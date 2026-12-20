"""Regenerate the Official Judgement artwork and chimes in place with Pillow."""

import struct
import wave
from math import cos, exp, pi, sin, tau
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[2]
SPRITES = ROOT / "Assets/Sprites/PulseBeacon"
CUES = ROOT / "Assets/StreamingAssets/JudgementCues"
SAMPLE_RATE = 24_000

FRAMES = (
    ("title.png", -60, "#ffba61", 1, True),
    ("title_dim.png", -70, "#edaa80", 0.6, True),
    ("title_rest.png", -80, "#c8b1ff", 0.13, True),
    ("title_accent.png", -50, "#fff1b0", 1.16, True),
    ("game_idle.png", -90, "#ffba61", 0.6, False),
    ("game_accent_left.png", -146, "#fff0a2", 1.08, False),
    ("game_accent_right.png", -34, "#fff0a2", 1.08, False),
    ("game_beat_left.png", -146, "#d5b3ff", 0.82, False),
    ("game_beat_right.png", -34, "#d5b3ff", 0.82, False),
    ("help.png", -35, "#d5b3ff", 0.7, False),
    ("search.png", -20, "#fff0a2", 0.85, False),
    ("display.png", -65, "#ffba61", 1, False),
    ("app_icon.png", -90, "#ffba61", 1, False),
)


def draw_frame(filename, angle, color, amplitude, tall):
    image = Image.new("RGBA", (1024, 1280 if tall else 1024))
    draw = ImageDraw.Draw(image)
    cx, cy = 512, image.height // 2

    def circle(radius):
        return (cx - radius, cy - radius, cx + radius, cy + radius)

    draw.ellipse(circle(439), fill=(100, 77, 214, 22))
    draw.ellipse(circle(409), fill=(125, 87, 222, 35))
    draw.ellipse(circle(381), fill="#161329", outline="#876be9", width=16)
    draw.arc(circle(356), 202, 338, fill="#cab6ff", width=9)
    draw.arc(circle(356), 22, 158, fill="#634eae", width=9)
    for index in range(12):
        direction = index * tau / 12
        dx, dy = cos(direction), sin(direction)
        draw.line([(cx + 305 * dx, cy + 305 * dy), (cx + 327 * dx, cy + 327 * dy)],
                  fill="#8e79ce", width=7)
    glyph = [(-203, 19), (-119, 19), (-66, -126), (-5, 142), (49, -39), (105, 19), (203, 19)]
    draw.line([(cx + x, cy + y * amplitude) for x, y in glyph], fill=color, width=22, joint="curve")
    baseline = cy + 19 * amplitude
    for x in (-203, 203):
        draw.ellipse((cx + x - 11, baseline - 11, cx + x + 11, baseline + 11), fill=color)
    direction = angle * pi / 180
    x, y = cx + 367 * cos(direction), cy + 367 * sin(direction)
    draw.ellipse((x - 17, y - 17, x + 17, y + 17), fill=color, outline="#fff3de", width=4)
    image.resize((image.width // 2, image.height // 2), Image.Resampling.LANCZOS).save(
        SPRITES / filename, optimize=True
    )


def cue_notes(name):
    if any(word in name for word in ("fail", "miss", "bad", "no_clear")):
        return (392, 311)
    if set(name) <= {"s", "+"} or any(word in name for word in ("clear", "perfect", "combo", "fc_", "ap_")):
        return (523, 659, 784)
    if any(word in name for word in ("init", "majdata", "ready", "welcome", "start")):
        return (440, 587, 698)
    return (523, 622)


def write_cue(path):
    pitches = cue_notes(path.stem.lower())
    variant = sum(path.name.encode()) % 3
    samples = bytearray()
    for index in range(int(SAMPLE_RATE * (0.105 * (len(pitches) - 1) + 0.255))):
        timestamp = index / SAMPLE_RATE
        value = 0
        for slot, pitch in enumerate(pitches):
            age = timestamp - slot * 0.105
            if 0 <= age < 0.255:
                frequency = pitch * 2 ** (variant / 12)
                envelope = min(1, age / 0.009, (0.255 - age) / 0.022) * exp(-15 * age)
                value += 0.21 * envelope * (sin(tau * frequency * age) + 0.18 * sin(tau * frequency * 2 * age))
        samples.extend(struct.pack("<h", round(32767 * value)))
    with wave.open(str(path), "wb") as result:
        result.setparams((1, 2, SAMPLE_RATE, 0, "NONE", "not compressed"))
        result.writeframes(samples)


if __name__ == "__main__":
    for frame in FRAMES:
        draw_frame(*frame)
    for metadata in sorted(CUES.glob("*.wav.meta")):
        write_cue(metadata.with_suffix(""))
