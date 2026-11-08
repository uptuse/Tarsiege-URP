#!/usr/bin/env -S blender --background --python
"""Build the isolated Roamer Medium head atlas layout and export Unity FBX.

The pass changes only UV loops and polygon material assignments for the
approved helmet/neck/fang faces. Geometry, topology, skin weights, body UVs,
armature data, and object transforms are audit-locked.
"""

import hashlib
import json
import math
import os
from array import array

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree


REPO = "/Users/koshy/Tarsiege-URP"
OFFICIAL_MEDIUM = os.path.join(
    REPO, "Tools/blender/generated/official-armor/OFFICIAL_Medium.blend")
OFFICIAL_COMPARISON = os.path.join(
    REPO, "Tools/blender/generated/official-armor/OFFICIAL_Medium_vs_Heavy.blend")
UNITY_FBX = os.path.join(
    REPO, "Assets/Meshes/Character/Approved/Medium/SK_Roamer_Medium_v1.fbx")
REVIEW_ROOT = os.path.join(
    REPO, "Artifacts/reviews/roamer-medium-head-pbr")
GEOMETRY_JSON = os.path.join(REVIEW_ROOT, "HEAD_ATLAS_GEOMETRY.json")
AUDIT_JSON = os.path.join(REVIEW_ROOT, "HEAD_GEOMETRY_AUDIT.json")
PRESERVED_PROJECTION = os.path.join(
    REPO, "Artifacts/reviews/roamer-medium-head-decals/HEAD_DECAL_PROJECTION.json")

BASE_OBJECT = "MEDIUM_BaseBody"
MOUTH_OBJECTS = (
    "MEDIUM_MediumFang_CentralKeel",
    "MEDIUM_MediumFang_Intake_L",
    "MEDIUM_MediumFang_Intake_R",
)
HEAD_MATERIAL = "PBR_Roamer_Medium_Head"
SOURCE_IMAGE = "T_Tactical_BaseColor_GalePaint.png"
VISOR_FACES = {72, 75, 428, 819, 822, 8007, 8010, 8631, 8634, 8935}
INTAKE_GLOW_FACES = {1, 2, 16, 26, 37, 57, 70, 80}
ORIGINAL_BASE_FACE_COUNT = 14844
HELMET_FACE_COUNT = 1176
HEAD_UNION_FACE_COUNT = 1320
ATLAS_SIZE = 2048
UV_MARGIN = 20.0 / ATLAS_SIZE


def sha256(path):
    with open(path, "rb") as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def topology(objects):
    return {
        obj.name: (len(obj.data.vertices), len(obj.data.edges), len(obj.data.polygons))
        for obj in objects
    }


def coordinate_digest(objects):
    digest = hashlib.sha256()
    for obj in objects:
        digest.update(obj.name.encode("utf-8"))
        for vertex in obj.data.vertices:
            digest.update(array("f", tuple(vertex.co)).tobytes())
    return digest.hexdigest()


def weight_digest(objects):
    digest = hashlib.sha256()
    for obj in objects:
        digest.update(obj.name.encode("utf-8"))
        for vertex in obj.data.vertices:
            for group in sorted(vertex.groups, key=lambda item: item.group):
                digest.update(f"{vertex.index}:{group.group}:{group.weight:.9f};".encode())
    return digest.hexdigest()


def active_uv(obj):
    layer = obj.data.uv_layers.active
    if layer is None:
        raise RuntimeError(f"Missing active UV map: {obj.name}")
    return layer


def body_uv_digest(obj, selected_faces):
    digest = hashlib.sha256()
    uv = active_uv(obj).data
    for polygon in obj.data.polygons:
        if polygon.index in selected_faces:
            continue
        for loop_index in polygon.loop_indices:
            digest.update(array("f", tuple(uv[loop_index].uv)).tobytes())
    return digest.hexdigest()


def group_weights(obj, group_name):
    group_index = obj.vertex_groups[group_name].index
    return {
        vertex.index: max(
            [item.weight for item in vertex.groups if item.group == group_index] or [0.0])
        for vertex in obj.data.vertices
    }


def select_head_faces(base):
    head_weights = group_weights(base, "head.x")
    neck_weights = group_weights(base, "c_subneck_1.x")
    helmet = {
        polygon.index for polygon in base.data.polygons
        if all(head_weights[index] >= 0.5 for index in polygon.vertices)
    }
    neck = {
        polygon.index for polygon in base.data.polygons
        if sum(neck_weights[index] for index in polygon.vertices) /
           len(polygon.vertices) >= 0.05
    }
    if len(helmet) != HELMET_FACE_COUNT or len(neck) != 144 or helmet & neck:
        raise RuntimeError(
            f"Head selection contract changed: helmet={len(helmet)}, "
            f"neck={len(neck)}, overlap={len(helmet & neck)}")
    if not VISOR_FACES <= helmet:
        raise RuntimeError("Locked Razor Slit faces left the head-weighted shell")
    return helmet, neck, helmet | neck


def image_sampler():
    source = bpy.data.images.get(SOURCE_IMAGE)
    if source is None:
        raise RuntimeError(f"Missing authored segmentation image: {SOURCE_IMAGE}")
    image = source.copy()
    image.scale(512, 512)
    width, height = image.size
    pixels = array("f", [0.0]) * (width * height * 4)
    image.pixels.foreach_get(pixels)
    bpy.data.images.remove(image)

    def sample(uv):
        x = min(width - 1, max(0, int((uv.x % 1.0) * width)))
        y = min(height - 1, max(0, int((uv.y % 1.0) * height)))
        offset = (y * width + x) * 4
        return tuple(pixels[offset + channel] for channel in range(3))

    return sample


def classify_faces(base, helmet, neck):
    sample = image_sampler()
    uv = active_uv(base).data
    preserved = {}
    if os.path.exists(PRESERVED_PROJECTION):
        with open(PRESERVED_PROJECTION, "r", encoding="utf-8") as handle:
            projection = json.load(handle)
        preserved = {
            entry["face"]: entry["zone"]
            for entry in projection["triangles"]
            if entry["object"] == BASE_OBJECT and
            entry["face"] < ORIGINAL_BASE_FACE_COUNT
        }
    zones = {}
    source_luminance = {}
    for face_index in sorted(helmet | neck):
        polygon = base.data.polygons[face_index]
        colors = [sample(uv[index].uv) for index in polygon.loop_indices]
        color = tuple(
            sum(value[channel] for value in colors) / len(colors)
            for channel in range(3))
        luminance = 0.2126 * color[0] + 0.7152 * color[1] + 0.0722 * color[2]
        source_luminance[face_index] = luminance
        if face_index >= ORIGINAL_BASE_FACE_COUNT:
            zone = "shell"
        elif face_index in preserved:
            zone = preserved[face_index]
        elif face_index in VISOR_FACES:
            zone = "visor"
        elif face_index in neck:
            zone = "neck"
        elif luminance >= 0.32:
            zone = "shell"
        else:
            zone = "graphite"
        zones[(base.name, face_index)] = zone
    return zones, source_luminance


def classify_mouth(objects, zones):
    counts = {}
    for obj in objects:
        edge_indices = {
            index for index, material in enumerate(obj.data.materials)
            if material and "LayerEdge" in material.name
        }
        for polygon in obj.data.polygons:
            if obj.name == "MEDIUM_MediumFang_CentralKeel":
                zone = "fang"
            elif (obj.name != "MEDIUM_MediumFang_CentralKeel" and
                  (polygon.material_index in edge_indices or
                   polygon.index in INTAKE_GLOW_FACES)):
                zone = "intake_glow"
            else:
                zone = "mouth"
            zones[(obj.name, polygon.index)] = zone
            counts[zone] = counts.get(zone, 0) + 1
    return counts


def head_material():
    material = bpy.data.materials.get(HEAD_MATERIAL)
    if material is None:
        material = bpy.data.materials.new(HEAD_MATERIAL)
    material.diffuse_color = (0.5, 0.5, 0.5, 1.0)
    material.use_nodes = True
    return material


def assign_materials(base, mouth_objects, selected_faces, material):
    try:
        head_slot = next(
            index for index, item in enumerate(base.data.materials)
            if item == material)
    except StopIteration:
        base.data.materials.append(material)
        head_slot = len(base.data.materials) - 1
    for face_index in selected_faces:
        base.data.polygons[face_index].material_index = head_slot
    for obj in mouth_objects:
        obj.data.materials.clear()
        obj.data.materials.append(material)
        for polygon in obj.data.polygons:
            polygon.material_index = 0
        obj.data.update(calc_edges=True)
    base.data.update(calc_edges=True)
    return head_slot


def smart_project(base, mouth_objects, selected_faces):
    objects = [base] + list(mouth_objects)
    bpy.ops.object.mode_set(mode="OBJECT") if bpy.context.object and bpy.context.object.mode != "OBJECT" else None
    bpy.ops.object.select_all(action="DESELECT")
    for obj in objects:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = base
    bpy.context.tool_settings.mesh_select_mode = (False, False, True)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="DESELECT")
    bpy.ops.object.mode_set(mode="OBJECT")
    for obj in objects:
        for polygon in obj.data.polygons:
            polygon.select = obj != base or polygon.index in selected_faces
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.uv.smart_project(
        angle_limit=math.radians(50.0),
        margin_method="SCALED",
        rotate_method="AXIS_ALIGNED_Y",
        island_margin=UV_MARGIN,
        area_weight=0.5,
        correct_aspect=True,
        scale_to_bounds=True,
    )
    bpy.ops.object.mode_set(mode="OBJECT")
    for obj in objects:
        for polygon in obj.data.polygons:
            polygon.select = False
    bpy.context.view_layer.update()


def combined_bvh(scene):
    vertices = []
    polygons = []
    for obj in scene.objects:
        if obj.type != "MESH":
            continue
        offset = len(vertices)
        vertices.extend(obj.matrix_world @ vertex.co for vertex in obj.data.vertices)
        polygons.extend(
            tuple(offset + index for index in polygon.vertices)
            for polygon in obj.data.polygons)
    return BVHTree.FromPolygons(vertices, polygons, all_triangles=False)


def hemisphere_directions(normal, count=20):
    tangent = normal.orthogonal().normalized()
    bitangent = normal.cross(tangent).normalized()
    result = []
    golden = math.pi * (3.0 - math.sqrt(5.0))
    for index in range(count):
        z = (index + 0.5) / count
        radius = math.sqrt(max(0.0, 1.0 - z * z))
        angle = index * golden
        direction = (
            tangent * (math.cos(angle) * radius) +
            bitangent * (math.sin(angle) * radius) +
            normal * z)
        result.append(direction.normalized())
    return result


def vertex_metrics(scene, objects, selected_by_object):
    bvh = combined_bvh(scene)
    metrics = {}
    for obj in objects:
        selected_vertices = {
            index
            for face_index in selected_by_object[obj.name]
            for index in obj.data.polygons[face_index].vertices
        }
        normal_matrix = obj.matrix_world.to_3x3()
        incident = {index: [] for index in selected_vertices}
        for polygon in obj.data.polygons:
            for index in polygon.vertices:
                if index in incident:
                    incident[index].append((normal_matrix @ polygon.normal).normalized())
        for index in sorted(selected_vertices):
            vertex = obj.data.vertices[index]
            point = obj.matrix_world @ vertex.co
            normal = (normal_matrix @ vertex.normal).normalized()
            occlusion = 0.0
            for direction in hemisphere_directions(normal):
                hit, _normal, _face, distance = bvh.ray_cast(
                    point + normal * 0.0015, direction, 0.18)
                if hit is not None:
                    occlusion += max(0.0, 1.0 - distance / 0.18)
            occlusion /= 20.0
            ao = max(0.22, 1.0 - occlusion * 0.82)
            angles = [normal.angle(face_normal) for face_normal in incident[index]]
            curvature = min(1.0, (sum(angles) / max(1, len(angles))) /
                            math.radians(38.0))
            metrics[(obj.name, index)] = (ao, curvature)
    return metrics


def atlas_geometry(scene, objects, selected_by_object, zones):
    metrics = vertex_metrics(scene, objects, selected_by_object)
    triangles = []
    zone_counts = {}
    for obj in objects:
        uv = active_uv(obj).data
        for face_index in sorted(selected_by_object[obj.name]):
            polygon = obj.data.polygons[face_index]
            if len(polygon.vertices) != 3:
                raise RuntimeError(f"Head atlas expects triangles: {obj.name}:{face_index}")
            zone = zones[(obj.name, face_index)]
            zone_counts[zone] = zone_counts.get(zone, 0) + 1
            triangle = {
                "object": obj.name,
                "face": face_index,
                "zone": zone,
                "uv": [list(uv[index].uv) for index in polygon.loop_indices],
                "ao": [metrics[(obj.name, index)][0] for index in polygon.vertices],
                "curvature": [metrics[(obj.name, index)][1] for index in polygon.vertices],
            }
            triangles.append(triangle)
    return {
        "atlas_size": ATLAS_SIZE,
        "uv_margin_pixels": UV_MARGIN * ATLAS_SIZE,
        "triangles": triangles,
        "zone_face_counts": zone_counts,
    }


def copy_mesh_contract(source_objects):
    result = {}
    for obj in source_objects:
        result[obj.name] = {
            "coordinates": [tuple(vertex.co) for vertex in obj.data.vertices],
            "uv": [tuple(loop.uv) for loop in active_uv(obj).data],
            "material_names": [
                material.name if material else None for material in obj.data.materials],
            "material_indices": [polygon.material_index for polygon in obj.data.polygons],
        }
    return result


def apply_mesh_contract(scene, contract):
    for name, data in contract.items():
        obj = scene.objects[name]
        if (len(obj.data.vertices) != len(data["coordinates"]) or
                len(obj.data.polygons) != len(data["material_indices"]) or
                len(active_uv(obj).data) != len(data["uv"])):
            raise RuntimeError(f"Comparison topology mismatch: {name}")
        for vertex, coordinate in zip(obj.data.vertices, data["coordinates"]):
            vertex.co = coordinate
        for loop, uv in zip(active_uv(obj).data, data["uv"]):
            loop.uv = uv
        obj.data.materials.clear()
        for material_name in data["material_names"]:
            material = bpy.data.materials.get(material_name)
            if material is None:
                material = bpy.data.materials.new(material_name)
            obj.data.materials.append(material)
        for polygon, material_index in zip(
                obj.data.polygons, data["material_indices"]):
            polygon.material_index = material_index
        obj.data.update(calc_edges=True)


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
            active_object=rig, object=rig, selected_objects=export_objects,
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
    return {
        "path": UNITY_FBX,
        "mesh_object_count": sum(obj.type == "MESH" for obj in export_objects),
        "armature_object_count": sum(obj.type == "ARMATURE" for obj in export_objects),
        "sha256": sha256(UNITY_FBX),
    }


def verify_export(expected_meshes):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=UNITY_FBX)
    meshes = [obj for obj in bpy.context.scene.objects if obj.type == "MESH"]
    armatures = [obj for obj in bpy.context.scene.objects if obj.type == "ARMATURE"]
    base = bpy.data.objects.get(BASE_OBJECT)
    if len(meshes) != expected_meshes or len(armatures) != 1 or base is None:
        raise RuntimeError("Unity FBX import verification failed")
    material_names = [material.name for material in base.data.materials]
    if not any(name.startswith(HEAD_MATERIAL) for name in material_names):
        raise RuntimeError(f"Head material missing after FBX import: {material_names}")
    head_slot = next(
        index for index, name in enumerate(material_names)
        if name.startswith(HEAD_MATERIAL))
    head_faces = sum(
        polygon.material_index == head_slot for polygon in base.data.polygons)
    if head_faces != HEAD_UNION_FACE_COUNT:
        raise RuntimeError(f"Head submesh face count changed: {head_faces}")
    mouth_slots = {}
    for name in MOUTH_OBJECTS:
        obj = bpy.data.objects[name]
        mouth_slots[name] = [material.name for material in obj.data.materials]
        if len(obj.data.materials) != 1 or not mouth_slots[name][0].startswith(HEAD_MATERIAL):
            raise RuntimeError(f"Mouth material consolidation failed: {name}")
    return {
        "mesh_object_count": len(meshes),
        "armature_object_count": len(armatures),
        "bone_count": len(armatures[0].data.bones),
        "base_materials": material_names,
        "base_head_face_count": head_faces,
        "mouth_materials": mouth_slots,
        "detached_temple_objects": any(
            name in bpy.data.objects for name in
            ("MEDIUM_HelmetTempleFill_L", "MEDIUM_HelmetTempleFill_R")),
    }


def main():
    os.makedirs(REVIEW_ROOT, exist_ok=True)
    bpy.ops.wm.open_mainfile(filepath=OFFICIAL_MEDIUM)
    scene = bpy.context.scene
    base = scene.objects[BASE_OBJECT]
    mouth = [scene.objects[name] for name in MOUTH_OBJECTS]
    objects = [base] + mouth
    if scene.get("approved_medium_head_pbr"):
        if not scene.get("approved_medium_underbrow_fill"):
            raise RuntimeError("Medium head PBR pass is already applied")
        del scene["approved_medium_head_pbr"]
        if "approved_medium_head_pbr_audit" in scene:
            del scene["approved_medium_head_pbr_audit"]

    before_topology = topology(objects)
    before_coordinates = coordinate_digest(objects)
    before_weights = weight_digest(objects)
    helmet, neck, selected = select_head_faces(base)
    before_body_uv = body_uv_digest(base, selected)
    zones, source_luminance = classify_faces(base, helmet, neck)
    mouth_zone_counts = classify_mouth(mouth, zones)

    material = head_material()
    head_slot = assign_materials(base, mouth, selected, material)
    smart_project(base, mouth, selected)

    after_topology = topology(objects)
    after_coordinates = coordinate_digest(objects)
    after_weights = weight_digest(objects)
    after_body_uv = body_uv_digest(base, selected)
    if before_topology != after_topology:
        raise RuntimeError("Head PBR pass changed topology")
    if before_coordinates != after_coordinates:
        raise RuntimeError("Head PBR pass changed vertex coordinates")
    if before_weights != after_weights:
        raise RuntimeError("Head PBR pass changed skin weights")
    if before_body_uv != after_body_uv:
        raise RuntimeError("Head PBR pass changed body UV loops")

    selected_by_object = {BASE_OBJECT: selected}
    selected_by_object.update({obj.name: set(range(len(obj.data.polygons))) for obj in mouth})
    geometry = atlas_geometry(scene, objects, selected_by_object, zones)
    with open(GEOMETRY_JSON, "w", encoding="utf-8") as handle:
        json.dump(geometry, handle, indent=2, sort_keys=True)

    audit = {
        "edit_type": "HEAD_UV_AND_MATERIAL_ASSIGNMENT_ONLY",
        "added_geometry": False,
        "topology_unchanged": before_topology == after_topology,
        "coordinates_unchanged": before_coordinates == after_coordinates,
        "skin_weights_unchanged": before_weights == after_weights,
        "body_uv_unchanged": before_body_uv == after_body_uv,
        "topology": after_topology,
        "helmet_face_count": len(helmet),
        "neck_face_count": len(neck),
        "head_union_face_count": len(selected),
        "visor_face_count": len(VISOR_FACES),
        "mouth_face_count": sum(len(obj.data.polygons) for obj in mouth),
        "mouth_zone_counts": mouth_zone_counts,
        "head_material_slot": head_slot,
        "base_materials": [item.name for item in base.data.materials],
        "zone_face_counts": geometry["zone_face_counts"],
        "source_shell_luminance_range": [
            min(source_luminance.values()), max(source_luminance.values())],
        "atlas_size": ATLAS_SIZE,
        "uv_margin_pixels": geometry["uv_margin_pixels"],
    }
    scene["approved_medium_head_pbr"] = "v1 Heavy parity, isolated head atlas"
    scene["approved_medium_head_pbr_audit"] = json.dumps(audit, sort_keys=True)
    scene["official_revision"] = "Medium_v7_HeavyParityHeadPBR"
    bpy.ops.wm.save_as_mainfile(filepath=OFFICIAL_MEDIUM)
    contract = copy_mesh_contract(objects)

    bpy.ops.wm.open_mainfile(filepath=OFFICIAL_COMPARISON)
    comparison = bpy.context.scene
    apply_mesh_contract(comparison, contract)
    comparison["approved_medium_head_pbr"] = "v1 Heavy parity, isolated head atlas"
    comparison["approved_medium_head_pbr_audit"] = json.dumps(audit, sort_keys=True)
    comparison["comparison_medium"] = "OFFICIAL_Medium.blend / Heavy Parity Head PBR v1"
    bpy.ops.wm.save_as_mainfile(filepath=OFFICIAL_COMPARISON)

    bpy.ops.wm.open_mainfile(filepath=OFFICIAL_MEDIUM)
    export = export_unity_fbx(bpy.context.scene)
    bpy.context.scene["unity_exported"] = True
    bpy.context.scene["unity_export_path"] = UNITY_FBX
    bpy.ops.wm.save_as_mainfile(filepath=OFFICIAL_MEDIUM)
    verification = verify_export(export["mesh_object_count"])
    audit["unity_export"] = export
    audit["unity_export_verification"] = verification
    with open(AUDIT_JSON, "w", encoding="utf-8") as handle:
        json.dump(audit, handle, indent=2, sort_keys=True)
    print("HEAD_PBR_AUDIT=" + json.dumps(audit, sort_keys=True))


if __name__ == "__main__":
    main()
