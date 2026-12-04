"""Build a local Windows x64 installation candidate from a pinned loader archive."""

import argparse
import hashlib
import json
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
PROJECT = Path(__file__).resolve().parents[1]


def read_materials(directory: Path, fetch_missing: bool, manifest_name: str = "loader-materials.json") -> dict[str, bytes]:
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


def build_candidate(loader: Path, output: Path, materials: Path, unity_libs: Path, fetch_missing: bool = False) -> None:
    with loader.open("rb") as source:
        if hashlib.file_digest(source, "sha256").hexdigest() != LOADER_SHA256:
            raise ValueError("加载器压缩包与官方固定版本 791 的校验值不符。")
        source.seek(0)
        unity_archive = unity_libs.read_bytes()
        if hashlib.sha256(unity_archive).hexdigest() != UNITY_LIBS_SHA256:
            raise ValueError("引擎基础文件与官方 6000.3.18 压缩包校验值不符。")
        game = PROJECT / "src/FmAiCommentary.Game"
        compiled = game / "bin/Release/net6.0"
        loader_config = game / "Assets/loader.cfg"
        logging = ConfigParser()
        logging.read_string(loader_config.read_text(encoding="utf-8"))
        if logging.getboolean("Logging.Console", "Enabled", fallback=True) or not logging.getboolean(
            "Logging.Disk", "Enabled", fallback=False
        ):
            raise ValueError("整包必须关闭加载器日志窗口，并保留文件日志。")
        settings = game / "Assets/config.example.json"
        config = json.loads(settings.read_text(encoding="utf-8"))
        if any(item["apiKey"] or item["voice"] or item["libraryOrigin"] for item in config["voiceProfiles"]) or any(
            item["apiKey"] or item["endpoint"] or item["model"] for item in config["textModels"]
        ) or config["voiceTranscriptEndpoint"] or config["starterLibraryKey"] or config["libraryStyle"]:
            raise ValueError("配置样例含配音音色、写词地址或密钥。")
        if config.get("backgroundSearch") != {"enabled": True}:
            raise ValueError("配置样例必须开启联网搜索。")
        project_files = {
            "BepInEx/config/BepInEx.cfg": loader_config,
            f"{PLUGIN_DIR}/FmAiCommentary.dll": compiled / "FmAiCommentary.dll",
            f"{PLUGIN_DIR}/FmAiCommentary.deps.json": compiled / "FmAiCommentary.deps.json",
            f"{PLUGIN_DIR}/config.json": settings,
            "FM-AI-Commentary-Install.md": PROJECT / "docs/install-windows.md",
            "FM-AI-Commentary-LICENSE.txt": PROJECT / "LICENSE",
            "ThirdParty/SOURCES.md": PROJECT / "docs/loader-sources.md",
        }
        if output.exists():
            raise FileExistsError(f"输出文件已存在：{output}")
        verified_materials = read_materials(materials, fetch_missing)
        reader = read_materials(materials, fetch_missing, "save-reader-materials.json")
        with TemporaryDirectory(dir=output.parent) as temporary:
            archive = Path(temporary) / "candidate.zip"
            with ZipFile(source) as upstream, ZipFile(archive, "w", ZIP_DEFLATED) as candidate:
                for entry in upstream.infolist():
                    candidate.writestr(entry, upstream.read(entry))
                for name, path in project_files.items():
                    candidate.write(path, name)
                reader_dir = f"{PLUGIN_DIR}/save-reader"
                candidate.write(PROJECT / "tools/read_history.py", f"{reader_dir}/read_history.py")
                for data in reader.values():
                    with ZipFile(BytesIO(data)) as runtime:
                        for entry in runtime.infolist():
                            if not entry.is_dir():
                                candidate.writestr(f"{reader_dir}/{entry.filename}", runtime.read(entry))
                candidate.writestr(UNITY_LIBS_ENTRY, unity_archive)
                for name, content in verified_materials.items():
                    candidate.writestr(f"ThirdParty/{name}", content)
            archive.rename(output)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("loader", type=Path, help="官方 Windows x64 加载器压缩包（固定版本 791）")
    parser.add_argument("output", type=Path, help="本机验收压缩包的输出路径")
    parser.add_argument("--materials", type=Path, required=True, help="固定版本的第三方许可和源码材料目录")
    parser.add_argument("--unity-libs", type=Path, required=True, help="官方 6000.3.18 引擎基础文件压缩包")
    parser.add_argument("--fetch-materials", action="store_true", help="从固定来源下载本机缺少的第三方材料")
    options = parser.parse_args()
    try:
        build_candidate(options.loader, options.output, options.materials, options.unity_libs, options.fetch_materials)
    except (OSError, ValueError) as error:
        parser.exit(1, f"{error}\n")
    print(options.output)


if __name__ == "__main__":
    main()
