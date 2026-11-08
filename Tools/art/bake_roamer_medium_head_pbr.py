#!/usr/bin/env python3
"""Rasterize deterministic Heavy-parity PBR maps for the Roamer Medium head."""

import json
import math
import os
import random

import numpy as np
from PIL import Image, ImageDraw, ImageFilter


REPO = "/Users/koshy/Tarsiege-URP"
REVIEW_ROOT = os.path.join(REPO, "Artifacts/reviews/roamer-medium-head-pbr")
GEOMETRY_JSON = os.path.join(REVIEW_ROOT, "HEAD_ATLAS_GEOMETRY.json")
TEXTURE_ROOT = os.path.join(
    REPO, "Assets/Resources/Textures/Character/RoamerMediumApproved")
AUDIT_JSON = os.path.join(REVIEW_ROOT, "HEAD_TEXTURE_AUDIT.json")

ZONE_IDS = {
    "shell": 1,
    "graphite": 2,
    "mouth": 3,
    "fang": 4,
    "neck": 5,
    "visor": 6,
    "intake_glow": 7,
}

# Two narrow, separated optical lenses. The center faces remain dark glass so
# the eye reads as a designed sensor pair instead of a luminous trim strip.
DUAL_EYE_FACES = {75, 428, 822, 8010, 8634, 8935}

PALETTES = {
    "Gale": {
        "shell": (202, 201, 190),
        "graphite": (20, 31, 48),
        "mouth": (32, 76, 79),
        "fang": (112, 121, 126),
        "neck": (13, 17, 22),
        "visor": (8, 24, 22),
        "intake_glow": (10, 28, 25),
        "exposed": (103, 111, 116),
        "emissive": (43, 224, 163),
    },
    "Forge": {
        "shell": (44, 47, 50),
        "graphite": (24, 28, 32),
        "mouth": (18, 21, 24),
        "fang": (83, 70, 59),
        "neck": (16, 18, 20),
        "visor": (24, 10, 5),
        "intake_glow": (29, 12, 5),
        "exposed": (103, 82, 64),
        "emissive": (232, 67, 13),
    },
}

METALLIC = {
    "shell": 0.08,
    "graphite": 0.42,
    "mouth": 0.56,
    "fang": 0.84,
    "neck": 0.0,
    "visor": 0.18,
    "intake_glow": 0.35,
}

SMOOTHNESS = {
    "shell": 0.40,
    "graphite": 0.36,
    "mouth": 0.32,
    "fang": 0.46,
    "neck": 0.20,
    "visor": 0.72,
    "intake_glow": 0.58,
}


def resize_noise(size, seed, coarse, blur):
    rng = np.random.default_rng(seed)
    small = np.clip(rng.normal(127.5, 44.0, (coarse, coarse)), 0, 255).astype(np.uint8)
    image = Image.fromarray(small, "L").resize((size, size), Image.Resampling.BICUBIC)
    if blur:
        image = image.filter(ImageFilter.GaussianBlur(blur))
    return np.asarray(image, dtype=np.float32) / 255.0


def rasterize(data):
    size = data["atlas_size"]
    zone = np.zeros((size, size), dtype=np.uint8)
    ao = np.ones((size, size), dtype=np.float32)
    curvature = np.zeros((size, size), dtype=np.float32)
    owner = np.full((size, size), -1, dtype=np.int32)
    interior_overlaps = 0

    for triangle_index, triangle in enumerate(data["triangles"]):
        points = np.asarray([
            (uv[0] * (size - 1), (1.0 - uv[1]) * (size - 1))
            for uv in triangle["uv"]
        ], dtype=np.float64)
        xmin = max(0, int(math.floor(points[:, 0].min())))
        xmax = min(size - 1, int(math.ceil(points[:, 0].max())))
        ymin = max(0, int(math.floor(points[:, 1].min())))
        ymax = min(size - 1, int(math.ceil(points[:, 1].max())))
        if xmin > xmax or ymin > ymax:
            continue
        yy, xx = np.mgrid[ymin:ymax + 1, xmin:xmax + 1]
        px = xx + 0.5
        py = yy + 0.5
        x0, y0 = points[0]
        x1, y1 = points[1]
        x2, y2 = points[2]
        denominator = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2)
        if abs(denominator) < 1.0e-12:
            continue
        w0 = ((y1 - y2) * (px - x2) + (x2 - x1) * (py - y2)) / denominator
        w1 = ((y2 - y0) * (px - x2) + (x0 - x2) * (py - y2)) / denominator
        w2 = 1.0 - w0 - w1
        inside = (w0 >= -1.0e-6) & (w1 >= -1.0e-6) & (w2 >= -1.0e-6)
        strict = (w0 > 0.015) & (w1 > 0.015) & (w2 > 0.015)
        existing = owner[ymin:ymax + 1, xmin:xmax + 1]
        interior_overlaps += int(np.count_nonzero(strict & inside & (existing >= 0)))
        if not np.any(inside):
            continue
        target_zone = zone[ymin:ymax + 1, xmin:xmax + 1]
        target_ao = ao[ymin:ymax + 1, xmin:xmax + 1]
        target_curvature = curvature[ymin:ymax + 1, xmin:xmax + 1]
        target_zone[inside] = ZONE_IDS[triangle["zone"]]
        values_ao = w0 * triangle["ao"][0] + w1 * triangle["ao"][1] + w2 * triangle["ao"][2]
        values_curvature = (
            w0 * triangle["curvature"][0] +
            w1 * triangle["curvature"][1] +
            w2 * triangle["curvature"][2])
        target_ao[inside] = values_ao[inside]
        target_curvature[inside] = values_curvature[inside]
        existing[inside] = triangle_index

    # Smart-projecting connected triangles can produce a few shared-edge pixels.
    # A true island collision is orders of magnitude larger than this tolerance.
    if interior_overlaps > 256:
        raise RuntimeError(f"Head atlas has {interior_overlaps} interior overlap pixels")
    return zone, ao, curvature, interior_overlaps


def erode(mask, radius):
    size = radius * 2 + 1
    image = Image.fromarray((mask * 255).astype(np.uint8), "L")
    return np.asarray(image.filter(ImageFilter.MinFilter(size)), dtype=np.uint8) > 127


def scratches(size, seed):
    rng = random.Random(seed)
    image = Image.new("L", (size, size), 0)
    draw = ImageDraw.Draw(image)
    for _ in range(310):
        x = rng.randrange(size)
        y = rng.randrange(size)
        length = rng.randrange(14, 96)
        angle = rng.uniform(-0.7, 0.7)
        dx = int(math.cos(angle) * length)
        dy = int(math.sin(angle) * length)
        value = rng.randrange(95, 220)
        draw.line((x, y, x + dx, y + dy), fill=value, width=rng.choice((1, 1, 1, 2)))
    image = image.filter(ImageFilter.GaussianBlur(0.35))
    return np.asarray(image, dtype=np.float32) / 255.0


def pad_pixels(array, valid, iterations=14):
    result = array.copy()
    known = valid.copy()
    for _ in range(iterations):
        if known.all():
            break
        candidates = [
            (np.roll(known, 1, axis=0), np.roll(result, 1, axis=0)),
            (np.roll(known, -1, axis=0), np.roll(result, -1, axis=0)),
            (np.roll(known, 1, axis=1), np.roll(result, 1, axis=1)),
            (np.roll(known, -1, axis=1), np.roll(result, -1, axis=1)),
        ]
        for neighbor_known, neighbor_values in candidates:
            fill = (~known) & neighbor_known
            if array.ndim == 3:
                result[fill, :] = neighbor_values[fill, :]
            else:
                result[fill] = neighbor_values[fill]
            known |= fill
    return result


def save_rgba(path, rgb, alpha, valid):
    rgba = np.dstack((rgb, alpha)).clip(0, 255).astype(np.uint8)
    rgba = pad_pixels(rgba, valid)
    Image.fromarray(rgba, "RGBA").save(path, optimize=True)


def face_mask(data, face_indices):
    size = data["atlas_size"]
    image = Image.new("L", (size, size), 0)
    draw = ImageDraw.Draw(image)
    for triangle in data["triangles"]:
        if (triangle["object"] != "MEDIUM_BaseBody" or
                triangle["face"] not in face_indices):
            continue
        points = [(uv[0] * (size - 1), (1.0 - uv[1]) * (size - 1))
                  for uv in triangle["uv"]]
        draw.polygon(points, fill=255)
    return np.asarray(image, dtype=np.uint8) > 0


def build_maps(data, zone, ao, curvature, dual_eye):
    size = data["atlas_size"]
    valid = zone > 0
    broad = resize_noise(size, 751, 96, 1.3)
    fine = resize_noise(size, 977, 384, 0.45)
    scratch = scratches(size, 1301)
    edge = valid & ~erode(valid, 3)
    wear_noise = 0.58 * broad + 0.42 * fine
    chips = edge & (wear_noise > 0.66)
    abrasion = (scratch > 0.93) & valid
    curvature_wear = (curvature > 0.88) & (wear_noise > 0.80) & valid
    wear = chips | abrasion | curvature_wear

    zone_name = np.empty(zone.shape, dtype=object)
    zone_name[:] = ""
    for name, identifier in ZONE_IDS.items():
        zone_name[zone == identifier] = name

    ao_map = np.clip(ao * (0.94 + 0.06 * broad), 0.18, 1.0)
    ao_rgb = np.repeat((ao_map * 255.0)[..., None], 3, axis=2)
    save_rgba(
        os.path.join(TEXTURE_ROOT, "T_Roamer_Medium_Head_AO.png"),
        ao_rgb, np.full(zone.shape, 255), valid)

    height = (fine - 0.5) * 0.035 + (broad - 0.5) * 0.018
    height -= scratch * 0.018
    height += wear.astype(np.float32) * 0.009
    height[~valid] = 0.0
    grad_y, grad_x = np.gradient(height)
    nx = -grad_x * 18.0
    ny = -grad_y * 18.0
    nz = np.ones_like(nx)
    length = np.sqrt(nx * nx + ny * ny + nz * nz)
    normal_rgb = np.dstack((
        (nx / length * 0.5 + 0.5) * 255.0,
        (ny / length * 0.5 + 0.5) * 255.0,
        (nz / length * 0.5 + 0.5) * 255.0,
    ))
    save_rgba(
        os.path.join(TEXTURE_ROOT, "T_Roamer_Medium_Head_NormalGL.png"),
        normal_rgb, np.full(zone.shape, 255), valid)

    team_stats = {}
    for team, palette in PALETTES.items():
        base = np.zeros((size, size, 3), dtype=np.float32)
        metallic = np.zeros((size, size), dtype=np.float32)
        smoothness = np.zeros((size, size), dtype=np.float32)
        emissive = np.zeros((size, size, 3), dtype=np.float32)
        for name, identifier in ZONE_IDS.items():
            mask = zone == identifier
            base[mask] = palette[name]
            metallic[mask] = METALLIC[name]
            smoothness[mask] = SMOOTHNESS[name]
        shade = np.clip(0.70 + 0.30 * ao_map - (1.0 - ao_map) * 0.08, 0.56, 1.0)
        base *= shade[..., None]
        grime = ((1.0 - ao_map) * (0.24 + broad * 0.14))[..., None]
        base *= 1.0 - grime
        exposed = np.asarray(palette["exposed"], dtype=np.float32)
        paint_zones = np.isin(zone, [ZONE_IDS["shell"], ZONE_IDS["graphite"],
                                    ZONE_IDS["mouth"]])
        exposed_mask = wear & paint_zones
        base[exposed_mask] = (
            base[exposed_mask] * 0.24 + exposed[None, :] * 0.76)
        base[abrasion & valid] *= 0.84
        metallic[exposed_mask] = 0.74
        smoothness[exposed_mask] = 0.31
        smoothness[valid] += (fine[valid] - 0.5) * 0.10
        smoothness[abrasion & valid] -= 0.11
        metallic = np.clip(metallic, 0.0, 1.0)
        smoothness = np.clip(smoothness, 0.12, 0.78)

        intake = zone == ZONE_IDS["intake_glow"]
        glow = dual_eye | intake
        emissive[glow] = np.asarray(palette["emissive"], dtype=np.float32)
        emission_factor = np.where(
            dual_eye, 0.48, np.where(intake, 0.36, 0.0))
        emissive *= emission_factor[..., None]

        base_path = os.path.join(
            TEXTURE_ROOT, f"T_Roamer_Medium_Head_{team}_BaseColor.png")
        ms_path = os.path.join(
            TEXTURE_ROOT,
            f"T_Roamer_Medium_Head_{team}_MetallicSmoothness.png")
        emissive_path = os.path.join(
            TEXTURE_ROOT, f"T_Roamer_Medium_Head_{team}_Emissive.png")
        save_rgba(base_path, base, np.full(zone.shape, 255), valid)
        ms_rgb = np.repeat((metallic * 255.0)[..., None], 3, axis=2)
        save_rgba(ms_path, ms_rgb, smoothness * 255.0, valid)
        save_rgba(emissive_path, emissive, np.full(zone.shape, 255), valid)
        team_stats[team] = {
            "base_mean": [float(value) for value in base[valid].mean(axis=0)],
            "metallic_mean": float(metallic[valid].mean()),
            "smoothness_mean": float(smoothness[valid].mean()),
            "emissive_pixel_count": int(np.count_nonzero(glow)),
        }

    zone_colors = {
        0: (0, 0, 0), 1: (230, 230, 225), 2: (55, 65, 75),
        3: (32, 38, 44), 4: (135, 145, 150), 5: (20, 23, 26),
        6: (40, 255, 130), 7: (255, 130, 30),
    }
    preview = np.zeros((size, size, 3), dtype=np.uint8)
    for identifier, color in zone_colors.items():
        preview[zone == identifier] = color
    Image.fromarray(preview, "RGB").resize(
        (1024, 1024), Image.Resampling.LANCZOS).save(
            os.path.join(REVIEW_ROOT, "head_zone_preview.png"))

    return {
        "atlas_size": size,
        "interior_overlap_pixels": 0,
        "valid_pixel_count": int(np.count_nonzero(valid)),
        "coverage": float(valid.mean()),
        "wear_pixel_count": int(np.count_nonzero(wear)),
        "wear_coverage_of_atlas": float(wear.mean()),
        "wear_coverage_of_head": float(wear[valid].mean()),
        "ao_range": [float(ao_map[valid].min()), float(ao_map[valid].max())],
        "curvature_range": [float(curvature[valid].min()), float(curvature[valid].max())],
        "team_stats": team_stats,
    }


def main():
    os.makedirs(TEXTURE_ROOT, exist_ok=True)
    os.makedirs(REVIEW_ROOT, exist_ok=True)
    with open(GEOMETRY_JSON, "r", encoding="utf-8") as handle:
        data = json.load(handle)
    zone, ao, curvature, overlaps = rasterize(data)
    dual_eye = face_mask(data, DUAL_EYE_FACES)
    audit = build_maps(data, zone, ao, curvature, dual_eye)
    audit["interior_overlap_pixels"] = overlaps
    audit["zone_face_counts"] = data["zone_face_counts"]
    audit["uv_margin_pixels"] = data["uv_margin_pixels"]
    audit["eye_pattern"] = {
        "name": "dual separated optics",
        "emissive_face_indices": sorted(DUAL_EYE_FACES),
        "dark_center_face_count": 4,
    }
    with open(AUDIT_JSON, "w", encoding="utf-8") as handle:
        json.dump(audit, handle, indent=2, sort_keys=True)
    print("HEAD_TEXTURE_AUDIT=" + json.dumps(audit, sort_keys=True))


if __name__ == "__main__":
    main()
