#!/usr/bin/env python3
"""Stage D -- texture synthesis.

Takes the Stage C bakes (AO + curvature per material category) plus the
ambientCG tiling library already in the repo, and emits the four maps the Unity
forge binds:

    {slug}_{cat}_basecolor.png   sRGB
    {slug}_{cat}_normal.png      OpenGL / Y+ (matches build_base_pbr.py and FaxLab3D)
    {slug}_{cat}_mask.png        LINEAR, R=metallic G=AO B=detail A=smoothness
    {slug}_{cat}_emissive.png    sRGB, Glow category only

The packing is not a choice -- it is the project's existing contract. Tools/
build_base_pbr.py states it, UrpMaterialCompat.cs consumes it, and the one mask
texture binds to BOTH _MetallicGlossMap and _OcclusionMap because URP reads
metallic from R, smoothness from A and occlusion from G.

Layering, each masked by a real baked map rather than noise:

    primer -> paint -> edge wear (curvature high) -> cavity grime (AO low)
           -> tiling detail (ambientCG, high frequency)

Authored for the shipping grade: ACES + contrast +2 + saturation -6 + white
balance +9, bloom threshold 1.2 (Assets/Settings/TarsiegeVolumeProfile.asset).
That is why no base colour here is pure -- white paint sits at 0.93/0.95/0.98 and
metals in the 0.32-0.46 band, exactly as the existing spinfusor materials do.
"""

from __future__ import annotations

import argparse
import json
import os

import numpy as np
from PIL import Image

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ACG = os.path.join(REPO, "Assets", "ThirdParty", "Textures", "Weapons", "ambientcg")

# Ranges lifted from Tools/build_base_pbr.py so generated maps sit in the same
# band as everything else the project ships.
METAL_RANGE = (0.04, 0.78)
AO_RANGE = (0.24, 1.0)
SMOOTH_RANGE = (0.28, 0.58)
DETAIL_RANGE = (0.12, 0.86)

# Tiling mix is deliberately LOW. Smart UV project gives islands of very
# different scale, so a fixed tiling repeat lands at a different apparent size on
# every island and reads as blotching rather than as surface. Until the unwrap is
# scale-normalised, the tiling set contributes fine variation only and the
# category's authored colour does the work.
#
# category -> (base colour linear, metallic, smoothness, tiling set, tiling mix)
CATEGORIES = {
    "Paint":     ((0.93, 0.95, 0.98), 0.06, 0.50, "PaintedMetal016", 0.10),
    "Secondary": ((0.055, 0.075, 0.105), 0.24, 0.42, "Metal049A", 0.12),
    "Accent":    ((0.67, 0.52, 0.19), 0.82, 0.61, "Metal031", 0.12),
    "Metal":     ((0.36, 0.41, 0.46), 1.00, 0.64, "Metal031", 0.16),
    "Polymer":   ((0.030, 0.036, 0.044), 0.00, 0.28, "Plastic006", 0.12),
    "Glass":     ((0.05, 0.55, 0.72), 0.05, 0.88, "Metal056B", 0.10),
    "Glow":      ((0.02, 0.02, 0.02), 0.00, 0.40, "Metal056B", 0.10),
    "DiscPaint": ((0.88, 0.90, 0.94), 0.10, 0.54, "PaintedMetal016", 0.10),
    "DiscMetal": ((0.42, 0.46, 0.50), 1.00, 0.68, "Metal031", 0.16),
    "DiscGlow":  ((0.02, 0.02, 0.02), 0.00, 0.40, "Metal056B", 0.10),
}

# What shows through when the paint wears off an edge.
WORN_METAL = (0.46, 0.47, 0.49)
GRIME = (0.055, 0.050, 0.044)
EMISSIVE = {"Glow": (0.16, 0.62, 0.95), "DiscGlow": (0.30, 0.72, 1.0)}


def _load(path: str, size: int, mode: str = "RGB") -> np.ndarray:
    img = Image.open(path).convert(mode).resize((size, size), Image.LANCZOS)
    return np.asarray(img).astype(np.float32) / 255.0


def _tile(path: str, size: int, repeat: int, mode: str = "RGB") -> np.ndarray:
    src = Image.open(path).convert(mode)
    step = max(8, size // repeat)
    src = src.resize((step, step), Image.LANCZOS)
    out = Image.new(mode, (size, size))
    for y in range(0, size, step):
        for x in range(0, size, step):
            out.paste(src, (x, y))
    return np.asarray(out).astype(np.float32) / 255.0


def _acg(set_name: str, kind: str) -> str | None:
    p = os.path.join(ACG, set_name, f"{set_name}_2K-JPG_{kind}.jpg")
    return p if os.path.exists(p) else None


def _save(arr: np.ndarray, path: str) -> None:
    os.makedirs(os.path.dirname(path), exist_ok=True)
    mode = "RGBA" if arr.ndim == 3 and arr.shape[2] == 4 else "RGB"
    Image.fromarray((np.clip(arr, 0.0, 1.0) * 255.0 + 0.5).astype(np.uint8),
                    mode).save(path, optimize=True)


def _remap(x: np.ndarray, lo: float, hi: float) -> np.ndarray:
    return lo + np.clip(x, 0.0, 1.0) * (hi - lo)


def synth(cat: str, bake_dir: str, out_dir: str, slug: str, size: int,
          repeat: int) -> list[str]:
    if cat not in CATEGORIES:
        return []
    base_rgb, metal, smooth, acg_set, mix = CATEGORIES[cat]

    ao_p = os.path.join(bake_dir, f"{cat}_ao.png")
    cv_p = os.path.join(bake_dir, f"{cat}_curv.png")
    ao = _load(ao_p, size, "L") if os.path.exists(ao_p) else np.ones((size, size), np.float32)
    cv = _load(cv_p, size, "L") if os.path.exists(cv_p) else np.full((size, size), 0.5, np.float32)
    if ao.ndim == 3:
        ao = ao[..., 0]
    if cv.ndim == 3:
        cv = cv[..., 0]

    # Convex edges only. Pointiness is centred on 0.5, so anything above it is a
    # ridge -- which is exactly where paint rubs through in the real world.
    wear = np.clip((cv - 0.58) / 0.26, 0.0, 1.0) ** 1.6
    grime = np.clip((0.62 - ao) / 0.50, 0.0, 1.0) ** 1.5

    col_p = _acg(acg_set, "Color")
    tint = _tile(col_p, size, repeat) if col_p else np.full((size, size, 3), 0.5, np.float32)
    tint_l = tint.mean(axis=2, keepdims=True)

    base = np.zeros((size, size, 3), np.float32) + np.array(base_rgb, np.float32)
    # high-frequency surface variation from the tiling set, luminance-only so it
    # does not fight the category's authored hue
    base = base * (1.0 - mix) + base * (tint_l / max(tint_l.mean(), 1e-4)) * mix
    base = base * (1.0 - wear[..., None]) + np.array(WORN_METAL, np.float32) * wear[..., None]
    base = base * (1.0 - grime[..., None] * 0.34) + np.array(GRIME, np.float32) * (grime[..., None] * 0.34)
    base *= _remap(ao, 0.88, 1.0)[..., None]

    written = []
    bc = os.path.join(out_dir, f"{slug}_{cat}_basecolor.png")
    _save(base, bc)
    written.append(bc)

    nrm_p = _acg(acg_set, "NormalGL")
    nrm = (_tile(nrm_p, size, repeat) if nrm_p
           else np.dstack([np.full((size, size), 0.5, np.float32),
                           np.full((size, size), 0.5, np.float32),
                           np.ones((size, size), np.float32)]))
    np_path = os.path.join(out_dir, f"{slug}_{cat}_normal.png")
    _save(nrm, np_path)
    written.append(np_path)

    rough_p = _acg(acg_set, "Roughness")
    rough = _load(rough_p, size, "L") if rough_p else np.full((size, size), 0.5, np.float32)
    if rough.ndim == 3:
        rough = rough[..., 0]

    m_metal = np.full((size, size), metal, np.float32)
    m_metal = np.maximum(m_metal, wear * 0.86)              # exposed metal at edges
    m_metal *= 1.0 - grime * 0.30                            # grime is dielectric
    m_smooth = np.full((size, size), smooth, np.float32) * (1.0 - rough * 0.34)
    m_smooth = m_smooth * (1.0 - grime * 0.45) + wear * 0.10
    m_detail = _remap(tint_l[..., 0], DETAIL_RANGE[0], DETAIL_RANGE[1])

    mask = np.dstack([
        np.clip(m_metal, *METAL_RANGE),
        np.clip(_remap(ao, *AO_RANGE), *AO_RANGE),
        m_detail,
        np.clip(m_smooth, *SMOOTH_RANGE),
    ])
    mk = os.path.join(out_dir, f"{slug}_{cat}_mask.png")
    _save(mask, mk)
    written.append(mk)

    if cat in EMISSIVE:
        glow = np.zeros((size, size, 3), np.float32) + np.array(EMISSIVE[cat], np.float32)
        glow *= _remap(ao, 0.55, 1.0)[..., None]
        em = os.path.join(out_dir, f"{slug}_{cat}_emissive.png")
        _save(glow, em)
        written.append(em)
    return written


def main() -> None:
    ap = argparse.ArgumentParser(prog="texture-synth")
    ap.add_argument("--model", required=True, help="build dir, e.g. .../spinfusor_b")
    ap.add_argument("--size", type=int, default=1024)
    ap.add_argument("--repeat", type=int, default=4)
    args = ap.parse_args()

    manifest = os.path.join(args.model, "manifest.json")
    with open(manifest) as fh:
        doc = json.load(fh)
    slug = doc["variant"]
    bake_dir = os.path.join(args.model, "bake")
    out_dir = os.path.join(args.model, "textures")

    cats = sorted({c for c in doc.get("categories", {})})
    total = []
    for cat in cats:
        got = synth(cat, bake_dir, out_dir, slug, args.size, args.repeat)
        total += got
        print(f"[tex] {cat:<10} {len(got)} maps")

    doc["textures"] = sorted(os.path.basename(p) for p in total)
    doc["texture_dir"] = out_dir
    with open(manifest, "w") as fh:
        json.dump(doc, fh, indent=2)
    print(f"[tex] {len(total)} maps -> {out_dir}")


if __name__ == "__main__":
    main()
