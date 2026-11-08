#!/usr/bin/env -S blender --background --python
"""Raise native upper armor and reduce calf mass without adding geometry."""

import collections
import json
from pathlib import Path

import bpy
from mathutils import Vector


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_GaleFamilyStrippedV1.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_GaleRaisedArmorSlimCalfV1.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/gale-raised-armor-slim-calf-v1"
PAINTMASK = REPO / "Assets/FaxLab3D/SciFiRobotCharactersPack/Textures/T_Hunter_Paintmask.png"
RELIEF_M = 0.0025
CALF_X_REDUCTION = 0.14
CALF_Y_REDUCTION = 0.10


def clamp01(value):
    return max(0.0, min(1.0, value))


def smoothstep(edge0, edge1, value):
    if edge0 == edge1:
        return 0.0
    t = clamp01((value - edge0) / (edge1 - edge0))
    return t * t * (3.0 - 2.0 * t)


def band(value, rise0, rise1, fall0, fall1):
    return smoothstep(rise0, rise1, value) * (1.0 - smoothstep(fall0, fall1, value))


def group_weight(obj, vertex, names):
    indices = {obj.vertex_groups[name].index for name in names if name in obj.vertex_groups}
    return min(1.0, sum(item.weight for item in vertex.groups if item.group in indices))


def lerp(a, b, t):
    return a + (b - a) * t


def lower_leg_axis(z, knee, ankle):
    t = clamp01((knee.z - z) / max(knee.z - ankle.z, 1e-8))
    return lerp(knee, ankle, t)


def sample_mask(image, uv):
    width, height = image.size
    u = uv.x % 1.0
    v = uv.y % 1.0
    x = min(width - 1, int(u * width))
    y = min(height - 1, int(v * height))
    return image.pixels[(y * width + x) * 4]


def face_group_weight(obj, polygon, names):
    if not polygon.vertices:
        return 0.0
    return sum(group_weight(obj, obj.data.vertices[index], names)
               for index in polygon.vertices) / len(polygon.vertices)


def upper_armor_faces(obj, basis, paintmask):
    uv_layer = obj.data.uv_layers.active
    if uv_layer is None:
        raise RuntimeError("Hunter body has no active UV layer")
    world = obj.matrix_world
    selected = set()
    head_groups = ("head.x", "neck.x", "c_subneck_1.x")
    hand_groups = tuple(name for name in obj.vertex_groups.keys()
                        if name.startswith(("hand.", "c_thumb", "c_index", "c_middle", "c_ring", "c_pinky")))
    for polygon in obj.data.polygons:
        center = sum((world @ basis.data[index].co for index in polygon.vertices), Vector()) / len(polygon.vertices)
        if center.z < 0.965 or center.z > 1.555:
            continue
        if face_group_weight(obj, polygon, head_groups) > 0.24:
            continue
        if face_group_weight(obj, polygon, hand_groups) > 0.34:
            continue
        mask = sum(sample_mask(paintmask, uv_layer.data[loop].uv)
                   for loop in polygon.loop_indices) / len(polygon.loop_indices)
        if mask >= 0.50:
            selected.add(polygon.index)
    return selected


def author_upper_relief(obj, basis, key, selected_faces):
    total = collections.Counter()
    selected = collections.Counter()
    for polygon in obj.data.polygons:
        for index in polygon.vertices:
            total[index] += 1
            if polygon.index in selected_faces:
                selected[index] += 1

    world = obj.matrix_world.copy()
    inverse = world.inverted()
    normal_matrix = world.to_3x3().inverted().transposed()
    moved = 0
    full_weight = 0
    maximum = 0.0
    for vertex in obj.data.vertices:
        if not selected[vertex.index]:
            continue
        weight = selected[vertex.index] / total[vertex.index]
        point = world @ basis.data[vertex.index].co
        normal = (normal_matrix @ vertex.normal).normalized()
        displacement = RELIEF_M * weight
        key.data[vertex.index].co = inverse @ (point + normal * displacement)
        moved += 1
        full_weight += weight >= 0.999
        maximum = max(maximum, displacement)
    return {"selected_faces": len(selected_faces), "moved_vertices": moved,
            "full_weight_vertices": full_weight, "maximum_displacement_m": maximum}


def author_calf_slim(obj, basis, key, axes):
    world = obj.matrix_world.copy()
    inverse = world.inverted()
    edits = []
    for vertex in obj.data.vertices:
        point = world @ basis.data[vertex.index].co
        calf = band(point.z, 0.255, 0.345, 0.485, 0.600)
        if calf <= 1e-6 or abs(point.x) > 0.30:
            continue
        side = "l" if point.x >= 0.0 else "r"
        weight = group_weight(obj, vertex, (
            "leg_stretch." + side,
            "leg_twist." + side,
            "leg_twist_2." + side,
        ))
        if weight <= 0.04:
            continue
        influence = calf * smoothstep(0.04, 0.38, weight)
        center = lower_leg_axis(point.z, *axes[side])
        before = point.copy()
        point.x = center.x + (point.x - center.x) * (1.0 - CALF_X_REDUCTION * influence)
        point.y = center.y + (point.y - center.y) * (1.0 - CALF_Y_REDUCTION * influence)
        key.data[vertex.index].co = inverse @ point
        edits.append((vertex.index, (point - before).length, influence))
    return {
        "moved_vertices": len(edits),
        "maximum_displacement_m": max((item[1] for item in edits), default=0.0),
        "peak_influence": max((item[2] for item in edits), default=0.0),
        "peak_x_reduction_percent": CALF_X_REDUCTION * 100.0,
        "peak_y_reduction_percent": CALF_Y_REDUCTION * 100.0,
    }


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))

    body = bpy.data.objects["Hunter_LOD0_BackWaistV1"]
    if body.data.shape_keys:
        raise RuntimeError("Expected the stripped source to have no shape keys")

    basis = body.shape_key_add(name="Basis", from_mix=False)
    calf_key = body.shape_key_add(name="CalfSlim_V1", from_mix=False)
    relief_key = body.shape_key_add(name="UpperArmorRelief_V1", from_mix=False)
    calf_key.value = 1.0
    relief_key.value = 1.0

    armature = bpy.data.objects["root"]
    axes = {}
    for side in ("l", "r"):
        knee = armature.matrix_world @ armature.data.bones["leg_stretch." + side].head_local
        ankle = armature.matrix_world @ armature.data.bones["foot." + side].head_local
        axes[side] = (knee, ankle)

    paintmask = bpy.data.images.load(str(PAINTMASK), check_existing=True)
    paintmask.colorspace_settings.name = "Non-Color"
    paintmask.pixels[0]  # force image load before the repeated UV samples
    selected_faces = upper_armor_faces(body, basis, paintmask)
    relief_report = author_upper_relief(body, basis, relief_key, selected_faces)
    calf_report = author_calf_slim(body, basis, calf_key, axes)

    body["construction"] = "Single welded host with adjustable native armor relief"
    body["upper_armor_relief_mm"] = RELIEF_M * 1000.0
    body["calf_x_reduction_percent"] = CALF_X_REDUCTION * 100.0
    body["calf_y_reduction_percent"] = CALF_Y_REDUCTION * 100.0
    body["geometry_added"] = False
    body["uvs_preserved"] = True
    body["weights_preserved"] = True
    bpy.context.scene["hunter_revision"] = "LightGaleRaisedArmorSlimCalfV1"
    bpy.context.scene["upper_armor_relief_shape_key"] = relief_key.name
    bpy.context.scene["calf_slim_shape_key"] = calf_key.name

    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "shape_keys": [key.name for key in body.data.shape_keys.key_blocks],
        "relief": relief_report,
        "calf": calf_report,
        "geometry_added": False,
        "topology_preserved": [len(body.data.vertices), len(body.data.edges), len(body.data.polygons)],
        "uvs_preserved": True,
        "weights_preserved": True,
        "materials_preserved": [material.name for material in body.data.materials],
        "ankles_preserved": "Full falloff below z=0.255m",
        "knees_preserved": "Full falloff above z=0.600m",
    }
    (ARTIFACT_DIR / "metrics.json").write_text(json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_GALE_RAISED_ARMOR_SLIM_CALF_V1", json.dumps(main(), sort_keys=True))
