#!/usr/bin/env -S blender --background --python
"""Export the existing Hunter helmet UV islands for authored PBR paint work."""

import os
import sys
import bpy

sys.path.insert(0, os.path.dirname(__file__))
import humanize_hunter_v2 as hunter


OUTPUT = os.path.join(
    hunter.REPO, "Artifacts", "concepts", "light-hunter-rescue",
    "hunter_head_uv.ppm")


def draw_line(pixels, width, height, start, end):
    x0, y0 = start
    x1, y1 = end
    dx = abs(x1 - x0)
    sx = 1 if x0 < x1 else -1
    dy = -abs(y1 - y0)
    sy = 1 if y0 < y1 else -1
    error = dx + dy
    while True:
        for oy in (-1, 0, 1):
            for ox in (-1, 0, 1):
                x, y = x0 + ox, y0 + oy
                if 0 <= x < width and 0 <= y < height:
                    offset = (y * width + x) * 3
                    pixels[offset:offset + 3] = b"\x59\xf0\xa0"
        if x0 == x1 and y0 == y1:
            break
        twice = 2 * error
        if twice >= dy:
            error += dy
            x0 += sx
        if twice <= dx:
            error += dx
            y0 += sy

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=hunter.INPUT_FBX)
mesh = next(obj for obj in bpy.context.scene.objects
            if obj.type == "MESH" and obj.name == "Hunter_LOD0")
selected = []
for polygon in mesh.data.polygons:
    weight = sum(hunter.group_weight(
        mesh, mesh.data.vertices[index], hunter.HEAD_GROUP_PREFIXES)
        for index in polygon.vertices) / len(polygon.vertices)
    polygon.select = weight > .52
    if polygon.select:
        selected.append(polygon)
os.makedirs(os.path.dirname(OUTPUT), exist_ok=True)
width = height = 2048
pixels = bytearray(width * height * 3)
uv_layer = mesh.data.uv_layers.active.data
for polygon in selected:
    points = []
    for loop_index in polygon.loop_indices:
        uv = uv_layer[loop_index].uv
        points.append((round(uv.x * (width - 1)),
                       round((1.0 - uv.y) * (height - 1))))
    for index, start in enumerate(points):
        draw_line(pixels, width, height, start, points[(index + 1) % len(points)])
with open(OUTPUT, "wb") as handle:
    handle.write(("P6\n%d %d\n255\n" % (width, height)).encode("ascii"))
    handle.write(pixels)
print("wrote:", OUTPUT)
