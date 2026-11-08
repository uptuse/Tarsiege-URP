#!/usr/bin/env -S blender --background --python
"""Render untouched SK_Tactical versus the complete official Medium armor."""

import math
import os

import bpy
import numpy as np
from mathutils import Vector


REPO = "/Users/koshy/Tarsiege-URP"
ORIGINAL_FBX = os.path.join(
    REPO, "Assets", "FaxLab3D", "SciFiRobotCharactersPack", "Models",
    "SK_Tactical.fbx")
OFFICIAL_BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "official-armor",
    "OFFICIAL_Medium.blend")
OUTPUT_DIR = os.path.join(
    REPO, "Artifacts", "reviews",
    "official-medium-fullbody-original-vs-current")


def look_at(obj, point):
    obj.rotation_euler = (Vector(point) - obj.location).to_track_quat("-Z", "Y").to_euler()


def import_original():
    bpy.ops.import_scene.fbx(
        filepath=ORIGINAL_FBX,
        automatic_bone_orientation=False,
    )
    rig = bpy.data.objects.get("root")
    lod0 = bpy.data.objects.get("Tactical_LOD0")
    if rig is None or lod0 is None:
        raise RuntimeError("Untouched Tactical FBX did not import as expected")
    for level in ("Tactical_LOD1", "Tactical_LOD2"):
        obj = bpy.data.objects.get(level)
        if obj:
            obj.hide_render = True
            obj.hide_viewport = True
    rig.name = "ORIGINAL_TACTICAL_RIG"
    lod0.name = "ORIGINAL_TACTICAL_LOD0"
    rig.location.x = -0.82
    return rig, lod0


def append_official():
    with bpy.data.libraries.load(OFFICIAL_BLEND, link=False) as (source, target):
        if "OFFICIAL_MEDIUM_ARMOR" not in source.collections:
            raise RuntimeError("Missing official Medium root collection")
        target.collections = ["OFFICIAL_MEDIUM_ARMOR"]
    collection = target.collections[0]
    bpy.context.scene.collection.children.link(collection)
    rig = bpy.data.objects.get("OFFICIAL_MEDIUM_RIG")
    if rig is None:
        raise RuntimeError("Missing official Medium rig")
    rig.location.x = 0.82
    for obj in collection.all_objects:
        obj.hide_render = False
        obj.hide_viewport = False
        obj.hide_set(False)
    return collection, rig


def apply_equalized_comparison_material(scene):
    """Use one neutral material so this is strictly a geometry comparison.

    The untouched source FBX has no embedded material, so assigning the current
    character texture to it would make the original appear incorrectly mapped.
    """
    material = bpy.data.materials.new("FullbodyComparisonNeutral")
    material.use_nodes = True
    principled = material.node_tree.nodes.get("Principled BSDF")
    principled.inputs["Base Color"].default_value = (0.16, 0.22, 0.21, 1.0)
    principled.inputs["Metallic"].default_value = 0.28
    principled.inputs["Roughness"].default_value = 0.38
    scene.view_layers[0].material_override = material
    return material


def setup_render():
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1800
    scene.render.resolution_y = 1180
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    scene.view_settings.look = "AgX - Medium High Contrast"

    world = bpy.data.worlds.new("OriginalCurrentMediumWorld")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (
        0.004, 0.008, 0.013, 1.0)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.19
    scene.world = world

    def area(name, energy, size, color, location, target=(0, 0, 1.0)):
        data = bpy.data.lights.new(name, "AREA")
        data.energy = energy
        data.shape = "DISK"
        data.size = size
        data.color = color
        light = bpy.data.objects.new(name, data)
        scene.collection.objects.link(light)
        light.location = location
        look_at(light, target)

    area("FullbodyCompareKey", 720, 3.0, (1.0, 0.82, 0.67), (-3.2, -4.0, 3.7))
    area("FullbodyCompareFill", 390, 3.2, (0.30, 0.62, 1.0), (3.4, -2.0, 2.8))
    area("FullbodyCompareRim", 840, 2.8, (0.20, 1.0, 0.62), (0.8, 3.2, 3.2))

    camera_data = bpy.data.cameras.new("OriginalCurrentMediumCamera")
    camera_data.type = "ORTHO"
    camera_data.ortho_scale = 2.65
    camera = bpy.data.objects.new("OriginalCurrentMediumCamera", camera_data)
    scene.collection.objects.link(camera)
    scene.camera = camera
    return scene, camera


def frame_all_visible_meshes(scene, camera, padding=1.72):
    """Fit every render-visible mesh in the orthographic camera with margin."""
    depsgraph = bpy.context.evaluated_depsgraph_get()
    camera_inverse = camera.matrix_world.inverted()
    xs = []
    ys = []
    for obj in scene.objects:
        if obj.type != "MESH" or obj.hide_render:
            continue
        evaluated = obj.evaluated_get(depsgraph)
        for corner in evaluated.bound_box:
            camera_point = camera_inverse @ (evaluated.matrix_world @ Vector(corner))
            xs.append(camera_point.x)
            ys.append(camera_point.y)
    if not xs:
        raise RuntimeError("No visible comparison meshes to frame")
    width = max(xs) - min(xs)
    height = max(ys) - min(ys)
    aspect = scene.render.resolution_x / scene.render.resolution_y
    camera.data.ortho_scale = max(height, width / aspect) * padding


FONT = {
    "A": ("01110", "10001", "10001", "11111", "10001", "10001", "10001"),
    "C": ("01111", "10000", "10000", "10000", "10000", "10000", "01111"),
    "E": ("11111", "10000", "10000", "11110", "10000", "10000", "11111"),
    "G": ("01110", "10001", "10000", "10111", "10001", "10001", "01110"),
    "I": ("11111", "00100", "00100", "00100", "00100", "00100", "11111"),
    "L": ("10000", "10000", "10000", "10000", "10000", "10000", "11111"),
    "N": ("10001", "11001", "10101", "10101", "10101", "10011", "10001"),
    "O": ("01110", "10001", "10001", "10001", "10001", "10001", "01110"),
    "R": ("11110", "10001", "10001", "11110", "10100", "10010", "10001"),
    "T": ("11111", "00100", "00100", "00100", "00100", "00100", "00100"),
    "U": ("10001", "10001", "10001", "10001", "10001", "10001", "01110"),
}


def draw_label(canvas, text, center_x, y, scale=5):
    glyph_width = 5 * scale
    spacing = 2 * scale
    total = len(text) * glyph_width + (len(text) - 1) * spacing
    x = center_x - total // 2
    color = np.array((0.70, 1.0, 0.90, 1.0), dtype=np.float32)
    for character in text:
        for row, line in enumerate(reversed(FONT[character])):
            for column, bit in enumerate(line):
                if bit == "1":
                    canvas[y + row * scale:y + (row + 1) * scale,
                           x + column * scale:x + (column + 1) * scale] = color
        x += glyph_width + spacing


def label_render(source_path, output_path):
    image = bpy.data.images.load(source_path, check_existing=False)
    width, height = map(int, image.size)
    pixels = np.empty(width * height * 4, dtype=np.float32)
    image.pixels.foreach_get(pixels)
    tile = pixels.reshape((height, width, 4))
    label_height = 78
    canvas = np.zeros((height + label_height, width, 4), dtype=np.float32)
    canvas[:, :, :3] = (0.004, 0.008, 0.012)
    canvas[:, :, 3] = 1.0
    canvas[:height] = tile
    draw_label(canvas, "ORIGINAL", width // 4, height + 18)
    draw_label(canvas, "CURRENT", width * 3 // 4, height + 18)
    divider = width // 2
    canvas[:, divider - 1:divider + 1, :3] = (0.12, 0.24, 0.24)
    output = bpy.data.images.new(os.path.basename(output_path),
                                 width=width, height=height + label_height, alpha=False)
    output.pixels.foreach_set(canvas.reshape(-1))
    output.filepath_raw = output_path
    output.file_format = "PNG"
    output.save()
    bpy.data.images.remove(image)
    bpy.data.images.remove(output)


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    os.makedirs(OUTPUT_DIR, exist_ok=True)
    original_rig, original_lod0 = import_original()
    _, official_rig = append_official()
    scene, camera = setup_render()
    comparison_material = apply_equalized_comparison_material(scene)
    scene["comparison"] = "Untouched SK_Tactical FBX left vs official Medium right"
    scene["original_source"] = ORIGINAL_FBX
    scene["current_source"] = OFFICIAL_BLEND
    scene["comparison_material"] = comparison_material.name
    scene["material_policy"] = "Same neutral material on both; source FBX has no embedded material"
    scene["unity_exported"] = False

    views = {
        "front": ((0, -5.0, 0.92), (0, 0, 0.92)),
        "threequarter": ((3.6, -5.2, 0.92), (0, 0, 0.92)),
    }
    outputs = {}
    for view, (position, target) in views.items():
        camera.location = position
        look_at(camera, target)
        bpy.context.view_layer.update()
        frame_all_visible_meshes(scene, camera)
        raw = os.path.join(OUTPUT_DIR, f"raw_{view}.png")
        scene.render.filepath = raw
        bpy.ops.render.render(write_still=True)
        final = os.path.join(
            OUTPUT_DIR, f"original_left_current_right_{view}.png")
        label_render(raw, final)
        outputs[view] = final

    return {
        "original_fbx": ORIGINAL_FBX,
        "current_official": OFFICIAL_BLEND,
        "outputs": outputs,
        "comparison_material": comparison_material.name,
        "official_modified": False,
        "unity_exported": False,
    }


if __name__ == "__main__":
    result = main()
