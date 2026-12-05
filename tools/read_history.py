"""Read saved game background for the players and teams in this match."""

from collections import Counter
import json
import sys

def read_history(path, player_ids, home_ids=None, away_ids=None):
    import fmsave

    with fmsave.open(path, strict=True) as save:
        if save.info.build != "27.1.1+2511875" or not save.info.game_date:
            return None
        players = list(save.players())
        game_counts = Counter(p.unique_id for p in players)
        save_counts = Counter(p.uid for p in players)
        game_id = {p.uid: p.unique_id for p in players if p.unique_id in player_ids
                   and game_counts[p.unique_id] == 1 and save_counts[p.uid] == 1}
        people = [dict(PlayerId=p.unique_id, FullName=p.full_name, BirthDate=p.birth_date.isoformat())
                  for p in players if p.uid in game_id and p.full_name and p.birth_date]
        rows = []
        for row in save.player_season_history():
            if row.player_uid not in game_id or row.kind != "league" or not row.club_uid or not row.club_name:
                continue
            appearances = row.starts + row.substitute_appearances
            if appearances > 0:
                rows.append(dict(PlayerId=game_id[row.player_uid], ClubId=row.club_uid, Club=row.club_name,
                                 Appearances=appearances, ArchiveYear=row.season_year))
        result = dict(SavedDate=save.info.game_date.isoformat(), Rows=rows, People=people)
        if home_ids is None or away_ids is None:
            return result
        try:
            result["Season"] = [dict(PlayerId=game_id[r.player_uid], Club=r.club_name, Starts=r.starts,
                Subs=r.substitute_appearances, Goals=r.goals, Assists=r.assists, Rating=r.average_rating)
                for r in save.player_season_stats() if r.player_uid in game_id and r.kind == "overall"]
        except fmsave.FmsaveError:
            pass
        # Only identify a side if every resolved club in its match roster agrees.
        def club(side):
            ids = {p.club_uid for p in players if game_id.get(p.uid) in side and p.club_uid}
            return next(iter(ids)) if len(ids) == 1 else None

        home, away = club(home_ids), club(away_ids)
        if home and away and home != away:
            try:
                past = (f for f in save.fixtures() if f.played and f.date and f.date < save.info.game_date
                        and {f.home_club_uid, f.away_club_uid} == {home, away}
                        and f.home_team_slot == 0 and f.away_team_slot == 0)
                result["Meetings"] = [dict(Date=f.date.isoformat(), Home=f.home_club_name, Away=f.away_club_name,
                    HomeGoals=f.home_goals, AwayGoals=f.away_goals, Competition=f.competition_name)
                    for f in sorted(past, key=lambda f: f.date, reverse=True)[:10]]
            except fmsave.FmsaveError:
                pass
        return result


if __name__ == "__main__":
    selected = {int(value) for value in sys.argv[2].split(",")}
    sides = [{int(x) for x in side.split(",") if x} for side in sys.argv[3:5]]
    print(json.dumps(read_history(sys.argv[1], selected, *sides), ensure_ascii=True))
