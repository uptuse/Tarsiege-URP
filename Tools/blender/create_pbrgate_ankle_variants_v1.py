#!/usr/bin/env -S blender --background --python
"""Create ankle-only diameter variants of the verified PBR-Gate Hunter."""

import json
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_PBRGate_BootDonorSizeV1.blend"
OUTPUT_DIR = REPO / "Tools/blender/generated/hunter/ankle-variants"
METRICS = REPO / "Artifacts/concepts/light-hunter-rescue/pbrgate-ankle-variants-v1/metrics.json"
BODY_NAME = "Hunter_LOD0"
ARMATURE_NAME = "root"
VARIANTS = (20, 30, 40, 50)


def clamp01(value):
    return max(0.0, min(1.0, value))


def smoothstep(value):
    value = clamp01(value)
    return value * value * (3.0 - 2.0 * value)


def ankle_weight(z):
    # Only the narrow ankle shaft: blend in just above the boot overlap, stay
    # full through the ankle, and return to zero before the calf belly starts.
    rise = smoothstep((z - .125) / (.160 - .125))
    fall = 1.0 - smoothstep((z - .235) / (.315 - .235))
    return min(rise, fall)


def axis_point(armature, side, z):
    ankle_bone = armature.data.bones["foot." + side]
    leg_bone = armature.data.bones["leg_stretch." + side]
    ankle = armature.matrix_world @ ankle_bone.head_local
    knee = armature.matrix_world @ leg_bone.head_local
    blend = clamp01((z - ankle.z) / max(knee.z - ankle.z, 1e-8))
    return ankle.lerp(knee, blend)


def main():
    report = {"source": str(SOURCE), "variants": {}}
    OUTPUT_DIR.mkdir(parents=True, exist_ok=True)
    METRICS.parent.mkdir(parents=True, exist_ok=True)

    for percentage in VARIANTS:
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
        body = bpy.data.objects[BODY_NAME]
        armature = bpy.data.objects[ARMATURE_NAME]
        inverse = body.matrix_world.inverted()
        factor = 1.0 + percentage / 100.0
        changed = []

        for vertex in body.data.vertices:
            point = body.matrix_world @ vertex.co
            weight = ankle_weight(point.z)
            if weight <= 0.0 or abs(point.x) >= .25:
                continue
            side = "l" if point.x > 0.0 else "r"
            axis = axis_point(armature, side, point.z)
            scale = 1.0 + (factor - 1.0) * weight
            point.x = axis.x + (point.x - axis.x) * scale
            point.y = axis.y + (point.y - axis.y) * scale
            vertex.co = inverse @ point
            changed.append(vertex.index)
        body.data.update()

        points = [body.matrix_world @ body.data.vertices[index].co
                  for index in changed]
        if not points or max(point.z for point in points) > .315 + 1e-5:
            raise RuntimeError("Ankle edit escaped its vertical band")
        output = OUTPUT_DIR / ("SK_Hunter_PBRGate_AnklePlus%02dV1.blend" % percentage)
        bpy.ops.wm.save_as_mainfile(filepath=str(output))
        report["variants"][str(percentage)] = {
            "output": str(output),
            "diameter_factor_at_ankle": factor,
            "changed_vertex_count": len(changed),
            "changed_bounds_m": {
                "min": [min(point[axis] for point in points) for axis in range(3)],
                "max": [max(point[axis] for point in points) for axis in range(3)],
            },
            "unchanged": ["boot islands", "calf belly", "knee", "thigh", "height",
                          "topology", "UVs", "weights", "materials"],
        }

    METRICS.write_text(json.dumps(report, indent=2, sort_keys=True))
    print("PBRGATE_ANKLE_VARIANTS_V1", json.dumps(report, sort_keys=True))


if __name__ == "__main__":
    main()
