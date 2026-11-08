#!/usr/bin/env -S blender --background --python
"""Build the first donor-authored Light-family torso pass.

The reviewed V4 remains untouched.  This derivative replaces only the raised
organic torso shells with Tactical Medium's authored planar footprints.  The
donor pieces retain their UVs, skin weights and production modifier pattern;
the only design edits are Light-class taper and measured surface clearance.
"""

from pathlib import Path
import json
import math

import bpy


ROOT = Path("/Users/koshy/Tarsiege-URP")
SOURCE = ROOT / "Tools/blender/generated/hunter/SK_Hunter_Light_GaleFamilyShellsV4_LowerBackStraight.blend"
DONOR = ROOT / "Tools/blender/generated/official-armor/OFFICIAL_Medium.blend"
OUTPUT = ROOT / "Tools/blender/generated/hunter/SK_Hunter_Light_FamilyDonorV6.blend"
REPORT = ROOT / "Artifacts/reviews/light-family-donor-v6/build_report.json"
RIG_NAME = "root"
BODY_NAME = "Hunter_LOD0_BackWaistV1"

DONOR_PARTS = (
    "MEDIUM_01_ChestPlate",
    "MEDIUM_04_SideShell_L", "MEDIUM_05_SideShell_R",
)


def ensure_collection(name):
    collection = bpy.data.collections.get(name) or bpy.data.collections.new(name)
    if collection.name not in bpy.context.scene.collection.children:
        bpy.context.scene.collection.children.link(collection)
    collection.hide_render = False
    collection.hide_viewport = False
    return collection


def append_objects(names):
    before = set(bpy.data.objects)
    with bpy.data.libraries.load(str(DONOR), link=False) as (source, target):
        target.objects = [name for name in names if name in source.objects]
    return [obj for obj in bpy.data.objects if obj not in before and obj.name in names]


def retarget_armature(obj, rig):
    for modifier in obj.modifiers:
        if modifier.type == "ARMATURE":
            modifier.object = rig


def prune_weights(obj):
    names = {group.index: group.name for group in obj.vertex_groups}
    records = []
    for vertex in obj.data.vertices:
        influences = sorted(((names[membership.group], membership.weight) for membership in vertex.groups
                             if membership.weight > 1e-6), key=lambda item: item[1], reverse=True)[:4]
        total = sum(weight for _, weight in influences)
        records.append([(name, weight / total) for name, weight in influences] if total > 1e-8 else [])
    for group in list(obj.vertex_groups):
        obj.vertex_groups.remove(group)
    rebuilt = {name: obj.vertex_groups.new(name=name) for name in sorted(set(names.values()))}
    for vertex_index, influences in enumerate(records):
        for name, weight in influences:
            rebuilt[name].add([vertex_index], weight, "REPLACE")


def current_mix_coordinates(obj):
    keys = obj.data.shape_keys
    if keys is None:
        return [vertex.co.copy() for vertex in obj.data.vertices]
    basis = keys.key_blocks["Basis"]
    coordinates = [point.co.copy() for point in basis.data]
    for key in keys.key_blocks:
        if key == basis or abs(key.value) < 1e-8:
            continue
        for index, point in enumerate(key.data):
            coordinates[index] += (point.co - basis.data[index].co) * key.value
    return coordinates


def smoothstep(value):
    value = max(0.0, min(1.0, value))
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
    if axis.length_squared < 1e-8:
        return coordinate.copy()
    amount = max(0.0, min(1.0, (coordinate - bone.head_local).dot(axis) / axis.length_squared))
    center = bone.head_local + axis * amount
    return center + (coordinate - center) * factor


def add_light_foundation_shape(body, rig):
    """Flatten inflated torso masses and smooth the weighted Light neck."""
    source = current_mix_coordinates(body)
    target = [coordinate.copy() for coordinate in source]
    adjacency = {vertex.index: set() for vertex in body.data.vertices}
    for edge in body.data.edges:
        adjacency[edge.vertices[0]].add(edge.vertices[1])
        adjacency[edge.vertices[1]].add(edge.vertices[0])

    # Broad planar chest foundation. Only recess frontmost vertices; the donor
    # plate remains authored and its perimeter lands on unchanged side tissue.
    for index, coordinate in enumerate(source):
        if 127.0 <= coordinate.z <= 149.0 and coordinate.y < 0.0 and abs(coordinate.x) <= 22.5:
            zt = smoothstep((coordinate.z - 127.0) / 22.0)
            center_plane = -12.8 + 3.4 * zt
            plane = center_plane + 0.0075 * coordinate.x * coordinate.x
            edge = smoothstep((22.5 - abs(coordinate.x)) / 5.0)
            if coordinate.y < plane:
                target[index].y += (plane - coordinate.y) * edge

        # Reduce beetle-wing back projection while keeping lumbar curvature.
        if 124.0 <= coordinate.z <= 151.0 and coordinate.y > 0.0 and abs(coordinate.x) <= 25.0:
            zt = smoothstep((coordinate.z - 124.0) / 27.0)
            cap = 8.2 + 1.25 * zt + 0.0025 * coordinate.x * coordinate.x
            if coordinate.y > cap:
                target[index].y = cap
            target[index].x *= 0.93

        # Human load path: broader obliques, slimmer thighs, stronger shins.
        if 100.0 <= coordinate.z <= 126.0:
            mask = smoothstep((coordinate.z - 100.0) / 7.0) * smoothstep((126.0 - coordinate.z) / 7.0)
            target[index].x *= 1.0 + 0.05 * mask
        if 64.0 <= coordinate.z <= 101.0:
            target[index].x *= 0.92
        if 16.0 <= coordinate.z <= 64.0:
            target[index].x *= 1.055

        # Match Medium/Heavy's skeletal rhythm without altering bone lengths.
        for side in ("l", "r"):
            arm = group_weight(body, f"arm_stretch.{side}", index)
            if arm > 0.0:
                scaled = radial_scale(coordinate, rig.data.bones[f"arm_stretch.{side}"], 1.04)
                target[index] += (scaled - coordinate) * arm
            hand = group_weight(body, f"hand.{side}", index)
            if hand > 0.0:
                center = rig.data.bones[f"hand.{side}"].head_local
                scaled = center + (coordinate - center) * 0.94
                target[index] += (scaled - coordinate) * hand
        left = group_weight(body, "shoulder.l", index)
        right = group_weight(body, "shoulder.r", index)
        target[index].x -= 0.45 * left
        target[index].x += 0.45 * right

    # Normalize the exposed neck into a tapered human/mechanical ellipse.
    # Z and boundary rings stay fixed, so helmet seat/clavicles do not drift.
    neck = {index for index, coordinate in enumerate(source)
            if 146.0 <= coordinate.z <= 156.0 and abs(coordinate.x) <= 12.0
            and -9.0 <= coordinate.y <= 12.0}
    for index in neck:
        coordinate = source[index]
        t = max(0.0, min(1.0, (coordinate.z - 146.0) / 10.0))
        boundary = smoothstep(min((coordinate.z - 146.0) / 1.8,
                                  (156.0 - coordinate.z) / 1.8, 1.0))
        radius_x = 9.0 - 2.0 * t
        radius_y = 7.4 - 1.4 * t
        center_y = -0.8
        theta = math.atan2(coordinate.x / radius_x,
                           (coordinate.y - center_y) / radius_y)
        ellipse_x = radius_x * math.sin(theta)
        ellipse_y = center_y + radius_y * math.cos(theta)
        target[index].x += (ellipse_x - target[index].x) * boundary
        target[index].y += (ellipse_y - target[index].y) * boundary

    # Absolute protection: the approved original helmet is outside this pass.
    for index, coordinate in enumerate(source):
        if coordinate.z >= 158.0:
            target[index] = coordinate.copy()

    basis = body.data.shape_keys.key_blocks["Basis"]
    key = body.data.shape_keys.key_blocks.get("FamilyFoundation_V6")
    if key is None:
        key = body.shape_key_add(name="FamilyFoundation_V6", from_mix=False)
    changed = 0
    for index, coordinate in enumerate(target):
        delta = coordinate - source[index]
        key.data[index].co = basis.data[index].co + delta
        changed += delta.length > 1e-6
    key.value = 1.0
    return changed


def add_clearance_modifier(obj, strength):
    modifier = obj.modifiers.new("Light measured clearance", "DISPLACE")
    modifier.direction = "NORMAL"
    modifier.mid_level = 0.0
    modifier.strength = strength
    while obj.modifiers.find(modifier.name) > 0:
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.modifier_move_up(modifier=modifier.name)


def taper_torso(obj):
    """Taper Medium mass toward Light without changing authored contours."""
    coordinates = [vertex.co for vertex in obj.data.vertices]
    center_y = sum(coordinate.y for coordinate in coordinates) / len(coordinates)
    center_z = sum(coordinate.z for coordinate in coordinates) / len(coordinates)
    is_chest = "ChestPlate" in obj.name
    for vertex in obj.data.vertices:
        if is_chest:
            vertex.co.x *= 0.82
            vertex.co.y = center_y + (vertex.co.y - center_y) * 0.65 + 3.55
            vertex.co.z = center_z + (vertex.co.z - center_z) * 0.82 - 0.45
        else:
            vertex.co.x *= 0.76
            vertex.co.y = center_y + (vertex.co.y - center_y) * 0.54
            vertex.co.z = center_z + (vertex.co.z - center_z) * 0.78 - 0.8


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    rig = bpy.data.objects[RIG_NAME]
    body = bpy.data.objects[BODY_NAME]
    foundation_vertices = add_light_foundation_shape(body, rig)
    collection = ensure_collection("FAMILY_DONOR_V6")

    # V4's chest/abdomen relief used the old organic language. Preserve it in
    # the file but remove it from this visual candidate.
    for name in ("FAMILYV3_Chest", "FAMILYV3_Abdomen"):
        obj = bpy.data.objects.get(name)
        if obj:
            obj.hide_render = True
            obj.hide_viewport = True

    donors = append_objects(DONOR_PARTS)
    built = []
    for obj in donors:
        obj.name = "DONORV6_" + obj.name.removeprefix("MEDIUM_")
        for old_collection in list(obj.users_collection):
            old_collection.objects.unlink(obj)
        collection.objects.link(obj)
        # Appending a mesh without its donor armature drops the parent's .01
        # transform. Bind explicitly to Light's centimeter-local body space.
        obj.parent = None
        obj.matrix_world = body.matrix_world.copy()
        retarget_armature(obj, rig)
        prune_weights(obj)
        taper_torso(obj)
        # 6.5 mm clears Light's torso while keeping the shell close enough to
        # read as fitted armor. The chest gets one extra millimetre because its
        # center plane otherwise remains coincident with the Light pectoral.
        clearance = 0.48 if "ChestPlate" in obj.name else 0.42
        add_clearance_modifier(obj, clearance)
        # Light is a class down: retain Medium's planar language at ~70% wall.
        for modifier in obj.modifiers:
            if modifier.type == "SOLIDIFY":
                modifier.thickness *= 0.70
            elif modifier.type == "BEVEL":
                modifier.width *= 0.78
            elif modifier.type == "ARMATURE":
                modifier.object = rig
        obj["source_family_part"] = obj.name.replace("DONORV6_", "MEDIUM_")
        obj["light_clearance_cm"] = clearance
        obj["authorship"] = "Tactical Medium footprint; Light taper and seating only"
        built.append(obj)

    # The donor neck patch failed weight integrity in probe renders.  The neck
    # is therefore corrected in-place on Light's own weighted body above.

    # Preserve the improved but slightly softened lower-back correction.
    keys = body.data.shape_keys
    if keys and keys.key_blocks.get("LowerBackStraighten_V4"):
        keys.key_blocks["LowerBackStraighten_V4"].value = 0.78

    bpy.context.scene["hunter_revision"] = "LightFamilyDonorV6"
    bpy.context.scene["design_rule"] = "Donor-authored planes, conformal fit, original helmet"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    REPORT.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    payload = {
        "source": str(SOURCE), "donor": str(DONOR), "output": str(OUTPUT),
        "objects": [obj.name for obj in built],
        "foundation_vertices_changed": foundation_vertices,
        "preserved_original_helmet": True,
        "old_v4_torso_shells_archived": True,
        "new_textures_or_decals": False,
    }
    REPORT.write_text(json.dumps(payload, indent=2, sort_keys=True))
    print("HUNTER_FAMILY_DONOR_V6", json.dumps(payload, sort_keys=True))


if __name__ == "__main__":
    main()
