"""Compose labeled review sheets for the Roamer lower-body scale study."""

from pathlib import Path
import os

from PIL import Image, ImageDraw, ImageFont


ROOT = Path(os.environ.get(
    "ROAMER_VARIANT_ROOT",
    "/Users/koshy/Tarsiege-URP/Artifacts/concepts/light-hunter-rescue/roamer-scale-variants",
))
PERCENTS = (90, 85, 80, 75, 70, 65)
FONT_PATH = "/System/Library/Fonts/Supplemental/Arial Bold.ttf"


def compose(view: str) -> Path:
    panels = []
    font = ImageFont.truetype(FONT_PATH, 54)
    for percent in PERCENTS:
        panel = Image.open(ROOT / f"{percent}pct" / f"{view}.png").convert("RGBA")
        draw = ImageDraw.Draw(panel, "RGBA")
        label = f"{percent}%"
        box = draw.textbbox((0, 0), label, font=font)
        width = box[2] - box[0]
        draw.rounded_rectangle((20, 18, 56 + width, 96), radius=10, fill=(0, 0, 0, 190))
        draw.text((38, 24), label, font=font, fill=(255, 255, 255, 255))
        panels.append(panel)

    panel_width, panel_height = panels[0].size
    sheet = Image.new("RGBA", (panel_width * 3, panel_height * 2), (8, 10, 12, 255))
    for index, panel in enumerate(panels):
        sheet.alpha_composite(panel, ((index % 3) * panel_width, (index // 3) * panel_height))
    output = ROOT / f"{view}-comparison.png"
    sheet.convert("RGB").save(output, quality=95)
    return output


if __name__ == "__main__":
    for view_name in ("front", "threequarter"):
        print(compose(view_name))
