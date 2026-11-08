#!/usr/bin/env -S blender --background --python
"""Render all in-project robot donors at one scale for kitbash evaluation."""

import os
import bpy
from mathutils import Vector


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
MODELS = (
    ("Hunter source", "Assets/Meshes/Character/SK_Hunter_Light.fbx"),
    ("Hunter alternate", "Assets/Meshes/Character/SK_Hunter_Codex.fbx"),
    ("Trooper", "Assets/Meshes/Character/SK_Trooper_Light.fbx"),
    ("Utility Bot", "Assets/Meshes/Character/SK_UtilityBot_Light.fbx"),
)
OUTPUT = os.path.join(
    REPO, "Artifacts", "concepts", "light-hunter-rescue", "donor_lineup.png")


def look_at(obj, point):
    obj.rotation_euler = (Vector(point) - obj.location).to_track_quat("-Z", "Y").to_euler()


bpy.ops.wm.read_factory_settings(use_empty=True)
for index, (label, relative_path) in enumerate(MODELS):
    before = set(bpy.context.scene.objects)
    bpy.ops.import_scene.fbx(filepath=os.path.join(REPO, relative_path))
    imported = [obj for obj in bpy.context.scene.objects if obj not in before]
    root = next((obj for obj in imported if obj.type == "ARMATURE"), None)
    if root is None:
        raise RuntimeError("No armature in " + relative_path)
    root.location.x = (index - 1.5) * 1.12
    for obj in imported:
        obj.select_set(False)

camera_data = bpy.data.cameras.new("DonorCamera")
camera = bpy.data.objects.new("DonorCamera", camera_data)
bpy.context.collection.objects.link(camera)
camera.location = (0.0, -7.4, 1.00)
camera.data.lens = 58
look_at(camera, (0.0, 0.0, .88))
bpy.context.scene.camera = camera

scene = bpy.context.scene
scene.render.engine = "BLENDER_WORKBENCH"
scene.display.shading.light = "STUDIO"
scene.display.shading.studio_light = "paint.sl"
scene.display.shading.color_type = "MATERIAL"
scene.display.shading.show_shadows = True
scene.display.shading.show_cavity = True
scene.display.shading.cavity_type = "WORLD"
scene.display.shading.curvature_ridge_factor = 1.8
scene.display.shading.curvature_valley_factor = 1.2
scene.render.resolution_x = 1800
scene.render.resolution_y = 720
scene.render.resolution_percentage = 100
scene.render.image_settings.file_format = "PNG"
scene.render.filepath = OUTPUT
scene.render.film_transparent = False
scene.world = bpy.data.worlds.new("DonorWorld")
scene.world.color = (.018, .022, .030)
os.makedirs(os.path.dirname(OUTPUT), exist_ok=True)
bpy.ops.render.render(write_still=True)
print("wrote:", OUTPUT)
