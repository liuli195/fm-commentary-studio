import hashlib
import json
import sys
import unittest
from io import BytesIO
from unittest.mock import patch
from zipfile import ZipFile
from pathlib import Path


class ReleaseSkillTests(unittest.TestCase):
    def test_claude_entry_records_path_to_shared_release_skill(self):
        repo = Path(__file__).resolve().parents[1]
        claude_entry = repo / ".claude" / "skills" / "fm-release"
        shared_skill = repo / ".agents" / "skills" / "fm-release"

        # Git may check out symlinks as text on Windows. This checks the
        # recorded target; native skill discovery requires a real link.
        if claude_entry.is_symlink():
            target = claude_entry.readlink()
        else:
            target = Path(claude_entry.read_text(encoding="utf-8"))

        self.assertFalse(target.is_absolute())
        self.assertEqual((claude_entry.parent / target).resolve(), shared_skill)
        self.assertTrue((shared_skill / "SKILL.md").is_file())

    def test_package_without_save_reader(self):
        repo = Path(__file__).resolve().parents[1]
        scripts = repo / ".agents/skills/fm-release/scripts"
        with patch.object(sys, "path", [str(scripts), *sys.path]):
            import publish_release as release

        asset = Path(release.package_name("1.0.0"))
        receipt = dict(version="1.0.0", asset=asset.name, commit="abc", sha256="123")
        plugin = release.PLUGIN_DIR
        required = ["winhttp.dll", "doorstop_config.ini", "BepInEx/core/BepInEx.Core.dll",
                    release.UNITY_LIBS_ENTRY, "README.md", "FM-AI-Commentary-Install.md", "FM-AI-Commentary-LICENSE.txt",
                    "ThirdParty/SOURCES.md", f"{plugin}/FmAiCommentary.dll", f"{plugin}/FmAiCommentary.deps.json"]

        required += ["BepInEx/config/BepInEx.cfg", "ThirdParty/example-LICENSE.txt"]
        manifest = {"example-LICENSE.txt": {"sha256": hashlib.sha256(b"sample").hexdigest()}}

        def verify(names):
            data = BytesIO()
            with ZipFile(data, "w") as archive:
                for name in names:
                    archive.writestr(name, "sample")
            with (patch.object(release, "release_version", return_value="1.0.0"),
                  patch.object(release, "git", return_value="abc"),
                  patch.object(release, "digest", return_value="123"),
                  patch.object(Path, "read_text", autospec=True, side_effect=lambda path, **kw:
                               json.dumps(manifest if path.name == "loader-materials.json" else receipt)),
                  patch.object(release, "ZipFile", return_value=ZipFile(data))):
                return release.verify(repo, asset, "123")

        self.assertEqual(verify(required), receipt)
        for names in ([name for name in required if name != "README.md"],
                      required[:-1], required[:-2] + required[-1:], required[1:], required + ["read_history.py"], required + [f"{plugin}/save-reader/python.exe"],
                      required + [r"Extra\SAVE-READER\read_history.py"], required + [f"{plugin}/other.dll"]):
            with self.assertRaises(ValueError):
                verify(names)
        manifest["example-LICENSE.txt"]["sha256"] = "incorrect"
        with self.assertRaises(ValueError):
            verify(required)
