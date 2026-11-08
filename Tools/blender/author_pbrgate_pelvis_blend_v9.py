#!/usr/bin/env -S blender --background --python
"""Finish the beltless Hunter pelvis blend.

Input V8 already removes the raised pelvis tube.  V9 erases the remaining
crease with a light surface relaxation, broadens the waist subtly, and reduces
upper-hip volume around each actual thigh joint.  Stance, leg height, chest,
boots, topology, UVs, materials, and skin weights remain intact.
"""

import json
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_PBRGate_BeltlessFlatPelvisV8.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_PBRGate_PelvisBlendV9.blend"
METRICS = REPO / "Artifacts/concepts/light-hunter-rescue/pbrgate-pelvis-blend-v9/metrics.json"


def clamp01(value):
    return max(0.0, min(1.0, value))


def smoothstep(value):
    value = clamp01(value)
    return value * value * (3.0 - 2.0 * value)


def group_weight(obj, vertex, prefixes):
    weight = 0.0
    for assignment in vertex.groups:
        name = obj.vertex_groups[assignment.group].name
        if any(name.startswith(prefix) for prefix in prefixes):
            weight += assignment.weight
    return min(1.0, weight)


def erase_remaining_v(obj):
    """Relax the last shallow crease without re-sculpting the whole pelvis."""
    world = obj.matrix_world.copy()
    inverse = world.inverted()
    original = [world @ vertex.co for vertex in obj.data.vertices]
    current = [point.copy() for point in original]
    neighbors = [[] for unused in obj.data.vertices]
    for edge in obj.data.edges:
        first, second = edge.vertices
        neighbors[first].append(second)
        neighbors[second].append(first)

    influences = []
    for point in original:
        lateral = 1.0 - smoothstep((abs(point.x) - 0.155) / 0.060)
        bottom = smoothstep((point.z - 0.875) / 0.035)
        top = 1.0 - smoothstep((point.z - 1.015) / 0.060)
        front = 1.0 - smoothstep((point.y + 0.005) / 0.055)
        influences.append(max(0.0, lateral * bottom * top * front))

    if obj.name.endswith("LOD2"):
        iterations, factors = 3, (0.006, 0.07, 0.010)
    elif obj.name.endswith("LOD1"):
        iterations, factors = 20, (0.015, 0.30, 0.050)
    else:
        iterations, factors = 28, (0.020, 0.38, 0.070)

    for unused_iteration in range(iterations):
        updated = [point.copy() for point in current]
        for index, point in enumerate(current):
            influence = influences[index]
            linked = neighbors[index]
            if influence <= 1e-6 or not linked:
                continue
            average = sum((current[neighbor] for neighbor in linked),
                          point.copy() * 0.0) / len(linked)
            updated[index].x += (average.x - point.x) * factors[0] * influence
            updated[index].y += (average.y - point.y) * factors[1] * influence
            updated[index].z += (average.z - point.z) * factors[2] * influence
        current = updated

    edits = []
    for vertex, before, after in zip(obj.data.vertices, original, current):
        displacement = (after - before).length
        if displacement <= 1e-7:
            continue
        vertex.co = inverse @ after
        edits.append((vertex.index, displacement))
    obj.data.update()
    return edits


def blend_waist_and_hips(obj, armature):
    """Join the waist and hips without moving either thigh-joint center."""
    world = obj.matrix_world.copy()
    inverse = world.inverted()
    hip_centers = {
        "l": armature.matrix_world @ armature.data.bones["thigh_stretch.l"].head_local,
        "r": armature.matrix_world @ armature.data.bones["thigh_stretch.r"].head_local,
    }
    edits = []

    for vertex in obj.data.vertices:
        point = world @ vertex.co
        before = point.copy()

        # Slightly fuller beltless waist.  The back/front depth increase is
        # intentionally smaller than the width increase.
        waist = smoothstep((point.z - 0.935) / 0.055) * (
            1.0 - smoothstep((point.z - 1.060) / 0.075))
        waist *= 1.0 - smoothstep((abs(point.x) - 0.245) / 0.055)
        waist *= 1.0 - smoothstep((abs(point.y + 0.020) - 0.145) / 0.045)
        if waist > 0.0:
            point.x *= 1.0 + 0.040 * waist
            point.y = -0.020 + (point.y + 0.020) * (1.0 + 0.020 * waist)

        # Reduce only the volume around each upper thigh/hip joint.  Scaling
        # around the bone head keeps stance width and animation pivots fixed.
        side = "l" if point.x > 0.0 else "r"
        prefixes = ("thigh_stretch." + side, "thigh_twist." + side,
                    "thigh_twist_2." + side)
        thigh = group_weight(obj, vertex, prefixes)
        hip_band = smoothstep((point.z - 0.780) / 0.060) * (
            1.0 - smoothstep((point.z - 0.945) / 0.050))
        hip = thigh * hip_band
        if hip > 0.0:
            center = hip_centers[side]
            scale = 1.0 - 0.045 * hip
            point.x = center.x + (point.x - center.x) * scale
            point.y = center.y + (point.y - center.y) * scale

        displacement = (point - before).length
        if displacement <= 1e-7:
            continue
        vertex.co = inverse @ point
        edits.append((vertex.index, displacement))

    obj.data.update()
    return edits


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))

    armature = bpy.data.objects["root"]
    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "belt_objects": [
            obj.name for obj in bpy.data.objects
            if obj.name.startswith("HunterBelt_LOD")],
        "lods": {},
    }
    for name in ("Hunter_LOD0", "Hunter_LOD1", "Hunter_LOD2"):
        obj = bpy.data.objects[name]
        topology = (len(obj.data.vertices), len(obj.data.edges),
                    len(obj.data.polygons))
        smooth_edits = erase_remaining_v(obj)
        proportion_edits = blend_waist_and_hips(obj, armature)
        report["lods"][name] = {
            "topology": topology,
            "v_smoothing_vertices": len(smooth_edits),
            "v_smoothing_max_m": max(
                (amount for unused, amount in smooth_edits), default=0.0),
            "proportion_vertices": len(proportion_edits),
            "proportion_max_m": max(
                (amount for unused, amount in proportion_edits), default=0.0),
            "unweighted_vertices": sum(
                1 for vertex in obj.data.vertices if not vertex.groups),
        }
        obj["torso_revision"] = "PelvisBlendV9"

    report["parameters"] = {
        "waist_width_increase_max": 0.040,
        "waist_depth_increase_max": 0.020,
        "upper_hip_radius_reduction_max": 0.045,
        "stance_and_hip_joint_centers_preserved": True,
    }
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    METRICS.parent.mkdir(parents=True, exist_ok=True)
    bpy.context.scene["hunter_revision"] = "PelvisBlendV9"
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    METRICS.write_text(json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("PBRGATE_PELVIS_BLEND_V9", json.dumps(main(), sort_keys=True))
