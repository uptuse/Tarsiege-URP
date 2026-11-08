#!/usr/bin/env python3
"""Build labeled sheets for thirty real Unity Forge Medium treatments."""

import os

from PIL import Image, ImageDraw, ImageFont


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ROOT = os.path.join(
    REPO, "Artifacts/review/armor-materials-20260827/medium-forge-versions")
OPTIONS = [
    ("heavyparity", "Heavy Parity"),
    ("heavyplatemap", "Heavy Plate Map"),
    ("heavylinework", "Heavy Linework"),
    ("heavywarmmetal", "Heavy Warm Metal"),
    ("heavyinverse", "Heavy Inverse"),
    ("heavycommand", "Heavy Command"),
    ("coalguard", "Coal Guard"),
    ("cinder", "Cinder"),
    ("blackfurnace", "Black Furnace"),
    ("nightsmelter", "Night Smelter"),
    ("ashpatrol", "Ash Patrol"),
    ("carbonservice", "Carbon Service"),
    ("bronzewarden", "Bronze Warden"),
    ("oxideofficer", "Oxide Officer"),
    ("burnished", "Burnished"),
    ("copperrail", "Copper Rail"),
    ("emberspine", "Ember Spine"),
    ("heatshield", "Heatshield"),
    ("diagonalanvil", "Diagonal Anvil"),
    ("counterburn", "Counterburn"),
    ("splitfoundry", "Split Foundry"),
    ("lowerguard", "Lower Guard"),
    ("lefthammer", "Left Hammer"),
    ("raideroxide", "Raider Oxide"),
    ("sentinelforge", "Sentinel Forge"),
    ("wardenforge", "Warden Forge"),
    ("vanguarddark", "Vanguard Dark"),
    ("vanguardbronze", "Vanguard Bronze"),
    ("vanguardember", "Vanguard Ember"),
    ("vanguardprime", "Vanguard Prime"),
]


def font(size, bold=False):
    path = ("/System/Library/Fonts/Supplemental/Arial Bold.ttf" if bold else
            "/System/Library/Fonts/Supplemental/Arial.ttf")
    return ImageFont.truetype(path, size) if os.path.exists(path) else ImageFont.load_default()


def build(view):
    columns, rows = 5, 6
    cell_w, cell_h = 360, 420
    sheet = Image.new("RGB", (columns * cell_w, rows * cell_h), (8, 11, 16))
    draw = ImageDraw.Draw(sheet)
    number_font = font(24, True)
    label_font = font(16)
    for index, (slug, label) in enumerate(OPTIONS, 1):
        row, column = divmod(index - 1, columns)
        x0, y0 = column * cell_w, row * cell_h
        path = os.path.join(ROOT, f"{index}_{slug}", f"{view}.png")
        image = Image.open(path).convert("RGB")
        image.thumbnail((346, 350), Image.Resampling.LANCZOS)
        x = x0 + (cell_w - image.width) // 2
        y = y0 + 56 + (350 - image.height) // 2
        sheet.paste(image, (x, y))
        draw.text((x0 + 12, y0 + 10), f"{index:02d}",
                  fill=(206, 91, 35), font=number_font)
        draw.text((x0 + 55, y0 + 14), label,
                  fill=(230, 233, 236), font=label_font)
        outline = (130, 59, 29) if index in (1, 7, 13, 19, 25) else (43, 49, 58)
        width = 2 if index in (1, 7, 13, 19, 25) else 1
        draw.rectangle((x0 + 1, y0 + 1, x0 + cell_w - 2, y0 + cell_h - 2),
                       outline=outline, width=width)
    output = os.path.join(ROOT, f"FORGE_VERSIONS_{view.upper()}.png")
    sheet.save(output, optimize=True)
    print(output)


if __name__ == "__main__":
    for camera_view in ("front", "threequarter", "back"):
        build(camera_view)
