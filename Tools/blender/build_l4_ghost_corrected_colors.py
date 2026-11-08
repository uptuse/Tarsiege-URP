#!/usr/bin/env -S blender --background --online-mode --python
"""Rebuild L4 Ghost with M2-style joint separation and current faction colors."""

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
SENTINEL_SCRIPT = os.path.join(
    ROOT, "Tools", "blender", "build_m2_sentinel_light_refinement.py")
SOURCE_FBX = os.path.join(
    ROOT, "Assets", "Meshes", "Character", "Approved", "Heavy",
    "SK_Breaker_Heavy_v1.fbx")
OUTPUT_ROOT = os.path.join(
    ROOT, "Tools", "blender", "generated", "l4-ghost-color-refinement")
ARTIFACT_ROOT = os.path.join(
    ROOT, "Artifacts", "concepts", "l4-ghost-color-refinement")
OUTPUT_BLEND = os.path.join(
    OUTPUT_ROOT, "CURRENT_HEAVY_L4_GHOST_CORRECTED_COLORS.blend")


def load_module(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


base = load_module("ghost_family_base", BASE_SCRIPT)
sentinel = load_module("ghost_sentinel_color_tools", SENTINEL_SCRIPT)


def assign_materials(obj, materials):
    while len(obj.data.materials) < len(materials):
        obj.data.materials.append(materials[len(obj.data.materials)])
    for index, material in enumerate(materials):
        slot = obj.material_slots[index]
        slot.link = "OBJECT"
        slot.material = material
    for polygon in obj.data.polygons:
        polygon.use_smooth = True


def make_root(name, target_collection, x, angle):
    root = bpy.data.objects.new(name, None)
    target_collection.objects.link(root)
    root.location = (x, 0.0, 0.0)
    root.rotation_euler.z = math.radians(angle)
    return root


def add_ghost(geometry, panels, target_collection, armor_material,
              clothing_material, name, x, angle):
    root = make_root(name + "_ROOT", target_collection, x, angle)
    root["tier"] = "Light"
    root["option"] = "L4 Ghost — corrected colors"
    root["design_rule"] = (
        "Original L4 geometry; M2-style armor/clothing joint material separation")

    body = bpy.data.objects.new(name + "_BODY", geometry)
    target_collection.objects.link(body)
    body.parent = root
    assign_materials(body, [armor_material, clothing_material])

    plate = bpy.data.objects.new(name + "_SEGMENTS", panels)
    target_collection.objects.link(plate)
    plate.parent = root
    assign_materials(plate, [armor_material])
    plate["plate_zones"] = json.dumps([
        "temple", "chest_compact", "forearm_outer", "ankle_guard"])
    plate["source_rule"] = "original L4 Ghost Heavy-derived panel selection"
    solidify = plate.modifiers.new("Ghost plate lift", "SOLIDIFY")
    solidify.thickness = .013
    solidify.offset = 1.0
    solidify.use_rim = True
    bevel = plate.modifiers.new("Ghost plate chamfer", "BEVEL")
    bevel.width = .0038
    bevel.segments = 2
    bevel.limit_method = "ANGLE"
    return root


def add_label(text, x, z, target_collection, material, size=.115):
    return base.text_object(
        text.replace(" ", "_") + "_LABEL", text, size,
        (x, -.02, z), target_collection, material)


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


def setup_render_rig():
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 2200
    scene.render.resolution_y = 1200
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.film_transparent = False
    scene.view_settings.look = "AgX - Medium High Contrast"

    world = bpy.data.worlds.new("GhostCorrectedWorld")
    world.use_nodes = True
    background = world.node_tree.nodes.get("Background")
    background.inputs["Color"].default_value = (.005, .008, .013, 1.0)
    background.inputs["Strength"].default_value = .17
    scene.world = world
    rig = base.collection("GHOST_CORRECTED_RENDER_RIG")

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

    area("Ghost_Key", 1250, 4.0, (1.0, .82, .68), (-4.1, -4.8, 5.2))
    area("Ghost_Fill", 900, 4.3, (.40, .68, 1.0), (4.2, -3.0, 3.6))
    area("Ghost_Rim", 1500, 3.2, (.28, 1.0, .72), (1.4, 3.6, 4.5))
    area("Ghost_Top", 850, 3.0, (1.0, 1.0, 1.0), (0.0, .3, 6.0))

    camera_data = bpy.data.cameras.new("GhostCorrectedCamera")
    camera_data.type = "ORTHO"
    camera_data.ortho_scale = 4.25
    camera = bpy.data.objects.new("GhostCorrectedCamera", camera_data)
    rig.objects.link(camera)
    camera.location = (0.0, -9.5, 1.20)
    look_at(camera, (0.0, 0.0, 1.20))
    scene.camera = camera

    bpy.ops.mesh.primitive_plane_add(size=30, location=(0.0, 4.5, -.018))
    ground = bpy.context.object
    ground.name = "GhostCorrectedGround"
    base.move_to_collection(ground, rig)
    ground.data.materials.append(base.flat_material(
        "GhostCorrectedGroundMat", (.022, .029, .040), 0.0, .76))
    return scene, camera


def render_collection(scene, camera, visible, reviews, filename):
    for collection in reviews:
        collection.hide_render = collection != visible
    bpy.context.view_layer.update()
    path = os.path.join(ARTIFACT_ROOT, filename)
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    for collection in reviews:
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
    scene.name = "L4_GHOST_CORRECTED_COLORS"
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.length_unit = "METERS"

    source_collection = base.collection("SOURCE_CURRENT_HEAVY_LOCKED")
    armature, lod0, imported = base.import_current_heavy(source_collection)
    base.pose_neutral(armature)
    source_mesh = base.baked_source_mesh(lod0)

    l4_spec = next(item for item in base.LIGHT_SPECS if item["code"] == "L4")
    ghost_mesh = base.morph_mesh(source_mesh, l4_spec, "Light")
    joint_fraction, joint_islands = sentinel.assign_joint_material_indices(ghost_mesh)
    ghost_panels = base.overlay_mesh(ghost_mesh, l4_spec)

    armor = {
        "Gale": base.current_heavy_material("gale"),
        "Forge": base.current_heavy_material("forge"),
    }
    clothing = {
        "Gale": base.flat_material("L4_GHOST_GALE_CLOTHING", (.012, .092, .078), .08, .78),
        "Forge": base.flat_material("L4_GHOST_FORGE_CLOTHING", (.004, .006, .009), .10, .80),
    }
    clay_armor = base.flat_material("L4_GHOST_CLAY_ARMOR", (.46, .51, .56), .14, .43)
    clay_joint = base.flat_material("L4_GHOST_CLAY_JOINT", (.025, .032, .040), .02, .82)
    labels = {
        "Gale": base.flat_material("GHOST_LABEL_GALE", (.76, 1.0, .88), 0.0, .33,
                                   emission=(.08, .9, .48)),
        "Forge": base.flat_material("GHOST_LABEL_FORGE", (1.0, .66, .40), 0.0, .33,
                                    emission=(1.0, .18, .015)),
        "Clay": base.flat_material("GHOST_LABEL_CLAY", (.82, .90, 1.0), 0.0, .35,
                                   emission=(.25, .55, 1.0)),
    }

    gale_collection = base.collection("L4_GHOST_CORRECTED_GALE")
    forge_collection = base.collection("L4_GHOST_CORRECTED_FORGE")
    clay_collection = base.collection("L4_GHOST_CORRECTED_CLAY")
    reviews = [gale_collection, forge_collection, clay_collection]

    for team, collection in (("Gale", gale_collection), ("Forge", forge_collection)):
        add_ghost(ghost_mesh, ghost_panels, collection, armor[team], clothing[team],
                  team.upper() + "_GHOST_FRONT", -.90, 0.0)
        add_ghost(ghost_mesh, ghost_panels, collection, armor[team], clothing[team],
                  team.upper() + "_GHOST_3Q", .90, 28.0)
        add_label("L4 GHOST FRONT", -.90, 2.15, collection, labels[team])
        add_label("L4 GHOST 3/4", .90, 2.15, collection, labels[team])

    add_ghost(ghost_mesh, ghost_panels, clay_collection, clay_armor, clay_joint,
              "CLAY_GHOST_FRONT", -.90, 0.0)
    add_ghost(ghost_mesh, ghost_panels, clay_collection, clay_armor, clay_joint,
              "CLAY_GHOST_3Q", .90, 28.0)
    add_label("ARMOR / CLOTHING", -.90, 2.15, clay_collection, labels["Clay"])
    add_label("L4 GHOST SHAPE", .90, 2.15, clay_collection, labels["Clay"])

    scene, camera = setup_render_rig()
    source_hash = sha256(SOURCE_FBX)
    scene["study"] = "Original L4 Ghost geometry with corrected current faction colors"
    scene["source_fbx"] = SOURCE_FBX
    scene["source_sha256"] = source_hash
    scene["geometry_contract"] = "Exact original L4 Ghost proportional morph and panels"
    scene["color_contract"] = (
        "M2-style armor/clothing joint separation; current Gale and Forge Heavy atlases")
    scene["joint_surface_fraction"] = joint_fraction
    scene["joint_uv_islands"] = joint_islands
    scene["gale_contract"] = "current white/green Heavy armor with deep-teal clothing joints"
    scene["forge_contract"] = "current near-black/orange Heavy armor with black clothing joints"

    bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)
    renders = [
        render_collection(scene, camera, gale_collection, reviews,
                          "l4_ghost_corrected_gale.png"),
        render_collection(scene, camera, forge_collection, reviews,
                          "l4_ghost_corrected_forge.png"),
        render_collection(scene, camera, clay_collection, reviews,
                          "l4_ghost_armor_clothing_map.png"),
    ]
    bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)
    result = {
        "blend": OUTPUT_BLEND,
        "renders": renders,
        "source_sha256": source_hash,
        "joint_surface_fraction": round(joint_fraction, 4),
        "joint_uv_islands": joint_islands,
        "body_faces": len(ghost_mesh.polygons),
        "panel_faces": len(ghost_panels.polygons),
        "objects": len(bpy.data.objects),
        "meshes": len(bpy.data.meshes),
        "materials": len(bpy.data.materials),
    }
    print("L4_GHOST_CORRECTED_COLORS", json.dumps(result, sort_keys=True))
    return result


if __name__ == "__main__":
    main()
