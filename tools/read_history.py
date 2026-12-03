"""Return verified archived league appearances for players in this match."""

from collections import Counter
import json
import sys

def read_history(path, player_ids):
    import fmsave

    with fmsave.open(path, strict=True) as save:
        if save.info.build != "27.1.1+2511875" or not save.info.game_date:
            return None
        players = list(save.players())
        game_counts = Counter(p.unique_id for p in players)
        save_counts = Counter(p.uid for p in players)
        game_id = {p.uid: p.unique_id for p in players if p.unique_id in player_ids
                   and game_counts[p.unique_id] == 1 and save_counts[p.uid] == 1}
        rows = []
        for row in save.player_season_history():
            if row.player_uid not in game_id or row.kind != "league" or not row.club_uid or not row.club_name:
                continue
            appearances = row.starts + row.substitute_appearances
            if appearances > 0:
                rows.append(dict(PlayerId=game_id[row.player_uid], ClubId=row.club_uid, Club=row.club_name,
                                 Appearances=appearances, ArchiveYear=row.season_year))
        return dict(SavedDate=save.info.game_date.isoformat(), Rows=rows)


if __name__ == "__main__":
    selected = {int(value) for value in sys.argv[2].split(",")}
    print(json.dumps(read_history(sys.argv[1], selected), ensure_ascii=True))
