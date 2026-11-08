#!/usr/bin/env python3
"""Compose the official Medium / Light baseline / official Heavy PBR gate."""

from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


ROOT = Path(__file__).resolve().parents[2]
ART = ROOT / "Artifacts/concepts/light-from-medium"
OUT = ART / "pbr-baseline/PBR_BASELINE_MEDIUM_LIGHT_HEAVY.png"
FONT = "/System/Library/Fonts/Supplemental/Arial.ttf"


def main():
    panels = [
        ("MEDIUM — OFFICIAL", "TACTICAL 4K PBR REFERENCE",
         ART / "full-color/COLOR_Medium_front.png"),
        ("LIGHT — BASELINE", "TACTICAL UV + SCULPT-AWARE HEAD MAPS",
         ART / "V3_recon_front.png"),
        ("HEAVY — OFFICIAL", "EXTERMINATOR 4K PBR REFERENCE",
         ART / "pbr-baseline/HEAVY_front.png"),
    ]
    width, image_height, header = 620, 820, 94
    canvas = Image.new("RGB", (width * len(panels), image_height + header),
                       (16, 21, 25))
    draw = ImageDraw.Draw(canvas)
    title_font = ImageFont.truetype(FONT, 26)
    sub_font = ImageFont.truetype(FONT, 13)
    for index, (title, subtitle, path) in enumerate(panels):
        image = Image.open(path).convert("RGB").resize(
            (width, image_height), Image.Resampling.LANCZOS)
        x = index * width
        canvas.paste(image, (x, header))
        title_box = draw.textbbox((0, 0), title, font=title_font)
        sub_box = draw.textbbox((0, 0), subtitle, font=sub_font)
        draw.text((x + (width - (title_box[2] - title_box[0])) / 2, 16),
                  title, fill=(228, 232, 235), font=title_font)
        draw.text((x + (width - (sub_box[2] - sub_box[0])) / 2, 55),
                  subtitle, fill=(110, 214, 202), font=sub_font)
        if index:
            draw.rectangle((x - 2, 0, x + 1, image_height + header),
                           fill=(6, 9, 11))
    OUT.parent.mkdir(parents=True, exist_ok=True)
    canvas.save(OUT)
    print(OUT)


if __name__ == "__main__":
    main()
