from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


ROOT = Path("/Users/koshy/Tarsiege-URP/Artifacts/concepts/light-hunter-rescue/lower-leg-proportion-v2")
OUT = ROOT / "lower_leg_v2_review_sheet.png"
ITEMS = [
    ("FULL SILHOUETTE", "front_full.png"),
    ("FRONT", "front_close.png"),
    ("THREE-QUARTER", "threequarter_close.png"),
    ("SIDE", "side_close.png"),
]


def load_font(size, bold=False):
    path = Path(
        "/System/Library/Fonts/Supplemental/Arial Bold.ttf"
        if bold
        else "/System/Library/Fonts/Supplemental/Arial.ttf"
    )
    return ImageFont.truetype(str(path), size) if path.exists() else ImageFont.load_default()


canvas = Image.new("RGB", (1740, 2070), (17, 19, 22))
draw = ImageDraw.Draw(canvas)
draw.text((60, 38), "KITE — LOWER LEG PROPORTION V2", fill=(240, 244, 245), font=load_font(42, True))
draw.text(
    (60, 94),
    "CUFF REMOVED  •  BODY-MESH ANKLE THICKENED  •  CALF TAPERED",
    fill=(150, 169, 172),
    font=load_font(22),
)
draw.rounded_rectangle((60, 140, 1680, 144), radius=2, fill=(111, 214, 200))

for index, (label, filename) in enumerate(ITEMS):
    col, row = index % 2, index // 2
    x, y = 60 + col * 820, 185 + row * 925
    draw.text((x, y), label, fill=(238, 242, 243), font=load_font(25, True))
    panel = Image.open(ROOT / filename).convert("RGB")
    panel.thumbnail((790, 850), Image.Resampling.LANCZOS)
    px = x + (790 - panel.width) // 2
    py = y + 45 + (850 - panel.height) // 2
    draw.rounded_rectangle((x, y + 42, x + 790, y + 892), radius=8, fill=(2, 3, 4))
    canvas.paste(panel, (px, py))

canvas.save(OUT, quality=95)
print(OUT)
