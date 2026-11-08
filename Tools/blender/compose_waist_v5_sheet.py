from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


ROOT = Path("/Users/koshy/Tarsiege-URP/Artifacts/concepts/light-hunter-rescue/waist-body-blend-v5")
OUT = ROOT / "waist_blend_v5_review_sheet.png"
ITEMS = [
    ("FULL SILHOUETTE", "front_full.png"),
    ("FRONT — ASSEMBLED", "front_waist.png"),
    ("THREE-QUARTER — ASSEMBLED", "threequarter_waist.png"),
    ("BODY CONTINUITY AUDIT", "body_continuity_audit.png"),
]


def font(size, bold=False):
    path = Path(
        "/System/Library/Fonts/Supplemental/Arial Bold.ttf"
        if bold
        else "/System/Library/Fonts/Supplemental/Arial.ttf"
    )
    return ImageFont.truetype(str(path), size) if path.exists() else ImageFont.load_default()


sheet = Image.new("RGB", (1740, 1830), (17, 19, 22))
draw = ImageDraw.Draw(sheet)
draw.text((60, 38), "KITE — WAIST CONTINUITY V5", fill=(240, 244, 245), font=font(42, True))
draw.text((60, 94), "GREEN YOKE CONFORMED  •  DARK-TO-GREEN BODY CONTOUR SMOOTHED", fill=(150, 169, 172), font=font(22))
draw.rounded_rectangle((60, 140, 1680, 144), radius=2, fill=(111, 214, 200))

for index, (label, filename) in enumerate(ITEMS):
    col, row = index % 2, index // 2
    x, y = 60 + col * 820, 180 + row * 810
    draw.text((x, y), label, fill=(238, 242, 243), font=font(25, True))
    panel = Image.open(ROOT / filename).convert("RGB")
    panel.thumbnail((790, 730), Image.Resampling.LANCZOS)
    px = x + (790 - panel.width) // 2
    py = y + 45 + (730 - panel.height) // 2
    draw.rounded_rectangle((x, y + 42, x + 790, y + 772), radius=8, fill=(2, 3, 4))
    sheet.paste(panel, (px, py))

sheet.save(OUT, quality=95)
print(OUT)
