"""Verify a built player package, upload a draft, or publish the verified draft."""

import argparse
import hashlib
import json
import re
import subprocess
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from package_windows import PLUGIN_DIR, UNITY_LIBS_ENTRY, digest, git, package_name, release_version


REPOSITORY = "liuli195/fm-commentary-studio"
RELEASE_REPO = f"github.com/{REPOSITORY}"


def verify(repo: Path, asset: Path, accepted_hash: str) -> dict:
    version = release_version(repo)
    if asset.name != package_name(version):
        raise ValueError("安装包文件名与仓库版本不符。")
    record = json.loads(asset.with_suffix(".build.json").read_text(encoding="utf-8"))
    if record["asset"] != asset.name or record["version"] != version:
        raise ValueError("安装包与构建记录的版本或文件名不一致。")
    commit = git(repo, "rev-parse", "HEAD")
    if record["commit"] != commit:
        raise ValueError("构建记录与当前提交不一致。")
    actual_hash = digest(asset)
    if record["sha256"] != actual_hash or accepted_hash.casefold() != actual_hash:
        raise ValueError("安装包与构建记录或验收校验值不一致。")
    with ZipFile(asset) as archive:
        names = archive.namelist()
        manifest = json.loads(Path(__file__).with_name("loader-materials.json").read_text(encoding="utf-8"))
        required = {
            "BepInEx/config/BepInEx.cfg", *(f"ThirdParty/{name}" for name in manifest),
            "winhttp.dll", "doorstop_config.ini", "BepInEx/core/BepInEx.Core.dll", UNITY_LIBS_ENTRY,
            "README.md", "FM-AI-Commentary-Install.md", "FM-AI-Commentary-LICENSE.txt", "ThirdParty/SOURCES.md",
            f"{PLUGIN_DIR}/FmAiCommentary.dll", f"{PLUGIN_DIR}/FmAiCommentary.deps.json",
        }
        if not required.issubset(names):
            raise ValueError("安装包缺少必需文件。")
        if len({name.casefold() for name in names}) != len(names) or archive.testzip():
            raise ValueError("安装包含重名文件或文件损坏。")
        for name, origin in manifest.items():
            if hashlib.sha256(archive.read(f"ThirdParty/{name}")).hexdigest() != origin["sha256"]:
                raise ValueError(f"第三方材料校验不符：{name}")
        for name in names:
            path = name.replace("\\", "/").casefold()
            parts = path.split("/")
            if ("save-reader" in parts or ".." in parts
                    or parts[-1] in {"read_history.py", "python.exe", "python314.dll", "python314.zip"}
                    or (path.startswith(f"{PLUGIN_DIR}/".casefold()) and name not in required)):
                raise ValueError("安装包含未经允许的解说目录文件。")
    return record


def gh(repo: Path, *args: str) -> str:
    return subprocess.check_output(["gh", *args], cwd=repo, text=True, encoding="utf-8").strip()


def check_remote(repo: Path, record: dict, tag: str) -> None:
    if record["clean"] is not True or git(repo, "status", "--porcelain", "--untracked-files=all"):
        raise ValueError("公开发布需要从干净仓库构建，并在干净仓库中运行。")
    urls = (f"https://github.com/{REPOSITORY}", f"https://github.com/{REPOSITORY}.git",
            f"git@github.com:{REPOSITORY}.git", f"ssh://git@github.com/{REPOSITORY}.git")
    if git(repo, "remote", "get-url", "origin") not in urls:
        raise ValueError("当前仓库的远端不是正式发布仓库。")
    main_ref = git(repo, "ls-remote", "origin", "refs/heads/main")
    if not main_ref.endswith("\trefs/heads/main"):
        raise ValueError("无法确认远端主分支。")
    tip = main_ref.split("\t", 1)[0]
    if tip != record["commit"]:
        comparison = f'repos/{REPOSITORY}/compare/{record["commit"]}...{tip}'
        status = gh(repo, "api", "--hostname", "github.com", comparison, "--jq", ".status")
        if status != "ahead":
            raise ValueError("安装包对应的提交未合入远端主分支。")
    ref = f"refs/tags/{tag}"
    remote_tags = git(repo, "ls-remote", "origin", ref, f"{ref}^{{}}")
    if remote_tags:
        tags = dict(line.split("\t")[::-1] for line in remote_tags.splitlines())
        if tags.get(f"{ref}^{{}}", tags.get(ref)) != record["commit"]:
            raise ValueError("已有同名标签指向另一提交。")


def find_release(repo: Path, tag: str) -> dict | None:
    pages = json.loads(gh(repo, "api", "--hostname", "github.com", f"repos/{REPOSITORY}/releases", "--paginate", "--slurp"))
    for page in pages:
        for release in page:
            if release["tag_name"] == tag:
                return release
    return None


def check_release(release: dict, tag: str, record: dict, notes: str, *, draft: bool) -> None:
    if (release["draft"] is not draft or release["target_commitish"] != record["commit"]
            or release["name"] != tag or release["prerelease"]
            or (release["body"] or "").replace("\r\n", "\n").strip() != notes):
        raise ValueError("同版发布的状态、提交或说明不一致，请先核对发布页。")
    assets = release["assets"]
    if len(assets) > 1 or any(item["name"] != record["asset"] for item in assets):
        raise ValueError("同版发布已有其他附件。")


def check_download(repo: Path, tag: str, record: dict, release: dict) -> None:
    if len(release["assets"]) != 1:
        raise ValueError("发布缺少完整安装包。")
    with TemporaryDirectory() as directory:
        gh(repo, "release", "download", tag, "--repo", RELEASE_REPO,
           "--pattern", record["asset"], "--dir", directory)
        if digest(Path(directory) / record["asset"]) != record["sha256"]:
            raise ValueError("从发布页下载的安装包校验值与验收包不一致。")


def deliver(repo: Path, asset: Path, record: dict, notes_path: Path, command: str, retry_empty_upload: bool) -> None:
    tag = f'v{record["version"]}'
    notes = notes_path.read_text(encoding="utf-8").strip()
    if not notes:
        raise ValueError("发布说明不能为空。")
    check_remote(repo, record, tag)
    release = find_release(repo, tag)
    if command == "draft":
        if release is None:
            gh(repo, "release", "create", tag, "--repo", RELEASE_REPO, "--draft",
               "--target", record["commit"], "--title", tag, "--notes-file", str(notes_path))
            release = find_release(repo, tag)
        if release is None:
            raise ValueError("未能读取发布草稿。")
        check_release(release, tag, record, notes, draft=True)
        if release["assets"]:
            existing = release["assets"][0]
            if existing["state"] == "starter" and existing["size"] == 0:
                if not retry_empty_upload:
                    raise ValueError("草稿留有上传失败的空附件。核实后可用 --retry-empty-upload 重试。")
                gh(repo, "api", "--hostname", "github.com", "--method", "DELETE",
                   f'repos/{REPOSITORY}/releases/assets/{existing["id"]}')
                release = find_release(repo, tag)
                if release is None:
                    raise ValueError("清理空附件后无法读回草稿。")
                check_release(release, tag, record, notes, draft=True)
        if not release["assets"]:
            gh(repo, "release", "upload", tag, str(asset), "--repo", RELEASE_REPO)
            release = find_release(repo, tag)
    elif release is not None and not release["draft"]:
        check_release(release, tag, record, notes, draft=False)
        check_download(repo, tag, record, release)
        print(release["html_url"])
        return

    if release is None:
        raise ValueError("请先创建并核对发布草稿。")
    check_release(release, tag, record, notes, draft=True)
    check_download(repo, tag, record, release)
    if command == "publish":
        gh(repo, "release", "edit", tag, "--repo", RELEASE_REPO, "--draft=false")
        release = find_release(repo, tag)
        if release is None:
            raise ValueError("未能读回已公开版本。")
        check_release(release, tag, record, notes, draft=False)
        check_download(repo, tag, record, release)
    print(release["html_url"])


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    actions = parser.add_subparsers(dest="command", required=True)
    for command in ("verify", "draft", "publish"):
        action = actions.add_parser(command)
        action.add_argument("--repo", type=Path, required=True)
        action.add_argument("--asset", type=Path, required=True)
        action.add_argument("--accepted-sha256", required=True, help="构建记录中的安装包 SHA-256 校验值")
        if command != "verify":
            action.add_argument("--notes", type=Path, required=True)
        if command == "draft":
            action.add_argument("--retry-empty-upload", action="store_true")
    options = parser.parse_args()
    repo, asset = options.repo.resolve(), options.asset.resolve()
    try:
        if not re.fullmatch(r"[A-Fa-f0-9]{64}", options.accepted_sha256):
            raise ValueError("请提供 64 位十六进制校验值。")
        record = verify(repo, asset, options.accepted_sha256)
        if options.command == "verify":
            print(json.dumps(record, ensure_ascii=False))
        else:
            deliver(repo, asset, record, options.notes.resolve(), options.command,
                    getattr(options, "retry_empty_upload", False))
    except (OSError, ValueError, KeyError, subprocess.CalledProcessError) as error:
        parser.exit(1, f"{error}\n")


if __name__ == "__main__":
    main()
