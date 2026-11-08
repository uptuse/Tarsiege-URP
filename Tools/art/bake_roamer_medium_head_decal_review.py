#!/usr/bin/env python3
"""Bake four real Aerospace side/top decal patterns into review PBR maps."""

import json
import math
import os

import numpy as np
from PIL import Image

import bake_roamer_medium_head_pbr as base


PROJECTION = os.path.join(
    base.REPO, "Artifacts/reviews/roamer-medium-head-decals/HEAD_DECAL_PROJECTION.json")
OUTPUT = os.path.join(
    base.REPO, "Assets/Textures/Character/Review/RoamerMediumHeadDecals")
AUDIT = os.path.join(
    base.REPO, "Artifacts/reviews/roamer-medium-head-decals/DECAL_AUDIT.json")
SOURCE_BASE = os.path.join(
    base.TEXTURE_ROOT, "T_Roamer_Medium_Head_Gale_BaseColor.png")
SOURCE_MS = os.path.join(
    base.TEXTURE_ROOT, "T_Roamer_Medium_Head_Gale_MetallicSmoothness.png")

OPTIONS = {
    "CrestShield": "Crest Shield / Forest",
    "CrestPillar": "Crest Pillar / Petrol",
    "CrestHex": "Crest Hex / Moss",
    "CrestCapsule": "Crest Capsule / Jade",
    "CrestSplit": "Crest Split / Pine",
    "CrownBlock": "Crown Block / Petrol",
    "OffsetCrest": "Offset Crest / Moss",
    "LowerCrest": "Lower Crest / Forest",
    "CrestBrow": "Crest Brow / Jade",
    "CrestDisc": "Crest Disc / Black Green",
    "Dome": "Dome / Forest",
    "SplitDome": "Split Dome / Petrol",
    "KeyBlock": "Key Block / Moss",
    "CrownArch": "Crown Arch / Pine",
    "OffsetMonolith": "Offset Monolith / Jade",
    "HammerBlock": "Hammer Block / Forest",
    "SteppedFortress": "Stepped Fortress / Petrol",
    "TwinBlocks": "Twin Blocks / Moss",
    "TwinEclipse": "Twin Eclipse / Jade",
    "BroadMask": "Broad Mask / Pine",
}

NAVY = np.asarray((15, 30, 50), dtype=np.float32)
TEAL = np.asarray((28, 92, 91), dtype=np.float32)
TITANIUM = np.asarray((142, 151, 157), dtype=np.float32)
MINT = np.asarray((66, 151, 126), dtype=np.float32)
DEEP_GREEN = np.asarray((17, 55, 46), dtype=np.float32)
FOREST = np.asarray((13, 50, 39), dtype=np.float32)
PETROL = np.asarray((15, 57, 62), dtype=np.float32)
MOSS = np.asarray((44, 61, 34), dtype=np.float32)
JADE = np.asarray((18, 72, 53), dtype=np.float32)
PINE = np.asarray((11, 42, 33), dtype=np.float32)
BLACK_GREEN = np.asarray((8, 31, 27), dtype=np.float32)
MIDNIGHT = np.asarray((12, 24, 38), dtype=np.float32)
CHARCOAL = np.asarray((21, 25, 30), dtype=np.float32)
GRAPHITE = np.asarray((28, 36, 43), dtype=np.float32)


def raster_world(payload):
    size = payload["atlas_size"]
    world = np.full((size, size, 3), np.nan, dtype=np.float32)
    owner = np.zeros((size, size), dtype=bool)
    for triangle in payload["triangles"]:
        if (triangle["object"] != "MEDIUM_BaseBody" or
                triangle["zone"] != "shell" or
                triangle["face"] >= 14844):
            continue
        points = np.asarray([
            (uv[0] * (size - 1), (1.0 - uv[1]) * (size - 1))
            for uv in triangle["uv"]
        ], dtype=np.float64)
        xyz = np.asarray(triangle["world"], dtype=np.float64)
        xmin = max(0, int(math.floor(points[:, 0].min())))
        xmax = min(size - 1, int(math.ceil(points[:, 0].max())))
        ymin = max(0, int(math.floor(points[:, 1].min())))
        ymax = min(size - 1, int(math.ceil(points[:, 1].max())))
        if xmin > xmax or ymin > ymax:
            continue
        yy, xx = np.mgrid[ymin:ymax + 1, xmin:xmax + 1]
        px, py = xx + .5, yy + .5
        x0, y0 = points[0]
        x1, y1 = points[1]
        x2, y2 = points[2]
        denominator = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2)
        if abs(denominator) < 1e-12:
            continue
        w0 = ((y1 - y2) * (px - x2) + (x2 - x1) * (py - y2)) / denominator
        w1 = ((y2 - y0) * (px - x2) + (x0 - x2) * (py - y2)) / denominator
        w2 = 1.0 - w0 - w1
        inside = (w0 >= -1e-7) & (w1 >= -1e-7) & (w2 >= -1e-7)
        target = world[ymin:ymax + 1, xmin:xmax + 1]
        target_owner = owner[ymin:ymax + 1, xmin:xmax + 1]
        write = inside & ~target_owner
        interpolated = (w0[..., None] * xyz[0] + w1[..., None] * xyz[1] +
                        w2[..., None] * xyz[2])
        target[write] = interpolated[write]
        target_owner[write] = True
    return world, owner


def line(value, center, half_width):
    return np.abs(value - center) <= half_width


def masks_for(slug, x, y, z, shell):
    ax = np.abs(x)
    side = shell & (ax > .054) & (z > 1.635)
    top = shell & (z > 1.755)
    layers = []

    top_span = top & (y > -.152) & (y < .082)
    top_t = np.clip((y + .152) / .234, 0.0, 1.0)
    crown_edge = np.clip(.070 - .13 * (y + .152), .039, .070)
    full_crown = top_span & (ax < crown_edge)
    forehead = shell & (y < -.125) & (z > 1.695) & (z < 1.783)
    forehead_t = np.clip((z - 1.695) / .088, 0.0, 1.0)
    keel_edge = .018 + .054 * forehead_t
    keel = (forehead & (ax < keel_edge) &
            (z > 1.696 + np.minimum(ax, .022) * .34))

    iteration_palettes = {
        "CrestShield": (MIDNIGHT, FOREST),
        "CrestPillar": (CHARCOAL, PETROL),
        "CrestHex": (NAVY, MOSS),
        "CrestCapsule": (GRAPHITE, JADE),
        "CrestSplit": (MIDNIGHT, PINE),
        "CrownBlock": (CHARCOAL, PETROL),
        "OffsetCrest": (NAVY, MOSS),
        "LowerCrest": (GRAPHITE, FOREST),
        "CrestBrow": (MIDNIGHT, JADE),
        "CrestDisc": (NAVY, BLACK_GREEN),
        "Dome": (MIDNIGHT, FOREST),
        "SplitDome": (CHARCOAL, PETROL),
        "KeyBlock": (NAVY, MOSS),
        "CrownArch": (GRAPHITE, PINE),
        "OffsetMonolith": (MIDNIGHT, JADE),
        "HammerBlock": (CHARCOAL, FOREST),
        "SteppedFortress": (NAVY, PETROL),
        "TwinBlocks": (GRAPHITE, MOSS),
        "TwinEclipse": (MIDNIGHT, JADE),
        "BroadMask": (CHARCOAL, PINE),
    }
    if slug in iteration_palettes:
        dark, accent = iteration_palettes[slug]
        base_mask = np.zeros(shell.shape, dtype=bool)
        accent_mask = np.zeros(shell.shape, dtype=bool)

        if slug == "CrestShield":
            base_mask = full_crown | keel
            shield = (forehead & (ax < (.012 + .033 * forehead_t)) &
                      (z > 1.708 + .16 * ax) & (z < 1.766))
            accent_mask = shield
        elif slug == "CrestPillar":
            base_mask = full_crown | keel
            accent_mask = ((top_span & (ax < .024) & (y < .050)) |
                           (forehead & (ax < .027) & (z > 1.707) &
                            (z < 1.770)))
        elif slug == "CrestHex":
            base_mask = full_crown | keel
            dz = np.abs(z - 1.741)
            accent_mask = (forehead & (ax < .040) & (dz < .030) &
                           ((ax + .72 * dz) < .050))
        elif slug == "CrestCapsule":
            base_mask = full_crown | keel
            accent_mask = (forehead &
                           (((x / .033) ** 2 + ((z - 1.741) / .027) ** 2) < 1.0))
        elif slug == "CrestSplit":
            base_mask = full_crown | keel
            accent_mask = (forehead & (ax > .012) & (ax < .050) &
                           (z > 1.724) & (z < 1.764))
        elif slug == "CrownBlock":
            base_mask = full_crown | keel
            accent_mask = (top_span & (y > -.015) & (y < .074) &
                           (ax < .050))
        elif slug == "OffsetCrest":
            base_mask = full_crown | keel
            accent_mask = (forehead & (x > -.012) & (x < .049) &
                           (z > 1.719) & (z < 1.765 - .20 * x))
        elif slug == "LowerCrest":
            base_mask = full_crown | keel
            accent_mask = (forehead & (ax < .036) & (z > 1.708) &
                           (z < 1.738) & (z > 1.706 + .20 * ax))
        elif slug == "CrestBrow":
            base_mask = full_crown | keel
            accent_mask = (forehead & (ax < .055) & (z > 1.744) &
                           (z < 1.765))
        elif slug == "CrestDisc":
            base_mask = full_crown | keel
            accent_mask = (forehead &
                           (((x / .034) ** 2 + ((z - 1.742) / .030) ** 2) < 1.0))
        elif slug == "Dome":
            dome = (top_span &
                    (((x / .064) ** 2 + ((y + .002) / .108) ** 2) < 1.0))
            face_block = (forehead & (ax < .046) & (z > 1.714) &
                          (z < 1.764))
            base_mask = dome | face_block
            accent_mask = forehead & (ax < .020) & (z > 1.724) & (z < 1.752)
        elif slug == "SplitDome":
            domes = (top_span & (ax > .012) &
                     (((ax / .064) ** 2 + ((y + .002) / .108) ** 2) < 1.0))
            face_blocks = forehead & (ax > .012) & (ax < .052) & (z > 1.716)
            base_mask = domes | face_blocks
            accent_mask = forehead & (ax < .019) & (z > 1.714) & (z < 1.758)
        elif slug == "KeyBlock":
            stem = top_span & (ax < .028)
            head = forehead & (ax < .060) & (z > 1.738) & (z < 1.770)
            key = forehead & (ax < .026) & (z > 1.704) & (z <= 1.738)
            base_mask = stem | head | key
            accent_mask = forehead & (ax < .017) & (z > 1.711) & (z < 1.733)
        elif slug == "CrownArch":
            outer = full_crown | (forehead & (ax < .066) & (z > 1.715))
            inner = ((top_span & (ax < .024) & (y < .045)) |
                     (forehead & (ax < .027) & (z > 1.730)))
            base_mask = outer & ~inner
            accent_mask = top_span & (ax < .036) & (y > .005) & (y < .072)
        elif slug == "OffsetMonolith":
            base_mask = ((top_span & (x > -.050) & (x < .026)) |
                         (forehead & (x > -.040) & (x < .034) & (z > 1.708)))
            accent_mask = (forehead & (x > -.022) & (x < .018) &
                           (z > 1.724) & (z < 1.757))
        elif slug == "HammerBlock":
            stem = top_span & (ax < .026)
            hammer = forehead & (ax < .066) & (z > 1.735) & (z < 1.768)
            handle = forehead & (ax < .025) & (z > 1.705) & (z <= 1.735)
            base_mask = stem | hammer | handle
            accent_mask = forehead & (ax < .016) & (z > 1.708) & (z < 1.730)
        elif slug == "SteppedFortress":
            roof = full_crown & (y > -.070)
            steps = (forehead &
                     (((ax < .060) & (z > 1.744)) |
                      ((ax < .043) & (z > 1.724)) |
                      ((ax < .024) & (z > 1.704))))
            base_mask = roof | steps
            accent_mask = forehead & (ax < .032) & (z > 1.727) & (z < 1.750)
        elif slug == "TwinBlocks":
            top_blocks = top_span & (ax > .012) & (ax < .058)
            face_blocks = (forehead & (ax > .013) & (ax < .054) &
                           (z > 1.716) & (z < 1.765))
            base_mask = top_blocks | face_blocks
            accent_mask = forehead & (ax < .020) & (z > 1.728) & (z < 1.753)
        elif slug == "TwinEclipse":
            top_discs = (top_span &
                         ((((ax - .030) / .028) ** 2 +
                           ((y + .006) / .092) ** 2) < 1.0))
            face_discs = (forehead &
                          ((((ax - .026) / .025) ** 2 +
                            ((z - 1.742) / .032) ** 2) < 1.0))
            base_mask = top_discs | face_discs
            accent_mask = (forehead &
                           (((x / .018) ** 2 + ((z - 1.742) / .022) ** 2) < 1.0))
        elif slug == "BroadMask":
            crown = top_span & (ax < .032)
            mask = forehead & (ax < .067) & (z > 1.720) & (z < 1.768)
            lower = forehead & (ax < .030) & (z > 1.705) & (z <= 1.720)
            base_mask = crown | mask | lower
            accent_mask = forehead & (ax < .023) & (z > 1.709) & (z < 1.742)

        layers.append((base_mask, dark, .12, .44))
        layers.append((accent_mask, accent, .10, .46))

        side_span = side & (y > -.128) & (y < .038)
        blade_t = np.clip((y + .128) / .166, 0.0, 1.0)
        blade_center = 1.691 + .056 * blade_t
        blade_half = .004 + .022 * blade_t
        blade = side_span & (np.abs(z - blade_center) < blade_half)
        layers.append((blade, accent, .10, .46))
        return layers

    if slug == "Carapace":
        layers.append((full_crown | keel, NAVY, .12, .44))
    elif slug == "Arrowhead":
        arrow = top_span & (ax < (.014 + .055 * top_t))
        spear = forehead & (ax < (.006 + .034 * forehead_t))
        layers.append((arrow | spear, NAVY, .12, .44))
    elif slug == "SplitCrown":
        split = (full_crown & (ax > .012)) | (keel & (ax > .010))
        layers.append((split, NAVY, .12, .44))
    elif slug == "Hammerhead":
        spine = top_span & (ax < .026)
        hammer = forehead & (z > 1.730) & (ax < .067)
        stem = forehead & (z <= 1.730) & (ax < (.010 + .020 * forehead_t))
        layers.append((spine | hammer | stem, NAVY, .12, .44))
    elif slug == "Reaper":
        rear_cap = full_crown & (y > -.050)
        reaper_edge = .012 + .052 * forehead_t
        reaper = forehead & (ax > .014) & (ax < reaper_edge)
        layers.append((rear_cap | reaper, NAVY, .12, .44))
    elif slug == "OffsetBlade":
        diagonal = top_span & (x > (-.060 + .095 * top_t)) & (x < .066)
        face_blade = forehead & (x > (-.055 + .045 * forehead_t)) & (x < .040)
        layers.append((diagonal | face_blade, NAVY, .12, .44))
    elif slug == "Citadel":
        cap = full_crown & (y > -.085)
        block = forehead & (z > 1.716) & (ax < .061)
        center_tower = forehead & (ax < .020)
        layers.append((cap | block | center_tower, NAVY, .12, .44))
    elif slug == "Scorpion":
        rear = full_crown & (y > -.005)
        tail = top_span & (ax < (.012 + .018 * top_t))
        stinger = forehead & (ax < (.006 + .016 * forehead_t))
        layers.append((rear | tail | stinger, NAVY, .12, .44))
    elif slug == "Manta":
        wings = full_crown & (ax > (.010 + .012 * (1.0 - top_t)))
        face_wings = keel & (ax > (.008 + .012 * (1.0 - forehead_t)))
        layers.append((wings | face_wings, NAVY, .12, .44))
    elif slug == "Monolith":
        monolith = top_span & (ax < .035)
        face = forehead & (ax < .035) & (z > 1.700 + .20 * ax)
        layers.append((monolith | face, NAVY, .12, .44))
    elif slug == "Predator":
        rear = full_crown & (y > -.030)
        neck = top_span & (ax < .024)
        brow = forehead & (z > 1.735 - .20 * ax) & (ax < .068)
        lower_fang = forehead & (ax < .015) & (z > 1.704)
        layers.append((rear | neck | brow | lower_fang, NAVY, .12, .44))
    elif slug == "Bastion":
        cap = full_crown & (y > -.105)
        stepped = forehead & (ax < .064) & (
            ((ax < .022) & (z > 1.702)) |
            ((ax >= .022) & (ax < .044) & (z > 1.718)) |
            ((ax >= .044) & (z > 1.737)))
        layers.append((cap | stepped, NAVY, .12, .44))
    elif slug == "Talon":
        talons = top_span & (ax > (.010 + .020 * top_t)) & (ax < crown_edge)
        face_talons = forehead & (ax > (.008 + .010 * forehead_t)) & (
            ax < (.025 + .045 * forehead_t))
        layers.append((talons | face_talons, NAVY, .12, .44))
    elif slug == "Eclipse":
        ellipse = top_span & (((x / .062) ** 2 + ((y + .010) / .105) ** 2) < 1.0)
        lower_disc = forehead & (((x / .047) ** 2 + ((z - 1.748) / .033) ** 2) < 1.0)
        layers.append((ellipse | lower_disc, NAVY, .12, .44))
    elif slug == "Harpoon":
        shaft = top_span & (ax < .020)
        head = forehead & (ax < (.012 + .060 * (1.0 - np.abs(forehead_t - .55))))
        point = forehead & (ax < .012) & (z > 1.700)
        layers.append((shaft | head | point, NAVY, .12, .44))
    elif slug == "Fortress":
        fortress = top_span & (ax < np.minimum(crown_edge + .015, .082))
        face = forehead & (ax < (.035 + .045 * forehead_t))
        center_notch = face & (ax < .011) & (z < 1.724)
        layers.append((fortress | (face & ~center_notch), NAVY, .12, .44))
    elif slug == "Viper":
        left = full_crown & (x < (.018 - .055 * top_t))
        right = forehead & (x > (-.010 + .030 * forehead_t)) & (x < .062)
        layers.append((left | right, NAVY, .12, .44))
        green_core = forehead & (x < .005) & (x > -.030) & (z > 1.720)
        layers.append((green_core, DEEP_GREEN, .10, .46))
    elif slug == "Widow":
        spine = top_span & (ax < .018)
        diamond = forehead & ((ax / .057 + np.abs(z - 1.742) / .047) < 1.0)
        layers.append((spine | diamond, NAVY, .12, .44))
        core = forehead & ((ax / .024 + np.abs(z - 1.742) / .019) < 1.0)
        layers.append((core, DEEP_GREEN, .10, .46))
    elif slug == "Raptor":
        cap = full_crown & (y > -.085)
        prongs = forehead & (ax > .014) & (ax < (.026 + .042 * forehead_t))
        bridge = forehead & (z > 1.758) & (ax < .065)
        layers.append((cap | prongs | bridge, NAVY, .12, .44))
    elif slug == "WarCrest":
        shell_mass = full_crown | keel
        layers.append((shell_mass, NAVY, .12, .44))
        crest = ((top_span & (ax < (.015 + .020 * top_t))) |
                 (forehead & (ax < (.008 + .020 * forehead_t)) & (z > 1.716)))
        layers.append((crest, DEEP_GREEN, .10, .46))
    else:
        raise RuntimeError("Unknown decal option: " + slug)

    # The side blade is held constant across all twenty crown treatments.
    # It is a filled, dark-green armor block that terminates into the graphite
    # brow, giving a fair comparison of top language only.
    side_span = side & (y > -.128) & (y < .038)
    blade_t = np.clip((y + .128) / .166, 0.0, 1.0)
    blade_center = 1.691 + .056 * blade_t
    blade_half = .004 + .022 * blade_t
    blade = side_span & (np.abs(z - blade_center) < blade_half)
    layers.append((blade, DEEP_GREEN, .10, .46))
    return layers


def apply_layer(color, metallic, smoothness, mask, paint, metal, gloss, detail):
    coverage = int(np.count_nonzero(mask))
    if coverage == 0:
        raise RuntimeError("Empty decal layer")
    authored = paint[None, None, :] * detail[..., None]
    color[mask] = authored[mask]
    metallic[mask] = metal
    smoothness[mask] = gloss
    return coverage


def main():
    os.makedirs(OUTPUT, exist_ok=True)
    os.makedirs(os.path.dirname(AUDIT), exist_ok=True)
    with open(PROJECTION, "r", encoding="utf-8") as handle:
        projection = json.load(handle)
    with open(base.GEOMETRY_JSON, "r", encoding="utf-8") as handle:
        atlas = json.load(handle)
    zone, _ao, _curvature, overlaps = base.rasterize(atlas)
    world, shell = raster_world(projection)
    x, y, z = world[..., 0], world[..., 1], world[..., 2]

    source_base = np.asarray(Image.open(SOURCE_BASE).convert("RGBA"), dtype=np.float32)
    source_ms = np.asarray(Image.open(SOURCE_MS).convert("RGBA"), dtype=np.float32)
    source_rgb = source_base[..., :3]
    source_luma = (source_rgb[..., 0] * .2126 + source_rgb[..., 1] * .7152 +
                   source_rgb[..., 2] * .0722)
    reference = float(np.median(source_luma[shell]))
    detail = np.clip(source_luma / max(reference, 1.0), .72, 1.09)
    valid = zone > 0
    audit_options = {}

    for slug, label in OPTIONS.items():
        color = source_rgb.copy()
        metallic = source_ms[..., 0].copy() / 255.0
        smoothness = source_ms[..., 3].copy() / 255.0
        layer_stats = []
        combined = np.zeros(shell.shape, dtype=bool)
        for mask, paint, metal, gloss in masks_for(slug, x, y, z, shell):
            count = apply_layer(
                color, metallic, smoothness, mask, paint, metal, gloss, detail)
            combined |= mask
            layer_stats.append(count)
        base.save_rgba(
            os.path.join(OUTPUT, f"T_Roamer_Medium_Head_Decal_{slug}_BaseColor.png"),
            color, source_base[..., 3], valid)
        ms_rgb = np.repeat((metallic * 255.0)[..., None], 3, axis=2)
        base.save_rgba(
            os.path.join(
                OUTPUT, f"T_Roamer_Medium_Head_Decal_{slug}_MetallicSmoothness.png"),
            ms_rgb, smoothness * 255.0, valid)
        preview = np.zeros((*combined.shape, 3), dtype=np.uint8)
        preview[combined] = (255, 255, 255)
        Image.fromarray(preview, "RGB").resize(
            (1024, 1024), Image.Resampling.LANCZOS).save(
                os.path.join(OUTPUT, f"T_Roamer_Medium_Head_Decal_{slug}_Mask.png"))
        audit_options[slug] = {
            "label": label,
            "decal_pixel_count": int(np.count_nonzero(combined)),
            "decal_coverage_of_shell": float(combined[shell].mean()),
            "layer_pixel_counts": layer_stats,
        }

    with open(AUDIT, "w", encoding="utf-8") as handle:
        json.dump({
            "atlas_size": projection["atlas_size"],
            "projection_triangle_count": projection["triangle_count"],
            "interior_overlap_samples": overlaps,
            "production_assets_touched": False,
            "base_direction": "Aerospace Command",
            "options": audit_options,
        }, handle, indent=2, sort_keys=True)
        handle.write("\n")


if __name__ == "__main__":
    main()
