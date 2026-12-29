#!/usr/bin/env python3
"""Makes the app's avatar pictures from the cut-out ones.

    pack.py CUT [--again]

Reads pictures.txt beside this file: one line per picture, "number group source", with _ for a space in the name of a
group. A line "order group group ..." puts the groups in the order they are shown in. A number belongs to its picture
for good, because players' choices are stored as numbers: add new pictures at the end, and take one away by deleting
its line, never by giving its number to another. Writes src/VpxStudio.App/Assets/Avatars/<number>.webp and index.txt.
Pictures that are already there are left alone unless --again is given.
"""
import sys
from pathlib import Path

from PIL import Image

here = Path(__file__).resolve().parent
target = here.parent.parent / "src" / "VpxStudio.App" / "Assets" / "Avatars"


def main(arguments):
    again = "--again" in arguments
    arguments = [one for one in arguments if one != "--again"]
    if len(arguments) != 1:
        sys.exit(__doc__)
    cut = Path(arguments[0])
    target.mkdir(parents=True, exist_ok=True)
    groups, seen = {}, set()
    for line in (here / "pictures.txt").read_text().splitlines():
        if not line.strip() or line.startswith("#"):
            continue
        if line.startswith("order "):
            groups = {name.replace("_", " "): [] for name in line.split()[1:]}
            continue
        number, group, source = line.split()
        if number in seen:
            sys.exit(f"{number} is listed twice.")
        seen.add(number)
        groups.setdefault(group.replace("_", " "), []).append(number)
        picture = target / f"{number}.webp"
        if again or not picture.exists():
            Image.open(cut / f"{source}.png").save(picture, "WEBP", quality=92, method=6)
    for old in target.glob("*.webp"):
        if old.stem not in seen:
            old.unlink()
    (target / "index.txt").write_text("".join(f"{group}: {' '.join(numbers)}\n" for group, numbers in groups.items() if numbers))
    print(f"{len(seen)} pictures in {len(groups)} groups, {sum(one.stat().st_size for one in target.glob('*.webp')) // 1024} KB")


if __name__ == "__main__":
    main(sys.argv[1:])
