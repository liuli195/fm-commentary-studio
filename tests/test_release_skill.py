import unittest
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
