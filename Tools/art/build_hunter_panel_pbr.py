#!/usr/bin/env python3
"""Derive stable PBR support maps from the authored Hunter panel albedos.

The Gale and Forge base-color atlases are intentional art, not noise fields. This
tool interprets their engraved rails as shallow relief and preserves the rest as a
calm ceramic plane. It never invents spatial patterns, so the normal, metallic,
smoothness, and occlusion maps remain registered to the approved line artwork.
"""

import os

import cv2
import numpy as np
from PIL import Image


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ROOT = os.path.join(
    REPO, "Assets", "Resources", "Textures", "Character", "TeamArmor")


def build(team):
    stem = "T_Hunter_Panels_%s" % team
    base_path = os.path.join(ROOT, stem + "_BaseColor.png")
    rgb = np.asarray(Image.open(base_path).convert("RGB"), dtype=np.float32)
    luminance = (rgb[:, :, 0] * .2126 + rgb[:, :, 1] * .7152 +
                 rgb[:, :, 2] * .0722) / 255.0

    # Engraved rails carry high local contrast; broad albedo value changes do not
    # become false geometry. Two radii retain both hairline marks and wider insets.
    local_small = luminance - cv2.GaussianBlur(luminance, (0, 0), 1.15)
    local_large = luminance - cv2.GaussianBlur(luminance, (0, 0), 3.10)
    height = np.clip(local_small * .90 + local_large * .34, -.12, .12)
    height = cv2.GaussianBlur(height, (0, 0), .52)

    dx = cv2.Sobel(height, cv2.CV_32F, 1, 0, ksize=3) * 2.20
    dy = cv2.Sobel(height, cv2.CV_32F, 0, 1, ksize=3) * 2.20
    normal = np.dstack((-dx, -dy, np.ones_like(dx)))
    normal /= np.maximum(np.linalg.norm(normal, axis=2, keepdims=True), 1e-6)
    normal_rgb = np.uint8(np.clip((normal + 1.0) * 127.5, 0, 255))

    relief = np.clip(np.abs(local_small) * 8.0 + np.abs(local_large) * 2.0,
                     0.0, 1.0)
    metallic = np.uint8((.08 + relief * .24) * 255.0)
    smoothness = np.uint8((.38 + relief * .20) * 255.0)
    packed = np.zeros((*relief.shape, 4), dtype=np.uint8)
    packed[:, :, 0] = metallic
    packed[:, :, 1] = 255
    packed[:, :, 2] = 255
    packed[:, :, 3] = smoothness
    occlusion = np.uint8((1.0 - relief * .18) * 255.0)

    outputs = {
        stem + "_NormalGL.png": normal_rgb,
        stem + "_MetallicSmoothness.png": packed,
        stem + "_Occlusion.png": occlusion,
    }
    for filename, pixels in outputs.items():
        mode = "RGBA" if pixels.ndim == 3 and pixels.shape[2] == 4 else (
            "RGB" if pixels.ndim == 3 else "L")
        path = os.path.join(ROOT, filename)
        Image.fromarray(pixels, mode).save(path)
        print("wrote", path)


def main():
    for team in ("Gale", "Forge"):
        build(team)


if __name__ == "__main__":
    main()
