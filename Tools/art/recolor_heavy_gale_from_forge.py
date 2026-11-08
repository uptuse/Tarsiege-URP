#!/usr/bin/env python3
"""Build Heavy Gale as a literal white/green counterpart to Heavy Forge.

The Forge base-color atlas is the immutable layout source:
- neutral charcoal/black paint becomes neutral white paint;
- orange paint and edge accents become vivid Gale green;
- authored high-frequency wear is retained without preserving the old dark
  macro color blocking.

The Forge emissive atlas is copied geometrically and retinted green, so both
Heavy factions use precisely the same highlight placement.
"""

from __future__ import annotations

import json
from pathlib import Path

import cv2
import numpy as np
from PIL import Image


ROOT = Path("/Users/koshy/Tarsiege-URP")
TEXTURES = (
    ROOT
    / "Assets/Resources/Textures/Character/BreakerHeavyApproved"
)
FORGE_BASE = TEXTURES / "T_Breaker_Forge_BaseColor.png"
FORGE_EMISSIVE = TEXTURES / "T_Breaker_Forge_Emissive.png"
GALE_BASE = TEXTURES / "T_Breaker_Gale_BaseColor.png"
GALE_EMISSIVE = TEXTURES / "T_Breaker_Gale_Emissive.png"
REPORT = (
    ROOT
    / "Artifacts/review/armor-materials-20260826"
    / "heavy-gale-literal-recolor-report.json"
)


def load(path: Path) -> np.ndarray:
    return np.asarray(Image.open(path).convert("RGBA"), dtype=np.float32) / 255.0


def save(path: Path, rgba: np.ndarray) -> None:
    Image.fromarray(
        np.uint8(np.clip(rgba, 0.0, 1.0) * 255.0 + 0.5),
        "RGBA",
    ).save(path)


def orange_mask(rgb: np.ndarray, alpha: np.ndarray) -> np.ndarray:
    hsv = cv2.cvtColor(np.float32(rgb), cv2.COLOR_RGB2HSV)
    hue, saturation = hsv[..., 0], hsv[..., 1]
    red, green, blue = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    return (
        (alpha > .01)
        & (hue <= 55.0)
        & (saturation >= .30)
        & (rgb.max(axis=-1) >= .16)
        & (red >= green * 1.15)
        & (red >= blue * 1.25)
    )


def white_green_base(source: np.ndarray) -> tuple[np.ndarray, int, int]:
    rgb, alpha = source[..., :3], source[..., 3]
    visible = alpha > .01
    orange = orange_mask(rgb, alpha)
    neutral = visible & ~orange

    # Strip the old charcoal macro-blocking while retaining scratches, pores,
    # and edge wear as local luminance variation.
    luma = rgb[..., 0] * .2126 + rgb[..., 1] * .7152 + rgb[..., 2] * .0722
    local_average = cv2.GaussianBlur(luma, (0, 0), sigmaX=5.0, sigmaY=5.0)
    detail = np.clip((luma - local_average) * 2.35, -.30, .18)
    white = np.asarray([.90, .91, .88], dtype=np.float32)

    output = np.zeros_like(rgb)
    output[neutral] = np.clip(
        white[None, :] * (1.0 + detail[neutral, None]),
        .52,
        .98,
    )

    # Preserve the authored orange intensity hierarchy but substitute a single
    # vivid green hue.
    if orange.any():
        value = rgb.max(axis=-1)
        reference = max(.01, float(np.percentile(value[orange], 96)))
        intensity = np.clip(value / reference, .42, 1.12)
        green = np.asarray([.035, .96, .29], dtype=np.float32)
        output[orange] = np.clip(
            green[None, :] * intensity[orange, None],
            0.0,
            1.0,
        )

    output[~visible] = 0.0
    return np.dstack((output, alpha)), int(neutral.sum()), int(orange.sum())


def green_emissive(source: np.ndarray) -> tuple[np.ndarray, int]:
    rgb, alpha = source[..., :3], source[..., 3]
    intensity = rgb.max(axis=-1)
    lit = intensity > .003
    output = np.zeros_like(rgb)
    if lit.any():
        reference = max(.01, float(np.percentile(intensity[lit], 96)))
        scale = np.clip(intensity / reference, 0.0, 1.35)
        green = np.asarray([.035, 1.0, .30], dtype=np.float32)
        output[lit] = np.clip(
            green[None, :] * scale[lit, None],
            0.0,
            1.0,
        )
    return np.dstack((output, alpha)), int(lit.sum())


def main() -> None:
    base, white_pixels, green_pixels = white_green_base(load(FORGE_BASE))
    emissive, emissive_pixels = green_emissive(load(FORGE_EMISSIVE))
    save(GALE_BASE, base)
    save(GALE_EMISSIVE, emissive)

    REPORT.parent.mkdir(parents=True, exist_ok=True)
    REPORT.write_text(
        json.dumps(
            {
                "status": "ok",
                "layout_source": str(FORGE_BASE),
                "white_pixels": white_pixels,
                "green_pixels": green_pixels,
                "green_emissive_pixels": emissive_pixels,
                "outputs": [str(GALE_BASE), str(GALE_EMISSIVE)],
            },
            indent=2,
        )
        + "\n",
        encoding="utf-8",
    )
    print(REPORT.read_text(encoding="utf-8"), end="")


if __name__ == "__main__":
    main()
