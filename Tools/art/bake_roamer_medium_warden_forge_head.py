#!/usr/bin/env python3
"""Bake the selected Warden Forge helmet treatment onto the real head atlas."""

import json
import os

import numpy as np
from PIL import Image

import bake_roamer_medium_head_decal_review as decals
import bake_roamer_medium_head_pbr as base


APPROVED = os.path.join(
    base.REPO, "Assets/Resources/Textures/Character/RoamerMediumApproved")
OUTPUT = os.path.join(
    base.REPO, "Assets/Textures/Character/Review/RoamerMediumWardenForge")
BASE_NAME = "T_Roamer_Medium_Head_Forge_Warden"

OBSIDIAN = np.asarray((17, 20, 24), dtype=np.float32)
GUNMETAL = np.asarray((48, 53, 58), dtype=np.float32)
DARK_BRONZE = np.asarray((52, 34, 24), dtype=np.float32)
BRONZE = np.asarray((91, 57, 31), dtype=np.float32)
DULL_ORANGE = np.asarray((151, 54, 16), dtype=np.float32)


def paint(color, metallic, smoothness, mask, value, metal, gloss, detail):
    if not np.any(mask):
        raise RuntimeError("Warden helmet layer projected to zero pixels")
    authored = value[None, None, :] * detail[..., None]
    color[mask] = authored[mask]
    metallic[mask] = metal
    smoothness[mask] = gloss


def main():
    os.makedirs(OUTPUT, exist_ok=True)
    with open(decals.PROJECTION, "r", encoding="utf-8") as handle:
        projection = json.load(handle)
    with open(base.GEOMETRY_JSON, "r", encoding="utf-8") as handle:
        atlas = json.load(handle)

    zone, _ao, _curvature, _overlaps = base.rasterize(atlas)
    world, shell = decals.raster_world(projection)
    x, y, z = world[..., 0], world[..., 1], world[..., 2]
    ax = np.abs(x)

    source_base = np.asarray(Image.open(os.path.join(
        APPROVED, "T_Roamer_Medium_Head_Forge_BaseColor.png")).convert("RGBA"),
        dtype=np.float32)
    source_ms = np.asarray(Image.open(os.path.join(
        APPROVED,
        "T_Roamer_Medium_Head_Forge_MetallicSmoothness.png")).convert("RGBA"),
        dtype=np.float32)
    color = source_base[..., :3].copy()
    metallic = source_ms[..., 0].copy() / 255.0
    smoothness = source_ms[..., 3].copy() / 255.0

    source_luma = (color[..., 0] * .2126 + color[..., 1] * .7152 +
                   color[..., 2] * .0722)
    reference = float(np.median(source_luma[shell]))
    detail = np.clip(source_luma / max(reference, 1.0), .78, 1.10)

    top = shell & (z > 1.755)
    top_span = top & (y > -.152) & (y < .082)
    top_t = np.clip((y + .152) / .234, 0.0, 1.0)
    crown_edge = np.clip(.070 - .13 * (y + .152), .039, .070)
    crown = top_span & (ax < crown_edge)

    forehead = shell & (y < -.125) & (z > 1.695) & (z < 1.783)
    forehead_t = np.clip((z - 1.695) / .088, 0.0, 1.0)
    keel_edge = .018 + .054 * forehead_t
    keel = (forehead & (ax < keel_edge) &
            (z > 1.696 + np.minimum(ax, .022) * .34))

    # Warden massing: the Gale crown logic survives, but in Forge's colder
    # gunmetal hierarchy with a restrained bronze brow anchor.
    paint(color, metallic, smoothness, crown | keel, GUNMETAL, .70, .48, detail)
    brow_anchor = (forehead & (ax > .052) & (ax < .068) &
                   (z > 1.742) & (z < 1.766))
    paint(color, metallic, smoothness, brow_anchor, DARK_BRONZE, .62, .43,
          detail)

    # An asymmetric bronze command plate replaces the old orange square. Its
    # clipped lower corner carries a three-bar rank stencil—no arrow language.
    command_plate = (forehead & (x > -.014) & (x < .047) &
                     (z > 1.719 + .12 * (x + .014)) &
                     (z < 1.763 - .22 * (x + .014)))
    clipped_corner = command_plate & (x > .028) & (z < 1.732 + .35 * x)
    command_plate &= ~clipped_corner
    paint(color, metallic, smoothness, command_plate, DARK_BRONZE, .58, .42,
          detail)
    command_bars = np.zeros(shell.shape, dtype=bool)
    for center, bottom in ((-.002, 1.729), (.011, 1.733), (.024, 1.737)):
        command_bars |= (command_plate & (np.abs(x - center) < .0023) &
                         (z > bottom) & (z < 1.754))
    paint(color, metallic, smoothness, command_bars, DULL_ORANGE, .09, .36,
          detail)

    # Twin crown rails make the top read as an authored continuation of the
    # command frame instead of a disconnected forehead sticker.
    rail_a = (top_span & (y > -.090) & (y < .066) &
              (np.abs(x - .020) < .0032))
    rail_b = (top_span & (y > -.055) & (y < .066) &
              (np.abs(x - .033) < .0022))
    paint(color, metallic, smoothness, rail_a, BRONZE, .52, .42, detail)
    paint(color, metallic, smoothness, rail_b, DULL_ORANGE, .10, .38, detail)

    # Two slim temple ribbons sit below the black brow on both side plates.
    side = shell & (ax > .054) & (z > 1.635)
    side_span = side & (y > -.128) & (y < .038)
    blade_t = np.clip((y + .128) / .166, 0.0, 1.0)
    blade_center = 1.691 + .056 * blade_t
    ribbon_bronze = side_span & (np.abs(z - (blade_center - .006)) < .0033)
    ribbon_orange = side_span & (np.abs(z - (blade_center + .007)) < .0020)
    paint(color, metallic, smoothness, ribbon_bronze, BRONZE, .50, .41, detail)
    paint(color, metallic, smoothness, ribbon_orange, DULL_ORANGE, .08, .36,
          detail)

    # Three compact registration ticks keep the marking language technical.
    ticks = np.zeros(shell.shape, dtype=bool)
    for center in (-.078, -.061, -.044):
        ticks |= (side & (np.abs(y - center) < .0030) &
                  (z > 1.715) & (z < 1.733))
    paint(color, metallic, smoothness, ticks, DULL_ORANGE, .08, .34, detail)

    valid = zone > 0
    base.save_rgba(os.path.join(OUTPUT, BASE_NAME + "_BaseColor.png"),
                   color, source_base[..., 3], valid)
    ms_rgb = np.repeat((metallic * 255.0)[..., None], 3, axis=2)
    base.save_rgba(os.path.join(
        OUTPUT, BASE_NAME + "_MetallicSmoothness.png"),
        ms_rgb, smoothness * 255.0, valid)

    authored = (crown | keel | brow_anchor | command_plate | command_bars |
                rail_a | rail_b | ribbon_bronze | ribbon_orange | ticks)
    mask = np.zeros((*authored.shape, 3), dtype=np.uint8)
    mask[authored] = (255, 255, 255)
    Image.fromarray(mask, "RGB").resize(
        (1024, 1024), Image.Resampling.LANCZOS).save(
            os.path.join(OUTPUT, BASE_NAME + "_Mask.png"))
    print(os.path.join(OUTPUT, BASE_NAME + "_BaseColor.png"))
    print(os.path.join(OUTPUT, BASE_NAME + "_MetallicSmoothness.png"))


if __name__ == "__main__":
    main()
