"""Package the files from a Unity Windows player directory."""

import argparse
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile


def shipping_path(path):
    return not any(
        part.casefold().endswith(("donotship", "dontshipitwithyourgame"))
        for part in path.parts
    )


def package(player, output):
    executables = list(player.glob("MajdataPlay-Official-Judgement*.exe"))
    if len(executables) != 1:
        raise SystemExit(f"Expected one Official Judgement executable in {player}")
    if not (player / f"{executables[0].stem}_Data").is_dir():
        raise SystemExit(f"Missing Unity player data in {player}")
    for name in ("UnityPlayer.dll", "LICENSE"):
        if not (player / name).is_file():
            raise SystemExit(f"Missing {name} in {player}")

    with ZipFile(output, "w", compression=ZIP_DEFLATED) as archive:
        for path in sorted(player.rglob("*")):
            relative = path.relative_to(player)
            if path.is_file() and shipping_path(relative):
                archive.write(path, relative.as_posix())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("player", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    package(args.player, args.output)
