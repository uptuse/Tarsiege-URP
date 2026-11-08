#!/usr/bin/env -S blender --background --python
"""Report head polygons whose authored Gale atlas reads as green visor trim."""

import json
import os
from array import array

import bpy


REPO = "/Users/koshy/Tarsiege-URP"
BLEND = os.path.join(REPO, "Tools", "blender", "generated", "official-armor", "OFFICIAL_Medium.blend")

bpy.ops.wm.open_mainfile(filepath=BLEND)
obj = bpy.data.objects["MEDIUM_BaseBody"]
mesh = obj.data
uv_layer = mesh.uv_layers.active.data
image = bpy.data.images["T_Tactical_BaseColor_GalePaint.png"]
image.scale(512, 512)
width, height = image.size
pixels = array("f", [0.0]) * (width * height * 4)
image.pixels.foreach_get(pixels)


def sample(uv):
    x = min(width - 1, max(0, int((uv.x % 1.0) * width)))
    y = min(height - 1, max(0, int((uv.y % 1.0) * height)))
    offset = (y * width + x) * 4
    return tuple(pixels[offset + channel] for channel in range(3))


candidates = []
for polygon in mesh.polygons:
    points = [obj.matrix_world @ mesh.vertices[index].co for index in polygon.vertices]
    center = sum(points, points[0] * 0.0) / len(points)
    if not (abs(center.x) <= 0.12 and center.y <= -0.075 and 1.625 <= center.z <= 1.705):
        continue
    colors = [sample(uv_layer[loop].uv) for loop in polygon.loop_indices]
    color = tuple(sum(value[channel] for value in colors) / len(colors) for channel in range(3))
    green_score = color[1] - max(color[0], color[2])
    candidates.append({
        "face": polygon.index,
        "center": list(center),
        "color": list(color),
        "green_score": green_score,
        "vertices": list(polygon.vertices),
        "normal": list(obj.matrix_world.to_3x3() @ polygon.normal),
    })

print("VISOR_UV=" + json.dumps(sorted(candidates, key=lambda item: item["green_score"], reverse=True)[:160]))
