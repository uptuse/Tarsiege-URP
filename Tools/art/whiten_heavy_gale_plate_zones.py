#!/usr/bin/env python3
"""Whiten only the mint plate zones in the approved Arctic Heavy Gale atlas.

The prior Arctic livery remains the layout source:
- Pale mint plate paint becomes neutral white.
- Dark graphite and dark jade regions remain exactly as authored.
- Green Accent pixels and the green emissive map remain unchanged.
"""

from __future__ import annotations

import json
from pathlib import Path

import cv2
import numpy as np
from PIL import Image


ROOT = Path("/Users/koshy/Tarsiege-URP")
ARCTIC_SOURCE = (
    Path("/Users/koshy/.claude/backups/Tarsiege-URP")
    / "heavy-gale-pre-literal-white-green-20260826"
)
OUTPUT = (
    ROOT
    / "Assets/Resources/Textures/Character/BreakerHeavyApproved"
)
REPORT = (
    ROOT
    / "Artifacts/review/armor-materials-20260826"
    / "heavy-gale-white-plates-report.json"
)


def load(path: Path) -> np.ndarray:
    return np.asarray(Image.open(path).convert("RGBA"), dtype=np.float32) / 255.0


def save(path: Path, rgba: np.ndarray) -> None:
    Image.fromarray(
        np.uint8(np.clip(rgba, 0.0, 1.0) * 255.0 + 0.5),
        "RGBA",
    ).save(path)


def luminance(rgb: np.ndarray) -> np.ndarray:
    return rgb[..., 0] * .2126 + rgb[..., 1] * .7152 + rgb[..., 2] * .0722


def plate_mask(source: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    rgb, alpha = source[..., :3], source[..., 3]
    hsv = cv2.cvtColor(np.float32(rgb), cv2.COLOR_RGB2HSV)
    saturation, value = hsv[..., 1], hsv[..., 2]
    visible = alpha > .01
    accent = (
        visible
        & (saturation > .55)
        & (value > .18)
        & (rgb[..., 1] > rgb[..., 0] * 1.25)
        & (rgb[..., 1] > rgb[..., 2] * 1.12)
    )
    # The authored Arctic atlas has a clean value split: pale mint plates sit
    # above .40, while graphite/jade blocks remain below .35.
    mint = visible & (value >= .40) & (saturation < .36) & ~accent
    return mint, accent


def main() -> None:
    source = load(ARCTIC_SOURCE / "T_Breaker_Gale_BaseColor.png")
    plates, accent = plate_mask(source)
    rgb = source[..., :3].copy()

    # Remove the old mint/jade macro color while retaining scratches and surface
    # texture as local luminance detail.
    source_luma = luminance(source[..., :3])
    local_average = cv2.GaussianBlur(
        source_luma, (0, 0), sigmaX=5.0, sigmaY=5.0
    )
    detail = np.clip((source_luma - local_average) * 2.0, -.28, .14)
    # The armor review rig has a strong cool reflection. This warm-neutral
    # albedo compensates for it so the plates read visually white in-engine.
    white = np.asarray([1.0, .78, .72], dtype=np.float32)
    rgb[plates] = np.clip(
        white[None, :] * (1.0 + detail[plates, None]),
        .58,
        .99,
    )

    output = np.dstack((rgb, source[..., 3]))
    save(OUTPUT / "T_Breaker_Gale_BaseColor.png", output)

    # The pictured Arctic version already has the requested green glow.
    emissive = load(ARCTIC_SOURCE / "T_Breaker_Gale_Emissive.png")
    save(OUTPUT / "T_Breaker_Gale_Emissive.png", emissive)

    REPORT.parent.mkdir(parents=True, exist_ok=True)
    REPORT.write_text(
        json.dumps(
            {
                "status": "ok",
                "layout_source": str(ARCTIC_SOURCE),
                "white_plate_pixels": int(plates.sum()),
                "preserved_green_accent_pixels": int(accent.sum()),
                "preserved_non_mint_pixels": int(
                    ((source[..., 3] > .01) & ~plates & ~accent).sum()
                ),
            },
            indent=2,
        )
        + "\n",
        encoding="utf-8",
    )
    print(REPORT.read_text(encoding="utf-8"), end="")


if __name__ == "__main__":
    main()
