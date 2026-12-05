from datetime import date
from types import SimpleNamespace
from unittest import TestCase
from unittest.mock import MagicMock, patch

from tools.read_history import read_history


class SaveHistoryTest(TestCase):
    def test_game_ids_join_through_player_table_and_ambiguous_ids_are_dropped(self):
        career = MagicMock()
        career.info = SimpleNamespace(build="27.1.1+2511875", game_date=date(2027, 2, 2))
        career.players.return_value = [SimpleNamespace(uid=11, unique_id=22, full_name="Lin Hai", birth_date=date(1998, 2, 4)), SimpleNamespace(uid=22, unique_id=33),
                                       SimpleNamespace(uid=44, unique_id=33)]
        career.player_season_history.return_value = [
            SimpleNamespace(player_uid=uid, kind="league", club_uid=uid, club_name=f"Club {uid}", starts=2,
                            substitute_appearances=0, season_year=2026) for uid in (11, 22, 44)]
        package = MagicMock()
        package.open.return_value.__enter__.return_value = career
        with patch.dict("sys.modules", fmsave=package):
            self.assertEqual(read_history("example.fm", {22, 33}), {
                "SavedDate": "2027-02-02", "People": [{"PlayerId": 22, "FullName": "Lin Hai", "BirthDate": "1998-02-04"}],
                "Rows": [
                    {"PlayerId": 22, "ClubId": 11, "Club": "Club 11", "Appearances": 2, "ArchiveYear": 2026}]})

    def test_season_and_previous_meeting_use_only_confirmed_match_clubs(self):
        career = MagicMock()
        career.info = SimpleNamespace(build="27.1.1+2511875", game_date=date(2027, 2, 2))
        career.players.return_value = [SimpleNamespace(uid=i, unique_id=i, full_name=None, birth_date=None,
            club_uid=i, club_name=f"Club {i}") for i in (11, 22)]
        career.player_season_stats.return_value = [SimpleNamespace(player_uid=11, club_uid=11, club_name="Club 11",
            kind="overall", starts=4, substitute_appearances=1, goals=3, assists=1, average_rating=7.3)]
        career.fixtures.return_value = [SimpleNamespace(home_club_uid=11, away_club_uid=22, home_club_name="Club 11",
            away_club_name="Club 22", home_team_slot=0, away_team_slot=0, date=date(2027,1,10),
            played=True, home_goals=2, away_goals=0, competition_name="Cup")]
        package = MagicMock()
        package.open.return_value.__enter__.return_value = career
        with patch.dict("sys.modules", fmsave=package):
            summary = read_history("example.fm", {11,22}, {11}, {22})
        self.assertEqual(summary["Season"][0]["Goals"], 3)
        self.assertEqual(summary["Meetings"][0]["AwayGoals"], 0)
        self.assertEqual(summary["Meetings"][0]["Date"], "2027-01-10")
