#!/usr/bin/env -S blender --background --python
"""Reduce Heavy Gale sleeve shimmer using a bone-derived UV mask.

Only triangles predominantly weighted to upper/lower arm bones are affected.
The packed metallic channel is preserved; smoothness in alpha is gently pulled
toward 0.24 so the sleeves read as a softer coated material beside the plates.
"""

from __future__ import annotations

import json
from pathlib import Path
import sys

import bpy

sys.path.append("/Users/koshy/Library/Python/3.13/lib/python/site-packages")
import numpy as np
from PIL import Image, ImageDraw, ImageFilter


ROOT = Path("/Users/koshy/Tarsiege-URP")
FBX = ROOT / "Assets/Meshes/Character/Approved/Heavy/SK_Breaker_Heavy_v1.fbx"
PACKED = (
    ROOT
    / "Assets/Resources/Textures/Character/BreakerHeavyApproved"
    / "T_Breaker_Gale_MetallicSmoothness.png"
)
ARTIFACTS = (
    ROOT
    / "Artifacts/review/armor-materials-20260826"
    / "heavy-gale-matte-sleeves"
)
MASK_OUTPUT = ARTIFACTS / "T_Breaker_Gale_SleeveMask.png"
REPORT_OUTPUT = ARTIFACTS / "report.json"

SMOOTHNESS_FLOOR = .24
SMOOTHNESS_RETAIN = .65
MIN_ARM_WEIGHT = .34


def arm_group(name: str) -> bool:
    lowered = name.lower()
    return (
        "forearm" in lowered
        or "upperarm" in lowered
        or "lowerarm" in lowered
        or lowered.startswith("arm_")
        or lowered.startswith("arm.")
    )


def hand_group(name: str) -> bool:
    lowered = name.lower()
    return any(
        token in lowered
        for token in ("hand", "thumb", "index", "middle", "ring", "pinky", "finger")
    )


def polygon_weight(obj, polygon, group_indices) -> float:
    total = 0.0
    for vertex_index in polygon.vertices:
        vertex = obj.data.vertices[vertex_index]
        total += sum(
            link.weight for link in vertex.groups if link.group in group_indices
        )
    return total / max(1, len(polygon.vertices))


def main() -> None:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=str(FBX))
    meshes = [
        obj
        for obj in bpy.context.scene.objects
        if obj.type == "MESH" and obj.data.uv_layers.active is not None
    ]
    if not meshes:
        raise RuntimeError("Breaker FBX contains no UV-mapped mesh")
    lod0 = [obj for obj in meshes if "lod0" in obj.name.lower()]
    obj = max(lod0 or meshes, key=lambda item: len(item.data.polygons))

    groups = {group.index: group.name for group in obj.vertex_groups}
    arms = {index for index, name in groups.items() if arm_group(name)}
    hands = {index for index, name in groups.items() if hand_group(name)}
    if not arms:
        raise RuntimeError(
            "No arm vertex groups found; available groups: "
            + ", ".join(sorted(groups.values()))
        )

    packed_image = Image.open(PACKED).convert("RGBA")
    width, height = packed_image.size
    mask = Image.new("L", (width, height), 0)
    draw = ImageDraw.Draw(mask)
    uv_data = obj.data.uv_layers.active.data
    selected_polygons = 0

    for polygon in obj.data.polygons:
        arm_weight = polygon_weight(obj, polygon, arms)
        hand_weight = polygon_weight(obj, polygon, hands)
        if arm_weight < MIN_ARM_WEIGHT or hand_weight >= arm_weight:
            continue
        points = []
        for loop_index in polygon.loop_indices:
            uv = uv_data[loop_index].uv
            points.append(
                (
                    round((uv.x % 1.0) * (width - 1)),
                    round((1.0 - (uv.y % 1.0)) * (height - 1)),
                )
            )
        draw.polygon(points, fill=255)
        selected_polygons += 1

    # A small feather avoids a visible roughness discontinuity at UV seams.
    mask = mask.filter(ImageFilter.GaussianBlur(radius=5.0))
    mask_array = np.asarray(mask, dtype=np.float32) / 255.0
    packed_array = np.asarray(packed_image, dtype=np.float32) / 255.0
    old_alpha = packed_array[..., 3].copy()
    softer_alpha = (
        SMOOTHNESS_FLOOR
        + (old_alpha - SMOOTHNESS_FLOOR) * SMOOTHNESS_RETAIN
    )
    packed_array[..., 3] = (
        old_alpha * (1.0 - mask_array) + softer_alpha * mask_array
    )

    Image.fromarray(
        np.uint8(np.clip(packed_array, 0.0, 1.0) * 255.0 + .5),
        "RGBA",
    ).save(PACKED)
    ARTIFACTS.mkdir(parents=True, exist_ok=True)
    mask.save(MASK_OUTPUT)

    selected = mask_array > .5
    report = {
        "status": "ok",
        "mesh": obj.name,
        "arm_groups": sorted(groups[index] for index in arms),
        "selected_polygons": selected_polygons,
        "mask_coverage": round(float(selected.mean()), 5),
        "mean_smoothness_before": round(float(old_alpha[selected].mean()), 4),
        "mean_smoothness_after": round(
            float(packed_array[..., 3][selected].mean()), 4
        ),
        "metallic_channel_changed": False,
        "mask": str(MASK_OUTPUT),
        "output": str(PACKED),
    }
    REPORT_OUTPUT.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(report, indent=2))


if __name__ == "__main__":
    main()
