import unittest
from pathlib import Path

from src.fm_ai_commentary.replay import Broadcast, MatchEvent, replay


class ReplayTest(unittest.TestCase):
    def test_kickoff_plays_the_prepared_line_and_records_the_broadcast(self):
        audible_clips = []
        broadcasts = []
        kickoff_clip = Path("sample-kickoff.wav")

        replay(
            [MatchEvent(second=0, kind="kickoff")],
            {"kickoff": kickoff_clip},
            play=audible_clips.append,
            report=broadcasts.append,
        )

        self.assertEqual(audible_clips, [kickoff_clip])
        self.assertEqual(
            broadcasts,
            [Broadcast(second=0, scene="kickoff", clip=kickoff_clip)],
        )
