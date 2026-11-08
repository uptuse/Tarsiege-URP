from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


ROOT = Path("/Users/koshy/Tarsiege-URP/Artifacts/team-identity/armor-current-comparison")
OUT = ROOT / "armor_tiers_current_sheet.png"

MODELS = [
    ("LIGHT", "KITE", "light_kite"),
    ("MEDIUM", "ROAMER", "medium_roamer"),
    ("HEAVY", "BREAKER", "heavy_breaker"),
]
VIEWS = [
    ("FRONT", "front.png"),
    ("THREE-QUARTER", "threequarter.png"),
    ("BACK", "back.png"),
]

BG = (17, 19, 22)
PANEL = (3, 4, 5)
TEXT = (237, 241, 242)
MUTED = (154, 168, 172)
ACCENT = (111, 214, 200)


def font(size: int, bold: bool = False):
    candidates = [
        "/System/Library/Fonts/Supplemental/Arial Bold.ttf" if bold else "/System/Library/Fonts/Supplemental/Arial.ttf",
        "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf" if bold else "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
    ]
    for candidate in candidates:
        if Path(candidate).exists():
            return ImageFont.truetype(candidate, size)
    return ImageFont.load_default()


cell_w, cell_h = 600, 760
left, top = 90, 210
col_gap, row_gap = 20, 64
sheet_w = left * 2 + cell_w * 3 + col_gap * 2
sheet_h = top + cell_h * 3 + row_gap * 2 + 100

sheet = Image.new("RGB", (sheet_w, sheet_h), BG)
draw = ImageDraw.Draw(sheet)

draw.text((left, 45), "CURRENT ARMOR TIERS", fill=TEXT, font=font(48, True))
draw.text((left, 108), "GALE COLORWAY  •  CONSISTENT STUDIO REVIEW", fill=MUTED, font=font(24, False))
draw.rounded_rectangle((left, 158, sheet_w - left, 162), radius=2, fill=ACCENT)

for col, (tier, name, folder) in enumerate(MODELS):
    x = left + col * (cell_w + col_gap)
    draw.text((x, 178), f"{tier} — {name}", fill=TEXT, font=font(29, True))

    for row, (view_label, filename) in enumerate(VIEWS):
        y = top + row * (cell_h + row_gap)
        source = Image.open(ROOT / folder / filename).convert("RGB")
        source.thumbnail((cell_w, cell_h), Image.Resampling.LANCZOS)
        px = x + (cell_w - source.width) // 2
        py = y + (cell_h - source.height) // 2
        draw.rounded_rectangle((x, y, x + cell_w, y + cell_h), radius=8, fill=PANEL)
        sheet.paste(source, (px, py))
        if col == 0:
            draw.text((18, y + cell_h // 2 - 13), view_label, fill=MUTED, font=font(19, True))

sheet.save(OUT, quality=95)
print(OUT)
