#!/usr/bin/env python3
"""Rebuild approved Kite and Breaker albedo atlases for Arctic vs Ember.

The source-of-truth palette is exported by ApprovedArmorMaterialTool from the
forged ArtDirectionProfile. Sources come from the immutable P3 scratch snapshot,
so rerunning this script never compounds colour or contrast changes.
"""

from __future__ import annotations

import json
from pathlib import Path

import cv2
import numpy as np
from PIL import Image


ROOT = Path("/Users/koshy/Tarsiege-URP")
PALETTE_PATH = ROOT / "Artifacts/review/armor-materials-20260826/livery-palette.json"
SOURCE = Path("/Users/koshy/.claude/backups/Tarsiege-URP/armor-materials-P3-pre-20260826")
KITE_SOURCE = SOURCE / "KiteLightApproved"
BREAKER_SOURCE = SOURCE / "BreakerHeavyApproved"
KITE_OUTPUT = ROOT / "Assets/Resources/Textures/Character/KiteLightApproved"
BREAKER_OUTPUT = ROOT / "Assets/Resources/Textures/Character/BreakerHeavyApproved"
REPORT_PATH = ROOT / "Artifacts/review/armor-materials-20260826/recolor-report.json"


def load(path: Path):
    image = Image.open(path).convert("RGBA")
    pixels = np.asarray(image, dtype=np.float32) / 255.0
    return pixels[..., :3], pixels[..., 3]


def save(path: Path, rgb, alpha):
    path.parent.mkdir(parents=True, exist_ok=True)
    rgba = np.dstack((np.clip(rgb, 0.0, 1.0), np.clip(alpha, 0.0, 1.0)))
    Image.fromarray(np.uint8(rgba * 255.0 + 0.5), "RGBA").save(path)


def hsv(rgb):
    converted = cv2.cvtColor(np.float32(rgb), cv2.COLOR_RGB2HSV)
    return converted[..., 0] / 360.0, converted[..., 1], converted[..., 2]


def luminance(rgb):
    return rgb[..., 0] * .2126 + rgb[..., 1] * .7152 + rgb[..., 2] * .0722


def component_mask(mask, fraction, skip_largest=1):
    count, labels, stats, centroids = cv2.connectedComponentsWithStats(
        np.uint8(mask), connectivity=8)
    components = []
    for label in range(1, count):
        area = int(stats[label, cv2.CC_STAT_AREA])
        if area < 48:
            continue
        cx, cy = (int(value) for value in centroids[label])
        score = ((cx * 73856093) ^ (cy * 19349663) ^ (area * 83492791)) & 0xffffffff
        components.append((area, score, label))
    by_area = sorted(components, reverse=True)
    forbidden = {label for _, _, label in by_area[:skip_largest]}
    target = int(mask.sum() * fraction)
    selected = np.zeros(mask.shape, dtype=bool)
    amount = 0
    for area, _, label in sorted(components, key=lambda item: item[1]):
        if label in forbidden or amount >= target:
            continue
        selected |= labels == label
        amount += area
    return selected


def paint_roles(rgb, alpha, roles, palette):
    source_luma = luminance(rgb)
    output = rgb.copy()
    for role, mask in roles.items():
        mask = np.asarray(mask, dtype=bool)
        if not mask.any():
            continue
        target = np.asarray(palette[role], dtype=np.float32)
        values = source_luma[mask]
        midpoint = max(.018, float(np.median(values)))
        detail = np.clip(values / midpoint, .24, 1.72)
        if role == "frame":
            detail = np.clip(detail, .38, 1.48)
        coloured = target[None, :] * detail[:, None]

        # Keep a restrained portion of the authored fine chroma/noise so scratches,
        # dirt and edge wear survive the palette replacement.
        chroma = np.clip(rgb[mask] / np.maximum(values[:, None], .025), .65, 1.38)
        coloured *= .86 + .14 * chroma
        output[mask] = np.clip(coloured, 0.0, 1.0)
    output[alpha <= .001] = 0.0
    return output


def recolour_kite_body(team, palette, report):
    name = f"T_Kite_Light_{team.title()}_Body_BaseColor.png"
    rgb, alpha = load(KITE_SOURCE / name)
    _, saturation, value = hsv(rgb)
    surface = (alpha > .01) & (value > .008)
    coloured = surface & (saturation > .105) & (value > .055)
    frame = surface & ~coloured
    panel = component_mask(coloured, .25, skip_largest=2)

    vivid = coloured & (saturation > np.percentile(saturation[coloured], 76))
    vivid &= value > np.percentile(value[coloured], 76)
    accent = cv2.dilate(np.uint8(vivid), np.ones((3, 3), np.uint8), iterations=1) > 0
    accent &= coloured
    # Keep the vivid splash deliberately visible without allowing it to consume
    # whole plates.
    if accent.sum() > coloured.sum() * .085:
        threshold = np.percentile(value[accent], 58)
        accent &= value >= threshold
    panel &= ~accent
    base = coloured & ~panel & ~accent
    roles = {"frame": frame, "base": base, "panel": panel, "accent": accent}
    save(KITE_OUTPUT / name, paint_roles(rgb, alpha, roles, palette), alpha)
    report[name] = {role: round(float(mask.sum() / max(1, surface.sum())), 4)
                    for role, mask in roles.items()}


HELMET_ROLE = {
    "Crown": "panel",
    "Temple": "panel",
    "Snout": "base",
    "Face": "base",
    "Lower": "base",
}


def recolour_kite_helmet(team, palette, report):
    for part, primary_role in HELMET_ROLE.items():
        name = f"T_Kite_Light_{team.title()}_Helmet_{part}_BaseColor.png"
        rgb, alpha = load(KITE_SOURCE / name)
        _, saturation, value = hsv(rgb)
        surface = (alpha > .01) & (value > .008)
        if not surface.any():
            continue
        dark_limit = np.percentile(value[surface], 11)
        frame = surface & (value <= dark_limit) & (saturation < .30)
        bright_limit = np.percentile(value[surface], 95)
        accent = surface & ~frame & (value >= bright_limit) & (saturation > .12)
        primary = surface & ~frame & ~accent
        roles = {"frame": frame, primary_role: primary, "accent": accent}
        save(KITE_OUTPUT / name, paint_roles(rgb, alpha, roles, palette), alpha)
        report[name] = {role: round(float(mask.sum() / max(1, surface.sum())), 4)
                        for role, mask in roles.items()}


def breaker_role_masks(gale_rgb, gale_alpha):
    _, saturation, value = hsv(gale_rgb)
    surface = (gale_alpha > .01) & (value > .008)
    coloured = surface & (saturation > .12) & (value > .055)
    frame = surface & ~coloured
    panel = component_mask(coloured, .31, skip_largest=3)

    line_rgb, _ = load(BREAKER_SOURCE / "T_Breaker_Gale_LineworkControl.png")
    line = luminance(line_rgb) > .28
    accent = cv2.dilate(np.uint8(line), np.ones((5, 5), np.uint8), iterations=1) > 0
    accent &= coloured
    panel &= ~accent
    base = coloured & ~panel & ~accent
    return surface, {"frame": frame, "base": base,
                     "panel": panel, "accent": accent}


def recolour_breaker(team, palette, shared_roles, surface, report):
    name = f"T_Breaker_{team.title()}_BaseColor.png"
    rgb, alpha = load(BREAKER_SOURCE / name)
    save(BREAKER_OUTPUT / name,
         paint_roles(rgb, alpha, shared_roles, palette), alpha)
    report[name] = {role: round(float(mask.sum() / max(1, surface.sum())), 4)
                    for role, mask in shared_roles.items()}

    emission_name = f"T_Breaker_{team.title()}_Emissive.png"
    emission_rgb, emission_alpha = load(BREAKER_SOURCE / emission_name)
    intensity = emission_rgb.max(axis=-1)
    nonzero = intensity > .003
    output = np.zeros_like(emission_rgb)
    if nonzero.any():
        scale = np.clip(intensity / max(.01, np.percentile(intensity[nonzero], 95)),
                        0.0, 1.35)
        output[nonzero] = np.asarray(palette["emissive"])[None, :] * scale[nonzero, None]
    save(BREAKER_OUTPUT / emission_name, output, emission_alpha)


def main():
    palette = json.loads(PALETTE_PATH.read_text(encoding="utf-8"))
    report = {"scheme": palette["scheme"], "owner_tweak": palette["owner_tweak"],
              "textures": {}}
    for team in ("gale", "forge"):
        recolour_kite_body(team, palette[team], report["textures"])
        recolour_kite_helmet(team, palette[team], report["textures"])

    gale_rgb, gale_alpha = load(BREAKER_SOURCE / "T_Breaker_Gale_BaseColor.png")
    surface, roles = breaker_role_masks(gale_rgb, gale_alpha)
    for team in ("gale", "forge"):
        recolour_breaker(team, palette[team], roles, surface, report["textures"])

    REPORT_PATH.parent.mkdir(parents=True, exist_ok=True)
    REPORT_PATH.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({"status": "ok", "scheme": palette["scheme"],
                      "textures": len(report["textures"]),
                      "report": str(REPORT_PATH)}))


if __name__ == "__main__":
    main()
