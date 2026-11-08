#!/usr/bin/env -S blender --background --online-mode --python
"""Create a Light armor refinement derived from the M2 Sentinel design logic.

The original M2 Sentinel is rebuilt as the visual reference.  The Light Sentinel keeps
its alternating armor / dark flexible-joint rhythm while reducing neck, shoulder,
torso, and limb mass.  All surfaces originate in the current Breaker Heavy LOD0.
"""

from __future__ import annotations

import bpy
import hashlib
import importlib.util
import json
import math
import os
from mathutils import Vector


ROOT = "/Users/koshy/Tarsiege-URP"
BASE_SCRIPT = os.path.join(
    ROOT, "Tools", "blender", "build_current_heavy_derived_armor_family.py")
PASS2_SCRIPT = os.path.join(
    ROOT, "Tools", "blender", "build_current_heavy_plate_separated_pass2.py")
SOURCE_FBX = os.path.join(
    ROOT, "Assets", "Meshes", "Character", "Approved", "Heavy",
    "SK_Breaker_Heavy_v1.fbx")
OUTPUT_ROOT = os.path.join(
    ROOT, "Tools", "blender", "generated", "sentinel-light-refinement")
ARTIFACT_ROOT = os.path.join(
    ROOT, "Artifacts", "concepts", "sentinel-light-refinement")
OUTPUT_BLEND = os.path.join(
    OUTPUT_ROOT, "CURRENT_HEAVY_M2_SENTINEL_LIGHT_REFINEMENT.blend")


def load_module(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


base = load_module("sentinel_family_base", BASE_SCRIPT)
pass2 = load_module("sentinel_plate_tools", PASS2_SCRIPT)


LIGHT_SENTINEL = {
    "code": "LS", "name": "SENTINEL_LIGHT", "tier": "Light", "height": 1.88,
    "x": [
        (0.00, .70), (.28, .64), (.49, .61), (.60, .57),
        (.68, .59), (.77, .64), (.82, .50), (.87, .55),
        (.94, .63), (1.00, .64),
    ],
    "y": [
        (0.00, .74), (.30, .69), (.52, .65), (.65, .62),
        (.76, .67), (.82, .56), (.87, .50), (.93, .67), (1.00, .70),
    ],
    "description": (
        "M2 Sentinel's repeated plate/joint cadence translated to a Light silhouette: "
        "thin throat, compact shoulders, shallow chest, and exposed flexible joint bands."),
}


LIGHT_SENTINEL_PLATES = [
    {"role": "HELMET_FACE", "kind": "helmet_light", "side": 0, "threshold": .28,
     "scale": (.95, .98, .96)},
    {"role": "CHEST_CENTER", "kind": "chest_center", "side": 0, "threshold": .22,
     "scale": (.86, .98, .82)},
    {"role": "CHEST_L", "kind": "chest_wing", "side": -1, "threshold": .28,
     "scale": (.82, .97, .80), "shift": (-.005, 0.0, 0.0)},
    {"role": "CHEST_R", "kind": "chest_wing", "side": 1, "threshold": .28,
     "scale": (.82, .97, .80), "shift": (.005, 0.0, 0.0)},
    {"role": "SHOULDER_L", "kind": "shoulder", "side": -1, "threshold": .40,
     "scale": (.70, .88, .70), "shift": (-.006, 0.0, -.010)},
    {"role": "SHOULDER_R", "kind": "shoulder", "side": 1, "threshold": .40,
     "scale": (.70, .88, .70), "shift": (.006, 0.0, -.010)},
    {"role": "FOREARM_L", "kind": "forearm", "side": -1, "threshold": .36,
     "scale": (.84, .94, .82)},
    {"role": "FOREARM_R", "kind": "forearm", "side": 1, "threshold": .36,
     "scale": (.84, .94, .82)},
    {"role": "THIGH_L", "kind": "thigh", "side": -1, "threshold": .54,
     "scale": (.72, .93, .68)},
    {"role": "THIGH_R", "kind": "thigh", "side": 1, "threshold": .54,
     "scale": (.72, .93, .68)},
    {"role": "SHIN_L", "kind": "shin", "side": -1, "threshold": .48,
     "scale": (.78, .94, .78)},
    {"role": "SHIN_R", "kind": "shin", "side": 1, "threshold": .48,
     "scale": (.78, .94, .78)},
]


def smoothstep(edge0, edge1, value):
    if edge0 == edge1:
        return float(value >= edge1)
    t = max(0.0, min(1.0, (value - edge0) / (edge1 - edge0)))
    return t * t * (3.0 - 2.0 * t)


def morph_light_sentinel(source_mesh):
    mesh = source_mesh.copy()
    mesh.name = "LS_SENTINEL_LIGHT_FOUNDATION_GEO"
    z_min = min(vertex.co.z for vertex in mesh.vertices)
    z_max = max(vertex.co.z for vertex in mesh.vertices)
    source_height = z_max - z_min
    source_half_width = max(abs(vertex.co.x) for vertex in mesh.vertices)

    for vertex in mesh.vertices:
        point = vertex.co.copy()
        zn = max(0.0, min(1.0, (point.z - z_min) / source_height))
        xn = abs(point.x) / source_half_width
        sx = base.interpolate(LIGHT_SENTINEL["x"], zn)
        sy = base.interpolate(LIGHT_SENTINEL["y"], zn)

        central = 1.0 - smoothstep(.28, .50, xn)
        neck_band = smoothstep(.785, .82, zn) * (1.0 - smoothstep(.87, .90, zn))
        neck_factor = 1.0 - .34 * central * neck_band

        shoulder_band = smoothstep(.68, .72, zn) * (1.0 - smoothstep(.82, .855, zn))
        shoulder_outer = smoothstep(.42, .76, xn)
        shoulder_weight = shoulder_band * shoulder_outer

        waist_band = smoothstep(.55, .60, zn) * (1.0 - smoothstep(.68, .72, zn))
        waist_factor = 1.0 - .035 * waist_band

        point.x *= sx * neck_factor * waist_factor * (1.0 - .18 * shoulder_weight)
        point.y *= sy * neck_factor * waist_factor * (1.0 - .09 * shoulder_weight)
        point.z = zn * LIGHT_SENTINEL["height"] - .020 * shoulder_weight
        vertex.co = point

    mesh.materials.clear()
    mesh.update()
    mesh["tier"] = "Light"
    mesh["variant"] = "LS Sentinel Light"
    mesh["source_geometry"] = SOURCE_FBX
    mesh["source_rule"] = "proportional morph of current Heavy LOD0 only"
    return mesh


def joint_hit(mesh, polygon):
    zn, xn, side, front, outer = pass2.normalized_face(mesh, polygon)
    center = polygon.center
    # The regions intentionally mirror the alternating dark fields that made M2
    # readable: throat, upper arm, elbow/glove, waist, hip socket, knee, and ankle.
    throat = .805 < zn < .875 and xn < .40
    upper_arm = .585 < zn < .725 and xn > .56
    elbow = .505 < zn < .595 and xn > .66
    glove = .405 < zn < .505 and xn > .73
    abdomen = .515 < zn < .655 and xn < .46
    hip_socket = .455 < zn < .575 and .18 < xn < .61
    inner_thigh = .345 < zn < .505 and xn < .34 and not outer
    knee = .265 < zn < .375 and .16 < xn < .58
    calf_rear = .105 < zn < .305 and .25 < xn < .64 and not front
    ankle = .045 < zn < .135 and .22 < xn < .62
    return any((throat, upper_arm, elbow, glove, abdomen, hip_socket,
                inner_thigh, knee, calf_rear, ankle))


def assign_joint_material_indices(mesh):
    for polygon in mesh.polygons:
        polygon.material_index = 0
    selected_faces = set()
    selected_area = 0.0
    total_area = sum(polygon.area for polygon in mesh.polygons)
    selected_islands = 0
    for island in base.uv_face_islands(mesh):
        fraction = pass2.island_fraction(mesh, island, joint_hit)
        if fraction >= .42:
            selected_islands += 1
            for face_index in island:
                mesh.polygons[face_index].material_index = 1
                selected_faces.add(face_index)
                selected_area += mesh.polygons[face_index].area
    mesh["joint_regions"] = json.dumps([
        "throat", "upper_arm", "elbow", "glove", "abdomen", "hip_socket",
        "inner_thigh", "knee", "calf_rear", "ankle"])
    mesh["joint_uv_islands"] = selected_islands
    mesh["joint_surface_fraction"] = selected_area / max(total_area, 1e-9)
    return selected_area / max(total_area, 1e-9), selected_islands


def assign_materials(obj, materials):
    while len(obj.data.materials) < len(materials):
        obj.data.materials.append(materials[len(obj.data.materials)])
    for index, material in enumerate(materials):
        slot = obj.material_slots[index]
        slot.link = "OBJECT"
        slot.material = material
    for polygon in obj.data.polygons:
        polygon.use_smooth = True


def add_reference_character(spec, geometry, panels, target_collection,
                            armor_material, joint_material, name, x, angle):
    root = pass2.make_root(name + "_ROOT", target_collection, (x, 0.0, 0.0), angle)
    root["reference"] = "Original M2 Sentinel first-pass logic"
    body = bpy.data.objects.new(name + "_BODY", geometry)
    target_collection.objects.link(body)
    body.parent = root
    assign_materials(body, [armor_material, joint_material])
    plate = bpy.data.objects.new(name + "_SEGMENTS", panels)
    target_collection.objects.link(plate)
    plate.parent = root
    assign_materials(plate, [armor_material])
    solidify = plate.modifiers.new("M2 plate lift", "SOLIDIFY")
    solidify.thickness = .021
    solidify.offset = 1.0
    solidify.use_rim = True
    bevel = plate.modifiers.new("M2 plate chamfer", "BEVEL")
    bevel.width = .006
    bevel.segments = 2
    bevel.limit_method = "ANGLE"
    return root


def add_light_character(mesh, library, target_collection, armor_material,
                        clothing_material, name, x, angle):
    root = pass2.make_root(name + "_ROOT", target_collection, (x, 0.0, 0.0), angle)
    root["tier"] = "Light"
    root["option"] = "Sentinel Light"
    root["design_intent"] = LIGHT_SENTINEL["description"]

    body = bpy.data.objects.new(name + "_BODY", mesh)
    target_collection.objects.link(body)
    body.parent = root
    assign_materials(body, [armor_material, clothing_material])

    for definition in library:
        plate = bpy.data.objects.new(name + "_" + definition["role"], definition["mesh"])
        target_collection.objects.link(plate)
        plate.parent = root
        plate.location = definition["center"] + definition["shift"]
        plate.scale = definition["scale"]
        assign_materials(plate, [armor_material])
        plate["plate_role"] = definition["role"]
        plate["independent_plate_object"] = True
        solidify = plate.modifiers.new("Light Sentinel plate depth", "SOLIDIFY")
        solidify.thickness = .013
        solidify.offset = 1.0
        solidify.use_rim = True
        bevel = plate.modifiers.new("Light Sentinel plate chamfer", "BEVEL")
        bevel.width = .0038
        bevel.segments = 2
        bevel.limit_method = "ANGLE"
    return root


def add_label(text, x, z, target_collection, material, size=.102):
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

    world = bpy.data.worlds.new("SentinelLightWorld")
    world.use_nodes = True
    background = world.node_tree.nodes.get("Background")
    background.inputs["Color"].default_value = (.005, .008, .013, 1.0)
    background.inputs["Strength"].default_value = .17
    scene.world = world
    rig = base.collection("SENTINEL_LIGHT_RENDER_RIG")

    def area(name, energy, size, color, location):
        data = bpy.data.lights.new(name, "AREA")
        data.energy = energy
        data.shape = "DISK"
        data.size = size
        data.color = color
        obj = bpy.data.objects.new(name, data)
        rig.objects.link(obj)
        obj.location = location
        look_at(obj, (0.0, 0.0, 1.05))

    area("Sentinel_Key", 1250, 4.0, (1.0, .82, .68), (-4.1, -4.8, 5.2))
    area("Sentinel_Fill", 900, 4.3, (.40, .68, 1.0), (4.2, -3.0, 3.6))
    area("Sentinel_Rim", 1500, 3.2, (.28, 1.0, .72), (1.4, 3.6, 4.5))
    area("Sentinel_Top", 850, 3.0, (1.0, 1.0, 1.0), (0.0, .3, 6.0))

    camera_data = bpy.data.cameras.new("SentinelLightCamera")
    camera_data.type = "ORTHO"
    camera_data.ortho_scale = 7.1
    camera = bpy.data.objects.new("SentinelLightCamera", camera_data)
    rig.objects.link(camera)
    camera.location = (0.0, -9.5, 1.16)
    look_at(camera, (0.0, 0.0, 1.16))
    scene.camera = camera

    bpy.ops.mesh.primitive_plane_add(size=30, location=(0.0, 4.5, -.018))
    ground = bpy.context.object
    ground.name = "SentinelLightGround"
    base.move_to_collection(ground, rig)
    ground.data.materials.append(base.flat_material(
        "SentinelLightGroundMat", (.022, .029, .040), 0.0, .76))
    return scene, camera


def render_collection(scene, camera, visible, all_reviews, filename,
                      ortho_scale=7.1, target_height=1.16):
    for collection in all_reviews:
        collection.hide_render = collection != visible
    camera.data.ortho_scale = ortho_scale
    camera.location = (0.0, -9.5, target_height)
    look_at(camera, (0.0, 0.0, target_height))
    bpy.context.view_layer.update()
    path = os.path.join(ARTIFACT_ROOT, filename)
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    for collection in all_reviews:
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
    scene.name = "M2_SENTINEL_LIGHT_REFINEMENT"
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.length_unit = "METERS"

    source_collection = base.collection("SOURCE_CURRENT_HEAVY_LOCKED")
    armature, lod0, imported = base.import_current_heavy(source_collection)
    base.pose_neutral(armature)
    source_mesh = base.baked_source_mesh(lod0)

    m2_spec = next(item for item in base.MEDIUM_SPECS if item["code"] == "M2")
    m2_mesh = base.morph_mesh(source_mesh, m2_spec, "Medium")
    base.assign_recess_indices(m2_mesh, m2_spec)
    m2_panels = base.overlay_mesh(m2_mesh, m2_spec)

    light_mesh = morph_light_sentinel(source_mesh)
    joint_fraction, joint_islands = assign_joint_material_indices(light_mesh)
    light_library, plate_fraction, source_islands = pass2.extract_plate_library(
        light_mesh, LIGHT_SENTINEL, LIGHT_SENTINEL_PLATES)

    armor = {
        "Gale": base.current_heavy_material("gale"),
        "Forge": base.current_heavy_material("forge"),
    }
    m2_joint = {
        "Gale": base.flat_material("M2_GALE_RECESS", (.018, .080, .070), .28, .62),
        "Forge": base.flat_material("M2_FORGE_RECESS", (.008, .010, .014), .32, .60),
    }
    clothing = {
        "Gale": base.flat_material("SENTINEL_LIGHT_GALE_CLOTHING", (.012, .092, .078), .08, .78),
        "Forge": base.flat_material("SENTINEL_LIGHT_FORGE_CLOTHING", (.004, .006, .009), .10, .80),
    }
    clay_armor = base.flat_material("SENTINEL_LIGHT_CLAY_ARMOR", (.46, .51, .56), .14, .43)
    clay_joint = base.flat_material("SENTINEL_LIGHT_CLAY_JOINT", (.025, .032, .040), .02, .82)
    labels = {
        "Gale": base.flat_material("SENTINEL_LABEL_GALE", (.76, 1.0, .88), 0.0, .33,
                                   emission=(.08, .9, .48)),
        "Forge": base.flat_material("SENTINEL_LABEL_FORGE", (1.0, .66, .40), 0.0, .33,
                                    emission=(1.0, .18, .015)),
        "Clay": base.flat_material("SENTINEL_LABEL_CLAY", (.82, .90, 1.0), 0.0, .35,
                                   emission=(.25, .55, 1.0)),
    }

    gale_collection = base.collection("SENTINEL_LIGHT_REVIEW_GALE")
    forge_collection = base.collection("SENTINEL_LIGHT_REVIEW_FORGE")
    clay_collection = base.collection("SENTINEL_LIGHT_REVIEW_CLAY")
    reviews = [gale_collection, forge_collection, clay_collection]

    for team, collection in (("Gale", gale_collection), ("Forge", forge_collection)):
        positions = [
            (-2.65, "M2 SENTINEL FRONT", "reference", 0.0),
            (-.88, "M2 SENTINEL 3/4", "reference", 28.0),
            (.88, "LIGHT SENTINEL FRONT", "light", 0.0),
            (2.65, "LIGHT SENTINEL 3/4", "light", 28.0),
        ]
        for index, (x, title, kind, angle) in enumerate(positions):
            if kind == "reference":
                add_reference_character(
                    m2_spec, m2_mesh, m2_panels, collection,
                    armor[team], m2_joint[team], "%s_M2_%d" % (team.upper(), index),
                    x, angle)
            else:
                add_light_character(
                    light_mesh, light_library, collection,
                    armor[team], clothing[team], "%s_LIGHT_%d" % (team.upper(), index),
                    x, angle)
            add_label(title, x, 2.23, collection, labels[team])

    add_reference_character(
        m2_spec, m2_mesh, m2_panels, clay_collection,
        clay_armor, clay_joint, "CLAY_M2", -1.3, 18.0)
    add_light_character(
        light_mesh, light_library, clay_collection,
        clay_armor, clay_joint, "CLAY_LIGHT", 1.3, 18.0)
    add_label("M2 MEDIUM SENTINEL", -1.3, 2.22, clay_collection, labels["Clay"])
    add_label("LIGHT SENTINEL", 1.3, 2.22, clay_collection, labels["Clay"])

    scene, camera = setup_render_rig()
    source_hash = sha256(SOURCE_FBX)
    scene["study"] = "M2 Sentinel translated to Light armor"
    scene["source_fbx"] = SOURCE_FBX
    scene["source_sha256"] = source_hash
    scene["source_uv_islands"] = source_islands
    scene["geometry_contract"] = (
        "Current Heavy only: proportional source morph plus complete authored UV-island plates")
    scene["reference"] = "Original M2 Sentinel first-pass material and panel logic"
    scene["light_design"] = json.dumps(LIGHT_SENTINEL, sort_keys=True)
    scene["light_plate_roles"] = json.dumps([item["role"] for item in light_library])
    scene["light_plate_surface_fraction"] = plate_fraction
    scene["light_clothing_joint_surface_fraction"] = joint_fraction
    scene["light_clothing_joint_uv_islands"] = joint_islands
    scene["gale_contract"] = "current green and white Breaker Heavy atlas plus deep-teal joint fields"
    scene["forge_contract"] = "current near-black/orange Breaker Heavy atlas plus black joint fields"

    bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)
    renders = [
        render_collection(scene, camera, clay_collection, reviews,
                          "m2_to_light_sentinel_clay.png", 4.65, 1.20),
        render_collection(scene, camera, gale_collection, reviews,
                          "m2_to_light_sentinel_gale.png", 7.1, 1.16),
        render_collection(scene, camera, forge_collection, reviews,
                          "m2_to_light_sentinel_forge.png", 7.1, 1.16),
    ]
    bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)

    result = {
        "blend": OUTPUT_BLEND,
        "renders": renders,
        "source_sha256": source_hash,
        "source_uv_islands": source_islands,
        "light_plate_objects": len(light_library),
        "light_plate_roles": [item["role"] for item in light_library],
        "light_plate_surface_fraction": round(plate_fraction, 4),
        "light_clothing_joint_surface_fraction": round(joint_fraction, 4),
        "light_clothing_joint_uv_islands": joint_islands,
        "objects": len(bpy.data.objects),
        "meshes": len(bpy.data.meshes),
        "materials": len(bpy.data.materials),
    }
    print("M2_SENTINEL_LIGHT_REFINEMENT", json.dumps(result, sort_keys=True))
    return result


if __name__ == "__main__":
    main()
