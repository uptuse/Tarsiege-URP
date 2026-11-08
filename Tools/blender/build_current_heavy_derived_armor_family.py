#!/usr/bin/env -S blender --background --online-mode --python
"""Build a current-Heavy-derived Light/Medium armor family study.

This is intentionally a curiosity/concept artifact rather than a production character
replacement.  Every character surface comes from the current Breaker Heavy LOD0 mesh;
the only geometric operations are proportional morphs and duplicated/offset selections
from that same mesh.  Gale and Forge use the current live Breaker atlas family.
"""

from __future__ import annotations

import bmesh
import bpy
import hashlib
import json
import math
import os
from mathutils import Matrix, Vector


ROOT = "/Users/koshy/Tarsiege-URP"
SOURCE_FBX = os.path.join(
    ROOT, "Assets", "Meshes", "Character", "Approved", "Heavy",
    "SK_Breaker_Heavy_v1.fbx")
TEXTURE_ROOT = os.path.join(
    ROOT, "Assets", "Resources", "Textures", "Character",
    "BreakerHeavyApproved")
OUTPUT_ROOT = os.path.join(
    ROOT, "Tools", "blender", "generated", "heavy-derived-armor-family")
ARTIFACT_ROOT = os.path.join(
    ROOT, "Artifacts", "concepts", "heavy-derived-armor-family-current")
OUTPUT_BLEND = os.path.join(
    OUTPUT_ROOT, "CURRENT_HEAVY_DERIVED_LIGHT_MEDIUM_5X2.blend")


LIGHT_SPECS = [
    {
        "code": "L1", "name": "SCOUT", "height": 1.82,
        "x": [(0.00, .73), (.30, .68), (.50, .64), (.63, .60),
              (.79, .63), (1.00, .66)],
        "y": [(0.00, .78), (.50, .72), (.72, .69), (1.00, .74)],
        "bands": [(.33, .030, .050), (.57, .026, .060), (.73, .025, .045)],
        "zones": ["brow", "chest_core", "shin_front"],
        "description": "Lowest coverage; compact chevron chest and clear shin rhythm.",
    },
    {
        "code": "L2", "name": "RAIDER", "height": 1.84,
        "x": [(0.00, .75), (.30, .70), (.50, .66), (.63, .62),
              (.79, .70), (1.00, .67)],
        "y": [(0.00, .80), (.50, .75), (.72, .72), (1.00, .75)],
        "bands": [(.39, .026, .050), (.58, .022, .045), (.72, .026, .055)],
        "zones": ["brow", "shoulder_caps", "forearm_outer", "thigh_outer"],
        "description": "Aggressive arm-led silhouette with Heavy-derived shoulder shards.",
    },
    {
        "code": "L3", "name": "STRIDER", "height": 1.88,
        "x": [(0.00, .70), (.30, .64), (.50, .61), (.63, .58),
              (.79, .61), (1.00, .63)],
        "y": [(0.00, .75), (.50, .69), (.72, .66), (1.00, .70)],
        "bands": [(.20, .020, .040), (.38, .024, .060), (.56, .024, .055),
                  (.69, .022, .045), (.82, .020, .040)],
        "zones": ["brow", "sternum", "thigh_front", "calf_outer"],
        "description": "Tallest Light; narrow torso with a long vertical plate cadence.",
    },
    {
        "code": "L4", "name": "GHOST", "height": 1.80,
        "x": [(0.00, .72), (.30, .66), (.50, .62), (.63, .59),
              (.79, .64), (1.00, .62)],
        "y": [(0.00, .74), (.50, .68), (.72, .65), (1.00, .68)],
        "bands": [(.42, .030, .070), (.61, .030, .070), (.77, .025, .050)],
        "zones": ["temple", "chest_compact", "forearm_outer", "ankle_guard"],
        "description": "Graphite-forward stealth read with isolated floating plates.",
    },
    {
        "code": "L5", "name": "KESTREL", "height": 1.85,
        "x": [(0.00, .76), (.30, .70), (.50, .65), (.63, .61),
              (.79, .72), (1.00, .66)],
        "y": [(0.00, .79), (.50, .73), (.72, .70), (1.00, .73)],
        "bands": [(.35, .025, .045), (.55, .024, .050), (.67, .020, .040),
                  (.78, .022, .045)],
        "zones": ["brow", "chest_wings", "shoulder_caps", "hip_wedges",
                  "shin_front"],
        "description": "Most armored Light; swept collar and wing-like plate grouping.",
    },
]


MEDIUM_SPECS = [
    {
        "code": "M1", "name": "VANGUARD", "height": 1.98,
        "x": [(0.00, .84), (.30, .80), (.50, .77), (.63, .75),
              (.79, .83), (1.00, .80)],
        "y": [(0.00, .89), (.50, .85), (.72, .83), (1.00, .85)],
        "bands": [(.39, .025, .035), (.57, .022, .040), (.72, .020, .035)],
        "zones": ["brow", "collar", "chest_wings", "shoulder_caps",
                  "thigh_front"],
        "description": "Balanced frontline read; broad collar and restrained leg plates.",
    },
    {
        "code": "M2", "name": "SENTINEL", "height": 1.96,
        "x": [(0.00, .82), (.30, .78), (.50, .75), (.63, .72),
              (.79, .79), (1.00, .78)],
        "y": [(0.00, .87), (.50, .82), (.72, .80), (1.00, .83)],
        "bands": [(.32, .020, .030), (.47, .020, .040), (.60, .020, .045),
                  (.74, .020, .040)],
        "zones": ["brow", "sternum", "chest_split", "forearm_outer",
                  "thigh_outer", "shin_front"],
        "description": "Most segmented Medium; repeated center/limb plate intervals.",
    },
    {
        "code": "M3", "name": "WARDEN", "height": 2.00,
        "x": [(0.00, .86), (.30, .82), (.50, .79), (.63, .76),
              (.79, .81), (1.00, .79)],
        "y": [(0.00, .91), (.50, .87), (.72, .84), (1.00, .86)],
        "bands": [(.36, .022, .035), (.55, .020, .035), (.68, .020, .035)],
        "zones": ["brow", "collar", "shoulder_caps", "hip_wedges",
                  "calf_outer", "ankle_guard"],
        "description": "Utility/guard emphasis; shoulder, hip, calf, and ankle chain.",
    },
    {
        "code": "M4", "name": "CORSAIR", "height": 1.97,
        "x": [(0.00, .83), (.30, .79), (.50, .74), (.63, .70),
              (.79, .86), (1.00, .79)],
        "y": [(0.00, .88), (.50, .83), (.72, .81), (1.00, .84)],
        "bands": [(.41, .024, .040), (.61, .026, .050), (.76, .022, .040)],
        "zones": ["temple", "chest_split", "shoulder_caps", "forearm_outer",
                  "thigh_front"],
        "description": "Heavy shoulders over a tight waist; fast breacher silhouette.",
    },
    {
        "code": "M5", "name": "BASTION", "height": 2.02,
        "x": [(0.00, .88), (.30, .85), (.50, .82), (.63, .80),
              (.79, .88), (1.00, .84)],
        "y": [(0.00, .93), (.50, .90), (.72, .88), (1.00, .90)],
        "bands": [(.38, .020, .030), (.58, .020, .030), (.73, .020, .030)],
        "zones": ["brow", "collar", "chest_core", "chest_wings",
                  "shoulder_caps", "forearm_outer", "hip_wedges",
                  "thigh_front", "shin_front"],
        "description": "Highest coverage; the direct bridge between Medium and Heavy.",
    },
]


# These are not donor shapes.  They identify broad regions of the Heavy atlas
# that each option pushes into a matte recess treatment, leaving its listed lifted
# panels in the exact current Heavy faction finish.  The contrast creates genuinely
# different coverage reads without repainting or introducing a foreign asset family.
RECESS_REGIONS = {
    "L1": ["shoulders", "forearms", "thighs"],
    "L2": ["chest_outer", "shins"],
    "L3": ["shoulders", "chest_outer", "forearms", "hips"],
    "L4": ["head", "chest_all", "shoulders", "thighs", "shins"],
    "L5": ["forearms", "calves"],
    "M1": ["forearms", "shins"],
    "M2": ["shoulders", "hips"],
    "M3": ["chest_outer", "forearms", "thighs"],
    "M4": ["chest_all", "shins"],
    "M5": ["forearms"],
}


def sha256(path: str) -> str:
    digest = hashlib.sha256()
    with open(path, "rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def ensure_dirs() -> None:
    os.makedirs(OUTPUT_ROOT, exist_ok=True)
    os.makedirs(ARTIFACT_ROOT, exist_ok=True)


def clean_scene() -> None:
    if bpy.context.object and bpy.context.object.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    # Data-API removal also catches the hidden/locked source collection from a
    # previous interactive rebuild; selection-based deletion intentionally skips it.
    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    for collection in list(bpy.data.collections):
        if collection.users == 0:
            bpy.data.collections.remove(collection)
    for datablocks in (bpy.data.meshes, bpy.data.curves, bpy.data.armatures,
                       bpy.data.cameras, bpy.data.lights, bpy.data.materials):
        for block in list(datablocks):
            if block.users == 0:
                datablocks.remove(block)
    for image in list(bpy.data.images):
        if image.type not in {"RENDER_RESULT", "COMPOSITING"} and image.users == 0:
            bpy.data.images.remove(image)


def collection(name: str, parent=None):
    found = bpy.data.collections.get(name)
    if found is None:
        found = bpy.data.collections.new(name)
    parent = parent or bpy.context.scene.collection
    if found.name not in parent.children:
        parent.children.link(found)
    return found


def move_to_collection(obj, target) -> None:
    for owner in list(obj.users_collection):
        owner.objects.unlink(obj)
    target.objects.link(obj)


def socket(shader, *names):
    for name in names:
        found = shader.inputs.get(name)
        if found is not None:
            return found
    raise RuntimeError("Missing Principled socket " + "/".join(names))


def image_node(nodes, path: str, name: str, non_color=False):
    image = bpy.data.images.load(path, check_existing=True)
    # Keep the source maps absolute.  This file is generated from an interactive
    # unsaved Blender session as well as background mode; bpy.path.relpath() uses
    # the unsaved session as its base and can otherwise create a broken //Users/...
    # path before the first save.
    image.filepath = path
    image.colorspace_settings.name = "Non-Color" if non_color else "sRGB"
    node = nodes.new("ShaderNodeTexImage")
    node.image = image
    node.name = name
    return node


def current_heavy_material(team: str):
    title = team.title()
    material = bpy.data.materials.new("CURRENT_HEAVY_%s_ATLAS" % team.upper())
    material.use_nodes = True
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    nodes.clear()

    output = nodes.new("ShaderNodeOutputMaterial")
    output.location = (900, 0)
    shader = nodes.new("ShaderNodeBsdfPrincipled")
    shader.location = (600, 0)
    shader.inputs["Metallic"].default_value = .16
    shader.inputs["Roughness"].default_value = .48
    socket(shader, "Coat Weight", "Clearcoat").default_value = .10
    socket(shader, "Coat Roughness", "Clearcoat Roughness").default_value = .24
    links.new(shader.outputs["BSDF"], output.inputs["Surface"])

    base = image_node(nodes, os.path.join(
        TEXTURE_ROOT, "T_Breaker_%s_BaseColor.png" % title),
        "CURRENT %s BASE COLOR" % team.upper())
    base.location = (-900, 240)
    ao = image_node(nodes, os.path.join(
        TEXTURE_ROOT, "T_Breaker_AO.png"), "CURRENT HEAVY AO", True)
    ao.location = (-900, 40)
    multiply = nodes.new("ShaderNodeMixRGB")
    multiply.blend_type = "MULTIPLY"
    multiply.inputs[0].default_value = .72
    multiply.location = (-520, 220)
    links.new(base.outputs["Color"], multiply.inputs[1])
    links.new(ao.outputs["Color"], multiply.inputs[2])
    links.new(multiply.outputs["Color"], shader.inputs["Base Color"])

    normal = image_node(nodes, os.path.join(
        TEXTURE_ROOT, "T_Breaker_NormalGL.png"), "CURRENT HEAVY NORMAL", True)
    normal.location = (-900, -190)
    decode = nodes.new("ShaderNodeNormalMap")
    decode.inputs["Strength"].default_value = .82
    decode.location = (-500, -180)
    links.new(normal.outputs["Color"], decode.inputs["Color"])
    links.new(decode.outputs["Normal"], shader.inputs["Normal"])

    packed = image_node(nodes, os.path.join(
        TEXTURE_ROOT, "T_Breaker_%s_MetallicSmoothness.png" % title),
        "CURRENT %s METALLIC SMOOTHNESS" % team.upper(), True)
    packed.location = (-900, -430)
    separate = nodes.new("ShaderNodeSeparateColor")
    separate.location = (-520, -430)
    links.new(packed.outputs["Color"], separate.inputs["Color"])
    links.new(separate.outputs["Red"], shader.inputs["Metallic"])
    invert = nodes.new("ShaderNodeMath")
    invert.operation = "SUBTRACT"
    invert.inputs[0].default_value = 1.0
    invert.location = (-250, -390)
    links.new(packed.outputs["Alpha"], invert.inputs[1])
    links.new(invert.outputs[0], shader.inputs["Roughness"])

    emissive = image_node(nodes, os.path.join(
        TEXTURE_ROOT, "T_Breaker_%s_Emissive.png" % title),
        "CURRENT %s EMISSIVE" % team.upper(), True)
    emissive.location = (-900, -680)
    links.new(emissive.outputs["Color"],
              socket(shader, "Emission Color", "Emission"))
    socket(shader, "Emission Strength").default_value = 2.5

    material["source_family"] = "Current Breaker Heavy"
    material["faction_pathway"] = team.title()
    material["palette_contract"] = (
        "green and white" if team == "gale" else
        "near-black with orange highlights")
    return material


def flat_material(name, color, metallic=.0, roughness=.5, emission=None):
    material = bpy.data.materials.new(name)
    material.use_nodes = True
    shader = material.node_tree.nodes.get("Principled BSDF")
    shader.inputs["Base Color"].default_value = (*color, 1.0)
    shader.inputs["Metallic"].default_value = metallic
    shader.inputs["Roughness"].default_value = roughness
    if emission:
        socket(shader, "Emission Color", "Emission").default_value = (*emission, 1.0)
        socket(shader, "Emission Strength").default_value = 2.2
    return material


def import_current_heavy(source_collection):
    before = set(bpy.context.scene.objects)
    bpy.ops.import_scene.fbx(filepath=SOURCE_FBX)
    imported = [obj for obj in bpy.context.scene.objects if obj not in before]
    for obj in imported:
        move_to_collection(obj, source_collection)
    armature = next((obj for obj in imported if obj.type == "ARMATURE"), None)
    lod0 = next((obj for obj in imported
                 if obj.type == "MESH" and "LOD0" in obj.name), None)
    if armature is None or lod0 is None:
        raise RuntimeError("Current Heavy import did not expose its armature and LOD0")
    for obj in imported:
        if obj.type == "MESH":
            # The FBX carries an obsolete authoring-machine normal path.  Geometry,
            # UVs and skin data are retained; current faction materials are authored
            # below from the live BreakerHeavyApproved maps.
            obj.data.materials.clear()
        obj.hide_render = True
        obj.hide_set(True)
    for material in list(bpy.data.materials):
        if material.users == 0:
            bpy.data.materials.remove(material)
    for image in list(bpy.data.images):
        if image.type not in {"RENDER_RESULT", "COMPOSITING"} and image.users == 0:
            bpy.data.images.remove(image)
    source_collection.hide_render = True
    source_collection.hide_viewport = True
    return armature, lod0, imported


def pose_neutral(armature) -> None:
    # Breaker's imported rest pose is already useful.  A small humeral drop makes
    # silhouette comparisons readable without inventing a new pose language.
    bpy.context.view_layer.objects.active = armature
    armature.select_set(True)
    for bone_name, degrees in (("arm_stretch.l", 24.0),
                               ("arm_stretch.r", -24.0)):
        pose = armature.pose.bones.get(bone_name)
        if pose is None:
            continue
        head = pose.head.copy()
        rotation = Matrix.Rotation(math.radians(degrees), 4, "Y")
        pose.matrix = (Matrix.Translation(head) @ rotation @
                       Matrix.Translation(-head) @ pose.matrix)
    bpy.context.view_layer.update()


def baked_source_mesh(source_obj):
    depsgraph = bpy.context.evaluated_depsgraph_get()
    evaluated = source_obj.evaluated_get(depsgraph)
    mesh = bpy.data.meshes.new_from_object(
        evaluated, preserve_all_data_layers=True, depsgraph=depsgraph)
    mesh.name = "CURRENT_HEAVY_LOD0_BAKED_SOURCE"
    mesh.transform(source_obj.matrix_world)
    mesh.update()

    xs = [v.co.x for v in mesh.vertices]
    ys = [v.co.y for v in mesh.vertices]
    zs = [v.co.z for v in mesh.vertices]
    center = Vector(((min(xs) + max(xs)) * .5,
                     (min(ys) + max(ys)) * .5,
                     min(zs)))
    for vertex in mesh.vertices:
        vertex.co -= center
    mesh.update()
    return mesh


def interpolate(anchors, value: float) -> float:
    if value <= anchors[0][0]:
        return anchors[0][1]
    for (x0, y0), (x1, y1) in zip(anchors, anchors[1:]):
        if value <= x1:
            t = (value - x0) / max(1e-8, x1 - x0)
            return y0 + (y1 - y0) * t
    return anchors[-1][1]


def morph_mesh(source_mesh, spec, tier: str):
    mesh = source_mesh.copy()
    mesh.name = "%s_%s_CURRENT_HEAVY_DERIVED_GEO" % (spec["code"], spec["name"])
    minimum = min(v.co.z for v in mesh.vertices)
    maximum = max(v.co.z for v in mesh.vertices)
    source_height = maximum - minimum
    target_height = spec["height"]
    for vertex in mesh.vertices:
        point = vertex.co.copy()
        zn = max(0.0, min(1.0, (point.z - minimum) / source_height))
        sx = interpolate(spec["x"], zn)
        sy = interpolate(spec["y"], zn)
        recess = 1.0
        for band, width, depth in spec["bands"]:
            weight = math.exp(-((zn - band) / width) ** 2)
            recess *= 1.0 - depth * weight
        point.x *= sx * recess
        point.y *= sy * recess
        point.z = zn * target_height
        vertex.co = point
    mesh.materials.clear()
    mesh.update()
    mesh["tier"] = tier
    mesh["variant"] = "%s %s" % (spec["code"], spec["name"])
    mesh["source_geometry"] = SOURCE_FBX
    mesh["source_rule"] = "proportional morph of current Heavy LOD0 only"
    return mesh


def region_selected(region: str, center: Vector, normal: Vector,
                    minimum: Vector, maximum: Vector) -> bool:
    width = max(abs(minimum.x), abs(maximum.x))
    height = maximum.z - minimum.z
    zn = (center.z - minimum.z) / max(height, 1e-8)
    xn = abs(center.x) / max(width, 1e-8)
    front = center.y < -0.008 and normal.y < .45
    outer = normal.x * center.x > -.02
    if region == "head":
        return zn > .855
    if region == "shoulders":
        return .645 < zn < .845 and xn > .49 and (front or outer)
    if region == "chest_all":
        return front and .605 < zn < .825 and xn < .67
    if region == "chest_outer":
        return front and .615 < zn < .815 and .31 < xn < .69
    if region == "forearms":
        return .435 < zn < .685 and xn > .57 and outer
    if region == "hips":
        return .485 < zn < .635 and .21 < xn < .62 and (front or outer)
    if region == "thighs":
        return .325 < zn < .575 and .17 < xn < .66 and (front or outer)
    if region == "shins":
        return .085 < zn < .365 and .16 < xn < .62 and (front or outer)
    if region == "calves":
        return .105 < zn < .405 and .30 < xn < .65 and outer
    return False


def uv_face_islands(mesh):
    """Return face groups separated by the Heavy's authored UV seams."""
    uv_layer = mesh.uv_layers.active
    if uv_layer is None:
        return [[polygon.index] for polygon in mesh.polygons]
    uv_data = uv_layer.data
    edge_faces = {}
    face_uv = {}
    for polygon in mesh.polygons:
        loops = list(polygon.loop_indices)
        uv_by_vertex = {}
        for loop_index in loops:
            loop = mesh.loops[loop_index]
            uv_by_vertex[loop.vertex_index] = uv_data[loop_index].uv.copy()
        face_uv[polygon.index] = uv_by_vertex
        for loop_index in loops:
            loop = mesh.loops[loop_index]
            edge_faces.setdefault(loop.edge_index, []).append(polygon.index)

    adjacency = {polygon.index: set() for polygon in mesh.polygons}
    epsilon = 1e-5
    for linked in edge_faces.values():
        if len(linked) != 2:
            continue
        first, second = linked
        common = set(face_uv[first]).intersection(face_uv[second])
        if len(common) != 2:
            continue
        continuous = all(
            (face_uv[first][vertex] - face_uv[second][vertex]).length <= epsilon
            for vertex in common)
        if continuous:
            adjacency[first].add(second)
            adjacency[second].add(first)

    islands = []
    unvisited = set(adjacency)
    while unvisited:
        seed = unvisited.pop()
        stack = [seed]
        island = [seed]
        while stack:
            face_index = stack.pop()
            for neighbor in adjacency[face_index]:
                if neighbor in unvisited:
                    unvisited.remove(neighbor)
                    stack.append(neighbor)
                    island.append(neighbor)
        islands.append(island)
    return islands


def island_hit_fraction(mesh, island, predicate) -> float:
    hit_area = 0.0
    total_area = 0.0
    for face_index in island:
        polygon = mesh.polygons[face_index]
        area = max(polygon.area, 1e-8)
        total_area += area
        if predicate(polygon.center, polygon.normal.normalized()):
            hit_area += area
    return hit_area / max(total_area, 1e-8)


def assign_recess_indices(mesh, spec) -> None:
    minimum, maximum = mesh_bounds(mesh)
    regions = RECESS_REGIONS[spec["code"]]
    for polygon in mesh.polygons:
        polygon.material_index = 0
    for island in uv_face_islands(mesh):
        fraction = island_hit_fraction(
            mesh, island,
            lambda center, normal: any(
                region_selected(region, center, normal, minimum, maximum)
                for region in regions))
        if fraction >= .20:
            for face_index in island:
                mesh.polygons[face_index].material_index = 1
    mesh["recess_regions"] = json.dumps(regions)


def mesh_bounds(mesh):
    minimum = Vector((1e9, 1e9, 1e9))
    maximum = Vector((-1e9, -1e9, -1e9))
    for vertex in mesh.vertices:
        for axis in range(3):
            minimum[axis] = min(minimum[axis], vertex.co[axis])
            maximum[axis] = max(maximum[axis], vertex.co[axis])
    return minimum, maximum


def zone_selected(zone: str, center: Vector, normal: Vector,
                  minimum: Vector, maximum: Vector) -> bool:
    width = max(abs(minimum.x), abs(maximum.x))
    height = maximum.z - minimum.z
    zn = (center.z - minimum.z) / max(height, 1e-8)
    xn = abs(center.x) / max(width, 1e-8)
    front = center.y < -0.015 and normal.y < .35
    outer = normal.x * center.x > -0.01

    if zone == "brow":
        return front and zn > .885 and xn < .34
    if zone == "temple":
        return zn > .865 and .26 < xn < .58 and outer
    if zone == "collar":
        return front and .745 < zn < .865 and xn < .56
    if zone == "sternum":
        return front and .615 < zn < .785 and xn < .23
    if zone == "chest_core":
        return front and .625 < zn < .805 and xn < .46
    if zone == "chest_compact":
        return front and .655 < zn < .765 and xn < .34
    if zone == "chest_wings":
        return front and .635 < zn < .805 and .26 < xn < .66
    if zone == "chest_split":
        return front and .625 < zn < .805 and (.12 < xn < .50)
    if zone == "shoulder_caps":
        return .655 < zn < .835 and xn > .54 and (front or outer)
    if zone == "forearm_outer":
        return .455 < zn < .675 and xn > .62 and outer
    if zone == "hip_wedges":
        return .495 < zn < .625 and .24 < xn < .57 and (front or outer)
    if zone == "thigh_front":
        return front and .335 < zn < .555 and .20 < xn < .56
    if zone == "thigh_outer":
        return .345 < zn < .565 and .34 < xn < .68 and outer
    if zone == "shin_front":
        return front and .105 < zn < .355 and .20 < xn < .56
    if zone == "calf_outer":
        return .115 < zn < .385 and .31 < xn < .62 and outer
    if zone == "ankle_guard":
        return .035 < zn < .165 and .24 < xn < .58 and (front or outer)
    return False


def overlay_mesh(base_mesh, spec):
    overlay = base_mesh.copy()
    overlay.name = "%s_%s_HEAVY_PANEL_REUSE" % (spec["code"], spec["name"])
    minimum, maximum = mesh_bounds(overlay)
    selected = set()
    for island in uv_face_islands(overlay):
        fraction = island_hit_fraction(
            overlay, island,
            lambda center, normal: any(
                zone_selected(zone, center, normal, minimum, maximum)
                for zone in spec["zones"]))
        if fraction >= .12:
            selected.update(island)
    bm = bmesh.new()
    bm.from_mesh(overlay)
    bm.faces.ensure_lookup_table()
    remove = [face for face in bm.faces if face.index not in selected]
    bmesh.ops.delete(bm, geom=remove, context="FACES")
    loose = [vertex for vertex in bm.verts if not vertex.link_faces]
    if loose:
        bmesh.ops.delete(bm, geom=loose, context="VERTS")
    bm.to_mesh(overlay)
    bm.free()
    overlay.materials.clear()
    for polygon in overlay.polygons:
        polygon.material_index = 0
    overlay.update()
    overlay["source_rule"] = "selected faces duplicated from morphed current Heavy"
    overlay["plate_zones"] = json.dumps(spec["zones"])
    return overlay


def assign_object_materials(obj, materials) -> None:
    # Gale and Forge objects intentionally share the exact same geometry datablock.
    # The material therefore has to be object-linked or the last faction authored
    # would overwrite both pathways through the shared mesh.
    while len(obj.data.materials) < len(materials):
        obj.data.materials.append(materials[len(obj.data.materials)])
    for index, material in enumerate(materials):
        slot = obj.material_slots[index]
        slot.link = "OBJECT"
        slot.material = material
    for polygon in obj.data.polygons:
        polygon.use_smooth = True


def make_variant_objects(spec, tier, geometry, panels, material, recess_material,
                         row_collection,
                         x_position, y_position):
    team = material["faction_pathway"]
    root = bpy.data.objects.new(
        "%s_%s_%s_ROOT" % (spec["code"], spec["name"], team.upper()), None)
    row_collection.objects.link(root)
    root.location = (x_position, y_position, 0.0)
    root.rotation_euler.z = math.radians(22.0)
    root["tier"] = tier
    root["option"] = "%s %s" % (spec["code"], spec["name"])
    root["color_pathway"] = team
    root["description"] = spec["description"]

    body = bpy.data.objects.new(
        "%s_%s_%s_BODY" % (spec["code"], spec["name"], team.upper()), geometry)
    row_collection.objects.link(body)
    body.parent = root
    assign_object_materials(body, [material, recess_material])

    plate = bpy.data.objects.new(
        "%s_%s_%s_SEGMENTS" % (spec["code"], spec["name"], team.upper()), panels)
    row_collection.objects.link(plate)
    plate.parent = root
    assign_object_materials(plate, [material])
    solidify = plate.modifiers.new("Heavy-derived plate lift", "SOLIDIFY")
    solidify.thickness = .016 if tier == "Light" else .021
    solidify.offset = 1.0
    solidify.use_rim = True
    bevel = plate.modifiers.new("Plate edge softness", "BEVEL")
    bevel.width = .0045 if tier == "Light" else .006
    bevel.segments = 3
    bevel.limit_method = "ANGLE"

    return root, body, plate


def text_object(name, body, size, location, target_collection, material):
    curve = bpy.data.curves.new(name + "_DATA", "FONT")
    curve.body = body
    curve.align_x = "CENTER"
    curve.align_y = "CENTER"
    curve.size = size
    curve.extrude = .002
    curve.bevel_depth = .0006
    obj = bpy.data.objects.new(name, curve)
    target_collection.objects.link(obj)
    obj.location = location
    obj.rotation_euler.x = math.radians(90.0)
    obj.data.materials.append(material)
    return obj


def look_at(obj, target) -> None:
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat(
        "-Z", "Y").to_euler()


def setup_review_scene():
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 2560
    scene.render.resolution_y = 1100
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    scene.render.image_settings.color_mode = "RGBA"
    scene.view_settings.look = "AgX - Medium High Contrast"
    scene.render.use_file_extension = True

    world = bpy.data.worlds.new("HeavyDerivedFamilyWorld")
    world.use_nodes = True
    background = world.node_tree.nodes.get("Background")
    background.inputs["Color"].default_value = (.006, .009, .014, 1.0)
    background.inputs["Strength"].default_value = .20
    scene.world = world

    render_collection = collection("RENDER_RIG")

    def area(name, energy, size, color, location, target=(0, 0, 1.0)):
        data = bpy.data.lights.new(name, "AREA")
        data.energy = energy
        data.shape = "DISK"
        data.size = size
        obj = bpy.data.objects.new(name, data)
        render_collection.objects.link(obj)
        obj.location = location
        look_at(obj, target)
        return obj

    area("Family_Key", 1150, 4.2, (1.0, .84, .70), (-4.3, -4.7, 5.0))
    area("Family_Fill", 760, 4.7, (.40, .66, 1.0), (4.5, -2.2, 3.4))
    area("Family_Rim", 1350, 3.4, (.32, 1.0, .80), (1.2, 3.8, 4.1))
    area("Family_Top", 900, 3.5, (1.0, 1.0, 1.0), (0.0, .5, 6.0))

    camera_data = bpy.data.cameras.new("Family_Lineup_Camera")
    camera_data.type = "ORTHO"
    # In the wide review frame Blender treats ortho_scale as horizontal extent;
    # 7.4 m yields a 3.18 m vertical frame at 2560x1100.
    camera_data.ortho_scale = 7.4
    camera = bpy.data.objects.new("Family_Lineup_Camera", camera_data)
    render_collection.objects.link(camera)
    camera.location = (0.0, -9.0, 1.25)
    look_at(camera, (0.0, 0.0, 1.25))
    scene.camera = camera

    bpy.ops.mesh.primitive_plane_add(size=30, location=(0, 5.5, -.018))
    ground = bpy.context.object
    ground.name = "Family_Review_Ground"
    move_to_collection(ground, render_collection)
    ground_mat = flat_material("Family_Ground", (.025, .032, .044), 0.0, .72)
    ground.data.materials.append(ground_mat)

    return scene


def render_row(scene, row_name, row_collection, rows, title_objects):
    saved_positions = {}
    for name, data in rows.items():
        visible = name == row_name
        data["collection"].hide_render = not visible
        for root in data["roots"]:
            saved_positions[root.name] = root.location.y
            if visible:
                root.location.y = 0.0
        for label in data["labels"]:
            saved_positions[label.name] = label.location.y
            if visible:
                label.location.y = -.02
    for title in title_objects:
        saved_positions[title.name] = title.location.y
        title.hide_render = title.get("row_name") != row_name
        if not title.hide_render:
            title.location.y = -.02

    bpy.context.view_layer.update()
    path = os.path.join(ARTIFACT_ROOT, row_name.lower() + "_lineup.png")
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)

    for name, data in rows.items():
        data["collection"].hide_render = False
        for root in data["roots"]:
            root.location.y = saved_positions[root.name]
        for label in data["labels"]:
            label.location.y = saved_positions[label.name]
    for title in title_objects:
        title.location.y = saved_positions[title.name]
        title.hide_render = False
    return path


def main():
    ensure_dirs()
    clean_scene()
    scene = bpy.context.scene
    scene.name = "CURRENT_HEAVY_DERIVED_ARMOR_FAMILY"
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.length_unit = "METERS"

    source_root = collection("SOURCE_CURRENT_HEAVY_LOCKED")
    light_root = collection("LIGHT_OPTIONS_CURRENT_HEAVY_DERIVED")
    medium_root = collection("MEDIUM_OPTIONS_CURRENT_HEAVY_DERIVED")
    armature, lod0, imported = import_current_heavy(source_root)
    pose_neutral(armature)
    source_mesh = baked_source_mesh(lod0)

    materials = {
        "Gale": current_heavy_material("gale"),
        "Forge": current_heavy_material("forge"),
    }
    recess_materials = {
        "Gale": flat_material("CURRENT_HEAVY_GALE_RECESS",
                              (.018, .080, .070), .28, .62),
        "Forge": flat_material("CURRENT_HEAVY_FORGE_RECESS",
                               (.008, .010, .014), .32, .60),
    }
    label_materials = {
        "Gale": flat_material("LABEL_GALE", (.78, 1.0, .91), 0.0, .33,
                              emission=(.10, .90, .60)),
        "Forge": flat_material("LABEL_FORGE", (1.0, .64, .38), 0.0, .33,
                               emission=(1.0, .20, .02)),
    }

    row_y = {
        "LIGHT_GALE": 0.0,
        "LIGHT_FORGE": 4.0,
        "MEDIUM_GALE": 8.0,
        "MEDIUM_FORGE": 12.0,
    }
    rows = {}
    x_positions = [-2.8, -1.4, 0.0, 1.4, 2.8]
    for row_name, y_position in row_y.items():
        tier, team = row_name.split("_")
        parent = light_root if tier == "LIGHT" else medium_root
        child = collection(row_name, parent)
        rows[row_name] = {
            "collection": child,
            "roots": [],
            "labels": [],
            "team": team.title(),
            "tier": tier.title(),
            "y": y_position,
        }

    geometry_by_option = {}
    panels_by_option = {}
    for tier, specs in (("Light", LIGHT_SPECS), ("Medium", MEDIUM_SPECS)):
        for spec in specs:
            geometry = morph_mesh(source_mesh, spec, tier)
            assign_recess_indices(geometry, spec)
            panels = overlay_mesh(geometry, spec)
            geometry_by_option[spec["code"]] = geometry
            panels_by_option[spec["code"]] = panels
            for team in ("Gale", "Forge"):
                row_name = "%s_%s" % (tier.upper(), team.upper())
                row = rows[row_name]
                index = specs.index(spec)
                root, body, plate = make_variant_objects(
                    spec, tier, geometry, panels, materials[team],
                    recess_materials[team],
                    row["collection"], x_positions[index], row["y"])
                row["roots"].append(root)
                label = text_object(
                    "%s_%s_%s_LABEL" % (spec["code"], spec["name"], team.upper()),
                    "%s  %s" % (spec["code"], spec["name"]), .105,
                    (x_positions[index], row["y"] - .02,
                     spec["height"] + .16),
                    row["collection"], label_materials[team])
                row["labels"].append(label)

    title_objects = []
    for row_name, row in rows.items():
        title = text_object(
            row_name + "_TITLE",
            "%s ARMOR  /  %s PATHWAY  /  CURRENT HEAVY DNA ONLY" %
            (row["tier"].upper(), row["team"].upper()),
            .145, (0.0, row["y"] - .02, 2.52), row["collection"],
            label_materials[row["team"]])
        title["row_name"] = row_name
        title_objects.append(title)

    setup_review_scene()

    scene["study"] = "Current Heavy-derived Light and Medium armor family"
    scene["source_fbx"] = SOURCE_FBX
    scene["source_sha256"] = sha256(SOURCE_FBX)
    scene["gale_contract"] = "current green and white Heavy atlas"
    scene["forge_contract"] = "current near-black Heavy atlas with orange highlights"
    scene["geometry_contract"] = (
        "No donor geometry: proportional morphs and duplicated selected Heavy faces only")
    scene["light_options"] = json.dumps(
        [{"code": s["code"], "name": s["name"],
          "description": s["description"], "zones": s["zones"]}
         for s in LIGHT_SPECS], sort_keys=True)
    scene["medium_options"] = json.dumps(
        [{"code": s["code"], "name": s["name"],
          "description": s["description"], "zones": s["zones"]}
         for s in MEDIUM_SPECS], sort_keys=True)

    bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)
    render_paths = []
    for row_name, row in rows.items():
        render_paths.append(render_row(scene, row_name, row["collection"],
                                       rows, title_objects))
    bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)

    result = {
        "blend": OUTPUT_BLEND,
        "renders": render_paths,
        "source": SOURCE_FBX,
        "source_sha256": scene["source_sha256"],
        "light_options": [s["code"] + " " + s["name"] for s in LIGHT_SPECS],
        "medium_options": [s["code"] + " " + s["name"] for s in MEDIUM_SPECS],
        "objects": len(bpy.data.objects),
        "meshes": len(bpy.data.meshes),
        "materials": len(bpy.data.materials),
    }
    print("CURRENT_HEAVY_DERIVED_FAMILY", json.dumps(result, sort_keys=True))
    return result


if __name__ == "__main__":
    main()
