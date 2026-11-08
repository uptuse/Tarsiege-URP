#!/usr/bin/env -S blender --background --python
"""Render the untouched official Heavy beside the panel-depth review candidate."""

import math
import os

import bpy
import numpy as np
from mathutils import Vector


REPO = "/Users/koshy/Tarsiege-URP"
SOURCE = os.path.join(
    REPO, "Tools", "blender", "generated", "official-armor",
    "OFFICIAL_Heavy.blend")
CANDIDATE = os.path.join(
    REPO, "Tools", "blender", "generated", "official-armor",
    "REVIEW_Heavy_PanelDepthCandidate.blend")
OUTPUT = os.path.join(
    REPO, "Artifacts", "reviews", "heavy-panel-depth-candidate")


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


def append_character(path, source_collection, label, x_offset):
    with bpy.data.libraries.load(path, link=False) as (source, target):
        if source_collection not in source.collections:
            raise RuntimeError(f"{path} lacks {source_collection}")
        target.collections = [source_collection]
    collection = target.collections[0]
    collection.name = label
    bpy.context.scene.collection.children.link(collection)
    rig = next((obj for obj in collection.all_objects if obj.type == "ARMATURE"), None)
    if rig is None:
        raise RuntimeError(f"{label} has no rig")
    rig.location.x = x_offset
    for obj in collection.all_objects:
        obj.hide_viewport = False
        obj.hide_set(False)
        if obj.type == "MESH":
            obj.hide_render = "LOD1" in obj.name or "LOD2" in obj.name
    return collection, rig


def setup_scene():
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    scene.view_settings.look = "AgX - Medium High Contrast"

    world = bpy.data.worlds.new("HeavyPanelDepthWorld")
    world.use_nodes = True
    background = world.node_tree.nodes["Background"]
    background.inputs["Color"].default_value = (0.003, 0.007, 0.011, 1.0)
    background.inputs["Strength"].default_value = 0.18
    scene.world = world

    def area(name, energy, size, color, location, target=(0, 0, 1.05)):
        data = bpy.data.lights.new(name, "AREA")
        data.energy = energy
        data.shape = "DISK"
        data.size = size
        data.color = color
        light = bpy.data.objects.new(name, data)
        scene.collection.objects.link(light)
        light.location = location
        look_at(light, target)

    # Mirrored, equal-energy lights make left/right geometry comparisons fair.
    area("PanelDepthKeyLeft", 480, 3.0, (1.0, 0.84, 0.70),
         (-3.5, -4.2, 3.6), (-0.92, 0, 1.05))
    area("PanelDepthKeyRight", 480, 3.0, (1.0, 0.84, 0.70),
         (3.5, -4.2, 3.6), (0.92, 0, 1.05))
    area("PanelDepthFill", 140, 3.4, (0.32, 0.58, 1.0),
         (0, -2.2, 2.8), (0, 0, 1.05))
    area("PanelDepthRimLeft", 420, 2.8, (0.18, 1.0, 0.60),
         (-2.8, 3.2, 3.1), (-0.92, 0, 1.05))
    area("PanelDepthRimRight", 420, 2.8, (0.18, 1.0, 0.60),
         (2.8, 3.2, 3.1), (0.92, 0, 1.05))

    data = bpy.data.cameras.new("HeavyPanelDepthCamera")
    data.type = "ORTHO"
    camera = bpy.data.objects.new("HeavyPanelDepthCamera", data)
    scene.collection.objects.link(camera)
    scene.camera = camera
    return scene, camera


FONT = {
    "A": ("01110", "10001", "10001", "11111", "10001", "10001", "10001"),
    "B": ("11110", "10001", "10001", "11110", "10001", "10001", "11110"),
    "C": ("01111", "10000", "10000", "10000", "10000", "10000", "01111"),
    "D": ("11110", "10001", "10001", "10001", "10001", "10001", "11110"),
    "E": ("11111", "10000", "10000", "11110", "10000", "10000", "11111"),
    "F": ("11111", "10000", "10000", "11110", "10000", "10000", "10000"),
    "I": ("11111", "00100", "00100", "00100", "00100", "00100", "11111"),
    "N": ("10001", "11001", "10101", "10101", "10101", "10011", "10001"),
    "O": ("01110", "10001", "10001", "10001", "10001", "10001", "01110"),
    "R": ("11110", "10001", "10001", "11110", "10100", "10010", "10001"),
    "T": ("11111", "00100", "00100", "00100", "00100", "00100", "00100"),
}


def draw_label(canvas, label, center_x, y, scale=5):
    glyph_width = 5 * scale
    spacing = 2 * scale
    total = len(label) * glyph_width + (len(label) - 1) * spacing
    x = center_x - total // 2
    color = np.array((0.70, 1.0, 0.90, 1.0), dtype=np.float32)
    for character in label:
        for row, line in enumerate(reversed(FONT[character])):
            for column, bit in enumerate(line):
                if bit == "1":
                    canvas[y + row * scale:y + (row + 1) * scale,
                           x + column * scale:x + (column + 1) * scale] = color
        x += glyph_width + spacing


def label_render(raw_path, final_path):
    image = bpy.data.images.load(raw_path, check_existing=False)
    width, height = map(int, image.size)
    pixels = np.empty(width * height * 4, dtype=np.float32)
    image.pixels.foreach_get(pixels)
    tile = pixels.reshape((height, width, 4))
    label_height = 78
    canvas = np.zeros((height + label_height, width, 4), dtype=np.float32)
    canvas[:, :, :3] = (0.003, 0.007, 0.011)
    canvas[:, :, 3] = 1.0
    canvas[:height] = tile
    draw_label(canvas, "BEFORE", width // 4, height + 18)
    draw_label(canvas, "CANDIDATE", width * 3 // 4, height + 18)
    divider = width // 2
    canvas[:, divider - 1:divider + 1, :3] = (0.12, 0.24, 0.24)
    output = bpy.data.images.new(
        os.path.basename(final_path), width=width,
        height=height + label_height, alpha=False)
    output.pixels.foreach_set(canvas.reshape(-1))
    output.filepath_raw = final_path
    output.file_format = "PNG"
    output.save()
    bpy.data.images.remove(image)
    bpy.data.images.remove(output)
    os.remove(raw_path)


def render_view(scene, camera, name, position, target, scale, resolution):
    scene.render.resolution_x, scene.render.resolution_y = resolution
    camera.location = position
    camera.data.ortho_scale = scale
    look_at(camera, target)
    raw = os.path.join(OUTPUT, f"raw_{name}.png")
    final = os.path.join(OUTPUT, f"heavy_before_left_panel_depth_right_{name}.png")
    scene.render.filepath = raw
    bpy.ops.render.render(write_still=True)
    label_render(raw, final)
    return final


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    os.makedirs(OUTPUT, exist_ok=True)
    before_collection, _ = append_character(
        SOURCE, "OFFICIAL_HEAVY_ARMOR", "BEFORE_HEAVY", -0.92)
    candidate_collection, _ = append_character(
        CANDIDATE, "OFFICIAL_HEAVY_ARMOR", "CANDIDATE_HEAVY", 0.92)
    scene, camera = setup_scene()
    scene["comparison"] = "Official Heavy before left vs panel-depth candidate right"
    scene["source"] = SOURCE
    scene["candidate"] = CANDIDATE
    scene["official_modified"] = False
    scene["unity_exported"] = False
    bpy.context.view_layer.update()

    outputs = {}
    outputs["front"] = render_view(
        scene, camera, "front", (0, -6.0, 0.94), (0, 0, 0.94),
        3.12, (1800, 1220))
    outputs["threequarter"] = render_view(
        scene, camera, "threequarter", (4.1, -5.6, 0.98), (0, 0, 0.94),
        3.26, (1800, 1220))
    outputs["back"] = render_view(
        scene, camera, "back", (0, 6.0, 0.94), (0, 0, 0.94),
        3.12, (1800, 1220))
    outputs["upper_front"] = render_view(
        scene, camera, "upper_front", (0, -6.0, 1.42), (0, 0, 1.42),
        3.24, (2400, 1000))
    outputs["upper_back"] = render_view(
        scene, camera, "upper_back", (0, 6.0, 1.42), (0, 0, 1.42),
        3.24, (2400, 1000))
    return {
        "outputs": outputs,
        "source_unchanged": SOURCE,
        "candidate": CANDIDATE,
        "official_modified": False,
        "unity_exported": False,
    }


if __name__ == "__main__":
    result = main()
