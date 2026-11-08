#!/usr/bin/env python3
"""Rebuild the Light-from-Medium 4K PBR baseline from its real sculpt UVs.

The body and armor retain the official Tactical texture contract. Only the
sculpted lower head is rebased: Medium mouth/grille information is removed,
surface statistics are matched to the Medium/Heavy dark composite pathway,
and emissive pixels are constrained to the new physical eye slit.
"""

import json
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter


ROOT = Path(__file__).resolve().parents[2]
TEAM = ROOT / "Assets/Resources/Textures/Character/TeamArmor"
VENDOR = ROOT / "Assets/FaxLab3D/SciFiRobotCharactersPack/Textures"
OUT = TEAM / "LightFromMediumBaseline"
REGIONS = ROOT / "Artifacts/concepts/light-from-medium/head_uv_regions.json"
QA = ROOT / "Artifacts/concepts/light-from-medium/pbr-baseline"


def load(path):
    return np.asarray(Image.open(path).convert("RGBA")).copy()


def smoothstep(value):
    value = np.clip(value, 0.0, 1.0)
    return value * value * (3.0 - 2.0 * value)


def sculpt_masks(triangles, size):
    """Rasterize interpolated sculpt coordinates, never polygon labels."""
    head = np.zeros((size, size), dtype=np.float32)
    x_field = np.zeros_like(head)
    y_field = np.zeros_like(head)
    z_field = np.zeros_like(head)
    for triangle in triangles:
        uv = np.asarray(triangle["uv"], dtype=np.float32)
        xy = np.empty_like(uv)
        xy[:, 0] = uv[:, 0] * (size - 1)
        xy[:, 1] = (1.0 - uv[:, 1]) * (size - 1)
        co = np.asarray(triangle["co"], dtype=np.float32)
        minimum = np.maximum(np.floor(xy.min(axis=0)).astype(int), 0)
        maximum = np.minimum(np.ceil(xy.max(axis=0)).astype(int), size - 1)
        if np.any(maximum < minimum):
            continue
        x0, y0 = minimum
        x1, y1 = maximum
        grid_x, grid_y = np.meshgrid(
            np.arange(x0, x1 + 1, dtype=np.float32),
            np.arange(y0, y1 + 1, dtype=np.float32))
        ax, ay = xy[0]
        bx, by = xy[1]
        cx, cy = xy[2]
        denominator = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
        if abs(float(denominator)) < 1.0e-7:
            continue
        wa = ((by - cy) * (grid_x - cx) +
              (cx - bx) * (grid_y - cy)) / denominator
        wb = ((cy - ay) * (grid_x - cx) +
              (ax - cx) * (grid_y - cy)) / denominator
        wc = 1.0 - wa - wb
        inside = (wa >= -.001) & (wb >= -.001) & (wc >= -.001)
        if not inside.any():
            continue
        region = np.s_[y0:y1 + 1, x0:x1 + 1]
        interpolated = (wa[..., None] * co[0] +
                        wb[..., None] * co[1] +
                        wc[..., None] * co[2])
        head[region][inside] = 1.0
        x_field[region][inside] = interpolated[..., 0][inside]
        y_field[region][inside] = interpolated[..., 1][inside]
        z_field[region][inside] = interpolated[..., 2][inside]

    front = smoothstep((-y_field - 7.4) / 3.8) * head
    face_height = smoothstep((167.1 - z_field) / 1.15)
    chin_gate = smoothstep((z_field - 152.6) / 1.5)
    lower = front * face_height * chin_gate
    slit_center = 167.15 + .58 * np.power(
        np.minimum(1.0, np.abs(x_field) / 7.8), 1.7)
    slit = np.exp(-np.power((z_field - slit_center) / .34, 4.0))
    slit *= smoothstep((8.3 - np.abs(x_field)) / .75) * front
    slit *= head
    return lower, slit


def family_dark_color(*base_maps):
    samples = []
    for image in base_maps:
        rgb = image[::8, ::8, :3].astype(np.float32)
        luminance = rgb[..., 0] * .2126 + rgb[..., 1] * .7152 + rgb[..., 2] * .0722
        selected = rgb[(luminance > 12.0) & (luminance < 92.0)]
        if len(selected):
            samples.append(selected)
    return np.median(np.concatenate(samples, axis=0), axis=0)


def family_dark_pbr(base_maps, packed_maps):
    samples = []
    for base, packed in zip(base_maps, packed_maps):
        rgb = base[::8, ::8, :3].astype(np.float32)
        luminance = rgb[..., 0] * .2126 + rgb[..., 1] * .7152 + rgb[..., 2] * .0722
        selected = packed[::8, ::8, :3][(luminance > 12.0) & (luminance < 92.0)]
        if len(selected):
            samples.append(selected)
    return np.median(np.concatenate(samples, axis=0), axis=0)


def blend(target, replacement, mask):
    weight = (np.asarray(mask, dtype=np.float32) / 255.0)[..., None]
    target[..., :3] = np.clip(
        target[..., :3].astype(np.float32) * (1.0 - weight) +
        replacement.astype(np.float32) * weight, 0, 255).astype(np.uint8)


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    QA.mkdir(parents=True, exist_ok=True)
    region_data = json.loads(REGIONS.read_text())

    medium_base = load(TEAM / "T_Tactical_BaseColor_GalePaint.png")
    heavy_base = load(TEAM / "T_Exterminator_BaseColor_GalePaint.png")
    medium_pbr = load(VENDOR / "T_Tactical_RoughMetAO.png")
    heavy_pbr = load(VENDOR / "T_Exterminator_RoughMetAO.png")
    medium_normal = load(VENDOR / "T_Tactical_NormalGL.png")
    medium_emissive = load(VENDOR / "T_Tactical_Emissive.png")

    size = medium_base.shape[0]
    lower_array, slit_array = sculpt_masks(region_data["triangles"], size)
    lower = Image.fromarray(np.clip(lower_array * 255.0, 0, 255).astype(np.uint8))
    slit = Image.fromarray(np.clip(slit_array * 255.0, 0, 255).astype(np.uint8))
    lower = lower.filter(ImageFilter.GaussianBlur(2.2))
    slit = slit.filter(ImageFilter.GaussianBlur(1.2))
    lower.save(QA / "T_LFM_HeadLowerFace_Mask.png")
    slit.save(QA / "T_LFM_EyeSlit_Mask.png")

    dark_color = family_dark_color(medium_base, heavy_base)
    dark_pbr = family_dark_pbr(
        (medium_base, heavy_base), (medium_pbr, heavy_pbr))

    authored_base = medium_base.copy()
    low_frequency = np.asarray(
        Image.fromarray(medium_base).filter(ImageFilter.GaussianBlur(28.0)),
        dtype=np.float32)[..., :3]
    source = medium_base[..., :3].astype(np.float32)
    micro_detail = np.clip((source - low_frequency) * .22, -12.0, 12.0)
    neutral_face = np.clip(dark_color + micro_detail, 0, 255)
    blend(authored_base, neutral_face, lower)

    authored_pbr = medium_pbr.copy()
    pbr_blur = np.asarray(
        Image.fromarray(medium_pbr).filter(ImageFilter.GaussianBlur(24.0)),
        dtype=np.float32)[..., :3]
    pbr_target = pbr_blur * .18 + dark_pbr * .82
    blend(authored_pbr, pbr_target, lower)

    authored_normal = medium_normal.copy()
    normal_blur = np.asarray(
        Image.fromarray(medium_normal).filter(ImageFilter.GaussianBlur(20.0)),
        dtype=np.float32)[..., :3]
    flat = np.empty_like(normal_blur)
    flat[..., 0] = 128.0
    flat[..., 1] = 128.0
    flat[..., 2] = 255.0
    normal_target = flat * .88 + normal_blur * .12
    blend(authored_normal, normal_target, lower)

    authored_emissive = medium_emissive.copy()
    lower_weight = (np.asarray(lower, dtype=np.float32) / 255.0)[..., None]
    authored_emissive[..., :3] = np.clip(
        authored_emissive[..., :3].astype(np.float32) * (1.0 - lower_weight),
        0, 255).astype(np.uint8)
    slit_weight = (np.asarray(slit, dtype=np.float32) / 255.0)[..., None]
    authored_emissive[..., :3] = np.maximum(
        authored_emissive[..., :3],
        (slit_weight * 255.0).astype(np.uint8))

    outputs = {
        "T_LFM_HeadBaseline_BaseColor_Gale.png": authored_base,
        "T_LFM_HeadBaseline_RoughMetAO.png": authored_pbr,
        "T_LFM_HeadBaseline_NormalGL.png": authored_normal,
        "T_LFM_HeadBaseline_Emissive.png": authored_emissive,
    }
    for name, image in outputs.items():
        Image.fromarray(image).save(OUT / name)

    metadata = {
        "schema": "lfm-pbr-baseline-v1",
        "resolution": [size, size],
        "body_uv_contract": "Official Tactical UVMap preserved",
        "reference_maps": {
            "medium_base": str(TEAM / "T_Tactical_BaseColor_GalePaint.png"),
            "heavy_base": str(TEAM / "T_Exterminator_BaseColor_GalePaint.png"),
            "medium_pbr": str(VENDOR / "T_Tactical_RoughMetAO.png"),
            "heavy_pbr": str(VENDOR / "T_Exterminator_RoughMetAO.png"),
        },
        "family_dark_base_median": dark_color.tolist(),
        "family_dark_rough_metal_ao_median": dark_pbr.tolist(),
        "head_rebuild": {
            "lower_face": "Medium grille detail neutralized on sculpt-derived UV region",
            "normal": "Lower face rebased toward tangent-space flat while retaining 12% macro form",
            "emissive": "Original lower-head emission cleared; new slit derived from sculpt geometry",
        },
        "outputs": [str(OUT / name) for name in outputs],
    }
    (OUT / "T_LFM_Baseline_manifest.json").write_text(
        json.dumps(metadata, indent=2))
    print(json.dumps(metadata, indent=2))


if __name__ == "__main__":
    main()
