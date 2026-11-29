import argparse
from collections.abc import Callable, Iterable, Mapping
from dataclasses import dataclass
from pathlib import Path


@dataclass(frozen=True)
class MatchEvent:
    second: int
    kind: str


@dataclass(frozen=True)
class Broadcast:
    second: int
    scene: str
    clip: Path


def replay(
    events: Iterable[MatchEvent],
    clips: Mapping[str, Path],
    *,
    play: Callable[[Path], None],
    report: Callable[[Broadcast], None],
) -> None:
    for event in events:
        if event.kind != "kickoff":
            continue
        clip = clips.get("kickoff")
        if clip is not None:
            play(clip)
            report(Broadcast(event.second, "kickoff", clip))


def main() -> int:
    parser = argparse.ArgumentParser(description="用自建比赛样例播放开球解说。")
    parser.add_argument("clip", type=Path, help="本机开球录音的 WAV 文件")
    args = parser.parse_args()
    if not args.clip.is_file():
        parser.error(f"找不到录音文件：{args.clip}")

    import winsound

    def play(clip: Path) -> None:
        winsound.PlaySound(str(clip), winsound.SND_FILENAME | winsound.SND_NODEFAULT)

    def report(broadcast: Broadcast) -> None:
        print(f"{broadcast.second} 秒 | {broadcast.scene} | 已播放 {broadcast.clip.name}")

    try:
        replay([MatchEvent(0, "kickoff")], {"kickoff": args.clip}, play=play, report=report)
    except RuntimeError as error:
        parser.exit(1, f"录音播放失败：{error}\n")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
