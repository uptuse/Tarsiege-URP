#!/usr/bin/env python3
"""Label the selected Gale Vanguard / Forge Warden / Heavy lineup captures."""

import os

from PIL import Image, ImageDraw, ImageFont


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ROOT = os.path.join(
    REPO, "Artifacts/review/armor-materials-20260827/medium-selected-team-lineup")
LABELS = (
    ("GALE", "MEDIUM - VANGUARD", (49, 128, 96)),
    ("GALE", "HEAVY - APPROVED", (49, 128, 96)),
    ("FORGE", "MEDIUM - WARDEN", (174, 78, 33)),
    ("FORGE", "HEAVY - APPROVED", (174, 78, 33)),
)


def font(size, bold=False):
    path = ("/System/Library/Fonts/Supplemental/Arial Bold.ttf" if bold else
            "/System/Library/Fonts/Supplemental/Arial.ttf")
    return ImageFont.truetype(path, size) if os.path.exists(path) else ImageFont.load_default()


def build(view):
    source = Image.open(os.path.join(ROOT, f"{view}.png")).convert("RGB")
    header = 112
    output = Image.new("RGB", (source.width, source.height + header), (7, 11, 17))
    output.paste(source, (0, header))
    draw = ImageDraw.Draw(output)
    team_font = font(19, True)
    armor_font = font(16)
    cell = source.width // 4
    for index, (team, armor, color) in enumerate(LABELS):
        x0 = index * cell
        draw.rectangle((x0, 0, x0 + cell - 1, 5), fill=color)
        draw.text((x0 + 22, 24), team, font=team_font, fill=color)
        draw.text((x0 + 22, 58), armor, font=armor_font, fill=(225, 230, 234))
        if index:
            draw.line((x0, 18, x0, header - 18), fill=(46, 54, 65), width=1)
    path = os.path.join(ROOT, f"LINEUP_{view.upper()}.png")
    output.save(path, optimize=True)
    print(path)


if __name__ == "__main__":
    for camera_view in ("front", "threequarter", "back"):
        build(camera_view)
