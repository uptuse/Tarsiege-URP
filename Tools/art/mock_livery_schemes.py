#!/usr/bin/env python3
"""Build the three armor-livery owner-review sheets from post-P0 captures.

The mockups intentionally colour-key the existing rendered plate families.  They
are direction-lock images, not final atlas bakes: original lighting, grime, wear,
and occlusion are retained while dominant coloured shell pixels are reassigned to
neutral base, team panel, accent, and emissive roles.
"""

from __future__ import annotations

from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont


ROOT = Path("/Users/koshy/Tarsiege-URP")
INPUT = ROOT / "Artifacts/review/armor-materials-20260826/after-p0"
OUTPUT = ROOT / "Artifacts/review/armor-materials-20260826/livery-mockups"
VIEWS = ("front", "bust", "range")
UNITS = tuple((team, tier) for team in ("gale", "forge")
              for tier in ("light", "medium", "heavy"))

EMISSIVE = {
    "gale": (0.145, 0.851, 0.510),
    "forge": (1.000, 0.420, 0.173),
}

SCHEMES = {
    "A_arctic_vs_ember": {
        "title": "A — ARCTIC vs EMBER  ·  recommended",
        "why": "Light-vs-dark army value split; team panels + accent + glow.",
        "gale": {
            "base": (0.72, 0.73, 0.70),
            "frame": (0.050, 0.060, 0.065),
            "panel": (0.10, 0.36, 0.27),
            "accent": (0.10, 0.92, 0.50),
            "emissive": EMISSIVE["gale"],
        },
        "forge": {
            "base": (0.16, 0.15, 0.14),
            "frame": (0.085, 0.060, 0.042),
            "panel": (0.48, 0.25, 0.08),
            "accent": (1.00, 0.36, 0.07),
            "emissive": EMISSIVE["forge"],
        },
    },
    "B_unified_hardware": {
        "title": "B — UNIFIED HARDWARE",
        "why": "Shared military neutrals; faction lives in panels, cloth and glow.",
        "gale": {
            "base": (0.55, 0.56, 0.54),
            "frame": (0.055, 0.065, 0.070),
            "panel": (0.14, 0.29, 0.245),
            "accent": EMISSIVE["gale"],
            "emissive": EMISSIVE["gale"],
        },
        "forge": {
            "base": (0.55, 0.56, 0.54),
            "frame": (0.055, 0.065, 0.070),
            "panel": (0.38, 0.23, 0.14),
            "accent": EMISSIVE["forge"],
            "emissive": EMISSIVE["forge"],
        },
    },
    "C_matured_two_tone": {
        "title": "C — MATURED TWO-TONE",
        "why": "Desaturated current identity with bone panels and restrained trim.",
        "gale": {
            "base": (0.27, 0.34, 0.30),
            "frame": (0.055, 0.065, 0.065),
            "panel": (0.72, 0.73, 0.70),
            "accent": EMISSIVE["gale"],
            "emissive": EMISSIVE["gale"],
        },
        "forge": {
            "base": (0.37, 0.24, 0.18),
            "frame": (0.080, 0.060, 0.048),
            "panel": (0.74, 0.70, 0.62),
            "accent": EMISSIVE["forge"],
            "emissive": EMISSIVE["forge"],
        },
    },
}


def font(size, bold=False):
    candidates = [
        Path("/System/Library/Fonts/Supplemental/Arial Bold.ttf" if bold else
             "/System/Library/Fonts/Supplemental/Arial.ttf"),
        Path("/System/Library/Fonts/Helvetica.ttc"),
    ]
    for path in candidates:
        if path.is_file():
            return ImageFont.truetype(str(path), size=size)
    return ImageFont.load_default()


def srgb_luminance(rgb):
    return (0.2126 * rgb[..., 0] + 0.7152 * rgb[..., 1] +
            0.0722 * rgb[..., 2])


def rgb_to_hsv(rgb):
    maximum = rgb.max(axis=-1)
    minimum = rgb.min(axis=-1)
    delta = maximum - minimum
    saturation = np.divide(delta, maximum, out=np.zeros_like(delta),
                           where=maximum > 1e-6)
    hue = np.zeros_like(maximum)
    safe = delta > 1e-6
    red = safe & (maximum == rgb[..., 0])
    green = safe & (maximum == rgb[..., 1])
    blue = safe & (maximum == rgb[..., 2])
    hue[red] = ((rgb[..., 1] - rgb[..., 2])[red] / delta[red]) % 6
    hue[green] = ((rgb[..., 2] - rgb[..., 0])[green] / delta[green]) + 2
    hue[blue] = ((rgb[..., 0] - rgb[..., 1])[blue] / delta[blue]) + 4
    return hue / 6.0, saturation, maximum


def hue_distance(a, b):
    distance = np.abs(a - b)
    return np.minimum(distance, 1.0 - distance)


def recolour(image, team, palette):
    source = np.asarray(image.convert("RGB"), dtype=np.float32) / 255.0
    hue, saturation, value = rgb_to_hsv(source)
    luminance = srgb_luminance(source)

    # Saturated pixels define the rendered figure without contaminating the
    # neutral floor/background.  The bounding box lets us include its dark frame.
    seed = (saturation > 0.18) & (value > 0.065)
    ys, xs = np.where(seed)
    if len(xs) == 0:
        return image.copy()
    x0, x1 = xs.min(), xs.max()
    y0, y1 = ys.min(), ys.max()
    yy, xx = np.indices(seed.shape)
    inside = (xx >= x0) & (xx <= x1) & (yy >= y0) & (yy <= y1)
    subject = inside & ((saturation > 0.105) | (luminance > 0.16))
    coloured = subject & (saturation > 0.16) & (value > 0.075)

    xn = (xx - x0) / max(1, x1 - x0)
    yn = (yy - y0) / max(1, y1 - y0)
    if coloured.any():
        angles = hue[coloured] * (2.0 * np.pi)
        dominant_hue = (np.arctan2(np.sin(angles).mean(),
                                   np.cos(angles).mean()) /
                        (2.0 * np.pi)) % 1.0
    else:
        dominant_hue = 0.0
    outlier_hue = hue_distance(hue, dominant_hue) > 0.18

    # Existing visor/linework supplies the signal roles.  Outer plates become
    # the panel family; the remaining coloured shell becomes the dominant base.
    emissive = (coloured & (value > 0.74) & (saturation > 0.52) &
                (yn < 0.18) & (xn > 0.31) & (xn < 0.69))
    accent = coloured & ~emissive & outlier_hue & (saturation > 0.34)
    outer = ((xn < 0.225) | (xn > 0.775)) & (yn > 0.13)
    panel = coloured & ~emissive & ~accent & outer
    base = coloured & ~emissive & ~accent & ~panel
    frame = subject & ~coloured & (luminance < 0.24)

    result = source.copy()
    masks = ((frame, "frame"), (base, "base"), (panel, "panel"),
             (accent, "accent"), (emissive, "emissive"))
    for mask, role in masks:
        if not mask.any():
            continue
        target = np.asarray(palette[role], dtype=np.float32)
        target_luma = max(0.035, float(srgb_luminance(target)))
        original_luma = luminance[mask]
        midpoint = max(0.04, float(np.median(original_luma)))
        maximum_shade = 1.60 if role in ("accent", "emissive") else 1.35
        shade = np.clip(original_luma / midpoint, 0.32, maximum_shade)
        coloured_target = np.clip(target[None, :] * shade[:, None], 0.0, 1.0)
        # Preserve fine authored albedo variation rather than flattening every plate.
        local_detail = np.clip(source[mask] /
                               np.maximum(luminance[mask][:, None], 0.035),
                               0.70, 1.30)
        coloured_target *= (0.78 + 0.22 * local_detail)
        if role == "emissive":
            coloured_target = np.maximum(coloured_target, target[None, :] * 0.92)
        result[mask] = np.clip(coloured_target, 0.0, 1.0)
    return Image.fromarray(np.uint8(np.clip(result, 0.0, 1.0) * 255.0), "RGB")


def deutan_simulation(image):
    rgb = np.asarray(image.convert("RGB"), dtype=np.float32) / 255.0
    linear = np.where(rgb <= 0.04045, rgb / 12.92,
                      ((rgb + 0.055) / 1.055) ** 2.4)
    matrix = np.asarray([
        [0.367322, 0.860646, -0.227968],
        [0.280085, 0.672501, 0.047413],
        [-0.011820, 0.042940, 0.968881],
    ], dtype=np.float32)
    simulated = np.clip(linear @ matrix.T, 0.0, 1.0)
    srgb = np.where(simulated <= 0.0031308, simulated * 12.92,
                    1.055 * simulated ** (1 / 2.4) - 0.055)
    return Image.fromarray(np.uint8(np.clip(srgb, 0.0, 1.0) * 255.0), "RGB")


def fit_frame(image, size=300):
    fitted = image.copy()
    fitted.thumbnail((size, size), Image.Resampling.LANCZOS)
    tile = Image.new("RGB", (size, size), (7, 11, 17))
    tile.paste(fitted, ((size - fitted.width) // 2,
                        (size - fitted.height) // 2))
    return tile


def draw_sheet(key, scheme):
    margin = 42
    label_width = 205
    tile = 300
    gap = 16
    header = 190
    row_height = tile + 44
    width = margin * 2 + label_width + tile * 4 + gap * 3
    height = header + row_height * len(UNITS) + margin
    sheet = Image.new("RGB", (width, height), (10, 15, 23))
    draw = ImageDraw.Draw(sheet)
    draw.text((margin, 30), scheme["title"], font=font(34, True),
              fill=(233, 240, 244))
    draw.text((margin, 76), scheme["why"], font=font(20),
              fill=(162, 178, 188))

    swatch_x = margin
    for team in ("gale", "forge"):
        draw.text((swatch_x, 118), team.upper(), font=font(18, True),
                  fill=(220, 229, 233))
        swatch_x += 66
        for role in ("base", "frame", "panel", "accent", "emissive"):
            colour = tuple(round(channel * 255) for channel in scheme[team][role])
            draw.rounded_rectangle((swatch_x, 112, swatch_x + 52, 146),
                                   radius=5, fill=colour)
            swatch_x += 58
        swatch_x += 42

    column_x = margin + label_width
    for index, title in enumerate(("FRONT", "BUST", "RANGE", "RANGE · DEUTAN")):
        x = column_x + index * (tile + gap)
        draw.text((x, 158), title, font=font(16, True), fill=(132, 151, 163))

    for row, (team, tier) in enumerate(UNITS):
        y = header + row * row_height
        label_colour = tuple(round(channel * 255)
                             for channel in scheme[team]["accent"])
        draw.text((margin, y + 104), team.upper(), font=font(19, True),
                  fill=label_colour)
        draw.text((margin, y + 132), tier.upper(), font=font(28, True),
                  fill=(224, 232, 236))
        rendered = {}
        for column, view in enumerate(VIEWS):
            path = INPUT / team / f"{tier}_{view}.png"
            if not path.is_file():
                raise FileNotFoundError(path)
            original = Image.open(path).convert("RGB")
            rendered[view] = recolour(original, team, scheme[team])
            sheet.paste(fit_frame(rendered[view]),
                        (column_x + column * (tile + gap), y))
        sheet.paste(fit_frame(deutan_simulation(rendered["range"])),
                    (column_x + 3 * (tile + gap), y))
        draw.line((margin, y + tile + 17, width - margin, y + tile + 17),
                  fill=(28, 39, 48), width=1)

    OUTPUT.mkdir(parents=True, exist_ok=True)
    output = OUTPUT / f"scheme_{key}.png"
    sheet.save(output, optimize=True)
    return output


def main():
    outputs = [draw_sheet(key, scheme) for key, scheme in SCHEMES.items()]
    for output in outputs:
        print(output)


if __name__ == "__main__":
    main()
