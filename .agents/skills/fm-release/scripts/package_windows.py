"""Build the complete Windows player package for FM AI Commentary."""

import argparse
import hashlib
import json
import re
import subprocess
import tomllib
from configparser import ConfigParser
from io import BytesIO
from pathlib import Path
from tempfile import TemporaryDirectory
from urllib.request import urlopen
from zipfile import ZIP_DEFLATED, ZipFile


LOADER_SHA256 = "bb1c510909b69522733791f3a0817a487379a52da6468a492f1c9c19b3ec6f9a"
UNITY_LIBS_SHA256 = "e84bedd41486a682cf3482e7dd029eca950f733b0f193c7d4581eab875adcc9e"
UNITY_LIBS_ENTRY = "BepInEx/unity-libs/6000.3.18.zip"
PLUGIN_DIR = "BepInEx/plugins/FM-AI-Commentary"
PAGE_PARSER = "HtmlAgilityPack.dll"
PAGE_PARSER_LICENSE = "HtmlAgilityPack-LICENSE.txt"
PAGE_DNS = "DnsClient.dll"
PAGE_DNS_LICENSE = "DnsClient-LICENSE.txt"
GAME_PROJECT = Path("src/FmAiCommentary.Game")


def digest(path: Path) -> str:
    with path.open("rb") as source:
        return hashlib.file_digest(source, "sha256").hexdigest()


def git(repo: Path, *args: str) -> str:
    return subprocess.check_output(["git", "-C", str(repo), *args], text=True, encoding="utf-8").strip()


def release_version(repo: Path) -> str:
    code = (repo / GAME_PROJECT / "Plugin.cs").read_text(encoding="utf-8")
    match = re.search(r'internal const string CurrentVersion = "([0-9]+\.[0-9]+\.[0-9]+)";', code)
    if match is None:
        raise ValueError("游戏插件版本必须是三段数字。")
    project = tomllib.loads((repo / "pyproject.toml").read_text(encoding="utf-8"))["project"]
    packages = tomllib.loads((repo / "uv.lock").read_text(encoding="utf-8"))["package"]
    locked = next((item["version"] for item in packages if item["name"] == project["name"]), None)
    if match[1] != project["version"] or match[1] != locked:
        raise ValueError("游戏插件、项目和依赖锁定文件的版本不一致。")
    return match[1]


def check(repo: Path, game_dir: Path) -> dict:
    if Path(git(repo, "rev-parse", "--show-toplevel")).resolve() != repo:
        raise ValueError("请提供目标仓库根目录。")
    for item in ("fm.exe", "BepInEx/core/BepInEx.Core.dll", "BepInEx/core/Mono.Cecil.dll", "BepInEx/interop/FM.Match.dll"):
        if not (game_dir / item).is_file():
            raise ValueError(f"本机编译所需文件缺失：{game_dir / item}")
    return {
        "version": release_version(repo),
        "commit": git(repo, "rev-parse", "HEAD"),
        "clean": not git(repo, "status", "--porcelain", "--untracked-files=all"),
    }


def read_materials(directory: Path, fetch_missing: bool, manifest_name: str) -> dict[str, bytes]:
    manifest = Path(__file__).with_name(manifest_name)
    files = {}
    for name, origin in json.loads(manifest.read_text(encoding="utf-8")).items():
        path = directory / name
        missing = not path.exists()
        if fetch_missing and missing:
            with urlopen(origin["url"], timeout=30) as response:
                content = response.read()
            if "entry" in origin:
                with ZipFile(BytesIO(content)) as upstream:
                    content = upstream.read(origin["entry"])
        else:
            content = path.read_bytes()
        if hashlib.sha256(content).hexdigest() != origin["sha256"]:
            raise ValueError(f"第三方材料校验不符：{name}")
        if missing:
            directory.mkdir(parents=True, exist_ok=True)
            with path.open("xb") as saved:
                saved.write(content)
        files[name] = content
    return files


def check_defaults(game: Path) -> Path:
    loader_config = game / "Assets/loader.cfg"
    logging = ConfigParser()
    logging.read_string(loader_config.read_text(encoding="utf-8"))
    if logging.getboolean("Logging.Console", "Enabled", fallback=True) or not logging.getboolean(
        "Logging.Disk", "Enabled", fallback=False
    ):
        raise ValueError("整包必须关闭加载器日志窗口，并保留文件日志。")
    config = json.loads((game / "Assets/config.example.json").read_text(encoding="utf-8"))
    if any(item["apiKey"] or item["voice"] or item["libraryOrigin"] for item in config["voiceProfiles"]) or any(
        item["apiKey"] or item["endpoint"] or item["model"] for item in config["textModels"]
    ) or config["voiceTranscriptEndpoint"] or config["starterLibraryKey"] or config["libraryStyle"]:
        raise ValueError("程序内的默认配置含个人配音音色、写词服务或密钥。")
    if config.get("backgroundSearch") != {"enabled": True}:
        raise ValueError("默认配置必须开启联网搜索。")
    return loader_config


def package_name(version: str) -> str:
    return f"FM-AI-Commentary-v{version}-win-x64.zip"


def build(repo: Path, game_dir: Path, options: argparse.Namespace, source_info: dict) -> Path:
    version = source_info["version"]
    game = repo / GAME_PROJECT
    output = options.output_dir / package_name(version)
    receipt = output.with_suffix(".build.json")
    if output.exists() or receipt.exists():
        raise FileExistsError(f"输出文件已存在：{output}")
    if digest(options.loader) != LOADER_SHA256:
        raise ValueError("加载器压缩包与官方固定版本 791 的校验值不符。")
    unity_archive = options.unity_libs.read_bytes()
    if hashlib.sha256(unity_archive).hexdigest() != UNITY_LIBS_SHA256:
        raise ValueError("引擎基础文件与官方 6000.3.18 压缩包校验值不符。")
    loader_config = check_defaults(game)
    verified_materials = read_materials(options.materials, options.fetch_materials, "loader-materials.json")
    reader = read_materials(options.materials, options.fetch_materials, "save-reader-materials.json")
    subprocess.run([
        "dotnet", "build", str(game / "FmAiCommentary.Game.csproj"), "-c", "Release",
        "--no-incremental", f"-p:FM27GameDir={game_dir}", f"-p:Version={version}",
    ], cwd=repo, check=True)
    if check(repo, game_dir) != source_info:
        raise ValueError("构建期间仓库版本或状态发生变化，请重试。")
    compiled = game / "bin/Release/net6.0"
    subprocess.run([
        "powershell.exe", "-NoProfile", "-NonInteractive", "-File",
        str(Path(__file__).with_name("check_plugin_version.ps1")),
        "-PluginPath", str(compiled / "FmAiCommentary.dll"),
        "-CecilPath", str(game_dir / "BepInEx/core/Mono.Cecil.dll"),
        "-ExpectedVersion", version,
    ], check=True)
    project_files = {
        "BepInEx/config/BepInEx.cfg": loader_config,
        f"{PLUGIN_DIR}/FmAiCommentary.dll": compiled / "FmAiCommentary.dll",
        f"{PLUGIN_DIR}/FmAiCommentary.deps.json": compiled / "FmAiCommentary.deps.json",
        f"{PLUGIN_DIR}/{PAGE_PARSER}": compiled / PAGE_PARSER,
        f"{PLUGIN_DIR}/{PAGE_DNS}": compiled / PAGE_DNS,
        "FM-AI-Commentary-Install.md": repo / "docs/install-windows.md",
        "FM-AI-Commentary-LICENSE.txt": repo / "LICENSE",
        "ThirdParty/SOURCES.md": repo / "docs/loader-sources.md",
    }
    options.output_dir.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(dir=output.parent) as temporary:
        archive = Path(temporary) / output.name
        with ZipFile(options.loader) as upstream, ZipFile(archive, "w", ZIP_DEFLATED) as package:
            for entry in upstream.infolist():
                package.writestr(entry, upstream.read(entry))
            for name, path in project_files.items():
                package.write(path, name)
            reader_dir = f"{PLUGIN_DIR}/save-reader"
            package.write(repo / "tools/read_history.py", f"{reader_dir}/read_history.py")
            for data in reader.values():
                with ZipFile(BytesIO(data)) as runtime:
                    for entry in runtime.infolist():
                        if not entry.is_dir():
                            package.writestr(f"{reader_dir}/{entry.filename}", runtime.read(entry))
            package.writestr(UNITY_LIBS_ENTRY, unity_archive)
            for name, content in verified_materials.items():
                package.writestr(f"ThirdParty/{name}", content)
        record = {**source_info, "asset": output.name, "sha256": digest(archive)}
        staged_receipt = Path(temporary) / receipt.name
        staged_receipt.write_text(json.dumps(record, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        archive.rename(output)
        try:
            staged_receipt.rename(receipt)
        except OSError:
            output.unlink()
            raise
    return output


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    for command in ("check", "build"):
        action = commands.add_parser(command)
        action.add_argument("--repo", type=Path, required=True, help="目标仓库根目录")
        action.add_argument("--game-dir", type=Path, required=True, help="本机已准备的游戏目录")
    action.add_argument("--loader", type=Path, required=True, help="固定版本 791 加载器压缩包")
    action.add_argument("--unity-libs", type=Path, required=True, help="6000.3.18 引擎基础文件压缩包")
    action.add_argument("--materials", type=Path, required=True, help="第三方材料目录")
    action.add_argument("--fetch-materials", action="store_true", help="下载材料清单内本机缺少的文件")
    action.add_argument("--output-dir", type=Path, required=True, help="完整安装包的输出目录")
    options = parser.parse_args()
    repo, game_dir = options.repo.resolve(), options.game_dir.resolve()
    try:
        info = check(repo, game_dir)
        if options.command == "check":
            print(json.dumps(info, ensure_ascii=False))
        else:
            print(build(repo, game_dir, options, info))
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        parser.exit(1, f"{error}\n")


if __name__ == "__main__":
    main()
