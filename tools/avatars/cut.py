#!/usr/bin/env python3
"""Cuts the round pictures out of a sheet of avatars.

    cut.py OUT SHEET [SHEET ...] [--grid 10x10]

Each picture is saved as OUT/<sheet>-<row><column>.png, round, with everything outside its ring see-through. A sheet
is a regular grid of circles on a dark background; a title line and faint grid lines are fine. OUT/<sheet>-found.png
shows what was taken, so a wrong cut is seen at once.
"""
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw


def busy(pixels):
    """How much is going on at every pixel: pictures are full of edges, the background has next to none."""
    gray = pixels.sum(axis=2) / 3
    across = np.abs(np.diff(gray, axis=1, prepend=gray[:, :1]))
    down = np.abs(np.diff(gray, axis=0, prepend=gray[:1]))
    return np.maximum(across, down) > 14


def lattice(profile, count):
    """The pitch and the start of `count` evenly spaced pictures along one side, where the profile is fullest."""
    length = len(profile)
    sums = np.concatenate([[0.0], np.cumsum(profile)])
    best = (-1e18, 0.0, 0.0)
    for pitch in np.arange(length / (count + 1.5), length / (count - 0.2), 0.25):
        width = pitch * 0.8
        for start in np.arange(0, length - pitch * (count - 1) - width, 1.0):
            inside = 0.0
            for i in range(count):
                left = int(start + i * pitch)
                inside += sums[int(left + width)] - sums[left]
            first, last = int(start), int(start + (count - 1) * pitch + width)
            outside = (sums[last] - sums[first]) - inside
            score = inside / (width * count) - outside / max(1.0, (last - first) - width * count)
            if score > best[0]:
                best = (score, pitch, start)
    return best[1], best[2]


def opened(mask):
    """The mask without anything thinner than three pixels, which takes the grid lines out."""
    def shifted(grid, pick):
        padded = np.pad(grid, 1, constant_values=not pick is np.maximum)
        out = padded[1:-1, 1:-1].copy()
        for dy in (0, 1, 2):
            for dx in (0, 1, 2):
                out = pick(out, padded[dy:dy + grid.shape[0], dx:dx + grid.shape[1]])
        return out

    return shifted(shifted(mask, np.minimum), np.maximum)


def circle_in(pixels, top, left, size):
    """The center and the diameter of the picture in one square of the grid."""
    top, left = max(0, top), max(0, left)
    cell = pixels[top:top + size, left:left + size].astype(int)
    patch = 5
    corners = np.concatenate([cell[:patch, :patch], cell[:patch, -patch:], cell[-patch:, :patch], cell[-patch:, -patch:]]).reshape(-1, 3)
    away = np.abs(cell - np.median(corners, axis=0)).sum(axis=2)
    mask = opened(away > 70)
    rows = np.flatnonzero(mask.sum(axis=1) >= 4)
    columns = np.flatnonzero(mask.sum(axis=0) >= 4)
    if len(rows) == 0 or len(columns) == 0:
        return None
    height, width = rows[-1] - rows[0] + 1, columns[-1] - columns[0] + 1
    middle_y, middle_x = (rows[0] + rows[-1] + 1) / 2, (columns[0] + columns[-1] + 1) / 2
    # A glow or a shadow makes one side longer than the other. The shorter side is the ring: along the longer one, the
    # ring is where most of the picture is.
    across = min(width, height)
    if height > across + 3:
        middle_y = fullest(mask.sum(axis=1), across)
        height = across
    if width > across + 3:
        middle_x = fullest(mask.sum(axis=0), across)
        width = across
    return top + middle_y, left + middle_x, width, height


def fullest(counts, length):
    """The middle of the stretch of this length that holds the most."""
    sums = np.concatenate([[0], np.cumsum(counts)])
    start = int(np.argmax(sums[length:] - sums[:-length]))
    return start + length / 2


def cut(sheet, out, across, down):
    image = Image.open(sheet).convert("RGB")
    pixels = np.asarray(image)
    edges = busy(pixels.astype(float))
    pitch_x, start_x = lattice(edges.sum(axis=0).astype(float), across)
    pitch_y, start_y = lattice(edges.sum(axis=1).astype(float), down)
    size = int(round(max(pitch_x, pitch_y)))
    found = image.copy()
    pen = ImageDraw.Draw(found)
    circles = []
    for row in range(down):
        for column in range(across):
            middle_y = start_y + row * pitch_y + pitch_y * 0.4
            middle_x = start_x + column * pitch_x + pitch_x * 0.4
            circles.append((row, column, circle_in(pixels, int(middle_y - size / 2), int(middle_x - size / 2), size)))

    usual = float(np.median([max(c[2], c[3]) for _, _, c in circles if c]))
    odd = []
    for row, column, circle in circles:
        name = f"{sheet.stem}-{row}{column}" if across <= 10 and down <= 10 else f"{sheet.stem}-{row:02}{column:02}"
        if circle is None or abs(circle[2] - circle[3]) > 5 or abs(max(circle[2], circle[3]) - usual) > usual * 0.12:
            odd.append((name, circle))
        if circle is None:
            continue
        y, x, width, height = circle
        across_it = max(width, height) + 1
        left, top = int(round(x - across_it / 2)), int(round(y - across_it / 2))
        picture = image.crop((left, top, left + across_it, top + across_it)).convert("RGBA")
        # The round edge is drawn four times as large and scaled down, so that it is smooth.
        shape = Image.new("L", (across_it * 4, across_it * 4), 0)
        ImageDraw.Draw(shape).ellipse((1, 1, across_it * 4 - 2, across_it * 4 - 2), fill=255)
        picture.putalpha(shape.resize((across_it, across_it), Image.LANCZOS))
        picture.save(out / f"{name}.png")
        pen.ellipse((left, top, left + across_it, top + across_it), outline=(255, 0, 255))
    found.save(out / f"{sheet.stem}-found.png")
    print(f"{sheet.name}: {len(circles) - sum(1 for _, _, c in circles if c is None)} pictures, about {usual:.0f} pixels across, pitch {pitch_x:.1f} x {pitch_y:.1f}")
    for name, circle in odd:
        print(f"  look at {name}: {'nothing found' if circle is None else f'{circle[2]} x {circle[3]}'}")


def main(arguments):
    grid = "10x10"
    if "--grid" in arguments:
        at = arguments.index("--grid")
        grid = arguments[at + 1]
        del arguments[at:at + 2]
    if len(arguments) < 2:
        sys.exit(__doc__)
    across, down = (int(part) for part in grid.split("x"))
    out = Path(arguments[0])
    out.mkdir(parents=True, exist_ok=True)
    for sheet in arguments[1:]:
        cut(Path(sheet), out, across, down)


if __name__ == "__main__":
    main(sys.argv[1:])
