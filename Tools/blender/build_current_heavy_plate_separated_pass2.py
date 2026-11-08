#!/usr/bin/env -S blender --background --online-mode --python
"""Build a plate-separated second pass for Light Scout and Medium Bastion.

The current production Breaker Heavy remains the sole armor source.  The Heavy's
authored UV islands are classified into named anatomical plate groups, extracted as
independent objects, and floated over a proportionally narrowed Heavy-derived dark
foundation.  This makes coverage, neck treatment, spacing, and silhouette editable
without introducing donor armor geometry.
"""

from __future__ import annotations

import bmesh
import bpy
import hashlib
import importlib.util
import json
import math
import os
from mathutils import Matrix, Vector


ROOT = "/Users/koshy/Tarsiege-URP"
BASE_SCRIPT = os.path.join(
    ROOT, "Tools", "blender", "build_current_heavy_derived_armor_family.py")
SOURCE_FBX = os.path.join(
    ROOT, "Assets", "Meshes", "Character", "Approved", "Heavy",
    "SK_Breaker_Heavy_v1.fbx")
OUTPUT_ROOT = os.path.join(
    ROOT, "Tools", "blender", "generated", "heavy-derived-armor-family-pass2")
ARTIFACT_ROOT = os.path.join(
    ROOT, "Artifacts", "concepts", "heavy-derived-armor-family-current-pass2")
OUTPUT_BLEND = os.path.join(
    OUTPUT_ROOT, "CURRENT_HEAVY_PLATE_SEPARATED_SCOUT_BASTION_PASS2.blend")


def load_base_module():
    spec = importlib.util.spec_from_file_location("heavy_family_pass1", BASE_SCRIPT)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


base = load_base_module()


SCOUT = {
    "code": "L1", "name": "SCOUT", "tier": "Light", "height": 1.84,
    "x": [
        (0.00, .64), (.26, .57), (.48, .53), (.60, .49),
        (.69, .46), (.77, .47), (.82, .38), (.87, .47),
        (.94, .57), (1.00, .59),
    ],
    "y": [
        (0.00, .68), (.30, .61), (.58, .56), (.72, .58),
        (.80, .46), (.85, .39), (.90, .57), (1.00, .62),
    ],
    "neck_compression": .58,
    "coverage_target": "30-40% hard-surface coverage",
    "description": (
        "Open-throat Light anchor: narrow shoulder line, no plated gorget, "
        "compact chest chevrons, isolated joint guards, and long negative-space runs."),
}


BASTION = {
    "code": "M5", "name": "BASTION", "tier": "Medium", "height": 1.98,
    "x": [
        (0.00, .75), (.28, .71), (.50, .69), (.61, .65),
        (.70, .68), (.78, .74), (.83, .61), (.88, .65),
        (.95, .70), (1.00, .71),
    ],
    "y": [
        (0.00, .80), (.32, .76), (.58, .72), (.72, .76),
        (.80, .70), (.86, .62), (.92, .76), (1.00, .78),
    ],
    "neck_compression": .78,
    "coverage_target": "55-70% hard-surface coverage",
    "description": (
        "Articulated Medium anchor: broad chest and shoulder protection with a "
        "three-part open-seam gorget instead of the Heavy's continuous neck barrel."),
}


def smoothstep(edge0, edge1, value):
    if edge0 == edge1:
        return float(value >= edge1)
    t = max(0.0, min(1.0, (value - edge0) / (edge1 - edge0)))
    return t * t * (3.0 - 2.0 * t)


def morph_foundation(source_mesh, spec):
    mesh = source_mesh.copy()
    mesh.name = "%s_%s_PASS2_FOUNDATION_GEO" % (spec["code"], spec["name"])
    z_min = min(vertex.co.z for vertex in mesh.vertices)
    z_max = max(vertex.co.z for vertex in mesh.vertices)
    source_height = z_max - z_min
    source_half_width = max(abs(vertex.co.x) for vertex in mesh.vertices)

    for vertex in mesh.vertices:
        point = vertex.co.copy()
        zn = max(0.0, min(1.0, (point.z - z_min) / source_height))
        sx = base.interpolate(spec["x"], zn)
        sy = base.interpolate(spec["y"], zn)

        # Only the central throat/collar volume receives the extra neck pinch;
        # shoulders and upper arms keep their independent silhouette controls.
        central = 1.0 - smoothstep(.28, .48, abs(point.x) / source_half_width)
        neck_band = smoothstep(.785, .825, zn) * (1.0 - smoothstep(.865, .895, zn))
        neck_factor = 1.0 - (1.0 - spec["neck_compression"]) * central * neck_band

        shoulder_weight = 0.0
        if spec["tier"] == "Light":
            shoulder_band = smoothstep(.675, .72, zn) * (1.0 - smoothstep(.815, .855, zn))
            shoulder_outer = smoothstep(.38, .72, abs(point.x) / source_half_width)
            shoulder_weight = shoulder_band * shoulder_outer

        # A quieter waist/underarm channel makes plate gaps read as actual negative
        # space rather than a different paint region on the Heavy shell.
        waist_band = smoothstep(.56, .61, zn) * (1.0 - smoothstep(.69, .735, zn))
        waist_factor = 1.0 - (.055 if spec["tier"] == "Light" else .025) * waist_band

        point.x *= sx * neck_factor * waist_factor * (1.0 - .30 * shoulder_weight)
        point.y *= sy * neck_factor * waist_factor * (1.0 - .14 * shoulder_weight)
        point.z = zn * spec["height"] - .034 * shoulder_weight
        vertex.co = point

    mesh.materials.clear()
    mesh.update()
    mesh["tier"] = spec["tier"]
    mesh["variant"] = "%s %s PASS2" % (spec["code"], spec["name"])
    mesh["source_geometry"] = SOURCE_FBX
    mesh["source_rule"] = "proportional morph of current Heavy LOD0 only"
    mesh["neck_compression"] = spec["neck_compression"]
    return mesh


_BOUNDS_CACHE = {}


def normalized_face(mesh, polygon):
    # Plate classification calls this for every face across several roles.  Cache
    # immutable per-mesh bounds so the audit remains linear rather than repeatedly
    # scanning all vertices for every polygon.
    key = mesh.as_pointer()
    bounds = _BOUNDS_CACHE.get(key)
    if bounds is None:
        bounds = base.mesh_bounds(mesh)
        _BOUNDS_CACHE[key] = bounds
    minimum, maximum = bounds
    height = maximum.z - minimum.z
    width = max(abs(minimum.x), abs(maximum.x))
    center = polygon.center
    normal = polygon.normal.normalized()
    zn = (center.z - minimum.z) / max(height, 1e-8)
    xn = abs(center.x) / max(width, 1e-8)
    side = -1 if center.x < -0.004 else 1 if center.x > .004 else 0
    front = center.y < -.003 and normal.y < .58
    outer = normal.x * center.x > -.012
    return zn, xn, side, front, outer


def side_matches(actual, wanted):
    if wanted == 0:
        return True
    return actual == wanted


def within(value, lower, upper):
    return lower < value < upper


def make_predicate(kind, side=0):
    def predicate(mesh, polygon):
        zn, xn, actual_side, front, outer = normalized_face(mesh, polygon)
        if not side_matches(actual_side, side):
            return False
        if kind == "helmet":
            return zn > .855
        if kind == "helmet_light":
            # Light keeps only the Heavy's face/brow shell.  The large rear helmet
            # island remains dark foundation, breaking the Heavy neck-to-skull mass.
            return front and zn > .845
        if kind == "brow":
            return front and zn > .875 and xn < .38
        if kind == "gorget_center":
            return front and within(zn, .755, .855) and xn < .22
        if kind == "gorget_side":
            return within(zn, .755, .855) and within(xn, .16, .49) and (front or outer)
        if kind == "chest_center":
            return front and within(zn, .625, .785) and xn < .34
        if kind == "chest_wing":
            return front and within(zn, .62, .79) and within(xn, .26, .62)
        if kind == "shoulder":
            return within(zn, .665, .825) and xn > .55 and (front or outer)
        if kind == "upper_arm":
            return within(zn, .57, .705) and xn > .72 and outer
        if kind == "forearm":
            return within(zn, .445, .625) and xn > .71 and (front or outer)
        if kind == "abdomen":
            return front and within(zn, .535, .655) and xn < .29
        if kind == "hip":
            return within(zn, .485, .615) and within(xn, .20, .58) and (front or outer)
        if kind == "thigh":
            return within(zn, .335, .54) and within(xn, .14, .58) and (front or outer)
        if kind == "knee":
            return front and within(zn, .275, .37) and within(xn, .18, .55)
        if kind == "shin":
            return front and within(zn, .10, .31) and within(xn, .18, .56)
        if kind == "calf":
            return within(zn, .10, .34) and within(xn, .30, .62) and outer
        if kind == "boot":
            return front and within(zn, .02, .12) and within(xn, .25, .62)
        return False
    return predicate


SCOUT_PLATES = [
    # No gorget/collar entries by design.
    {"role": "HELMET_FACE_SHELL", "kind": "helmet_light", "side": 0, "threshold": .30,
     "scale": (.92, .96, .94)},
    {"role": "BROW", "kind": "brow", "side": 0, "threshold": .22},
    {"role": "CHEST_CENTER", "kind": "chest_center", "side": 0, "threshold": .24,
     "scale": (.76, .96, .70)},
    {"role": "CHEST_L", "kind": "chest_wing", "side": -1, "threshold": .26,
     "scale": (.94, .98, .94)},
    {"role": "CHEST_R", "kind": "chest_wing", "side": 1, "threshold": .26,
     "scale": (.94, .98, .94)},
    {"role": "SHOULDER_L", "kind": "shoulder", "side": -1, "threshold": .34,
     "scale": (.58, .82, .62), "shift": (-.006, 0.0, -.016)},
    {"role": "SHOULDER_R", "kind": "shoulder", "side": 1, "threshold": .34,
     "scale": (.58, .82, .62), "shift": (.006, 0.0, -.016)},
    {"role": "FOREARM_L", "kind": "forearm", "side": -1, "threshold": .42,
     "scale": (.76, .91, .78)},
    {"role": "FOREARM_R", "kind": "forearm", "side": 1, "threshold": .42,
     "scale": (.76, .91, .78)},
    {"role": "KNEE_L", "kind": "knee", "side": -1, "threshold": .38,
     "scale": (.72, .90, .72)},
    {"role": "KNEE_R", "kind": "knee", "side": 1, "threshold": .38,
     "scale": (.72, .90, .72)},
    {"role": "SHIN_L", "kind": "shin", "side": -1, "threshold": .52,
     "scale": (.70, .90, .74)},
    {"role": "SHIN_R", "kind": "shin", "side": 1, "threshold": .52,
     "scale": (.70, .90, .74)},
]


BASTION_PLATES = [
    {"role": "HELMET_SHELL", "kind": "helmet", "side": 0, "threshold": .30,
     "scale": (.99, .99, 1.0)},
    {"role": "GORGET_CENTER", "kind": "gorget_center", "side": 0, "threshold": .24,
     "scale": (.88, .96, .88), "shift": (0.0, -.003, -.006)},
    {"role": "GORGET_L", "kind": "gorget_side", "side": -1, "threshold": .26,
     "scale": (.90, .96, .88), "shift": (-.012, 0.0, -.008)},
    {"role": "GORGET_R", "kind": "gorget_side", "side": 1, "threshold": .26,
     "scale": (.90, .96, .88), "shift": (.012, 0.0, -.008)},
    {"role": "CHEST_CENTER", "kind": "chest_center", "side": 0, "threshold": .20,
     "scale": (.97, .99, .96)},
    {"role": "CHEST_L", "kind": "chest_wing", "side": -1, "threshold": .20,
     "scale": (.96, .99, .96), "shift": (-.006, 0.0, 0.0)},
    {"role": "CHEST_R", "kind": "chest_wing", "side": 1, "threshold": .20,
     "scale": (.96, .99, .96), "shift": (.006, 0.0, 0.0)},
    {"role": "SHOULDER_L", "kind": "shoulder", "side": -1, "threshold": .24,
     "scale": (.94, .98, .94), "shift": (-.010, 0.0, -.004)},
    {"role": "SHOULDER_R", "kind": "shoulder", "side": 1, "threshold": .24,
     "scale": (.94, .98, .94), "shift": (.010, 0.0, -.004)},
    {"role": "UPPER_ARM_L", "kind": "upper_arm", "side": -1, "threshold": .35,
     "scale": (.94, .97, .92)},
    {"role": "UPPER_ARM_R", "kind": "upper_arm", "side": 1, "threshold": .35,
     "scale": (.94, .97, .92)},
    {"role": "FOREARM_L", "kind": "forearm", "side": -1, "threshold": .33,
     "scale": (.94, .97, .94)},
    {"role": "FOREARM_R", "kind": "forearm", "side": 1, "threshold": .33,
     "scale": (.94, .97, .94)},
    {"role": "ABDOMEN", "kind": "abdomen", "side": 0, "threshold": .24,
     "scale": (.95, .98, .92)},
    {"role": "HIP_L", "kind": "hip", "side": -1, "threshold": .26,
     "scale": (.94, .97, .93)},
    {"role": "HIP_R", "kind": "hip", "side": 1, "threshold": .26,
     "scale": (.94, .97, .93)},
    {"role": "THIGH_L", "kind": "thigh", "side": -1, "threshold": .30,
     "scale": (.94, .97, .94)},
    {"role": "THIGH_R", "kind": "thigh", "side": 1, "threshold": .30,
     "scale": (.94, .97, .94)},
    {"role": "KNEE_L", "kind": "knee", "side": -1, "threshold": .25,
     "scale": (.94, .97, .92)},
    {"role": "KNEE_R", "kind": "knee", "side": 1, "threshold": .25,
     "scale": (.94, .97, .92)},
    {"role": "SHIN_L", "kind": "shin", "side": -1, "threshold": .30,
     "scale": (.93, .97, .94)},
    {"role": "SHIN_R", "kind": "shin", "side": 1, "threshold": .30,
     "scale": (.93, .97, .94)},
]


def island_fraction(mesh, island, predicate):
    hit = 0.0
    total = 0.0
    for face_index in island:
        polygon = mesh.polygons[face_index]
        area = max(polygon.area, 1e-9)
        total += area
        if predicate(mesh, polygon):
            hit += area
    return hit / max(total, 1e-9)


def copy_selected_faces(source, selected, name):
    mesh = source.copy()
    mesh.name = name
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.faces.ensure_lookup_table()
    remove = [face for face in bm.faces if face.index not in selected]
    if remove:
        bmesh.ops.delete(bm, geom=remove, context="FACES")
    loose = [vertex for vertex in bm.verts if not vertex.link_faces]
    if loose:
        bmesh.ops.delete(bm, geom=loose, context="VERTS")
    bm.to_mesh(mesh)
    bm.free()
    mesh.materials.clear()
    for polygon in mesh.polygons:
        polygon.material_index = 0
        polygon.use_smooth = True
    mesh.update()
    return mesh


def recenter_mesh(mesh):
    minimum, maximum = base.mesh_bounds(mesh)
    center = (minimum + maximum) * .5
    for vertex in mesh.vertices:
        vertex.co -= center
    mesh.update()
    return center


def extract_plate_library(mesh, spec, plate_specs):
    islands = base.uv_face_islands(mesh)
    unclaimed = set(range(len(islands)))
    total_area = sum(polygon.area for polygon in mesh.polygons)
    library = []
    selected_area = 0.0

    for definition in plate_specs:
        predicate = make_predicate(definition["kind"], definition.get("side", 0))
        chosen = []
        for island_index in sorted(unclaimed):
            fraction = island_fraction(mesh, islands[island_index], predicate)
            if fraction >= definition["threshold"]:
                chosen.append(island_index)
        if not chosen:
            continue
        selected = set()
        for island_index in chosen:
            selected.update(islands[island_index])
            unclaimed.remove(island_index)
        plate = copy_selected_faces(
            mesh, selected,
            "%s_%s_%s_PLATE_GEO" % (spec["code"], spec["name"], definition["role"]))
        center = recenter_mesh(plate)
        area = sum(mesh.polygons[index].area for index in selected)
        selected_area += area
        plate["plate_role"] = definition["role"]
        plate["source_uv_islands"] = json.dumps(chosen)
        plate["source_face_count"] = len(selected)
        plate["source_geometry"] = SOURCE_FBX
        plate["source_rule"] = "whole authored UV islands extracted from current Heavy"
        library.append({
            "role": definition["role"], "mesh": plate, "center": center,
            "scale": Vector(definition.get("scale", (1.0, 1.0, 1.0))),
            "shift": Vector(definition.get("shift", (0.0, 0.0, 0.0))),
            "island_count": len(chosen), "face_count": len(selected), "area": area,
        })

    return library, selected_area / max(total_area, 1e-9), len(islands)


def make_root(name, target_collection, location, rotation_degrees):
    root = bpy.data.objects.new(name, None)
    target_collection.objects.link(root)
    root.location = location
    root.rotation_euler.z = math.radians(rotation_degrees)
    return root


def assign_material(obj, material):
    while len(obj.data.materials) < 1:
        obj.data.materials.append(material)
    slot = obj.material_slots[0]
    slot.link = "OBJECT"
    slot.material = material


def add_character(spec, foundation_mesh, plate_library, target_collection,
                  foundation_material, plate_material, root_name, location,
                  rotation_degrees=0.0, debug_materials=None):
    root = make_root(root_name, target_collection, location, rotation_degrees)
    root["tier"] = spec["tier"]
    root["option"] = "%s %s PASS2" % (spec["code"], spec["name"])
    root["design_intent"] = spec["description"]

    foundation = bpy.data.objects.new(root_name + "_FOUNDATION", foundation_mesh)
    target_collection.objects.link(foundation)
    foundation.parent = root
    assign_material(foundation, foundation_material)
    foundation["role"] = "NARROW_HEAVY_DERIVED_FOUNDATION"

    plate_objects = []
    for index, definition in enumerate(plate_library):
        plate = bpy.data.objects.new(root_name + "_" + definition["role"], definition["mesh"])
        target_collection.objects.link(plate)
        plate.parent = root
        plate.location = definition["center"] + definition["shift"]
        plate.scale = definition["scale"]
        material = (
            debug_materials[index % len(debug_materials)]
            if debug_materials else plate_material)
        assign_material(plate, material)
        plate["plate_role"] = definition["role"]
        plate["independent_plate_object"] = True

        solidify = plate.modifiers.new("Heavy surface plate depth", "SOLIDIFY")
        solidify.thickness = .012 if spec["tier"] == "Light" else .017
        solidify.offset = 1.0
        solidify.use_rim = True
        bevel = plate.modifiers.new("Plate edge chamfer", "BEVEL")
        bevel.width = .0035 if spec["tier"] == "Light" else .0048
        bevel.segments = 2
        bevel.limit_method = "ANGLE"
        plate_objects.append(plate)
    return root, foundation, plate_objects


def add_label(text, x, z, target_collection, material, size=.105):
    return base.text_object(
        text.replace(" ", "_") + "_LABEL", text, size,
        (x, -.02, z), target_collection, material)


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


def setup_render_rig():
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 2560
    scene.render.resolution_y = 1200
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.film_transparent = False
    scene.view_settings.look = "AgX - Medium High Contrast"
    scene.render.use_file_extension = True

    world = bpy.data.worlds.new("Pass2World")
    world.use_nodes = True
    background = world.node_tree.nodes.get("Background")
    background.inputs["Color"].default_value = (.005, .008, .013, 1.0)
    background.inputs["Strength"].default_value = .17
    scene.world = world

    rig = base.collection("PASS2_RENDER_RIG")

    def area(name, energy, size, color, location, target=(0, 0, 1.05)):
        data = bpy.data.lights.new(name, "AREA")
        data.energy = energy
        data.shape = "DISK"
        data.size = size
        data.color = color
        obj = bpy.data.objects.new(name, data)
        rig.objects.link(obj)
        obj.location = location
        look_at(obj, target)
        return obj

    area("Pass2_Key", 1250, 4.0, (1.0, .82, .68), (-4.1, -4.8, 5.2))
    area("Pass2_Fill", 900, 4.3, (.40, .68, 1.0), (4.2, -3.0, 3.6))
    area("Pass2_Rim", 1500, 3.2, (.28, 1.0, .72), (1.4, 3.6, 4.5))
    area("Pass2_Top", 850, 3.0, (1.0, 1.0, 1.0), (0.0, .3, 6.0))

    camera_data = bpy.data.cameras.new("Pass2Camera")
    camera_data.type = "ORTHO"
    camera_data.ortho_scale = 7.25
    camera = bpy.data.objects.new("Pass2Camera", camera_data)
    rig.objects.link(camera)
    camera.location = (0.0, -9.5, 1.18)
    look_at(camera, (0.0, 0.0, 1.18))
    scene.camera = camera

    bpy.ops.mesh.primitive_plane_add(size=30, location=(0.0, 4.5, -.018))
    ground = bpy.context.object
    ground.name = "Pass2_Ground"
    base.move_to_collection(ground, rig)
    ground.data.materials.append(base.flat_material(
        "Pass2_Ground_Mat", (.022, .029, .040), 0.0, .76))
    return scene, camera


def render_collection(scene, camera, visible_collection, all_review_collections,
                      filename, ortho_scale=7.25, target_height=1.18):
    for collection in all_review_collections:
        collection.hide_render = collection != visible_collection
    camera.data.ortho_scale = ortho_scale
    camera.location = (0.0, -9.5, target_height)
    look_at(camera, (0.0, 0.0, target_height))
    bpy.context.view_layer.update()
    path = os.path.join(ARTIFACT_ROOT, filename)
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    for collection in all_review_collections:
        collection.hide_render = False
    return path


def sha256(path):
    digest = hashlib.sha256()
    with open(path, "rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def main():
    os.makedirs(OUTPUT_ROOT, exist_ok=True)
    os.makedirs(ARTIFACT_ROOT, exist_ok=True)
    base.clean_scene()
    scene = bpy.context.scene
    scene.name = "CURRENT_HEAVY_PLATE_SEPARATED_PASS2"
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.length_unit = "METERS"

    source_collection = base.collection("SOURCE_CURRENT_HEAVY_LOCKED")
    armature, lod0, imported = base.import_current_heavy(source_collection)
    base.pose_neutral(armature)
    source_mesh = base.baked_source_mesh(lod0)

    scout_mesh = morph_foundation(source_mesh, SCOUT)
    bastion_mesh = morph_foundation(source_mesh, BASTION)
    scout_library, scout_coverage, scout_islands = extract_plate_library(
        scout_mesh, SCOUT, SCOUT_PLATES)
    bastion_library, bastion_coverage, bastion_islands = extract_plate_library(
        bastion_mesh, BASTION, BASTION_PLATES)

    current = {
        "Gale": base.current_heavy_material("gale"),
        "Forge": base.current_heavy_material("forge"),
    }
    foundation = {
        "Gale": base.flat_material("PASS2_GALE_FOUNDATION", (.012, .050, .045), .18, .65),
        "Forge": base.flat_material("PASS2_FORGE_FOUNDATION", (.006, .008, .011), .25, .62),
    }
    clay_under = base.flat_material("PASS2_CLAY_UNDER", (.045, .055, .065), .05, .72)
    clay_plate = base.flat_material("PASS2_CLAY_PLATE", (.38, .43, .48), .16, .43)
    clay_heavy = base.flat_material("PASS2_CLAY_HEAVY", (.21, .25, .29), .12, .52)
    label_neutral = base.flat_material(
        "PASS2_LABEL_NEUTRAL", (.82, .90, 1.0), 0.0, .35, emission=(.25, .55, 1.0))
    label_gale = base.flat_material(
        "PASS2_LABEL_GALE", (.76, 1.0, .88), 0.0, .33, emission=(.08, .9, .48))
    label_forge = base.flat_material(
        "PASS2_LABEL_FORGE", (1.0, .66, .40), 0.0, .33, emission=(1.0, .18, .015))
    debug_palette = [
        base.flat_material("SEGMENT_TEAL", (.04, .62, .57), .10, .42),
        base.flat_material("SEGMENT_ORANGE", (.95, .27, .055), .10, .42),
        base.flat_material("SEGMENT_BLUE", (.07, .30, .88), .10, .42),
        base.flat_material("SEGMENT_WHITE", (.72, .78, .84), .10, .42),
        base.flat_material("SEGMENT_YELLOW", (.92, .67, .06), .10, .42),
        base.flat_material("SEGMENT_MAGENTA", (.68, .08, .46), .10, .42),
    ]

    clay_collection = base.collection("PASS2_REVIEW_CLAY")
    gale_collection = base.collection("PASS2_REVIEW_GALE")
    forge_collection = base.collection("PASS2_REVIEW_FORGE")
    segment_collection = base.collection("PASS2_REVIEW_SEGMENTATION")
    reviews = [clay_collection, gale_collection, forge_collection, segment_collection]

    # Clay comparison includes the source Heavy at the same height baseline.
    heavy_root = make_root("CURRENT_HEAVY_REFERENCE_ROOT", clay_collection,
                           (-2.35, 0.0, 0.0), 18.0)
    heavy_obj = bpy.data.objects.new("CURRENT_HEAVY_REFERENCE", source_mesh)
    clay_collection.objects.link(heavy_obj)
    heavy_obj.parent = heavy_root
    assign_material(heavy_obj, clay_heavy)
    add_character(SCOUT, scout_mesh, scout_library, clay_collection,
                  clay_under, clay_plate, "PASS2_CLAY_SCOUT", (0.0, 0.0, 0.0), 18.0)
    add_character(BASTION, bastion_mesh, bastion_library, clay_collection,
                  clay_under, clay_plate, "PASS2_CLAY_BASTION", (2.35, 0.0, 0.0), 18.0)
    add_label("CURRENT HEAVY", -2.35, 2.23, clay_collection, label_neutral)
    add_label("LIGHT SCOUT  OPEN THROAT", 0.0, 2.23, clay_collection, label_neutral)
    add_label("MEDIUM BASTION  SPLIT GORGET", 2.35, 2.23, clay_collection, label_neutral)

    for team, collection, label_material in (
            ("Gale", gale_collection, label_gale),
            ("Forge", forge_collection, label_forge)):
        positions = [(-2.65, SCOUT, scout_mesh, scout_library, 0.0, "SCOUT FRONT"),
                     (-.88, SCOUT, scout_mesh, scout_library, 28.0, "SCOUT 3/4"),
                     (.88, BASTION, bastion_mesh, bastion_library, 0.0, "BASTION FRONT"),
                     (2.65, BASTION, bastion_mesh, bastion_library, 28.0, "BASTION 3/4")]
        for index, (x, spec, mesh, library, angle, title) in enumerate(positions):
            add_character(
                spec, mesh, library, collection, foundation[team], current[team],
                "PASS2_%s_%s_%d" % (team.upper(), spec["name"], index),
                (x, 0.0, 0.0), angle)
            add_label(title, x, 2.23, collection, label_material)

    add_character(SCOUT, scout_mesh, scout_library, segment_collection,
                  clay_under, clay_plate, "PASS2_SEGMENT_SCOUT", (-1.25, 0.0, 0.0),
                  12.0, debug_palette)
    add_character(BASTION, bastion_mesh, bastion_library, segment_collection,
                  clay_under, clay_plate, "PASS2_SEGMENT_BASTION", (1.25, 0.0, 0.0),
                  12.0, debug_palette)
    add_label("SCOUT  INDEPENDENT PLATES", -1.25, 2.18,
              segment_collection, label_neutral, .095)
    add_label("BASTION  INDEPENDENT PLATES", 1.25, 2.18,
              segment_collection, label_neutral, .095)

    scene, camera = setup_render_rig()
    source_hash = sha256(SOURCE_FBX)
    scene["study"] = "Current Heavy plate-separated Light Scout and Medium Bastion pass 2"
    scene["source_fbx"] = SOURCE_FBX
    scene["source_sha256"] = source_hash
    scene["geometry_contract"] = (
        "No donor armor geometry: current Heavy proportional foundation plus whole "
        "authored Heavy UV islands extracted into independent named plate objects")
    scene["scout_design"] = json.dumps(SCOUT, sort_keys=True)
    scene["bastion_design"] = json.dumps(BASTION, sort_keys=True)
    scene["scout_plate_roles"] = json.dumps([item["role"] for item in scout_library])
    scene["bastion_plate_roles"] = json.dumps([item["role"] for item in bastion_library])
    scene["scout_surface_area_coverage"] = scout_coverage
    scene["bastion_surface_area_coverage"] = bastion_coverage
    scene["source_uv_islands"] = scout_islands
    scene["gale_contract"] = "current green and white Breaker Heavy atlas on plates"
    scene["forge_contract"] = "current near-black Breaker Heavy atlas with orange highlights on plates"

    bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)
    renders = [
        render_collection(scene, camera, clay_collection, reviews,
                          "scout_bastion_clay_comparison.png", 7.1, 1.16),
        render_collection(scene, camera, segment_collection, reviews,
                          "scout_bastion_plate_segmentation.png", 4.75, 1.24),
        render_collection(scene, camera, gale_collection, reviews,
                          "scout_bastion_gale_pass2.png", 7.15, 1.16),
        render_collection(scene, camera, forge_collection, reviews,
                          "scout_bastion_forge_pass2.png", 7.15, 1.16),
    ]
    bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)

    result = {
        "blend": OUTPUT_BLEND,
        "renders": renders,
        "source": SOURCE_FBX,
        "source_sha256": source_hash,
        "source_uv_islands": scout_islands,
        "scout": {
            "plate_objects": len(scout_library),
            "plate_roles": [item["role"] for item in scout_library],
            "coverage": round(scout_coverage, 4),
            "faces": sum(item["face_count"] for item in scout_library),
        },
        "bastion": {
            "plate_objects": len(bastion_library),
            "plate_roles": [item["role"] for item in bastion_library],
            "coverage": round(bastion_coverage, 4),
            "faces": sum(item["face_count"] for item in bastion_library),
        },
        "objects": len(bpy.data.objects),
        "meshes": len(bpy.data.meshes),
        "materials": len(bpy.data.materials),
    }
    print("CURRENT_HEAVY_PLATE_SEPARATED_PASS2", json.dumps(result, sort_keys=True))
    return result


if __name__ == "__main__":
    main()
