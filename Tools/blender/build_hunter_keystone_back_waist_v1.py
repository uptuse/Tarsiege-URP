#!/usr/bin/env -S blender --background --python
"""Controlled Hunter proportion pass: narrower upper back and a 5% wider waist."""

import json
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneWholeBodyThicknessSweepV1.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneBackWaistV1.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-back-waist-v1"
SOURCE_SUFFIX = "_T25"


def smoothstep(edge0, edge1, value):
    if edge0 == edge1:
        return 0.0
    t = max(0.0, min(1.0, (value - edge0) / (edge1 - edge0)))
    return t * t * (3.0 - 2.0 * t)


def band(value, rise0, rise1, fall0, fall1):
    return smoothstep(rise0, rise1, value) * (1.0 - smoothstep(fall0, fall1, value))


def group_weight(obj, vertex, names):
    wanted = {obj.vertex_groups[name].index for name in names if name in obj.vertex_groups}
    return min(1.0, sum(item.weight for item in vertex.groups if item.group in wanted))


def field_scale(world_co, torso_weight=1.0, include_back=True, waist_multiplier=1.0):
    """Return X scale and the component masks at a world-space point."""
    waist = band(world_co.z, 0.985, 1.055, 1.175, 1.245)
    waist *= torso_weight * waist_multiplier

    upper_back = 0.0
    if include_back:
        upper_z = band(world_co.z, 1.205, 1.300, 1.475, 1.555)
        back_side = smoothstep(-0.065, 0.050, world_co.y)
        # Keep the shoulder/arm span fixed. The central back receives the full
        # correction and it eases out through the shoulder-root transition.
        central_torso = 1.0 - smoothstep(0.240, 0.340, abs(world_co.x))
        upper_back = upper_z * back_side * central_torso * torso_weight

    # The requested waist change peaks at exactly +5%; upper back peaks at -8%.
    return (1.0 + 0.05 * waist) * (1.0 - 0.08 * upper_back), waist, upper_back


def deform_body(obj):
    spine_names = (
        "root.x", "spine_01.x", "spine_02.x", "spine_03.x",
        "spine_04.x", "spine_05.x",
    )
    world = obj.matrix_world.copy()
    inverse = world.inverted()
    moved = 0
    peak_waist = 0.0
    peak_back = 0.0
    for vertex in obj.data.vertices:
        raw_weight = group_weight(obj, vertex, spine_names)
        if raw_weight <= 1e-5:
            continue
        # Skin weights are blended with shoulder bones at the torso silhouette.
        # Treat a clear spine contribution as torso membership instead of
        # attenuating the authored proportion change by that blend weight.
        weight = smoothstep(0.05, 0.35, raw_weight)
        point = world @ vertex.co
        scale, waist, upper_back = field_scale(point, weight, include_back=True)
        if abs(scale - 1.0) > 1e-7:
            point.x *= scale
            vertex.co = inverse @ point
            moved += 1
            peak_waist = max(peak_waist, waist)
            peak_back = max(peak_back, upper_back)
    obj.data.update()
    return {"moved_vertices": moved, "peak_waist_mask": peak_waist, "peak_back_mask": peak_back}


def deform_shell(obj, role):
    world = obj.matrix_world.copy()
    inverse = world.inverted()
    moved = 0
    for vertex in obj.data.vertices:
        point = world @ vertex.co
        include_back = role == "torso_foundation"
        waist_multiplier = 1.0
        if role == "belt":
            # The belt is the waist boundary, so it receives the complete 5% width change.
            waist = 1.0
            upper_back = 0.0
            scale = 1.05
        elif role == "pelvic_bridge":
            # Fade the widening out below the belt instead of changing hip width.
            waist_multiplier = smoothstep(0.930, 0.990, point.z)
            scale, waist, upper_back = field_scale(
                point, 1.0, include_back=False, waist_multiplier=waist_multiplier)
        else:
            scale, waist, upper_back = field_scale(
                point, 1.0, include_back=include_back, waist_multiplier=waist_multiplier)
        if abs(scale - 1.0) > 1e-7:
            point.x *= scale
            vertex.co = inverse @ point
            moved += 1
    obj.data.update()
    return moved


def torso_width(obj, z0, z1, back_only=False):
    world = obj.matrix_world
    spine_names = (
        "root.x", "spine_01.x", "spine_02.x", "spine_03.x",
        "spine_04.x", "spine_05.x",
    )
    points = []
    for vertex in obj.data.vertices:
        if group_weight(obj, vertex, spine_names) < 0.5:
            continue
        point = world @ vertex.co
        if z0 <= point.z <= z1 and (not back_only or point.y >= 0.0):
            points.append(point)
    return max((p.x for p in points), default=0.0) - min((p.x for p in points), default=0.0)


def copy_object(source, name, collection):
    clone = source.copy()
    clone.data = source.data.copy()
    clone.name = name
    clone.data.name = name + "_Mesh"
    collection.objects.link(clone)
    clone.hide_viewport = False
    clone.hide_render = False
    return clone


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))

    source_body = bpy.data.objects["Hunter_LOD0_WholeBody_T25"]
    source_plates = [
        obj for obj in bpy.data.objects
        if obj.type == "MESH" and obj.name.endswith(SOURCE_SUFFIX)
        and obj.get("candidate_role") == "armor_plate"
    ]
    if len(source_plates) != 9:
        raise RuntimeError(f"Expected 9 T25 plate objects, found {len(source_plates)}")

    before = {
        "upper_back_width_m": torso_width(source_body, 1.285, 1.34, back_only=True),
        "waist_width_m": torso_width(source_body, 1.06, 1.17, back_only=False),
    }

    for obj in bpy.context.scene.objects:
        if obj.type == "MESH":
            obj.hide_viewport = True
            obj.hide_render = True

    collection = bpy.data.collections.new("KEYSTONE_BACK_WAIST_V1")
    bpy.context.scene.collection.children.link(collection)
    body = copy_object(source_body, "Hunter_LOD0_BackWaistV1", collection)
    body["source_candidate"] = source_body.name
    body["upper_back_reduction_percent"] = 8.0
    body["waist_widen_percent"] = 5.0
    body_report = deform_body(body)

    plate_report = []
    for source in source_plates:
        clean_source_name = source.get("source_plate", source.name[:-4])
        clone = copy_object(source, clean_source_name + "_BackWaistV1", collection)
        clone["source_candidate"] = source.name
        clone["source_plate"] = clean_source_name
        clone["candidate_role"] = "armor_plate"
        if "TorsoFoundation" in clean_source_name:
            role = "torso_foundation"
        elif "Belt" in clean_source_name:
            role = "belt"
        elif "PelvicBridge" in clean_source_name:
            role = "pelvic_bridge"
        elif "Abdomen" in clean_source_name:
            role = "abdomen"
        else:
            role = "fixed"
        moved = deform_shell(clone, role) if role != "fixed" else 0
        plate_report.append({"name": clone.name, "role": role, "moved_vertices": moved})

    after = {
        "upper_back_width_m": torso_width(body, 1.285, 1.34, back_only=True),
        "waist_width_m": torso_width(body, 1.06, 1.17, back_only=False),
    }
    before["upper_back_width_cm"] = before["upper_back_width_m"] * 100.0
    before["waist_width_cm"] = before["waist_width_m"] * 100.0
    after["upper_back_width_cm"] = after["upper_back_width_m"] * 100.0
    after["waist_width_cm"] = after["waist_width_m"] * 100.0

    bpy.context.scene["hunter_revision"] = "LightKeystoneBackWaistV1"
    bpy.context.scene["upper_back_reduction_percent"] = 8.0
    bpy.context.scene["waist_widen_percent"] = 5.0
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))

    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "source_candidate": "T25",
        "upper_back_reduction_percent_peak": 8.0,
        "waist_widen_percent_peak": 5.0,
        "shoulders_scaled": False,
        "arms_scaled": False,
        "hips_scaled": False,
        "height_scaled": False,
        "body": body_report,
        "plates": plate_report,
        "before": before,
        "after": after,
    }
    (ARTIFACT_DIR / "metrics.json").write_text(json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_KEYSTONE_BACK_WAIST_V1", json.dumps(main(), sort_keys=True))
