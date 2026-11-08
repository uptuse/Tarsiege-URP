#!/usr/bin/env python3
"""Build labeled sheets from the real Unity Medium whole-body captures."""

import os

from PIL import Image, ImageDraw, ImageFont


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ROOT = os.path.join(
    REPO, "Artifacts/review/armor-materials-20260827/medium-whole-body-colorways")
OPTIONS = [
    ("heavyheritage", "Heavy Heritage"),
    ("forgetransfer", "Forge Transfer"),
    ("heavypolar", "Heavy Polar"),
    ("heavysiege", "Heavy Siege"),
    ("heavyranger", "Heavy Ranger"),
    ("heavycommand", "Heavy Command"),
    ("fleetcommand", "Fleet Command"),
    ("navalslate", "Naval Slate"),
    ("testpilot", "Test Pilot"),
    ("arcticservice", "Arctic Service"),
    ("nightinterceptor", "Night Interceptor"),
    ("rescueservice", "Rescue Service"),
    ("bonewarden", "Bone Warden"),
    ("mosscarapace", "Moss Carapace"),
    ("icepetrol", "Ice + Petrol"),
    ("jadecarbon", "Jade Carbon"),
    ("slateolive", "Slate + Olive"),
    ("obsidianceramic", "Obsidian + Ceramic"),
    ("diagonalstandard", "Diagonal Standard"),
    ("counterweight", "Counterweight"),
    ("officersplit", "Officer Split"),
    ("lowerguard", "Lower Guard"),
    ("leftcommand", "Left Command"),
    ("raideroffset", "Raider Offset"),
    ("sentinel", "Sentinel"),
    ("warden", "Warden"),
    ("vanguard", "Vanguard"),
    ("ghostpine", "Ghost Pine"),
    ("blackice", "Black Ice"),
    ("galeprime", "Gale Prime"),
]


def font(size, bold=False):
    path = ("/System/Library/Fonts/Supplemental/Arial Bold.ttf" if bold else
            "/System/Library/Fonts/Supplemental/Arial.ttf")
    if os.path.exists(path):
        return ImageFont.truetype(path, size)
    return ImageFont.load_default()


def build(view):
    columns, rows = 5, 6
    cell_w, cell_h = 360, 420
    sheet = Image.new("RGB", (columns * cell_w, rows * cell_h), (8, 12, 18))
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
                  fill=(74, 177, 136), font=number_font)
        draw.text((x0 + 55, y0 + 14), label,
                  fill=(230, 235, 239), font=label_font)
        if index in (1, 7, 13, 19, 25):
            draw.rectangle((x0 + 1, y0 + 1, x0 + cell_w - 2, y0 + cell_h - 2),
                           outline=(52, 114, 91), width=2)
        else:
            draw.rectangle((x0, y0, x0 + cell_w - 1, y0 + cell_h - 1),
                           outline=(42, 50, 62), width=1)
    output = os.path.join(ROOT, f"WHOLE_BODY_{view.upper()}.png")
    sheet.save(output, optimize=True)
    print(output)


if __name__ == "__main__":
    build("front")
    build("threequarter")
    build("back")
