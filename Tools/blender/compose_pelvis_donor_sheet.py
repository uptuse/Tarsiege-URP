#!/usr/bin/env python3
"""Compose the pelvis donor renders produced by review_pelvis_donors.py."""

import os

from PIL import Image, ImageDraw, ImageFont


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
REVIEW_DIR = os.path.join(
    REPO, "Artifacts", "concepts", "light-hunter-rescue", "pelvis-donor-review")

MODELS = (
    ("HUNTER CURRENT", "hunter_current"),
    ("TACTICAL", "tactical"),
    ("EXTERMINATOR", "exterminator"),
    ("TROOPER", "trooper"),
)
ANGLES = (
    ("FRONT", "front"),
    ("THREE QUARTER", "three_quarter"),
    ("SIDE", "side"),
    ("BACK", "back"),
)

TILE = 560
HEADER = 60
ROW_LABEL = 44


def font(size):
    try:
        return ImageFont.truetype("/System/Library/Fonts/Helvetica.ttc", size)
    except Exception:
        return ImageFont.load_default()


def main():
    width = len(MODELS) * TILE
    height = HEADER + len(ANGLES) * (TILE + ROW_LABEL)
    sheet = Image.new("RGB", (width, height), (18, 21, 27))
    draw = ImageDraw.Draw(sheet)

    for column, (label, _) in enumerate(MODELS):
        draw.text((column * TILE + TILE // 2, 20), label,
                  fill=(235, 239, 245), font=font(23), anchor="mt")

    for row, (angle_label, angle_slug) in enumerate(ANGLES):
        row_y = HEADER + row * (TILE + ROW_LABEL)
        draw.rectangle((0, row_y, width, row_y + ROW_LABEL), fill=(29, 35, 44))
        draw.text((18, row_y + ROW_LABEL // 2), angle_label,
                  fill=(135, 221, 255), font=font(18), anchor="lm")
        for column, (_, model_slug) in enumerate(MODELS):
            path = os.path.join(REVIEW_DIR, "%s_%s.png" % (model_slug, angle_slug))
            tile = Image.open(path).convert("RGB")
            sheet.paste(tile, (column * TILE, row_y + ROW_LABEL))

    output = os.path.join(REVIEW_DIR, "pelvis_donor_review_sheet.png")
    sheet.save(output)
    print(output)


if __name__ == "__main__":
    main()
