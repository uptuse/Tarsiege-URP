from pathlib import Path
from PIL import Image, ImageDraw, ImageFont


ROOT = Path("/Users/koshy/Tarsiege-URP")
OUT = ROOT / "Assets/Content/Weapons/DisplayModules/T_WeaponDisplayDigits.png"
FONT = "/System/Library/Fonts/Supplemental/DIN Condensed Bold.ttf"
CELL_W, CELL_H, CELLS = 96, 144, 11


atlas = Image.new("RGBA", (CELL_W * CELLS, CELL_H), (0, 0, 0, 0))
draw = ImageDraw.Draw(atlas)
font = ImageFont.truetype(FONT, 128)

for cell, glyph in enumerate("0123456789 "):
    if glyph == " ":
        continue
    bounds = draw.textbbox((0, 0), glyph, font=font, stroke_width=1)
    width = bounds[2] - bounds[0]
    height = bounds[3] - bounds[1]
    x = cell * CELL_W + (CELL_W - width) / 2 - bounds[0]
    y = (CELL_H - height) / 2 - bounds[1] - 2
    draw.text((x, y), glyph, font=font, fill=(255, 255, 255, 255), stroke_width=1,
              stroke_fill=(255, 255, 255, 255))

# Two transparent scan cuts keep the counter from reading like ordinary UI text.
for cell in range(10):
    x0 = cell * CELL_W
    for y in (49, 94):
        draw.rectangle((x0 + 10, y, x0 + CELL_W - 10, y + 2), fill=(0, 0, 0, 0))

OUT.parent.mkdir(parents=True, exist_ok=True)
atlas.save(OUT)
