#!/usr/bin/env -S blender --background --python
"""Render the pre-forehead Medium beside the approved Predator Brow."""

import math
import os

import bpy
import numpy as np
from mathutils import Vector


REPO = "/Users/koshy/Tarsiege-URP"
ORIGINAL_BLEND = os.path.join(
    "/Users/koshy/.Trash", "tarsiege-medium-forehead-superseded-20260822",
    "OFFICIAL_Medium.blend1")
EDITED_BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "official-armor",
    "OFFICIAL_Medium.blend")
OUTPUT_DIR = os.path.join(
    REPO, "Artifacts", "reviews", "official-medium-forehead",
    "original-vs-edited")


def look_at(obj, point):
    obj.rotation_euler = (Vector(point) - obj.location).to_track_quat("-Z", "Y").to_euler()


def setup_render():
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1000
    scene.render.resolution_y = 1000
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    scene.view_settings.look = "AgX - Medium High Contrast"
    for obj in list(scene.objects):
        if obj.type in ("LIGHT", "CAMERA"):
            bpy.data.objects.remove(obj, do_unlink=True)

    world = bpy.data.worlds.new("ForeheadComparisonWorld")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (
        0.005, 0.009, 0.014, 1.0)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.20
    scene.world = world

    def area(name, energy, size, color, location):
        data = bpy.data.lights.new(name, "AREA")
        data.energy = energy
        data.shape = "DISK"
        data.size = size
        data.color = color
        light = bpy.data.objects.new(name, data)
        scene.collection.objects.link(light)
        light.location = location
        look_at(light, (0, 0, 1.72))

    area("ForeheadCompareKey", 520, 2.0, (1.0, 0.82, 0.68), (-1.8, -2.4, 2.8))
    area("ForeheadCompareFill", 240, 2.3, (0.30, 0.62, 1.0), (1.7, -1.2, 2.3))
    area("ForeheadCompareRim", 600, 1.8, (0.22, 1.0, 0.62), (0.7, 2.0, 2.6))

    camera_data = bpy.data.cameras.new("ForeheadComparisonCamera")
    camera_data.type = "ORTHO"
    camera = bpy.data.objects.new("ForeheadComparisonCamera", camera_data)
    scene.collection.objects.link(camera)
    scene.camera = camera
    return scene, camera


def render_source(blend_file, prefix):
    bpy.ops.wm.open_mainfile(filepath=blend_file)
    scene = bpy.context.scene
    if scene.get("approved_helmet_eye") != "01 Razor Slit":
        raise RuntimeError(f"Missing Razor Slit in {blend_file}")
    expected = None if prefix == "original" else "01 Predator Brow"
    if scene.get("approved_forehead") != expected:
        raise RuntimeError(f"Unexpected forehead state in {blend_file}")
    scene, camera = setup_render()
    views = {
        "front": ((0, -3.2, 1.72), (0, 0, 1.72), 0.36),
        "threequarter": ((1.8, -3.0, 1.72), (0, 0, 1.715), 0.40),
    }
    outputs = {}
    for view, (position, target, scale) in views.items():
        camera.location = position
        camera.data.ortho_scale = scale
        look_at(camera, target)
        path = os.path.join(OUTPUT_DIR, f"{prefix}_{view}.png")
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        outputs[view] = path
    return outputs


FONT = {
    "A": ("01110", "10001", "10001", "11111", "10001", "10001", "10001"),
    "D": ("11110", "10001", "10001", "10001", "10001", "10001", "11110"),
    "E": ("11111", "10000", "10000", "11110", "10000", "10000", "11111"),
    "G": ("01110", "10001", "10000", "10111", "10001", "10001", "01110"),
    "I": ("11111", "00100", "00100", "00100", "00100", "00100", "11111"),
    "L": ("10000", "10000", "10000", "10000", "10000", "10000", "11111"),
    "N": ("10001", "11001", "10101", "10101", "10101", "10011", "10001"),
    "O": ("01110", "10001", "10001", "10001", "10001", "10001", "01110"),
    "R": ("11110", "10001", "10001", "11110", "10100", "10010", "10001"),
    "T": ("11111", "00100", "00100", "00100", "00100", "00100", "00100"),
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


def compose_pair(left_path, right_path, output_path):
    images = [bpy.data.images.load(path, check_existing=False)
              for path in (left_path, right_path)]
    width, height = map(int, images[0].size)
    gap = 18
    label_height = 72
    output_width = width * 2 + gap * 3
    output_height = height + label_height + gap * 2
    canvas = np.zeros((output_height, output_width, 4), dtype=np.float32)
    canvas[:, :, :3] = (0.004, 0.008, 0.012)
    canvas[:, :, 3] = 1.0
    for index, image in enumerate(images):
        pixels = np.empty(width * height * 4, dtype=np.float32)
        image.pixels.foreach_get(pixels)
        tile = pixels.reshape((height, width, 4))
        x = gap + index * (width + gap)
        canvas[gap:gap + height, x:x + width] = tile
    draw_label(canvas, "ORIGINAL", gap + width // 2, gap + height + 14)
    draw_label(canvas, "EDITED", gap * 2 + width + width // 2,
               gap + height + 14)
    output = bpy.data.images.new(os.path.basename(output_path),
                                 width=output_width, height=output_height, alpha=False)
    output.pixels.foreach_set(canvas.reshape(-1))
    output.filepath_raw = output_path
    output.file_format = "PNG"
    output.save()
    for image in images:
        bpy.data.images.remove(image)
    bpy.data.images.remove(output)


def main():
    os.makedirs(OUTPUT_DIR, exist_ok=True)
    original = render_source(ORIGINAL_BLEND, "original")
    edited = render_source(EDITED_BLEND, "edited")
    composites = {}
    for view in ("front", "threequarter"):
        output = os.path.join(
            OUTPUT_DIR, f"original_left_edited_right_{view}.png")
        compose_pair(original[view], edited[view], output)
        composites[view] = output
    return {
        "original": ORIGINAL_BLEND,
        "edited": EDITED_BLEND,
        "composites": composites,
        "official_modified": False,
        "unity_exported": False,
    }


if __name__ == "__main__":
    result = main()
