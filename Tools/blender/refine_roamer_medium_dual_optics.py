#!/usr/bin/env -S blender --background --python
"""Give the existing Medium optical strip a readable dual-lens height."""

import hashlib
import json
import os

import bpy
from mathutils import Vector


REPO = "/Users/koshy/Tarsiege-URP"
OFFICIAL = os.path.join(
    REPO, "Tools/blender/generated/official-armor/OFFICIAL_Medium.blend")
COMPARISON = os.path.join(
    REPO, "Tools/blender/generated/official-armor/OFFICIAL_Medium_vs_Heavy.blend")
FBX = os.path.join(
    REPO, "Assets/Meshes/Character/Approved/Medium/SK_Roamer_Medium_v1.fbx")
AUDIT = os.path.join(
    REPO, "Artifacts/reviews/roamer-medium-dual-optics/GEOMETRY_AUDIT.json")
BASE = "MEDIUM_BaseBody"
VISOR_FACES = {72, 75, 428, 819, 822, 8007, 8010, 8631, 8634, 8935}
EYE_CENTER_Z = 1.67225
HEIGHT_SCALE = 1.55
VERTICAL_SHIFT = 0.0006


def sha256(path):
    with open(path, "rb") as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def topology(mesh):
    return [len(mesh.vertices), len(mesh.edges), len(mesh.polygons)]


def world_area(obj, polygon):
    points = [obj.matrix_world @ obj.data.vertices[index].co
              for index in polygon.vertices]
    origin = points[0]
    return sum((points[index] - origin).cross(
        points[index + 1] - origin).length * .5
        for index in range(1, len(points) - 1))


def apply(obj):
    mesh = obj.data
    before_topology = topology(mesh)
    vertices = sorted({index for face in VISOR_FACES
                       for index in mesh.polygons[face].vertices})
    before = {index: (obj.matrix_world @ mesh.vertices[index].co).copy()
              for index in vertices}
    adjacent = [polygon for polygon in mesh.polygons
                if set(polygon.vertices) & set(vertices)]
    before_areas = {polygon.index: world_area(obj, polygon)
                    for polygon in adjacent}
    inverse = obj.matrix_world.inverted()
    for index, point in before.items():
        moved = point.copy()
        moved.z = (EYE_CENTER_Z +
                   (point.z - EYE_CENTER_Z) * HEIGHT_SCALE + VERTICAL_SHIFT)
        mesh.vertices[index].co = inverse @ moved
    mesh.update(calc_edges=True)
    mesh.validate(verbose=False, clean_customdata=False)
    bpy.context.view_layer.update()
    after = {index: (obj.matrix_world @ mesh.vertices[index].co).copy()
             for index in vertices}
    after_areas = {polygon.index: world_area(obj, polygon)
                   for polygon in adjacent}
    if topology(mesh) != before_topology:
        raise RuntimeError("Dual-optics pass changed topology")
    if min(after_areas.values()) < 1e-10:
        raise RuntimeError("Dual-optics pass collapsed an adjacent face")
    if max(abs(after[index].x - before[index].x) for index in vertices) > 1e-7:
        raise RuntimeError("Dual-optics pass changed lens width")
    if max(abs(after[index].y - before[index].y) for index in vertices) > 1e-7:
        raise RuntimeError("Dual-optics pass changed lens depth")
    symmetry = max(
        min((Vector((-point.x, point.y, point.z)) - other).length
            for other in after.values()) for point in after.values())
    if symmetry > 2e-5:
        raise RuntimeError("Dual-optics pass broke symmetry")
    return {
        "edit_type": "EXISTING_VISOR_VERTEX_HEIGHT_ONLY",
        "visor_face_count": len(VISOR_FACES),
        "visor_vertex_count": len(vertices),
        "height_scale": HEIGHT_SCALE,
        "vertical_shift_m": VERTICAL_SHIFT,
        "maximum_displacement_m": max(
            (after[index] - before[index]).length for index in vertices),
        "minimum_adjacent_face_area_ratio": min(
            after_areas[index] / before_areas[index]
            for index in after_areas if before_areas[index] > 1e-12),
        "symmetry_error_m": symmetry,
        "added_geometry": False,
        "topology_unchanged": True,
        "width_unchanged": True,
        "depth_unchanged": True,
        "vertex_indices": vertices,
    }


def export_fbx(scene):
    rig = scene.objects["OFFICIAL_MEDIUM_RIG"]
    objects = [obj for obj in scene.objects if obj.type in {"ARMATURE", "MESH"}]
    bpy.ops.object.select_all(action="DESELECT")
    for obj in objects:
        obj.hide_set(False)
        obj.hide_viewport = False
        obj.hide_render = False
        obj.select_set(True)
    bpy.context.view_layer.objects.active = rig
    with bpy.context.temp_override(
            active_object=rig, object=rig, selected_objects=objects,
            selected_editable_objects=objects):
        bpy.ops.export_scene.fbx(
            filepath=FBX, use_selection=True,
            object_types={"ARMATURE", "MESH"}, apply_unit_scale=True,
            apply_scale_options="FBX_SCALE_ALL", use_space_transform=True,
            bake_space_transform=False, add_leaf_bones=False,
            use_armature_deform_only=True, armature_nodetype="NULL",
            bake_anim=False, mesh_smooth_type="FACE", use_mesh_modifiers=True,
            path_mode="AUTO")
    return {
        "sha256": sha256(FBX),
        "mesh_object_count": sum(obj.type == "MESH" for obj in objects),
        "armature_object_count": sum(obj.type == "ARMATURE" for obj in objects),
    }


def verify_export():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=FBX)
    meshes = [obj for obj in bpy.context.scene.objects if obj.type == "MESH"]
    armatures = [obj for obj in bpy.context.scene.objects if obj.type == "ARMATURE"]
    base = bpy.data.objects[BASE]
    head_slot = next(index for index, material in enumerate(base.data.materials)
                     if material.name.startswith("PBR_Roamer_Medium_Head"))
    return {
        "mesh_object_count": len(meshes),
        "armature_object_count": len(armatures),
        "bone_count": len(armatures[0].data.bones),
        "base_topology": topology(base.data),
        "head_face_count": sum(
            polygon.material_index == head_slot for polygon in base.data.polygons),
    }


def main():
    os.makedirs(os.path.dirname(AUDIT), exist_ok=True)
    bpy.ops.wm.open_mainfile(filepath=OFFICIAL)
    scene = bpy.context.scene
    obj = scene.objects[BASE]
    audit = apply(obj)
    coordinates = [vertex.co.copy() for vertex in obj.data.vertices]
    scene["approved_medium_eye_pattern"] = "Aerospace dual separated optics v1"
    scene["official_revision"] = "Medium_v8_AerospaceDualOptics"
    bpy.ops.wm.save_as_mainfile(filepath=OFFICIAL)

    bpy.ops.wm.open_mainfile(filepath=COMPARISON)
    comparison = bpy.context.scene
    target = comparison.objects[BASE]
    if len(target.data.vertices) != len(coordinates):
        raise RuntimeError("Comparison topology no longer matches canonical")
    for vertex, coordinate in zip(target.data.vertices, coordinates):
        vertex.co = coordinate
    target.data.update(calc_edges=True)
    comparison["approved_medium_eye_pattern"] = (
        "Aerospace dual separated optics v1")
    comparison["comparison_medium"] = (
        "OFFICIAL_Medium.blend / Aerospace Dual Optics v1")
    bpy.ops.wm.save_as_mainfile(filepath=COMPARISON)

    bpy.ops.wm.open_mainfile(filepath=OFFICIAL)
    audit["unity_export"] = export_fbx(bpy.context.scene)
    bpy.context.scene["unity_exported"] = True
    bpy.context.scene["unity_export_path"] = FBX
    bpy.ops.wm.save_as_mainfile(filepath=OFFICIAL)
    audit["unity_export_verification"] = verify_export()
    with open(AUDIT, "w", encoding="utf-8") as handle:
        json.dump(audit, handle, indent=2, sort_keys=True)
        handle.write("\n")
    print("DUAL_OPTICS_AUDIT=" + json.dumps(audit, sort_keys=True))


if __name__ == "__main__":
    main()
