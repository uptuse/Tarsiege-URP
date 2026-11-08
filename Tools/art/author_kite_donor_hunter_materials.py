#!/usr/bin/env python3
"""Author Tactical-UV lower-body maps in the Hunter upper-body language.

Color and PBR statistics are transferred by semantic control class, preserving
the donor's baked wear and surface information.  Decals are explicitly authored
as mirrored, plate-centered paths exported from the actual V11 mesh; no random
or tiled pattern generation is used.
"""

import json
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter


REPO = Path(__file__).resolve().parents[2]
FAX = REPO / "Assets/FaxLab3D/SciFiRobotCharactersPack/Textures"
TEAM = REPO / "Assets/Resources/Textures/Character/TeamArmor"
PATHS = REPO / "Artifacts/concepts/light-hunter-rescue/material-audit/donor_uv_paths.json"


def load(path, mode="RGBA"):
    return np.asarray(Image.open(path).convert(mode))


def resized(array, size):
    if array.shape[0] == size and array.shape[1] == size:
        return array
    return np.asarray(Image.fromarray(array).resize((size, size), Image.Resampling.NEAREST))


def control_class(control):
    rgb = control[..., :3]
    winner = np.argmax(rgb, axis=2) + 1
    winner[np.max(rgb, axis=2) < 24] = 0
    return winner


def histogram_lut(source_values, target_values):
    src_hist = np.bincount(source_values, minlength=256).astype(np.float64)
    dst_hist = np.bincount(target_values, minlength=256).astype(np.float64)
    src_cdf = np.cumsum(src_hist) / max(1.0, src_hist.sum())
    dst_cdf = np.cumsum(dst_hist) / max(1.0, dst_hist.sum())
    return np.searchsorted(dst_cdf, src_cdf, side="left").clip(0, 255).astype(np.uint8)


def semantic_palette_transfer(source, source_control, target, target_control):
    out = source.copy()
    src_class = control_class(source_control)
    dst_class = control_class(target_control)
    for klass in range(4):
        sm = src_class == klass
        tm = dst_class == klass
        if not sm.any() or not tm.any():
            continue
        for channel in range(3):
            lut = histogram_lut(source[..., channel][sm], target[..., channel][tm])
            out[..., channel][sm] = lut[source[..., channel][sm]]
    return out


def pbr_distribution_transfer(source, target):
    out = source.copy()
    for channel in range(4):
        lut = histogram_lut(source[..., channel].ravel(), target[..., channel].ravel())
        out[..., channel] = lut[source[..., channel]]
    return out


def decal_mask(paths, size):
    image = Image.new("L", (size, size), 0)
    draw = ImageDraw.Draw(image)
    for view_paths in paths.values():
        for path in view_paths:
            points = [(round(u * (size - 1)), round((1.0 - v) * (size - 1)))
                      for u, v in path]
            if len(points) >= 2:
                draw.line(points, fill=255, width=7, joint="curve")
    return image


def region_mask(triangles, size):
    image = Image.new("L", (size, size), 0)
    draw = ImageDraw.Draw(image)
    for triangle in triangles:
        points = [(round(u * (size - 1)), round((1.0 - v) * (size - 1)))
                  for u, v in triangle]
        draw.polygon(points, fill=255)
    return image


def composite_detail_normal(base_rgba, mask_image):
    height = np.asarray(mask_image.filter(ImageFilter.GaussianBlur(2.2)), dtype=np.float32) / 255.0
    gy, gx = np.gradient(height)
    detail = np.stack((-gx * 9.0, gy * 9.0, np.ones_like(height)), axis=2)
    detail /= np.maximum(np.linalg.norm(detail, axis=2, keepdims=True), 1e-6)

    base = base_rgba[..., :3].astype(np.float32) / 127.5 - 1.0
    base /= np.maximum(np.linalg.norm(base, axis=2, keepdims=True), 1e-6)
    combined = np.stack((base[..., 0] + detail[..., 0],
                         base[..., 1] + detail[..., 1],
                         base[..., 2] * detail[..., 2]), axis=2)
    combined /= np.maximum(np.linalg.norm(combined, axis=2, keepdims=True), 1e-6)
    rgb = np.clip((combined + 1.0) * 127.5, 0, 255).astype(np.uint8)
    return np.dstack((rgb, base_rgba[..., 3]))


def main():
    path_data = json.loads(PATHS.read_text())
    tactical_control = load(REPO / "Assets/Textures/Character/T_Tactical_ArmorControl.png")
    hunter_pbr = load(FAX / "T_Hunter_RoughMetAO.png")
    tactical_pbr = load(FAX / "T_Tactical_RoughMetAO.png")
    tactical_normal = load(FAX / "T_Tactical_NormalGL.png")
    tactical_emissive = load(FAX / "T_Tactical_Emissive.png")

    authored_pbr = pbr_distribution_transfer(tactical_pbr, hunter_pbr)
    pbr_glute = np.asarray(region_mask(
        path_data["regions"]["back_glute"], authored_pbr.shape[0]), dtype=np.uint8)
    pbr_flex = np.asarray(region_mask(
        path_data["regions"]["front_flex"], authored_pbr.shape[0]), dtype=np.uint8)
    pbr_selected = pbr_glute > 0
    # RoughMetAO packing is R=roughness, G=metallic, B=AO.  The rear flexure is
    # graphite composite, not a mirrored secondary-metal plate.
    authored_pbr[..., 0][pbr_selected] = np.maximum(
        authored_pbr[..., 0][pbr_selected], 205)
    authored_pbr[..., 1][pbr_selected] = np.minimum(
        authored_pbr[..., 1][pbr_selected], 24)
    flex_selected = pbr_flex > 0
    # The front bridge is flexible suit composite: visibly rougher and much
    # less metallic than the surrounding rigid thigh and waist armor.
    authored_pbr[..., 0][flex_selected] = np.maximum(
        authored_pbr[..., 0][flex_selected], 212)
    authored_pbr[..., 1][flex_selected] = np.minimum(
        authored_pbr[..., 1][flex_selected], 14)
    Image.fromarray(authored_pbr).save(TEAM / "T_TacticalHunter_RoughMetAO.png")

    combined_emissive = tactical_emissive.copy()
    emissive_flex = np.asarray(region_mask(
        path_data["regions"]["front_flex"], combined_emissive.shape[0]), dtype=np.uint8)
    combined_emissive[..., :3][emissive_flex > 0] = 0

    for faction in ("Gale", "Forge"):
        hunter_base = load(TEAM / f"T_Hunter_BaseColor_{faction}Paint_AuthoredV2.png")
        tactical_base = load(TEAM / f"T_Tactical_BaseColor_{faction}Paint.png")
        hunter_control = load(REPO / f"Assets/Textures/Character/T_Hunter_ArmorControl_{faction}.png")

        base_size = tactical_base.shape[0]
        hunter_base = resized(hunter_base, base_size)
        base_tactical_control = resized(tactical_control, base_size)
        base_hunter_control = resized(hunter_control, base_size)
        mask_image = decal_mask(path_data["teams"][faction], base_size)
        mask = np.asarray(mask_image, dtype=np.float32) / 255.0
        glute_image = region_mask(path_data["regions"]["back_glute"], base_size)
        glute = np.asarray(glute_image, dtype=np.float32) / 255.0
        flex_image = region_mask(path_data["regions"]["front_flex"], base_size)
        flex = np.asarray(flex_image, dtype=np.float32) / 255.0

        lower_base = semantic_palette_transfer(
            tactical_base, base_tactical_control, hunter_base, base_hunter_control)
        marking_pixels = hunter_base[control_class(base_hunter_control) == 2, :3]
        graphite_pixels = hunter_base[control_class(base_hunter_control) == 0, :3]
        marking = np.median(marking_pixels, axis=0) if len(marking_pixels) else np.array([190, 205, 170])
        graphite = np.median(graphite_pixels, axis=0) if len(graphite_pixels) else np.array([18, 25, 27])
        primary_blend = (glute * .78)[..., None]
        lower_base[..., :3] = np.clip(
            lower_base[..., :3] * (1.0 - primary_blend) + graphite * primary_blend,
            0, 255).astype(np.uint8)
        flex_blend = (flex * .90)[..., None]
        lower_base[..., :3] = np.clip(
            lower_base[..., :3] * (1.0 - flex_blend) + graphite * flex_blend,
            0, 255).astype(np.uint8)
        blend = (mask * .18)[..., None]
        lower_base[..., :3] = np.clip(
            lower_base[..., :3] * (1.0 - blend) + marking * blend, 0, 255).astype(np.uint8)

        control_mask = decal_mask(path_data["teams"][faction], tactical_control.shape[0])
        glute_control = np.asarray(region_mask(
            path_data["regions"]["back_glute"], tactical_control.shape[0]),
            dtype=np.uint8)
        flex_control = np.asarray(region_mask(
            path_data["regions"]["front_flex"], tactical_control.shape[0]),
            dtype=np.uint8)
        lower_control = tactical_control.copy()
        selected = (glute_control > 0) | (flex_control > 0)
        lower_control[..., 0][selected] = 0
        lower_control[..., 1][selected] = 0
        lower_control[..., 2][selected] = 0
        marking_control = (np.asarray(control_mask, dtype=np.float32) * .34).astype(np.uint8)
        lower_control[..., 1] = np.maximum(lower_control[..., 1], marking_control)
        lower_normal = composite_detail_normal(tactical_normal, mask_image)

        Image.fromarray(lower_base).save(
            TEAM / f"T_TacticalHunter_BaseColor_{faction}Paint.png")
        Image.fromarray(lower_control).save(
            TEAM / f"T_TacticalHunter_{faction}_ArmorControl.png")
        Image.fromarray(lower_normal).save(
            TEAM / f"T_TacticalHunter_{faction}_NormalGL.png")

    Image.fromarray(combined_emissive).save(TEAM / "T_TacticalHunter_Emissive.png")
    print("[KiteDonorMaterials] authored Hunter-family Tactical UV maps in", TEAM)


if __name__ == "__main__":
    main()
