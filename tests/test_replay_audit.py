from io import StringIO
from unittest.mock import patch
import unittest
from pathlib import Path

from tools.replay_audit import CATALOG, audit, events


class ReplayAuditTest(unittest.TestCase):
    def setUp(self):
        self.base = Path("Replay-1")
        catalog = CATALOG
        data = {catalog: catalog.read_text(encoding="utf-8-sig")}

        class Stream(StringIO):
            def close(stream):
                data[stream.path] = stream.getvalue()
                super().close()

        def open_file(path, mode="r", **kwargs):
            handle = Stream(data[path] if mode == "r" else "")
            handle.path = path
            return handle

        self.enterContext(patch.object(Path, "open", open_file))
        self.enterContext(patch.object(Path, "exists", lambda path: path in data))
        self.base.with_suffix(".queue").write_text("ABC\tmatch.pkm\n" * 2)
        for i in range(2):
            path = Path(f"{self.base}-{i:02d}")
            path.with_suffix(".log").write_text("0 input ABC match.pkm\n1 complete 0 0 9 9\n2 done\n")
            path.with_suffix(".tsv").write_text(self.record(0) + self.record(1))

    @staticmethod
    def record(index, time=4):
        return f"0\t{index}\t{time}\tEventFoulTrip\t2\t11\t22\t-1\t-1\t-1\t-1\t0\t0\t3\n"

    def test_last_update_and_repeat(self):
        path = Path(f"{self.base}-00.tsv")
        path.write_text(self.record(0) + self.record(1, 3) + self.record(1))
        self.assertTrue(audit(self.base, {}))
        self.assertEqual(events(path)[1][0], 4)
        self.assertIn("客 22", Path(f"{self.base}-reviews.csv").read_text(encoding="utf-8-sig"))

    def test_incomplete_and_missing(self):
        Path(f"{self.base}-01.log").write_text("0 input ABC match.pkm\n1 incomplete\n2 done\n")
        self.assertFalse(audit(self.base, {}))
        path = Path(f"{self.base}-00.tsv")
        path.write_text(self.record(1))
        with self.assertRaises(ValueError):
            events(path)

    def test_changed_action_time(self):
        Path(f"{self.base}-01.tsv").write_text(self.record(0) + self.record(1, 7))
        with self.assertRaises(SystemExit):
            audit(self.base, {})
