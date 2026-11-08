#!/usr/bin/env -S blender --background --python
"""Render ten direct-mesh alternatives to Medium's circular ear modules."""

import math
import os

import bpy
import numpy as np
from mathutils import Vector


REPO = "/Users/koshy/Tarsiege-URP"
SOURCE = os.path.join(
    REPO, "Tools", "blender", "generated", "official-armor",
    "OFFICIAL_Medium.blend")
OUTPUT = os.path.join(
    REPO, "Artifacts", "reviews", "medium-ear-options")
BASE_OBJECT = "MEDIUM_BaseBody"
CY = -0.018
CZ = 1.686
SIDE_BASE_X = 0.0965

OPTIONS = (
    (1, "LOW_HEX"),
    (2, "VERTICAL_BLADE"),
    (3, "REAR_SWEPT"),
    (4, "FLUSH_OCTAGON"),
    (5, "RECESSED_SOCKET"),
    (6, "FORWARD_WEDGE"),
    (7, "D_SHIELD"),
    (8, "DIAMOND_PIVOT"),
    (9, "BLOCK_HINGE"),
    (10, "DISC_DELETE"),
)


def clamp(value, low=0.0, high=1.0):
    return max(low, min(high, value))


def smoothstep(edge0, edge1, value):
    value = clamp((value - edge0) / (edge1 - edge0))
    return value * value * (3.0 - 2.0 * value)


def lerp(a, b, weight):
    return a + (b - a) * weight


def ear_weight(point):
    ax = abs(point.x)
    dy = point.y - CY
    dz = point.z - CZ
    radius = math.sqrt((dy / 0.060) ** 2 + (dz / 0.064) ** 2)
    # Include the whole circular ear assembly, not just its raised center cap.
    # The narrow X fade preserves the welded transition into the helmet shell.
    side = smoothstep(0.0955, 0.1005, ax)
    radial = 1.0 - smoothstep(1.12, 1.30, radius)
    return side * radial, radius


def superellipse(dy, dz, width, height, power):
    ny = dy / width
    nz = dz / height
    radius = math.sqrt(ny * ny + nz * nz)
    if radius < 1.0e-8:
        return dy, dz
    angle = math.atan2(nz, ny)
    cosine = math.cos(angle)
    sine = math.sin(angle)
    denominator = (
        abs(cosine) ** power + abs(sine) ** power) ** (1.0 / power)
    return (
        width * radius * cosine / denominator,
        height * radius * sine / denominator,
    )


def option_target(option, point, radius):
    sign = 1.0 if point.x >= 0.0 else -1.0
    protrusion = max(0.0, abs(point.x) - SIDE_BASE_X)
    dy = point.y - CY
    dz = point.z - CZ
    inner = 1.0 - smoothstep(0.34, 0.67, radius)

    if option == 1:  # wide, low, unmistakably non-circular
        dy, dz = superellipse(dy * 1.18, dz * 0.60, 0.064, 0.036, 7.0)
        depth = protrusion * 0.62
    elif option == 2:  # tall comms blade
        dy, dz = superellipse(dy * 0.40, dz * 1.15, 0.026, 0.076, 8.0)
        dy -= 0.009 * (dz / 0.076)
        depth = protrusion * 0.46
    elif option == 3:  # rear-swept armored chevron
        dy, dz = superellipse(dy * 0.82 + dz * 0.52, dz * 0.72,
                              0.066, 0.050, 5.0)
        depth = protrusion * (0.52 + 0.18 * clamp((dz + 0.05) / 0.10))
    elif option == 4:  # thin flush octagonal plate
        dy, dz = superellipse(dy * 0.84, dz * 0.76, 0.055, 0.052, 10.0)
        depth = protrusion * 0.16
    elif option == 5:  # outer armor rim with a deep central socket
        dy, dz = superellipse(dy * 0.86, dz * 0.80, 0.055, 0.052, 8.0)
        depth = protrusion * 0.54 - 0.010 * inner
    elif option == 6:  # front-pointing wedge
        front = clamp((-dy + 0.055) / 0.11)
        dy, dz = superellipse(dy * (1.35 if dy < 0 else 0.58), dz * 0.62,
                              0.070, 0.042, 6.0)
        depth = protrusion * (0.38 + 0.42 * front)
    elif option == 7:  # D shield: clipped front, armored rear
        dy = max(dy * 0.82, -0.018)
        if dy > 0.0:
            dy *= 1.46
        dy, dz = superellipse(dy, dz * 0.78, 0.065, 0.054, 8.0)
        depth = protrusion * 0.58
    elif option == 8:  # rotated diamond pivot
        angle = math.radians(43.0)
        ry = dy * math.cos(angle) - dz * math.sin(angle)
        rz = dy * math.sin(angle) + dz * math.cos(angle)
        ry, rz = superellipse(ry * 0.74, rz * 0.74, 0.053, 0.053, 1.05)
        dy = ry * math.cos(-angle) - rz * math.sin(-angle)
        dz = ry * math.sin(-angle) + rz * math.cos(-angle)
        depth = protrusion * 0.50
    elif option == 9:  # compact squared mechanical hinge
        dy, dz = superellipse(dy * 0.58, dz * 0.62, 0.044, 0.048, 14.0)
        dy += 0.010
        depth = protrusion * 0.78 - 0.004 * inner
    elif option == 10:  # remove the headphone read; collapse into side armor
        dy, dz = superellipse(dy * 0.48, dz * 0.54, 0.034, 0.039, 9.0)
        depth = protrusion * 0.01 - 0.004 * inner
    else:
        raise ValueError(option)
    return Vector((sign * (SIDE_BASE_X + depth), CY + dy, CZ + dz))


def apply_option(obj, option, original_world):
    inverse = obj.matrix_world.inverted()
    changed = []
    max_displacement = 0.0
    for index, original in enumerate(original_world):
        weight, radius = ear_weight(original)
        if weight <= 1.0e-5:
            continue
        target = option_target(option, original, radius)
        edited = Vector((
            lerp(original.x, target.x, weight),
            lerp(original.y, target.y, weight),
            lerp(original.z, target.z, weight),
        ))
        obj.data.vertices[index].co = inverse @ edited
        changed.append(index)
        max_displacement = max(max_displacement, (edited - original).length)
    obj.data.update()
    bpy.context.view_layer.update()
    return {
        "changed_vertices": len(changed),
        "max_displacement_m": max_displacement,
        "bbox_min": [min(original_world[i][axis] for i in changed) for axis in range(3)],
        "bbox_max": [max(original_world[i][axis] for i in changed) for axis in range(3)],
    }


def restore(obj, original_local):
    for vertex, coordinate in zip(obj.data.vertices, original_local):
        vertex.co = coordinate
    obj.data.update()
    bpy.context.view_layer.update()


def look_at(obj, target):
    obj.rotation_euler = (
        Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


def setup_render():
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 720
    scene.render.resolution_y = 720
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    scene.view_settings.look = "AgX - Medium High Contrast"

    world = bpy.data.worlds.new("MediumEarOptionsWorld")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (
        0.004, 0.008, 0.013, 1.0)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.19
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
        look_at(light, (0, 0, 1.70))

    area("EarOptionKey", 510, 2.2, (1.0, 0.82, 0.67), (-1.7, -2.4, 2.8))
    area("EarOptionFill", 250, 2.4, (0.30, 0.62, 1.0), (1.8, -1.2, 2.3))
    area("EarOptionRim", 600, 1.9, (0.22, 1.0, 0.62), (0.7, 2.0, 2.6))

    data = bpy.data.cameras.new("MediumEarOptionCamera")
    data.type = "ORTHO"
    data.ortho_scale = 0.50
    camera = bpy.data.objects.new("MediumEarOptionCamera", data)
    scene.collection.objects.link(camera)
    camera.location = (1.72, -2.75, 1.72)
    look_at(camera, (0, -0.005, 1.69))
    scene.camera = camera
    return scene


FONT = {
    "0": ("01110", "10001", "10011", "10101", "11001", "10001", "01110"),
    "1": ("00100", "01100", "00100", "00100", "00100", "00100", "01110"),
    "2": ("01110", "10001", "00001", "00010", "00100", "01000", "11111"),
    "3": ("11110", "00001", "00001", "01110", "00001", "00001", "11110"),
    "4": ("00010", "00110", "01010", "10010", "11111", "00010", "00010"),
    "5": ("11111", "10000", "10000", "11110", "00001", "00001", "11110"),
    "6": ("01110", "10000", "10000", "11110", "10001", "10001", "01110"),
    "7": ("11111", "00001", "00010", "00100", "01000", "01000", "01000"),
    "8": ("01110", "10001", "10001", "01110", "10001", "10001", "01110"),
    "9": ("01110", "10001", "10001", "01111", "00001", "00001", "01110"),
}


def draw_number(canvas, label, center_x, y, scale=6):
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


def label_image(raw_path, final_path, label):
    image = bpy.data.images.load(raw_path, check_existing=False)
    width, height = map(int, image.size)
    pixels = np.empty(width * height * 4, dtype=np.float32)
    image.pixels.foreach_get(pixels)
    tile = pixels.reshape((height, width, 4))
    label_height = 64
    canvas = np.zeros((height + label_height, width, 4), dtype=np.float32)
    canvas[:, :, :3] = (0.004, 0.008, 0.013)
    canvas[:, :, 3] = 1.0
    canvas[:height] = tile
    draw_number(canvas, label, width // 2, height + 11)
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


def compose_sheet(paths, output_path):
    tiles = []
    for path in paths:
        image = bpy.data.images.load(path, check_existing=False)
        width, height = map(int, image.size)
        pixels = np.empty(width * height * 4, dtype=np.float32)
        image.pixels.foreach_get(pixels)
        tiles.append(pixels.reshape((height, width, 4)))
        bpy.data.images.remove(image)
    tile_height, tile_width = tiles[0].shape[:2]
    canvas = np.zeros((tile_height * 2, tile_width * 5, 4), dtype=np.float32)
    canvas[:, :, 3] = 1.0
    for index, tile in enumerate(tiles):
        row = index // 5
        column = index % 5
        y = (1 - row) * tile_height
        x = column * tile_width
        canvas[y:y + tile_height, x:x + tile_width] = tile
    output = bpy.data.images.new(
        os.path.basename(output_path), width=tile_width * 5,
        height=tile_height * 2, alpha=False)
    output.pixels.foreach_set(canvas.reshape(-1))
    output.filepath_raw = output_path
    output.file_format = "PNG"
    output.save()
    bpy.data.images.remove(output)


def main():
    bpy.ops.wm.open_mainfile(filepath=SOURCE)
    os.makedirs(OUTPUT, exist_ok=True)
    obj = bpy.data.objects[BASE_OBJECT]
    original_local = [vertex.co.copy() for vertex in obj.data.vertices]
    original_world = [obj.matrix_world @ coordinate for coordinate in original_local]
    scene = setup_render()
    scene["review_only"] = True
    scene["official_medium_modified"] = False
    scene["unity_exported"] = False

    original_path = os.path.join(OUTPUT, "00_original.png")
    scene.render.filepath = original_path
    bpy.ops.render.render(write_still=True)

    paths = []
    audits = {}
    for number, name in OPTIONS:
        restore(obj, original_local)
        audits[f"{number:02d}_{name}"] = apply_option(
            obj, number, original_world)
        raw = os.path.join(OUTPUT, f"raw_{number:02d}.png")
        final = os.path.join(OUTPUT, f"{number:02d}_{name.lower()}.png")
        scene.render.filepath = raw
        bpy.ops.render.render(write_still=True)
        label_image(raw, final, f"{number:02d}")
        paths.append(final)

    restore(obj, original_local)
    sheet = os.path.join(OUTPUT, "medium_ear_options_01_10.png")
    compose_sheet(paths, sheet)
    return {
        "source": SOURCE,
        "original": original_path,
        "sheet": sheet,
        "options": paths,
        "audits": audits,
        "official_modified": False,
        "unity_exported": False,
    }


if __name__ == "__main__":
    result = main()
