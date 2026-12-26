"""Draws Hamr.ico: a feather of Freyja's feather cloak (Old Norse fjaðrhamr), as mesh triangles.

James chose it on 2026-12-26 (review question q002383). Run `python make_icon.py` (needs Pillow) after a change;
Hamr.ico is generated and never edited by hand. Shapes and colours are chosen by eye.
"""
import math
from pathlib import Path

from PIL import Image, ImageDraw

CANVAS = 1024
NAVY = [(38, 74, 156), (52, 98, 188), (80, 132, 218), (128, 174, 244)]
TEAL = [(0, 136, 140), (0, 164, 164), (44, 192, 186), (110, 214, 204)]
WHITE = (255, 255, 255)
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]  # the sizes Windows asks for between 100% and 250% scaling
SMALL = 32  # up to this size: fewer and wider barbs, and no white mesh lines, which would blur the shape


def feather(small):
    image = Image.new('RGBA', (CANVAS, CANVAS))
    draw = ImageDraw.Draw(image)
    barbs, spread, line, quill = (4, 1.45, 0, 80) if small else (7, 1.0, 14, 44)

    def shaft(t):
        return 210 + 560 * t + 90 * math.sin(math.pi * t), 930 - 850 * t

    def half_width(t):
        return spread * 165 * math.sin(math.pi * min(1, t * 0.88 + 0.12) ** 0.8)

    def triangle(points, colour):
        draw.polygon(points, fill=colour)
        if line:
            draw.line(points + points[:1], fill=WHITE, width=line, joint='curve')

    def barb_tip(point, angle, reach, side):
        across = angle + side * math.pi / 2
        return (point[0] + reach * (math.cos(across) + 0.55 * math.cos(angle)),
                point[1] + reach * (math.sin(across) + 0.55 * math.sin(angle)))

    stations = []
    for k in range(barbs + 1):
        t = 0.2 + 0.8 * k / barbs
        here, before = shaft(t), shaft(t - 0.01)
        angle = math.atan2(here[1] - before[1], here[0] - before[0])
        stations.append((here, angle, half_width(k / barbs) if k < barbs else 0))

    for k, ((p, a, r), (q, b, r2)) in enumerate(zip(stations, stations[1:])):
        for side, colours in ((-1, NAVY), (1, TEAL)):
            inner = barb_tip(p, a, 0.72 * r + 20, side)
            outer = barb_tip(q, b, 1.2 * r2 + (25 if k == barbs - 1 else 0), side)
            triangle([p, inner, q], colours[1 + k % 2])
            triangle([inner, outer, q], colours[2 + k % 2])
    draw.line([shaft(0), shaft(0.24)], fill=NAVY[0], width=quill)
    return image


def icon(size):
    image = feather(size <= SMALL)
    image = image.crop(image.getbbox())
    margin = 0 if size <= SMALL else size // 32
    scale = (size - 2 * margin) / max(image.size)
    image = image.resize([max(1, round(side * scale)) for side in image.size], Image.LANCZOS)
    square = Image.new('RGBA', (size, size))
    square.paste(image, ((size - image.width) // 2, (size - image.height) // 2))
    return square


if __name__ == '__main__':
    images = [icon(size) for size in SIZES]
    images[-1].save(Path(__file__).with_name('Hamr.ico'), sizes=[(s, s) for s in SIZES], append_images=images[:-1])
