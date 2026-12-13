"""Offline audit of game event records. No commentary text is consumed."""
import argparse
import csv
import json
from collections import Counter, defaultdict
from pathlib import Path


def events(path):
    result = {}
    with path.open(encoding="utf-8-sig") as fp:
        for row in csv.reader(fp, delimiter="\t"):
            batch, index, clock, code, mask, *data = row
            if len(data) != 9:
                raise ValueError(path)
            if int(index) < 0:
                raise ValueError("负事件编号")
            result[int(index)] = (int(clock), code, int(mask), *map(int, data))
    if not result or sorted(result) != list(range(len(result))):
        raise ValueError(f"事件不连续 {path}")
    return result


def original(path):
    signals, names, frame = {}, {}, {}
    with Path(path).open(encoding="utf-8-sig") as fp:
        for line in fp:
            payload = line.partition("重放证据：")[2]
            if not payload:
                continue
            entry = json.loads(payload)
            data = entry["data"]
            if entry["kind"] == "frame":
                frame = data["frame"]
                for signal in frame["signals"]:
                    signals[signal["index"]] = signal
            elif entry["kind"] == "name-queued":
                names[data["id"]] = data["name"]
    return signals, names, frame


def save(path, header, rows):
    with path.open("w", encoding="utf-8-sig", newline="") as fp:
        writer = csv.writer(fp)
        writer.writerow(header.split())
        writer.writerows(rows)


CATALOG = Path(__file__).resolve().parents[1] / "src/FmAiCommentary.Game/Assets/event-facts.tsv"


def audit(base, sources):
    with CATALOG.open(encoding="utf-8-sig") as fp:
        catalog = {row["事件"]: row["调查类别"] for row in csv.DictReader(fp, delimiter="\t")
                   if row["调查类别"] != "常规"}
    first, summary, changes, actions, reviews = {}, [], [], [], []
    counts = defaultdict(Counter)
    jobs = Path(f"{base}.queue").read_text(encoding="utf-8-sig").splitlines()
    for number, job in enumerate(jobs):
        digest, name = job.split("\t")
        key = Path(name).stem
        path = Path(f"{base}-{number:02d}")
        log = path.with_suffix(".log")
        if not log.exists():
            break
        lines = log.read_text(encoding="utf-8-sig").splitlines()
        if not lines or not lines[-1].endswith(" done"):
            break
        if digest != lines[0].split()[2]:
            raise ValueError(f"来源不符 {log}")
        finish = next((line.split() for line in lines if line.split()[1] == "complete"), None)
        if not finish or finish[4] != finish[5]:
            summary.append([number, key, "未完成"])
            continue
        rows = events(path.with_suffix(".tsv"))
        score = "-".join(finish[2:4])
        if digest in first:
            prior, old_score = first[digest]
            diff = [i for i in rows.keys() | prior.keys() if rows.get(i) != prior.get(i)]
            summary.append([number, key, score, len(rows), len(diff), old_score == score])
            for i in sorted(diff):
                changes.append([number, key, i, "复测", prior.get(i), rows.get(i)])
            continue
        first[digest] = rows, score
        signals, names, frame = original(sources[digest]) if digest in sources else ({}, {}, {})
        ok = Counter()
        for i, s in signals.items():
            r = rows.get(i)
            fields = {"时间": (s["clock"], r[0] if r else None),
                      "动作": (s["code"], r[1] if r else None)}
            if s["team"]:
                fields["队"] = (s["team"], ("Away" if r[2] & 1 else "Home") if r else None)
            if s.get("playerId", 0) > 0:
                fields["球员"] = (s["playerId"], r[3:9] if r else ())
            for field, (old, new) in fields.items():
                ok[field+"总"] += 1
                if (old in new if field == "球员" else old == new):
                    ok[field] += 1
                else:
                    changes.append([number, key, i, field, old, new])
        summary.append([number, key, score, len(rows), "", "", frame.get("clock"), finish[4],
                        f"{frame['homeGoals']}-{frame['awayGoals']}" if frame else "",
                        *[ok[k] for k in ("时间总","时间","动作","队总","队","球员总","球员")]])
        for i, row in rows.items():
            clock, code, mask, *values = row
            players = []
            for pos, uid in enumerate(values[:6]):
                side = "客" if mask & (1 << pos) else "主"
                players.append(f"{side} {uid} {names.get(uid, '')}" if uid > 0 else "")
            action = [number, key, i, clock, code, catalog.get(code, ""), "客" if mask & 1 else "主",
                      *players, *values[6:]]
            actions.append(action)
            if code in catalog:
                counts[code][number] += 1
                reviews.append(action + [" ".join(f"{j}.{rows[j][1]}" for j in
                                range(max(0, i-3), min(len(rows), i+7)))])
    def output(label, header, items):
        save(Path(f"{base}-{label}.csv"), header, items)
    head = "序号 录像 编号 时刻 动作 分组 首位队标 球员1 球员2 球员3 球员4 球员5 球员6 附加值 标记 持续"
    output("events", head, actions)
    output("reviews", head+" 前三至后六条（供核对）", reviews)
    output("catalog", "类别 事件 记录数 录像数", [[group, code, sum(counts[code].values()), len(counts[code])]
                                                  for code, group in catalog.items()])
    output("summary", "序号 录像 比分 事件数 复测不同条数 比分一致 原场末时刻 回放末时刻 原场末比分 原场条数 同时刻 同动作 有队 同队 有人 同人", summary)
    output("diff", "序号 录像 编号 项目 对照值 回放值", changes)
    try:
        print(f"回放 {len(summary)}/{len(jobs)}，不同录像 {len(first)}，事件 {len(actions)}，判罚相关 {len(reviews)}")
    except UnicodeEncodeError:
        print(f"Replays {len(summary)}/{len(jobs)}, unique {len(first)}, events {len(actions)}, rulings {len(reviews)}")
    if not jobs or len(summary) != len(jobs) or any(len(line) <= 3 for line in summary):
        return False
    if any(line[4] or line[5] is False for line in summary):
        raise SystemExit("复测不一致，请检查差异表")
    return True


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("base", type=Path)
    parser.add_argument("--logs", type=Path)
    args = parser.parse_args()
    files = json.loads(args.logs.read_text(encoding="utf-8-sig")) if args.logs else []
    if not audit(args.base, {f["sha"]: f["log"] for f in files}):
        raise SystemExit("有比赛未完成")
