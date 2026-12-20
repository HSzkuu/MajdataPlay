"""Validate the assets used by the Official Judgement Windows release."""

import argparse
import wave
from pathlib import Path

CUES = Path("Assets/StreamingAssets/JudgementCues")
PLAYER = "MajdataPlay-Official-Judgement"
BEACON_GUID = "a3e8d98ecb77400b82dd7934cc24160b"
OLD_MODEL_GUID = "a6e4c74ba1ccc0144bceae02e28f4a91"


def check_source():
    for path in (Path("Assets/Models/xxlb"), Path("Assets/StreamingAssets/Voice")):
        if path.exists() or path.with_suffix(".meta").exists():
            raise SystemExit(f"Reserved assets present: {path}")
    for root in (Path("Assets/Sprites"), Path("ArtMaterials")):
        for path in root.rglob("*"):
            if "xxlb" in path.name.lower():
                raise SystemExit(f"Reserved sprite present: {path}")
    for scene in Path("Assets/Scenes").rglob("*.unity"):
        if OLD_MODEL_GUID in scene.read_text(encoding="utf-8-sig"):
            raise SystemExit(f"Reserved model referenced in {scene}")
    for name in ("Calibrator", "List", "Practice", "Result", "TotalResult"):
        scene = Path(f"Assets/Scenes/{name}.unity")
        if BEACON_GUID not in scene.read_text(encoding="utf-8-sig"):
            raise SystemExit(f"Pulse Beacon missing from {scene}")

    cues = sorted(CUES.glob("*.wav"))
    if len(cues) != 58:
        raise SystemExit(f"Expected 58 synthesized cues, found {len(cues)}")
    for cue in cues:
        with wave.open(str(cue)) as sample:
            if sample.getnchannels() != 1 or sample.getnframes() == 0:
                raise SystemExit(f"Invalid cue: {cue}")
    print(f"Validated scene references and {len(cues)} synthesized cues")
    return cues


def check_player(build, cues):
    executable = build / f"{PLAYER}.exe"
    if not executable.is_file() or executable.stat().st_size == 0:
        raise SystemExit(f"Windows executable missing: {executable}")
    data = build / f"{PLAYER}_Data"
    streaming = data / "StreamingAssets"
    if (streaming / "Voice").exists():
        raise SystemExit(f"Reserved voice folder in {streaming}")
    output = streaming / CUES.name
    if {cue.name for cue in cues} != {cue.name for cue in output.glob("*.wav")}:
        raise SystemExit(f"Windows build has a different cue list: {output}")
    for cue in cues:
        if cue.read_bytes() != (output / cue.name).read_bytes():
            raise SystemExit(f"Windows build changed {cue.name}")
    bridge = next(data.rglob("FFmpegUnityBridge.dll"), None)
    if bridge is None:
        raise SystemExit(f"FFmpeg Windows bridge missing in {data}")
    with bridge.open("rb") as dll:
        if dll.read(2) != b"MZ":
            raise SystemExit(f"FFmpeg Windows bridge is not a PE binary: {bridge}")
    print(f"Validated {executable.name}, bundled cues and the FFmpeg Windows bridge")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build", type=Path, help="also validate the Windows player directory")
    args = parser.parse_args()
    source_cues = check_source()
    if args.build:
        check_player(args.build, source_cues)
