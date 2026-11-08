#!/usr/bin/env -S blender --background --python
"""Render fixed-camera PelvisV3 blockout views from the review blend."""

import math
import os

import bpy
from mathutils import Vector


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
SOURCE = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter", "SK_Hunter_PelvisV3.blend")
OUTPUT = os.path.join(
    REPO, "Artifacts", "concepts", "light-hunter-rescue", "pelvis-v3-blockout")
ANGLES = (("front", 0.0), ("threequarter", 38.0),
          ("side", 90.0), ("back", 180.0))


def look_at(object_, point):
    object_.rotation_euler = (
        Vector(point) - object_.location).to_track_quat("-Z", "Y").to_euler()


def main():
    bpy.ops.wm.open_mainfile(filepath=SOURCE)
    for object_ in bpy.data.objects:
        if object_.name.endswith("_LOD1") or object_.name.endswith("_LOD2"):
            object_.hide_render = True

    body = bpy.data.materials.get("HunterBody")
    panel = bpy.data.materials.get("HunterPanel")
    belt = bpy.data.materials.get("HunterBelt")
    seam = bpy.data.materials.get("HunterSeam")
    if body:
        body.diffuse_color = (0.42, 0.48, 0.55, 1.0)
    if panel:
        panel.diffuse_color = (0.30, 0.62, 0.53, 1.0)
    if belt:
        belt.diffuse_color = (0.075, 0.095, 0.12, 1.0)
    if seam:
        seam.diffuse_color = (0.025, 0.035, 0.05, 1.0)

    scene = bpy.context.scene
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.display.shading.light = "STUDIO"
    scene.display.shading.studio_light = "paint.sl"
    scene.display.shading.color_type = "MATERIAL"
    scene.display.shading.show_shadows = True
    scene.display.shading.show_cavity = True
    scene.display.shading.cavity_type = "WORLD"
    scene.display.shading.curvature_ridge_factor = 2.0
    scene.display.shading.curvature_valley_factor = 1.35
    scene.render.resolution_x = 900
    scene.render.resolution_y = 900
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.world = bpy.data.worlds.new("PelvisV3ReviewWorld")
    scene.world.color = (0.012, 0.016, 0.022)

    camera_data = bpy.data.cameras.new("PelvisV3ReviewCamera")
    camera_data.type = "ORTHO"
    camera_data.ortho_scale = 0.67
    camera = bpy.data.objects.new("PelvisV3ReviewCamera", camera_data)
    bpy.context.collection.objects.link(camera)
    scene.camera = camera

    os.makedirs(OUTPUT, exist_ok=True)
    center = Vector((0.0, 0.0, 0.94))
    for stem, angle in ANGLES:
        radians = math.radians(angle)
        camera.location = (
            math.sin(radians) * 3.60,
            -math.cos(radians) * 3.60,
            center.z,
        )
        look_at(camera, center)
        scene.render.filepath = os.path.join(OUTPUT, stem + ".png")
        bpy.ops.render.render(write_still=True)
        print("WROTE", scene.render.filepath)


if __name__ == "__main__":
    main()
