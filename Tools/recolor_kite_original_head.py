"""Recolor the approved Kite original helmet atlases to the reference palette.

The operation preserves each atlas' authored lighting, wear, and transparent/
black padding while replacing the strong legacy faction hue with a controlled
sage/graphite Gale palette and a warm graphite/ember Forge translation.
Original PNGs are copied to the review artifact folder before first mutation.
"""

from __future__ import annotations

import json
import shutil
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter


ROOT = Path(__file__).resolve().parents[1]
TEXTURE_ROOT = ROOT / "Assets/Resources/Textures/Character/KiteLightApproved"
ARTIFACT_ROOT = ROOT / "Artifacts/reviews/light-original-head-reference-palette"
BACKUP_ROOT = ARTIFACT_ROOT / "source-textures"
AUDIT_PATH = ARTIFACT_ROOT / "TEXTURE_AUDIT.json"
CENTER_PLATE_UV = (
    ROOT
    / "Tools/blender/generated/light-from-medium/kite_crown_center_plate_uv.json"
)


PALETTES = {
    "Gale": {
        "Crown": (105, 119, 110),
        "Face": (77, 91, 84),
        "Lower": (55, 63, 60),
        "Snout": (45, 51, 49),
        "Temple": (37, 42, 47),
        "Visor": (31, 37, 40),
    },
    "Forge": {
        "Crown": (87, 80, 71),
        "Face": (79, 66, 55),
        "Lower": (56, 48, 43),
        "Snout": (43, 38, 35),
        "Temple": (34, 34, 36),
        "Visor": (39, 36, 34),
    },
}

CENTER_PLATE = {
    "Gale": (45, 53, 53),
    "Forge": (45, 40, 37),
}


def recolor(source: Image.Image, target_rgb: tuple[int, int, int], visor: bool) -> Image.Image:
    original_mode = source.mode
    rgba = np.asarray(source.convert("RGBA"), dtype=np.float32) / 255.0
    rgb = rgba[..., :3]
    alpha = rgba[..., 3:4]
    luminance = (
        rgb[..., 0] * 0.2126
        + rgb[..., 1] * 0.7152
        + rgb[..., 2] * 0.0722
    )
    mask = (rgb.max(axis=2) > 0.018) & (alpha[..., 0] > 0.01)
    valid = luminance[mask]
    median = float(np.percentile(valid, 52.0)) if valid.size else 0.25
    target = np.asarray(target_rgb, dtype=np.float32) / 255.0

    # Preserve authored value structure. Visors retain a stronger highlight
    # range; opaque armor stays restrained and reads as coated metal/ceramic.
    factor = np.clip(luminance / max(median, 0.025), 0.28, 1.78 if visor else 1.58)
    colored = target[None, None, :] * factor[..., None]
    neutral_detail = (rgb - luminance[..., None]) * (0.025 if visor else 0.07)
    colored = np.clip(colored + neutral_detail, 0.0, 1.0)

    output = rgba.copy()
    output[..., :3][mask] = colored[mask]
    output[..., :3][~mask] = rgb[~mask]
    output[..., 3:4] = alpha
    image = Image.fromarray(np.round(output * 255.0).astype(np.uint8), mode="RGBA")
    return image.convert(original_mode) if original_mode != "RGBA" else image


def center_plate_mask(size: tuple[int, int]) -> Image.Image:
    payload = json.loads(CENTER_PLATE_UV.read_text())
    width, height = size
    mask = Image.new("L", size, 0)
    draw = ImageDraw.Draw(mask)
    for triangle in payload["triangles"]:
        points = [
            (u * (width - 1), (1.0 - v) * (height - 1))
            for u, v in triangle
        ]
        draw.polygon(points, fill=255)
    # Close sub-pixel raster gaps along shared UV edges without changing the
    # authored plate silhouette.
    return mask.filter(ImageFilter.MaxFilter(3))


def apply_center_plate(
    source: Image.Image,
    base: Image.Image,
    target_rgb: tuple[int, int, int],
) -> Image.Image:
    plate = recolor(source, target_rgb, False).convert("RGBA")
    result = base.convert("RGBA")
    result.paste(plate, (0, 0), center_plate_mask(result.size))
    return result.convert(base.mode)


def main() -> None:
    BACKUP_ROOT.mkdir(parents=True, exist_ok=True)
    records = []
    for faction, roles in PALETTES.items():
        for role, target in roles.items():
            name = f"T_Kite_Light_{faction}_Helmet_{role}_BaseColor.png"
            path = TEXTURE_ROOT / name
            if not path.exists():
                raise FileNotFoundError(path)
            backup = BACKUP_ROOT / name
            if not backup.exists():
                shutil.copy2(path, backup)

            source = Image.open(backup)
            result = recolor(source, target, role == "Visor")
            if role == "Crown":
                result = apply_center_plate(
                    source, result, CENTER_PLATE[faction]
                )
            result.save(path, optimize=True)

            data = np.asarray(result.convert("RGB"), dtype=np.float32)
            mask = data.max(axis=2) > 5
            mean = data[mask].mean(axis=0) if mask.any() else np.zeros(3)
            records.append(
                {
                    "texture": str(path.relative_to(ROOT)),
                    "backup": str(backup.relative_to(ROOT)),
                    "target_rgb": list(target),
                    "center_plate_rgb": (
                        list(CENTER_PLATE[faction]) if role == "Crown" else None
                    ),
                    "output_nonblack_mean_rgb": [round(float(value), 2) for value in mean],
                }
            )

    AUDIT_PATH.parent.mkdir(parents=True, exist_ok=True)
    AUDIT_PATH.write_text(json.dumps({"textures": records}, indent=2) + "\n")
    print(json.dumps({"recolored": len(records), "audit": str(AUDIT_PATH)}))


if __name__ == "__main__":
    main()
