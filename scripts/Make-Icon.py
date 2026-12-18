"""Generate the multi-resolution Windows icon from the geometry in assets/Pinly.svg."""

from math import cos, radians, sin
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[1]
SCALE = 12
SIDE = 64 * SCALE
image = Image.new("RGBA", (SIDE, SIDE))
tile = Image.new("RGBA", image.size)
pixels = tile.load()
for y in range(SIDE):
    for x in range(SIDE):
        fraction = (x + y) / (2 * (SIDE - 1))
        rgb = tuple(round(a + (b - a) * fraction) for a, b in zip((32, 90, 131), (16, 40, 66)))
        pixels[x, y] = (*rgb, 255)


def bounds(*values):
    return tuple(round(value * SCALE) for value in values)


mask = Image.new("L", image.size)
ImageDraw.Draw(mask).rounded_rectangle(bounds(3, 3, 61, 61), 14 * SCALE, fill=255)
image.paste(tile, (0, 0), mask)
draw = ImageDraw.Draw(image)
draw.rounded_rectangle(bounds(3, 3, 61, 61), 14 * SCALE, outline="#64a4c7", width=round(1.15 * SCALE))
draw.arc(bounds(13, 13, 23, 23), 180, 270, fill="#6ca3bf", width=2 * SCALE)
draw.line([bounds(18, 13), bounds(26, 13)], fill="#6ca3bf", width=2 * SCALE)
draw.arc(bounds(41, 41, 51, 51), 0, 90, fill="#6ca3bf", width=2 * SCALE)
draw.line([bounds(38, 51), bounds(46, 51)], fill="#6ca3bf", width=2 * SCALE)

angle = radians(38)


def rotate(x, y):
    return bounds(32 + (x - 32) * cos(angle) - (y - 32) * sin(angle),
                  32 + (x - 32) * sin(angle) + (y - 32) * cos(angle))


pin = [rotate(x, y) for x, y in [(25, 17), (39, 17), (36.3, 20.3), (36.3, 28.7),
       (41.5, 33.7), (41.5, 36.5), (22.5, 36.5), (22.5, 33.7), (27.7, 28.7), (27.7, 20.3)]]
draw.polygon(pin, fill="#97e4ff")
draw.line(pin + pin[:1], fill="#e9faff", width=round(2.2 * SCALE), joint="curve")
draw.line([rotate(32, 36.5), rotate(32, 47)], fill="#e9faff", width=round(2.2 * SCALE))
image.resize((256, 256), Image.Resampling.LANCZOS).save(
    ROOT / "assets" / "Pinly.ico", sizes=[(size, size) for size in (16, 20, 24, 32, 40, 48, 64, 128, 256)]
)
