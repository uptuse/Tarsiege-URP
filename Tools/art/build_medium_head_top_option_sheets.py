#!/usr/bin/env python3
"""Build labeled comparison sheets from the real Unity helmet captures."""

import os

from PIL import Image, ImageDraw, ImageFont


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ROOT = os.path.join(
    REPO, "Artifacts/review/armor-materials-20260827/medium-head-decals")
OPTIONS = [
    ("crestshield", "Crest Shield / Forest"),
    ("crestpillar", "Crest Pillar / Petrol"),
    ("cresthex", "Crest Hex / Moss"),
    ("crestcapsule", "Crest Capsule / Jade"),
    ("crestsplit", "Crest Split / Pine"),
    ("crownblock", "Crown Block / Petrol"),
    ("offsetcrest", "Offset Crest / Moss"),
    ("lowercrest", "Lower Crest / Forest"),
    ("crestbrow", "Crest Brow / Jade"),
    ("crestdisc", "Crest Disc / Black Green"),
    ("dome", "Dome / Forest"),
    ("splitdome", "Split Dome / Petrol"),
    ("keyblock", "Key Block / Moss"),
    ("crownarch", "Crown Arch / Pine"),
    ("offsetmonolith", "Offset Monolith / Jade"),
    ("hammerblock", "Hammer Block / Forest"),
    ("steppedfortress", "Stepped Fortress / Petrol"),
    ("twinblocks", "Twin Blocks / Moss"),
    ("twineclipse", "Twin Eclipse / Jade"),
    ("broadmask", "Broad Mask / Pine"),
]


def font(size, bold=False):
    names = [
        "/System/Library/Fonts/Supplemental/Arial Bold.ttf" if bold else
        "/System/Library/Fonts/Supplemental/Arial.ttf",
        "/System/Library/Fonts/Helvetica.ttc",
    ]
    for name in names:
        if os.path.exists(name):
            return ImageFont.truetype(name, size)
    return ImageFont.load_default()


def build(view):
    columns, rows = 5, 4
    cell_w, cell_h = 400, 450
    sheet = Image.new("RGB", (columns * cell_w, rows * cell_h), (8, 12, 18))
    draw = ImageDraw.Draw(sheet)
    title_font = font(25, True)
    sub_font = font(17, False)
    for index, (slug, label) in enumerate(OPTIONS, 1):
        row, column = divmod(index - 1, columns)
        x0, y0 = column * cell_w, row * cell_h
        path = os.path.join(ROOT, f"{index}_{slug}", f"{view}.png")
        image = Image.open(path).convert("RGB")
        image.thumbnail((382, 382), Image.Resampling.LANCZOS)
        x = x0 + (cell_w - image.width) // 2
        y = y0 + 58 + (382 - image.height) // 2
        sheet.paste(image, (x, y))
        draw.text((x0 + 14, y0 + 10), f"{index:02d}",
                  fill=(73, 180, 141), font=title_font)
        draw.text((x0 + 58, y0 + 13), label,
                  fill=(230, 235, 239), font=sub_font)
        draw.rectangle((x0, y0, x0 + cell_w - 1, y0 + cell_h - 1),
                       outline=(42, 50, 62), width=1)
    output = os.path.join(ROOT, f"TOP_OPTIONS_{view.upper()}.png")
    sheet.save(output, optimize=True)
    print(output)


if __name__ == "__main__":
    build("front")
    build("elevated")
