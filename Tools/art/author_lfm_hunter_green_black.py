#!/usr/bin/env python3
"""Repalette the Hunter head to the Light-from-Medium green/black family.

The Hunter UV layout and all non-color PBR maps are preserved. Its broad shell
is mapped to Tactical Gale green while recessed structure becomes graphite.
The lower face is intentionally one uninterrupted shell so it reads as a
helmet, not as painted facial anatomy.
"""

import json
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter


ROOT = Path(__file__).resolve().parents[2]
TEAM = ROOT / "Assets/Resources/Textures/Character/TeamArmor"
OUT = TEAM / "LightFromMediumBaseline"
SOURCE = TEAM / "T_Hunter_BaseColor_GalePaint_AuthoredV2.png"
TACTICAL = TEAM / "T_Tactical_BaseColor_GalePaint.png"
TARGET = OUT / "T_LFM_HunterHead_BaseColor_GreenBlack.png"
NEUTRAL = (ROOT /
           "Assets/FaxLab3D/SciFiRobotCharactersPack/Textures/"
           "T_Hunter_BaseColor_NeutralPaint.png")
UV_REGIONS = ROOT / "Artifacts/concepts/light-from-medium/head_uv_regions.json"


def smoothstep(value):
    value = np.clip(value, 0.0, 1.0)
    return value * value * (3.0 - 2.0 * value)


def sculpt_face_masks(size):
    """Raster smooth 3D-coordinate color zones into the Hunter UV layout."""
    width, height = size
    masks = {
        "face": np.zeros((height, width), dtype=np.uint8),
    }
    if not UV_REGIONS.exists():
        return {name: value.astype(np.float32) for name, value in masks.items()}

    data = json.loads(UV_REGIONS.read_text())
    for triangle in data.get("triangles", []):
        coordinates = np.asarray(triangle["co"], dtype=np.float32)
        if coordinates[:, 1].min() >= -9.7 or coordinates[:, 2].min() >= 159.7:
            continue
        points = np.asarray([
            (float(uv[0]) * (width - 1),
             (1.0 - float(uv[1])) * (height - 1))
            for uv in triangle["uv"]
        ], dtype=np.float32)
        x0, y0 = points[0]
        x1, y1 = points[1]
        x2, y2 = points[2]
        denominator = ((y1 - y2) * (x0 - x2) +
                       (x2 - x1) * (y0 - y2))
        if abs(float(denominator)) < 1.0e-5:
            continue
        min_x = max(0, int(np.floor(points[:, 0].min())))
        max_x = min(width - 1, int(np.ceil(points[:, 0].max())))
        min_y = max(0, int(np.floor(points[:, 1].min())))
        max_y = min(height - 1, int(np.ceil(points[:, 1].max())))
        if min_x > max_x or min_y > max_y:
            continue

        grid_y, grid_x = np.mgrid[min_y:max_y + 1, min_x:max_x + 1]
        weight0 = ((y1 - y2) * (grid_x - x2) +
                   (x2 - x1) * (grid_y - y2)) / denominator
        weight1 = ((y2 - y0) * (grid_x - x2) +
                   (x0 - x2) * (grid_y - y2)) / denominator
        weight2 = 1.0 - weight0 - weight1
        inside = ((weight0 >= -1.0e-4) & (weight1 >= -1.0e-4) &
                  (weight2 >= -1.0e-4))
        if not inside.any():
            continue

        x = (weight0 * coordinates[0, 0] +
             weight1 * coordinates[1, 0] +
             weight2 * coordinates[2, 0])
        y = (weight0 * coordinates[0, 1] +
             weight1 * coordinates[1, 1] +
             weight2 * coordinates[2, 1])
        z = (weight0 * coordinates[0, 2] +
             weight1 * coordinates[1, 2] +
             weight2 * coordinates[2, 2])
        abs_x = np.abs(x)
        face = inside & (y < -10.0) & (z < 159.35) & (abs_x < 6.9)

        face_target = masks["face"][min_y:max_y + 1, min_x:max_x + 1]
        face_target[face] = 255

    return {
        name: np.asarray(
            Image.fromarray(value, "L").filter(ImageFilter.GaussianBlur(2.2)),
            dtype=np.float32) / 255.0
        for name, value in masks.items()
    }


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    source_image = Image.open(SOURCE).convert("RGBA")
    source = np.asarray(source_image).astype(np.float32)
    neutral_image = Image.open(NEUTRAL).convert("RGBA")
    if neutral_image.size != source_image.size:
        neutral_image = neutral_image.resize(
            source_image.size, Image.Resampling.LANCZOS)
    neutral = np.asarray(neutral_image).astype(np.float32)
    tactical = np.asarray(Image.open(TACTICAL).convert("RGBA")).astype(np.float32)

    tactical_rgb = tactical[..., :3]
    tactical_luma = (tactical_rgb[..., 0] * .2126 +
                     tactical_rgb[..., 1] * .7152 +
                     tactical_rgb[..., 2] * .0722)
    green_samples = tactical_rgb[
        (tactical_luma > 95.0) &
        (tactical_rgb[..., 1] - tactical_rgb[..., 0] > 18.0)]
    black_samples = tactical_rgb[
        (tactical_luma > 12.0) & (tactical_luma < 58.0)]
    family_green = np.median(green_samples, axis=0)
    family_black = np.median(black_samples, axis=0)

    rgb = source[..., :3]
    luma = rgb[..., 0] * .2126 + rgb[..., 1] * .7152 + rgb[..., 2] * .0722
    green_chroma = rgb[..., 1] - rgb[..., 0]

    # Hunter teal has a strong green-over-red separation.  Cream etching does
    # not, so it intentionally falls into the black pathway with the cloth and
    # grooves.  Soft thresholds retain antialiased island borders.
    plate_mask = smoothstep((green_chroma - 9.0) / 20.0)
    plate_mask *= smoothstep((luma - 28.0) / 34.0)
    plate_mask = np.asarray(
        Image.fromarray(np.uint8(plate_mask * 255.0)).filter(
            ImageFilter.GaussianBlur(1.1)), dtype=np.float32) / 255.0

    # Wear comes from the clean neutral paint, not the tattooed Gale color.
    # This retains believable PBR breakup while removing painted-in etching.
    neutral_rgb = neutral[..., :3]
    low_frequency = np.asarray(
        neutral_image.filter(ImageFilter.GaussianBlur(22.0)),
        dtype=np.float32)[..., :3]
    detail = np.clip((neutral_rgb - low_frequency) * .30, -11.0, 11.0)
    recolored = (family_black[None, None, :] * (1.0 - plate_mask[..., None]) +
                 family_green[None, None, :] * plate_mask[..., None] + detail)

    # Rebuild the lower face as one broad sculpt-aware shell. Avoid a dark
    # mouth stripe or cheek patches: those turn this hard-surface form back
    # into facial anatomy instead of a simple sealed helmet.
    masks = sculpt_face_masks(source_image.size)
    face = masks["face"][..., None]
    face_green = family_green[None, None, :] + detail * .72
    recolored = recolored * (1.0 - face) + face_green * face

    output = source.copy()
    output[..., :3] = np.clip(recolored, 0.0, 255.0)
    Image.fromarray(output.astype(np.uint8), "RGBA").save(TARGET)
    print({
        "target": str(TARGET),
        "family_green": family_green.tolist(),
        "family_black": family_black.tolist(),
        "face_mask_pixels": int((masks["face"] > .5).sum()),
    })


if __name__ == "__main__":
    main()
