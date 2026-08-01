#!/usr/bin/env python3
"""Build Unity-ready PBR maps from a neutral, front-facing material capture."""

from __future__ import annotations

import argparse
from pathlib import Path

import numpy as np
from PIL import Image, ImageEnhance, ImageFilter


def as_float(image: Image.Image) -> np.ndarray:
    return np.asarray(image, dtype=np.float32) / 255.0


def save_gray(values: np.ndarray, path: Path) -> None:
    pixels = np.clip(values * 255.0 + 0.5, 0, 255).astype(np.uint8)
    Image.fromarray(pixels, "L").save(path, optimize=True)


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("source", type=Path)
    parser.add_argument("output_dir", type=Path)
    parser.add_argument("--name", required=True)
    parser.add_argument("--size", type=int, default=2048)
    args = parser.parse_args()

    args.output_dir.mkdir(parents=True, exist_ok=True)
    source = Image.open(args.source).convert("RGB")
    source = source.resize((args.size, args.size), Image.Resampling.LANCZOS)

    # Albedo remains deliberately restrained. A little local contrast preserves panel
    # identity without turning the source capture's seam shading into baked lighting.
    albedo = ImageEnhance.Color(source).enhance(0.88)
    albedo = ImageEnhance.Contrast(albedo).enhance(0.92)
    albedo = ImageEnhance.Brightness(albedo).enhance(1.14)
    albedo_path = args.output_dir / f"{args.name}_albedo.png"
    albedo.save(albedo_path, optimize=True)

    rgb = as_float(albedo)
    luminance = rgb[..., 0] * 0.2126 + rgb[..., 1] * 0.7152 + rgb[..., 2] * 0.0722
    gray_image = Image.fromarray(np.clip(luminance * 255.0, 0, 255).astype(np.uint8), "L")
    local = as_float(gray_image.filter(ImageFilter.GaussianBlur(radius=22)))
    micro = as_float(gray_image.filter(ImageFilter.GaussianBlur(radius=1.15)))

    # Dark values relative to the local plate tone are seams, fasteners, and chips.
    cavity = np.clip((local - micro) * 5.5, 0.0, 1.0)
    raised = np.clip((micro - local) * 2.0, 0.0, 1.0)
    height = np.clip(0.62 - cavity * 0.52 + raised * 0.10, 0.04, 0.82)
    save_gray(height, args.output_dir / f"{args.name}_height.png")

    # Tangent-space OpenGL normal map. Macro panel relief stays subtle; seams carry
    # enough slope to catch grazing highlights without looking stamped or inflated.
    dy, dx = np.gradient(height)
    strength = 7.0
    nx = -dx * strength
    ny = dy * strength
    nz = np.ones_like(height)
    inv_length = 1.0 / np.sqrt(nx * nx + ny * ny + nz * nz)
    normal = np.stack(
        ((nx * inv_length + 1.0) * 0.5,
         (ny * inv_length + 1.0) * 0.5,
         (nz * inv_length + 1.0) * 0.5),
        axis=-1,
    )
    Image.fromarray(np.clip(normal * 255.0 + 0.5, 0, 255).astype(np.uint8), "RGB").save(
        args.output_dir / f"{args.name}_normal.png", optimize=True
    )

    # URP-compatible packed mask: R metallic, G ambient occlusion, B detail mask,
    # A smoothness. Painted coating is mostly dielectric; only damaged edges expose
    # metal. Panel-to-panel smoothness variation is broad and intentionally quiet.
    chroma = np.max(rgb, axis=-1) - np.min(rgb, axis=-1)
    exposed = np.clip(cavity * 1.35 + (0.12 - chroma) * 1.8, 0.0, 1.0)
    metallic = np.clip(0.06 + exposed * 0.66, 0.04, 0.78)
    ao = np.clip(1.0 - cavity * 0.72, 0.24, 1.0)
    smooth_local = as_float(gray_image.filter(ImageFilter.GaussianBlur(radius=55)))
    smoothness = np.clip(0.40 + (smooth_local - np.mean(smooth_local)) * 0.75, 0.28, 0.58)
    smoothness *= 1.0 - cavity * 0.24
    detail_mask = np.clip(0.82 - cavity * 0.52, 0.12, 0.86)
    mask = np.stack((metallic, ao, detail_mask, smoothness), axis=-1)
    Image.fromarray(np.clip(mask * 255.0 + 0.5, 0, 255).astype(np.uint8), "RGBA").save(
        args.output_dir / f"{args.name}_mask.png", optimize=True
    )

    # Roughness is exported independently for DCC inspection and future shader work.
    save_gray(1.0 - smoothness, args.output_dir / f"{args.name}_roughness.png")

    # Seamless, isotropic orange-peel detail. The periodic FFT construction guarantees
    # matching borders, while the high-frequency band prevents a readable directional
    # or diamond pattern when tiled at paint-detail scale.
    micro_size = 512
    seed = sum((index + 1) * byte for index, byte in enumerate(args.name.encode("utf-8")))
    rng = np.random.default_rng(seed)
    white = rng.normal(size=(micro_size, micro_size))
    fy = np.fft.fftfreq(micro_size)[:, None]
    fx = np.fft.fftfreq(micro_size)[None, :]
    radius = np.sqrt(fx * fx + fy * fy)
    band = np.exp(-((radius / 0.24) ** 4)) - np.exp(-((radius / 0.035) ** 4))
    micro_height = np.fft.ifft2(np.fft.fft2(white) * band).real
    micro_height -= micro_height.mean()
    micro_height /= max(micro_height.std(), 1e-6)
    micro_height = np.clip(0.5 + micro_height * 0.075, 0.2, 0.8)
    mdx = (np.roll(micro_height, -1, axis=1) - np.roll(micro_height, 1, axis=1)) * 0.5
    mdy = (np.roll(micro_height, -1, axis=0) - np.roll(micro_height, 1, axis=0)) * 0.5
    mnx = -mdx * 1.7
    mny = mdy * 1.7
    mnz = np.ones_like(micro_height)
    minv = 1.0 / np.sqrt(mnx * mnx + mny * mny + mnz * mnz)
    micro_normal = np.stack(
        ((mnx * minv + 1.0) * 0.5,
         (mny * minv + 1.0) * 0.5,
         (mnz * minv + 1.0) * 0.5),
        axis=-1,
    )
    Image.fromarray(
        np.clip(micro_normal * 255.0 + 0.5, 0, 255).astype(np.uint8), "RGB"
    ).save(args.output_dir / f"{args.name}_micro_normal.png", optimize=True)


if __name__ == "__main__":
    main()
