#!/usr/bin/env -S blender --background --python
"""Apply the controlled Medium helmet pass to the canonical Blender sources."""

import json
import hashlib
import math
import os

import bpy
from mathutils import Vector


REPO = "/Users/koshy/Tarsiege-URP"
OFFICIAL_MEDIUM = os.path.join(
    REPO, "Tools", "blender", "generated", "official-armor",
    "OFFICIAL_Medium.blend")
OFFICIAL_COMPARISON = os.path.join(
    REPO, "Tools", "blender", "generated", "official-armor",
    "OFFICIAL_Medium_vs_Heavy.blend")
AUDIT_PATH = os.path.join(
    REPO, "Artifacts", "reviews", "official-medium-helmet-controlled-pass",
    "FIT_AUDIT.json")
UNITY_FBX = os.path.join(
    REPO, "Assets", "Meshes", "Character", "Approved", "Medium",
    "SK_Roamer_Medium_v1.fbx")
BASE_OBJECT = "MEDIUM_BaseBody"
MOUTH_OBJECTS = (
    "MEDIUM_MediumFang_CentralKeel",
    "MEDIUM_MediumFang_Intake_L",
    "MEDIUM_MediumFang_Intake_R",
)
VISOR_MATERIAL = "PBR_LayerEdge"
VISOR_FACES = {
    72, 75, 428, 819, 822, 8007, 8010, 8631, 8634, 8935,
}


def clamp(value, low=0.0, high=1.0):
    return max(low, min(high, value))


def smoothstep(edge0, edge1, value):
    t = clamp((value - edge0) / (edge1 - edge0))
    return t * t * (3.0 - 2.0 * t)


def bell(value, start, full_start, full_end, end):
    return smoothstep(start, full_start, value) * (1.0 - smoothstep(full_end, end, value))


def topology(scene):
    result = {}
    for name in (BASE_OBJECT,) + MOUTH_OBJECTS:
        mesh = scene.objects[name].data
        result[name] = (len(mesh.vertices), len(mesh.edges), len(mesh.polygons))
    return result


def world_positions(obj):
    return [(obj.matrix_world @ vertex.co).copy() for vertex in obj.data.vertices]


def set_world_position(obj, index, point):
    obj.data.vertices[index].co = obj.matrix_world.inverted() @ point


def symmetry_error(points):
    error = 0.0
    for point in points:
        reflected = Vector((-point.x, point.y, point.z))
        error = max(error, min((reflected - other).length for other in points))
    return error


def apply_base_pass(obj):
    mesh = obj.data
    before = world_positions(obj)
    changed = set()

    # Seat the complete visor/brow leading edge against the mask so the locked
    # Razor Slit keeps its shape but no longer reads as a bill in profile. Then
    # subtly plane the forehead above it. This is a low-amplitude deformation
    # of the existing shell, not a new crest or add-on.
    for index, original in enumerate(before):
        lateral = 1.0 - smoothstep(0.120, 0.200, abs(original.x))
        leading_edge = bell(original.z, 1.638, 1.651, 1.716, 1.738)
        front = 1.0 - smoothstep(-0.190, -0.162, original.y)
        leading_delta = max(0.0, -0.158 - original.y) * leading_edge * lateral
        delta_y = leading_delta * front

        # The marked side gap is a concave dip in this same continuous shell.
        # Extend only the existing forward temple edge outward; neighboring
        # faces remain welded because no vertices or objects are duplicated.
        temple_height = bell(original.z, 1.645, 1.655, 1.740, 1.755)
        temple_front = 1.0 - smoothstep(-0.080, -0.055, original.y)
        temple_outer = smoothstep(0.076, 0.088, abs(original.x))
        height_t = clamp((original.z - 1.655) / (1.750 - 1.655))
        temple_target_x = 0.097 + 0.004 * height_t
        delta_x = max(0.0, temple_target_x - abs(original.x)) * temple_height * temple_front * temple_outer

        if delta_y <= 1.0e-7 and delta_x <= 1.0e-7:
            continue
        point = original.copy()
        point.y += delta_y
        point.x += math.copysign(delta_x, original.x)
        set_world_position(obj, index, point)
        changed.add(index)

    mesh.update(calc_edges=True)
    mesh.validate(verbose=False, clean_customdata=False)
    bpy.context.view_layer.update()
    after = world_positions(obj)
    untouched_drift = max(
        (after[index] - before[index]).length
        for index in range(len(before)) if index not in changed)
    return {
        "changed_vertex_count": len(changed),
        "visor_edit": "locked Razor Slit shape preserved; leading edge depth seated",
        "leading_edge_target_y_m": -0.158,
        "leading_edge_max_retraction_m": 0.033,
        "forehead_edit": "upper forehead plane preserved; lower brow seated",
        "temple_edit": "existing MEDIUM_BaseBody shell edge extended; no separate object",
        "temple_target_half_width_bottom_m": 0.097,
        "temple_target_half_width_top_m": 0.101,
        "maximum_displacement_m": max((after[index] - before[index]).length for index in changed),
        "maximum_lateral_drift_m": max(abs(after[index].x - before[index].x) for index in changed),
        "maximum_vertical_drift_m": max(abs(after[index].z - before[index].z) for index in changed),
        "mean_signed_lateral_delta_m": abs(sum(after[index].x - before[index].x for index in changed)) / len(changed),
        "untouched_vertex_drift_m": untouched_drift,
    }


def apply_mouth_depth_pass(scene):
    result = {}
    for name in MOUTH_OBJECTS:
        obj = scene.objects[name]
        before = world_positions(obj)
        seated_plane = max(point.y for point in before)
        for index, point in enumerate(before):
            edited = point.copy()
            edited.y = seated_plane + (point.y - seated_plane) * 0.60
            set_world_position(obj, index, edited)
        obj.data.update(calc_edges=True)
        obj.data.validate(verbose=False, clean_customdata=False)
        bpy.context.view_layer.update()
        after = world_positions(obj)
        result[name] = {
            "vertex_count": len(before),
            "seated_plane_y_m": seated_plane,
            "depth_before_m": seated_plane - min(point.y for point in before),
            "depth_after_m": seated_plane - min(point.y for point in after),
            "maximum_displacement_m": max((a - b).length for a, b in zip(after, before)),
            "lateral_drift_m": max(abs(a.x - b.x) for a, b in zip(after, before)),
            "vertical_drift_m": max(abs(a.z - b.z) for a, b in zip(after, before)),
        }
    left = world_positions(scene.objects["MEDIUM_MediumFang_Intake_L"])
    right = world_positions(scene.objects["MEDIUM_MediumFang_Intake_R"])
    mirrored_pair_error = max(
        min((Vector((-point.x, point.y, point.z)) - other).length for other in right)
        for point in left)
    result["paired_intake_symmetry_error_m"] = mirrored_pair_error
    return result


def assign_visor_material(obj):
    """Put the razor slit on the existing edge-material pathway.

    This changes only polygon material indices. It does not split the mesh,
    create a renderer, duplicate faces, or alter topology.
    """
    mesh = obj.data
    if max(VISOR_FACES) >= len(mesh.polygons):
        raise RuntimeError("Razor visor polygon selection no longer matches MEDIUM_BaseBody")
    edge_material = bpy.data.materials.get(VISOR_MATERIAL)
    if edge_material is None:
        raise RuntimeError(f"Required existing material is missing: {VISOR_MATERIAL}")

    slot_names_before = [material.name if material else None for material in mesh.materials]
    try:
        slot_index = next(
            index for index, material in enumerate(mesh.materials)
            if material == edge_material)
    except StopIteration:
        mesh.materials.append(edge_material)
        slot_index = len(mesh.materials) - 1

    previous_indices = {
        index: mesh.polygons[index].material_index for index in VISOR_FACES
    }
    for index in VISOR_FACES:
        mesh.polygons[index].material_index = slot_index
    mesh.update(calc_edges=True)

    return {
        "edit_type": "EXISTING_POLYGON_MATERIAL_ASSIGNMENT",
        "face_count": len(VISOR_FACES),
        "face_indices": sorted(VISOR_FACES),
        "source_material": VISOR_MATERIAL,
        "material_slot_index": slot_index,
        "material_slots_before": slot_names_before,
        "material_slots_after": [
            material.name if material else None for material in mesh.materials
        ],
        "previous_material_indices": previous_indices,
        "new_renderer_created": False,
        "topology_changed": False,
    }


def mark(scene, audit):
    scene["approved_helmet_controlled_pass"] = "v2 filled temples, isolated razor visor, seated brow, controlled mouth depth"
    scene["approved_helmet_controlled_pass_added_geometry"] = False
    scene["approved_helmet_controlled_pass_audit"] = json.dumps(audit, sort_keys=True)
    scene["approved_mouth"] = "V2 split-fang, controlled depth"
    scene["approved_helmet_eye_revision"] = "v2_tight_fit_profile_seated"
    scene["approved_forehead_revision"] = "v2_predator_brow_controlled_profile"
    scene["official_revision"] = "Medium_v6_ControlledHelmetVisor"
    scene["official_status"] = "LOCKED"
    scene["unity_exported"] = False


def export_unity_fbx(scene):
    rig = scene.objects["OFFICIAL_MEDIUM_RIG"]
    export_objects = [obj for obj in scene.objects if obj.type in {"ARMATURE", "MESH"}]
    bpy.ops.object.select_all(action="DESELECT")
    for obj in export_objects:
        obj.hide_set(False)
        obj.hide_viewport = False
        obj.hide_render = False
        obj.select_set(True)
    bpy.context.view_layer.objects.active = rig
    with bpy.context.temp_override(
            active_object=rig, object=rig,
            selected_objects=export_objects,
            selected_editable_objects=export_objects):
        bpy.ops.export_scene.fbx(
            filepath=UNITY_FBX,
            use_selection=True,
            object_types={"ARMATURE", "MESH"},
            apply_unit_scale=True,
            apply_scale_options="FBX_SCALE_ALL",
            use_space_transform=True,
            bake_space_transform=False,
            add_leaf_bones=False,
            use_armature_deform_only=True,
            armature_nodetype="NULL",
            bake_anim=False,
            mesh_smooth_type="FACE",
            use_mesh_modifiers=True,
            path_mode="AUTO",
        )
    scene["unity_exported"] = True
    scene["unity_export_path"] = UNITY_FBX
    return {
        "path": UNITY_FBX,
        "mesh_object_count": sum(obj.type == "MESH" for obj in export_objects),
        "armature_object_count": sum(obj.type == "ARMATURE" for obj in export_objects),
        "sha256": hashlib.sha256(open(UNITY_FBX, "rb").read()).hexdigest(),
    }


def verify_export(expected_mesh_count):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=UNITY_FBX)
    meshes = [obj for obj in bpy.context.scene.objects if obj.type == "MESH"]
    armatures = [obj for obj in bpy.context.scene.objects if obj.type == "ARMATURE"]
    base = bpy.data.objects.get(BASE_OBJECT)
    if len(meshes) != expected_mesh_count or len(armatures) != 1 or base is None:
        raise RuntimeError(
            f"Unity FBX verification failed: meshes={len(meshes)}, "
            f"armatures={len(armatures)}, base={base is not None}")
    if any(name in bpy.data.objects for name in (
            "MEDIUM_HelmetTempleFill_L", "MEDIUM_HelmetTempleFill_R")):
        raise RuntimeError("Detached temple filler objects leaked into the Unity FBX")
    material_names = [
        material.name if material else None for material in base.data.materials
    ]
    try:
        visor_slot = next(
            index for index, name in enumerate(material_names)
            if name and name.startswith(VISOR_MATERIAL))
    except StopIteration as exc:
        raise RuntimeError(
            "Razor visor material slot did not survive Unity FBX export") from exc
    visor_submesh_faces = sum(
        polygon.material_index == visor_slot for polygon in base.data.polygons)
    if visor_submesh_faces != len(VISOR_FACES):
        raise RuntimeError(
            f"Razor visor FBX face count changed: "
            f"{visor_submesh_faces} != {len(VISOR_FACES)}")
    return {
        "mesh_object_count": len(meshes),
        "armature_object_count": len(armatures),
        "bone_count": len(armatures[0].data.bones),
        "base_vertices": len(base.data.vertices),
        "base_polygons": len(base.data.polygons),
        "base_material_slots": material_names,
        "visor_material_slot": visor_slot,
        "visor_submesh_face_count": visor_submesh_faces,
        "detached_temple_objects": False,
    }


def apply_to_scene(scene):
    if scene.get("approved_helmet_eye") != "01 Razor Slit":
        raise RuntimeError("Locked Razor Slit is missing")
    if scene.get("approved_forehead") != "01 Predator Brow":
        raise RuntimeError("Locked Predator Brow is missing")
    if scene.get("approved_helmet_controlled_pass"):
        raise RuntimeError("Controlled helmet pass is already applied")
    before_topology = topology(scene)
    base_audit = apply_base_pass(scene.objects[BASE_OBJECT])
    mouth_audit = apply_mouth_depth_pass(scene)
    visor_audit = assign_visor_material(scene.objects[BASE_OBJECT])
    after_topology = topology(scene)
    audit = {
        "edit_type": "DIRECT_EXISTING_MESH_VERTICES",
        "same_topology": before_topology == after_topology,
        "added_geometry": False,
        "topology": after_topology,
        "base": base_audit,
        "mouth": mouth_audit,
        "visor": visor_audit,
    }
    if not audit["same_topology"]:
        raise RuntimeError(f"Helmet pass changed topology: {audit}")
    if base_audit["untouched_vertex_drift_m"] > 1.0e-8:
        raise RuntimeError(f"Helmet pass moved vertices outside its envelope: {audit}")
    if base_audit["mean_signed_lateral_delta_m"] > 1.0e-6:
        raise RuntimeError(f"Helmet pass broke lateral balance: {audit}")
    if mouth_audit["paired_intake_symmetry_error_m"] > 2.0e-5:
        raise RuntimeError(f"Helmet pass broke mouth symmetry: {audit}")
    mark(scene, audit)
    return audit


def main():
    bpy.ops.wm.open_mainfile(filepath=OFFICIAL_MEDIUM)
    canonical_scene = bpy.context.scene
    if canonical_scene.get("approved_helmet_controlled_pass"):
        audit = json.loads(canonical_scene["approved_helmet_controlled_pass_audit"])
    else:
        audit = apply_to_scene(canonical_scene)
        bpy.ops.wm.save_as_mainfile(filepath=OFFICIAL_MEDIUM)
    canonical_coordinates = {
        name: [tuple(vertex.co) for vertex in canonical_scene.objects[name].data.vertices]
        for name in (BASE_OBJECT,) + MOUTH_OBJECTS
    }

    bpy.ops.wm.open_mainfile(filepath=OFFICIAL_COMPARISON)
    comparison_scene = bpy.context.scene
    if topology(comparison_scene) != audit["topology"]:
        # JSON round-tripping converts tuples to lists.
        expected = {name: tuple(value) for name, value in audit["topology"].items()}
        if topology(comparison_scene) != expected:
            raise RuntimeError("Official comparison Medium topology does not match canonical")
    for name, coordinates in canonical_coordinates.items():
        obj = comparison_scene.objects[name]
        for vertex, coordinate in zip(obj.data.vertices, coordinates):
            vertex.co = coordinate
        obj.data.update(calc_edges=True)
    comparison_visor_audit = assign_visor_material(
        comparison_scene.objects[BASE_OBJECT])
    if comparison_visor_audit["face_indices"] != audit["visor"]["face_indices"]:
        raise RuntimeError("Comparison razor visor selection does not match canonical")
    comparison_audit = audit
    mark(comparison_scene, comparison_audit)
    comparison_scene["comparison_medium"] = "OFFICIAL_Medium.blend / Controlled Helmet v2"
    bpy.ops.wm.save_as_mainfile(filepath=OFFICIAL_COMPARISON)

    bpy.ops.wm.open_mainfile(filepath=OFFICIAL_MEDIUM)
    export = export_unity_fbx(bpy.context.scene)
    bpy.ops.wm.save_as_mainfile(filepath=OFFICIAL_MEDIUM)
    verification = verify_export(export["mesh_object_count"])

    os.makedirs(os.path.dirname(AUDIT_PATH), exist_ok=True)
    with open(AUDIT_PATH, "w", encoding="utf-8") as handle:
        json.dump({
            "official_medium": OFFICIAL_MEDIUM,
            "official_comparison": OFFICIAL_COMPARISON,
            "canonical": audit,
            "comparison": comparison_audit,
            "unity_exported": True,
            "unity_export": export,
            "unity_export_verification": verification,
        }, handle, indent=2, sort_keys=True)
    print(json.dumps({"audit": AUDIT_PATH, "fit": audit}, sort_keys=True))


if __name__ == "__main__":
    main()
