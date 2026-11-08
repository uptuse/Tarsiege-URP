#!/usr/bin/env -S blender --background --python
"""Render deterministic front, three-quarter, and profile Medium helmet reviews."""

import os
import sys

import bpy
from mathutils import Vector


REPO = "/Users/koshy/Tarsiege-URP"
BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "official-armor",
    "OFFICIAL_Medium.blend")
OUTPUT = os.path.join(REPO, "Artifacts", "reviews", "official-medium-helmet-controlled-pass")


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


def area(name, energy, size, color, location, target):
    data = bpy.data.lights.new(name, "AREA")
    data.energy = energy
    data.shape = "DISK"
    data.size = size
    data.color = color
    obj = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = location
    look_at(obj, target)


def main():
    suffix = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "current"
    os.makedirs(OUTPUT, exist_ok=True)
    bpy.ops.wm.open_mainfile(filepath=BLEND)
    scene = bpy.context.scene
    if suffix == "visor_selection":
        obj = scene.objects["MEDIUM_BaseBody"]
        material = bpy.data.materials.new("VisorSelectionProof")
        material.diffuse_color = (1.0, 0.015, 0.25, 1.0)
        material.use_nodes = True
        material.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (
            1.0, 0.015, 0.25, 1.0)
        obj.data.materials.append(material)
        slot = len(obj.data.materials) - 1
        visor_faces = {
            72, 75, 428, 819, 822, 8007, 8010, 8631, 8634, 8935,
        }
        selected = 0
        for polygon in obj.data.polygons:
            if polygon.index in visor_faces:
                polygon.material_index = slot
                selected += 1
        print({"visor_selection_face_count": selected})
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 900
    scene.render.resolution_y = 900
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    scene.view_settings.look = "AgX - Medium High Contrast"

    world = bpy.data.worlds.new("MediumHelmetReviewWorld")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.006, 0.010, 0.016, 1.0)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.24
    scene.world = world

    target = (0.0, -0.015, 1.675)
    area("HelmetReviewKey", 560, 1.8, (1.0, 0.84, 0.70), (-1.6, -2.2, 2.65), target)
    area("HelmetReviewFill", 300, 2.2, (0.40, 0.68, 1.0), (1.8, -1.2, 2.25), target)
    area("HelmetReviewRim", 620, 1.6, (0.28, 1.0, 0.64), (0.5, 1.8, 2.35), target)

    camera_data = bpy.data.cameras.new("MediumHelmetReviewCamera")
    camera_data.type = "ORTHO"
    camera = bpy.data.objects.new("MediumHelmetReviewCamera", camera_data)
    scene.collection.objects.link(camera)
    scene.camera = camera

    views = {
        "front": ((0.0, -3.2, 1.69), target, 0.46),
        "threequarter": ((1.8, -3.0, 1.71), target, 0.50),
        "profile": ((3.2, -0.02, 1.69), target, 0.48),
    }
    outputs = []
    for name, (position, aim, scale) in views.items():
        camera.location = position
        camera.data.ortho_scale = scale
        look_at(camera, aim)
        path = os.path.join(OUTPUT, f"{suffix}_{name}.png")
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        outputs.append(path)
    print({"outputs": outputs})


if __name__ == "__main__":
    main()
