#!/usr/bin/env python3
"""Bake three low-wear, production-format Medium head colorway reviews."""

import json
import os

import numpy as np
from PIL import Image, ImageDraw

import bake_roamer_medium_head_pbr as base


OUTPUT = os.path.join(
    base.REPO, "Assets/Textures/Character/Review/RoamerMediumHeadColorways")
AUDIT = os.path.join(
    base.REPO, "Artifacts/reviews/roamer-medium-head-colorways/COLORWAY_AUDIT.json")

PALETTES = {
    "Aerospace": {
        "label": "Aerospace Command",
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
    "Frontier": {
        "label": "Frontier Legion",
        "shell": (154, 132, 91),
        "graphite": (66, 27, 31),
        "mouth": (57, 61, 42),
        "fang": (115, 86, 49),
        "neck": (18, 18, 16),
        "visor": (32, 13, 4),
        "intake_glow": (38, 17, 5),
        "exposed": (118, 103, 77),
        "emissive": (241, 105, 23),
    },
    "Sovereign": {
        "label": "Sovereign Night",
        "shell": (98, 113, 143),
        "graphite": (59, 31, 71),
        "mouth": (76, 42, 58),
        "fang": (105, 115, 130),
        "neck": (14, 16, 22),
        "visor": (8, 20, 31),
        "intake_glow": (8, 24, 36),
        "exposed": (107, 113, 124),
        "emissive": (61, 196, 235),
    },
}

# Two separated optics replace the single fully emissive bar. The four center
# faces remain dark glass, producing a deliberate graphite bridge.
DUAL_EYE_FACES = {75, 428, 822, 8010, 8634, 8935}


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


def build():
    os.makedirs(OUTPUT, exist_ok=True)
    os.makedirs(os.path.dirname(AUDIT), exist_ok=True)
    with open(base.GEOMETRY_JSON, "r", encoding="utf-8") as handle:
        data = json.load(handle)
    zone, ao, curvature, overlaps = base.rasterize(data)
    size = data["atlas_size"]
    valid = zone > 0
    dual_eye = face_mask(data, DUAL_EYE_FACES)
    broad = base.resize_noise(size, 2197, 96, 1.3)
    fine = base.resize_noise(size, 2357, 384, 0.45)

    # About two percent restrained edge exposure, with no painted-on scratches.
    edge = valid & ~base.erode(valid, 3)
    wear_noise = broad * .58 + fine * .42
    chips = edge & (wear_noise > .865)
    chips |= valid & (curvature > .91) & (wear_noise > .91)

    ao_map = np.clip(ao * (.965 + .035 * broad), .22, 1.0)
    ao_rgb = np.repeat((ao_map * 255.0)[..., None], 3, axis=2)
    base.save_rgba(
        os.path.join(OUTPUT, "T_Roamer_Medium_Head_Review_AO.png"),
        ao_rgb, np.full(zone.shape, 255), valid)

    height = (fine - .5) * .017 + (broad - .5) * .006
    height += chips.astype(np.float32) * .006
    height[~valid] = 0.0
    grad_y, grad_x = np.gradient(height)
    nx = -grad_x * 12.0
    ny = -grad_y * 12.0
    nz = np.ones_like(nx)
    length = np.sqrt(nx * nx + ny * ny + nz * nz)
    normal = np.dstack((
        (nx / length * .5 + .5) * 255.0,
        (ny / length * .5 + .5) * 255.0,
        (nz / length * .5 + .5) * 255.0,
    ))
    base.save_rgba(
        os.path.join(OUTPUT, "T_Roamer_Medium_Head_Review_NormalGL.png"),
        normal, np.full(zone.shape, 255), valid)

    metallic = np.zeros(zone.shape, dtype=np.float32)
    smoothness = np.zeros(zone.shape, dtype=np.float32)
    for name, identifier in base.ZONE_IDS.items():
        mask = zone == identifier
        metallic[mask] = base.METALLIC[name]
        smoothness[mask] = base.SMOOTHNESS[name]
    paint = np.isin(zone, [base.ZONE_IDS["shell"], base.ZONE_IDS["graphite"],
                           base.ZONE_IDS["mouth"]])
    exposed = chips & paint
    metallic[exposed] = .74
    smoothness[exposed] = .33
    smoothness[valid] += (fine[valid] - .5) * .055
    smoothness = np.clip(smoothness, .16, .76)
    ms_rgb = np.repeat((metallic * 255.0)[..., None], 3, axis=2)
    base.save_rgba(
        os.path.join(OUTPUT,
                     "T_Roamer_Medium_Head_Review_MetallicSmoothness.png"),
        ms_rgb, smoothness * 255.0, valid)

    stats = {}
    for slug, palette in PALETTES.items():
        color = np.zeros((size, size, 3), dtype=np.float32)
        emission = np.zeros((size, size, 3), dtype=np.float32)
        for name, identifier in base.ZONE_IDS.items():
            color[zone == identifier] = palette[name]
        shade = np.clip(.80 + .20 * ao_map, .70, 1.0)
        color *= shade[..., None]
        color *= 1.0 - ((1.0 - ao_map) * (.11 + broad * .05))[..., None]
        color[exposed] = (color[exposed] * .30 +
                          np.asarray(palette["exposed"], dtype=np.float32) * .70)
        intake = zone == base.ZONE_IDS["intake_glow"]
        glow = dual_eye | intake
        emission[glow] = np.asarray(palette["emissive"], dtype=np.float32)
        emission *= np.where(
            dual_eye, .48, np.where(intake, .36, 0.0))[..., None]
        base.save_rgba(
            os.path.join(OUTPUT,
                         f"T_Roamer_Medium_Head_{slug}_BaseColor.png"),
            color, np.full(zone.shape, 255), valid)
        base.save_rgba(
            os.path.join(OUTPUT,
                         f"T_Roamer_Medium_Head_{slug}_Emissive.png"),
            emission, np.full(zone.shape, 255), valid)
        stats[slug] = {
            "label": palette["label"],
            "palette": {key: list(value) for key, value in palette.items()
                        if key != "label"},
            "mean_base_rgb": [float(value) for value in color[valid].mean(axis=0)],
        }

    with open(AUDIT, "w", encoding="utf-8") as handle:
        json.dump({
            "atlas_size": size,
            "body_assets_touched": False,
            "production_head_assets_touched": False,
            "interior_overlap_samples": overlaps,
            "wear_coverage_of_head": float(chips[valid].mean()),
            "eye_pattern": {
                "name": "dual separated optics",
                "emissive_face_indices": sorted(DUAL_EYE_FACES),
                "dark_center_face_count": 4,
            },
            "options": stats,
        }, handle, indent=2, sort_keys=True)
        handle.write("\n")


if __name__ == "__main__":
    build()
