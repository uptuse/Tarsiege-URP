#!/usr/bin/env -S blender --background --python
"""Build a slim, reduced-coverage Light candidate from OFFICIAL_Medium."""

from pathlib import Path
import hashlib
import json
import math

import bmesh
import bpy
from mathutils import Vector


ROOT = Path("/Users/koshy/Tarsiege-URP")
SOURCE = ROOT / "Tools/blender/generated/official-armor/OFFICIAL_Medium.blend"
OUTPUT = ROOT / "Tools/blender/generated/hunter/SK_Light_FromOfficialMedium_V1.blend"
ARTIFACTS = ROOT / "Artifacts/reviews/light-from-official-medium-v1"
REPORT = ARTIFACTS / "build_report.json"

BASE_NAME = "MEDIUM_BaseBody"
RIG_NAME = "OFFICIAL_MEDIUM_RIG"

# Removing these secondary overlays exposes the intact Tactical underlayer and
# creates deliberate undersuit/negative-space bands without deleting body faces.
REMOVE_OVERLAYS = {
    "MEDIUM_04_SideShell_L",
    "MEDIUM_05_SideShell_R",
    "MEDIUM_08_AbdomenShell_L",
    "MEDIUM_09_AbdomenShell_R",
    "MEDIUM_03_ThighShell_L",
    "MEDIUM_04_ThighShell_R",
    "MEDIUM_07_KneeGuard_L",
    "MEDIUM_08_KneeGuard_R",
}


def file_hash(path):
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        while True:
            block = stream.read(1024 * 1024)
            if not block:
                break
            digest.update(block)
    return digest.hexdigest()


def smoothstep(edge0, edge1, value):
    value = max(0.0, min(1.0, (value - edge0) / (edge1 - edge0)))
    return value * value * (3.0 - 2.0 * value)


def group_weight(obj, group_name, vertex_index):
    group = obj.vertex_groups.get(group_name)
    if group is None:
        return 0.0
    try:
        return group.weight(vertex_index)
    except RuntimeError:
        return 0.0


def radial_scale(coordinate, bone, factor):
    axis = bone.tail_local - bone.head_local
    if axis.length_squared < 1.0e-8:
        return coordinate.copy()
    amount = max(
        0.0,
        min(1.0, (coordinate - bone.head_local).dot(axis) / axis.length_squared),
    )
    center = bone.head_local + axis * amount
    return center + (coordinate - center) * factor


def region_extents(obj):
    regions = {
        "torso": (112.0, 154.0),
        "waist_pelvis": (91.0, 116.0),
        "upper_legs": (55.0, 101.0),
        "lower_legs": (17.0, 57.0),
    }
    result = {}
    for name, (low, high) in regions.items():
        points = [vertex.co for vertex in obj.data.vertices if low <= vertex.co.z <= high]
        if not points:
            continue
        result[name] = {
            "width_cm": max(point.x for point in points) - min(point.x for point in points),
            "depth_cm": max(point.y for point in points) - min(point.y for point in points),
            "height_cm": max(point.z for point in points) - min(point.z for point in points),
        }
    return result


def slim_base_body(body, rig):
    """Reduce mass while retaining height, rig, UVs, and approved helmet."""
    changed = 0
    max_displacement = 0.0
    limb_factors = {
        "shoulder.l": 0.80,
        "shoulder.r": 0.80,
        "arm_stretch.l": 0.82,
        "arm_stretch.r": 0.82,
        "forearm_stretch.l": 0.82,
        "forearm_stretch.r": 0.82,
        "hand.l": 0.92,
        "hand.r": 0.92,
        "thigh_stretch.l": 0.82,
        "thigh_stretch.r": 0.82,
        "leg_stretch.l": 0.85,
        "leg_stretch.r": 0.85,
        "foot.l": 0.92,
        "foot.r": 0.92,
    }

    for vertex in body.data.vertices:
        original = vertex.co.copy()
        target = original.copy()
        z = original.z

        # Light torso: retain height but narrow the ribcage and flatten depth.
        torso = smoothstep(106.0, 119.0, z) * (1.0 - smoothstep(151.0, 158.0, z))
        if torso > 0.0:
            target.x *= 1.0 - 0.115 * torso
            target.y *= 1.0 - 0.095 * torso

        # Open the waist and reduce the armored pelvis block.
        pelvis = smoothstep(88.0, 98.0, z) * (1.0 - smoothstep(114.0, 124.0, z))
        if pelvis > 0.0:
            target.x *= 1.0 - 0.095 * pelvis
            target.y *= 1.0 - 0.080 * pelvis

        # Bone-radial scaling changes limb thickness without moving joint ends.
        for group_name, factor in limb_factors.items():
            weight = group_weight(body, group_name, vertex.index)
            if weight <= 1.0e-6:
                continue
            bone = rig.data.bones.get(group_name)
            if bone is None:
                continue
            scaled = radial_scale(original, bone, factor)
            target += (scaled - original) * weight

        # The Medium helmet approvals are family anchors and remain untouched.
        if z >= 157.5:
            target = original

        displacement = (target - original).length
        if displacement > 1.0e-6:
            vertex.co = target
            changed += 1
            max_displacement = max(max_displacement, displacement)

    body.data.update()
    return {"changed_vertices": changed, "max_displacement_cm": max_displacement}


def scale_component_mesh(obj, local_scale, global_x=1.0):
    coordinates = [vertex.co.copy() for vertex in obj.data.vertices]
    center = sum(coordinates, Vector((0.0, 0.0, 0.0))) / len(coordinates)
    sx, sy, sz = local_scale
    max_displacement = 0.0
    for vertex, original in zip(obj.data.vertices, coordinates):
        target = Vector((
            center.x + (original.x - center.x) * sx,
            center.y + (original.y - center.y) * sy,
            center.z + (original.z - center.z) * sz,
        ))
        target.x *= global_x
        max_displacement = max(max_displacement, (target - original).length)
        vertex.co = target
    obj.data.update()
    return max_displacement


def component_recipe(name):
    if "ChestPlate" in name:
        return (0.80, 0.65, 0.80), 1.0, 0.40
    if "SideShell" in name:
        return (0.76, 0.62, 0.78), 0.91, 0.36
    if "ShoulderShell" in name:
        return (0.68, 0.60, 0.66), 0.92, 0.34
    if "HipShell" in name:
        return (0.72, 0.62, 0.70), 0.91, 0.36
    if "ThighShell" in name:
        return (0.76, 0.68, 0.76), 0.94, 0.40
    if "KneeGuard" in name:
        return (0.72, 0.64, 0.70), 0.94, 0.38
    if "ShinFront" in name:
        return (0.64, 0.58, 0.76), 0.93, 0.34
    if "MediumFang" in name:
        return (1.0, 1.0, 1.0), 1.0, 0.72
    return (0.86, 0.78, 0.84), 1.0, 0.48


def reduce_component(obj):
    scale, global_x, thickness_factor = component_recipe(obj.name)
    displacement = scale_component_mesh(obj, scale, global_x)
    modifier_changes = []
    for modifier in obj.modifiers:
        if modifier.type == "SOLIDIFY":
            before = modifier.thickness
            modifier.thickness *= thickness_factor
            modifier_changes.append((modifier.name, "SOLIDIFY", before, modifier.thickness))
        elif modifier.type == "BEVEL":
            before = modifier.width
            modifier.width *= 0.62
            modifier_changes.append((modifier.name, "BEVEL", before, modifier.width))
    obj["armor_class"] = "LIGHT"
    obj["light_derivative"] = "OfficialMedium_V1"
    obj["coverage_reduction"] = list(scale)
    obj["wall_depth_factor"] = thickness_factor
    return {
        "max_displacement_cm": displacement,
        "scale": list(scale),
        "global_x": global_x,
        "modifier_changes": modifier_changes,
    }


def rename_candidate_objects():
    mapping = {}
    rig = bpy.data.objects[RIG_NAME]
    rig.name = "LIGHT_MEDIUM_DERIVATIVE_RIG"
    mapping[RIG_NAME] = rig.name
    for obj in list(bpy.data.objects):
        old = obj.name
        if old.startswith("MEDIUM_"):
            obj.name = "LIGHT_" + old.removeprefix("MEDIUM_")
            mapping[old] = obj.name
        for modifier in obj.modifiers:
            if modifier.type == "ARMATURE" and modifier.object is rig:
                modifier.name = "Light_Rig"
    root = bpy.data.collections.get("OFFICIAL_MEDIUM_ARMOR")
    if root is not None:
        root.name = "CANDIDATE_LIGHT_FROM_OFFICIAL_MEDIUM_V1"
    return mapping


def scene_metadata(removed):
    scene = bpy.context.scene
    scene["armor_class"] = "LIGHT"
    scene["candidate_status"] = "REVIEW_ONLY"
    scene["candidate_revision"] = "Light_FromOfficialMedium_V1"
    scene["source_official_medium"] = str(SOURCE)
    scene["source_official_medium_revision"] = "Medium_v4_SizeMinus2_RazorSlit_PredatorBrow_EarsDeleted"
    scene["design_rule"] = "slimmer body; reduced plate coverage and depth; approved Medium helmet preserved"
    scene["removed_secondary_overlays"] = json.dumps(sorted(removed))
    scene["unity_exported"] = False
    scene["canonical_for_ai"] = False
    scene["production_status"] = "review_candidate_not_exported"
    for key in ("official_status", "official_revision", "height_m"):
        if key in scene:
            del scene[key]


def validate_candidate(base, rig):
    bm = bmesh.new()
    bm.from_mesh(base.data)
    base_nonmanifold = sum(1 for edge in bm.edges if len(edge.link_faces) != 2)
    bm.free()
    meshes = [obj for obj in bpy.data.objects if obj.type == "MESH"]
    return {
        "mesh_objects": len(meshes),
        "base_counts": {
            "vertices": len(base.data.vertices),
            "edges": len(base.data.edges),
            "faces": len(base.data.polygons),
        },
        "base_nonmanifold_edges": base_nonmanifold,
        "zero_area_faces": sum(
            1 for obj in meshes for polygon in obj.data.polygons
            if polygon.area <= 1.0e-10),
        "unweighted_vertices": sum(
            1 for obj in meshes for vertex in obj.data.vertices if not vertex.groups),
        "armature_target_errors": [
            f"{obj.name}:{modifier.name}" for obj in meshes
            for modifier in obj.modifiers
            if modifier.type == "ARMATURE" and modifier.object is not rig
        ],
        "lights": [obj.name for obj in bpy.data.objects if obj.type == "LIGHT"],
        "cameras": [obj.name for obj in bpy.data.objects if obj.type == "CAMERA"],
    }


def look_at(obj, target):
    obj.rotation_euler = (
        Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


def render_views(prefix):
    ARTIFACTS.mkdir(parents=True, exist_ok=True)
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 720
    scene.render.resolution_y = 900
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    scene.view_settings.look = "AgX - Medium High Contrast"

    world = bpy.data.worlds.new(f"{prefix}_ReviewWorld")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (
        0.003, 0.007, 0.011, 1.0)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.17
    scene.world = world

    def area(name, energy, size, color, location):
        data = bpy.data.lights.new(name, "AREA")
        data.energy = energy
        data.shape = "DISK"
        data.size = size
        data.color = color
        light = bpy.data.objects.new(name, data)
        scene.collection.objects.link(light)
        light.location = location
        look_at(light, (0.0, 0.0, 1.0))

    area(f"{prefix}_Key", 470, 2.6, (1.0, 0.82, 0.68), (-2.5, -3.6, 3.1))
    area(f"{prefix}_Fill", 250, 2.8, (0.28, 0.60, 1.0), (2.7, -1.7, 2.4))
    area(f"{prefix}_Rim", 560, 2.1, (0.18, 1.0, 0.60), (1.8, 3.0, 2.6))

    camera_data = bpy.data.cameras.new(f"{prefix}_Camera")
    camera_data.type = "ORTHO"
    camera = bpy.data.objects.new(f"{prefix}_Camera", camera_data)
    scene.collection.objects.link(camera)
    scene.camera = camera
    views = {
        "front": ((0.0, -5.2, 1.15), (0.0, 0.0, 0.97), 2.10),
        "threequarter": ((2.9, -4.6, 1.30), (0.0, 0.0, 0.98), 2.12),
        "side": ((5.2, -0.08, 1.15), (0.0, 0.0, 0.98), 2.10),
        "back": ((0.0, 5.2, 1.15), (0.0, 0.0, 0.97), 2.10),
    }
    paths = []
    for name, (location, target, scale) in views.items():
        camera.location = location
        camera_data.ortho_scale = scale
        look_at(camera, target)
        path = ARTIFACTS / f"{prefix}_{name}.png"
        scene.render.filepath = str(path)
        bpy.ops.render.render(write_still=True)
        paths.append(str(path))
    return paths


def main():
    source_hash_before = file_hash(SOURCE)

    # Matched Medium baseline renders for an honest silhouette comparison.
    bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    medium_renders = render_views("medium")

    # Reopen to guarantee the review rig/world cannot enter the candidate file.
    bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    base = bpy.data.objects[BASE_NAME]
    rig = bpy.data.objects[RIG_NAME]
    before_extents = region_extents(base)
    base_edit = slim_base_body(base, rig)
    after_extents = region_extents(base)

    removed = []
    for name in sorted(REMOVE_OVERLAYS):
        obj = bpy.data.objects.get(name)
        if obj is not None:
            removed.append(name)
            bpy.data.objects.remove(obj, do_unlink=True)

    component_edits = {}
    for obj in list(bpy.data.objects):
        if obj.type != "MESH" or obj is base or not obj.name.startswith("MEDIUM_"):
            continue
        component_edits[obj.name] = reduce_component(obj)

    rename_map = rename_candidate_objects()
    base = bpy.data.objects[rename_map[BASE_NAME]]
    rig = bpy.data.objects[rename_map[RIG_NAME]]
    scene_metadata(removed)
    validation = validate_candidate(base, rig)

    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    output_hash = file_hash(OUTPUT)
    source_hash_after = file_hash(SOURCE)

    # Render after the clean candidate save; review helpers remain unsaved.
    light_renders = render_views("light")
    payload = {
        "source": str(SOURCE),
        "source_hash_before": source_hash_before,
        "source_hash_after": source_hash_after,
        "source_unchanged": source_hash_before == source_hash_after,
        "output": str(OUTPUT),
        "output_hash": output_hash,
        "candidate_revision": "Light_FromOfficialMedium_V1",
        "base_body_edit": base_edit,
        "regional_extents_before_cm": before_extents,
        "regional_extents_after_cm": after_extents,
        "removed_overlays": removed,
        "component_edits": component_edits,
        "renamed_objects": rename_map,
        "validation": validation,
        "medium_renders": medium_renders,
        "light_renders": light_renders,
        "existing_light_replaced": False,
        "unity_exported": False,
    }
    ARTIFACTS.mkdir(parents=True, exist_ok=True)
    REPORT.write_text(json.dumps(payload, indent=2, sort_keys=True))
    return payload


if __name__ == "__main__":
    result = main()
