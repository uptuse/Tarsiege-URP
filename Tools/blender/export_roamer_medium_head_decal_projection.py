#!/usr/bin/env -S blender --background --python
"""Export UV-to-world projection data for real Medium helmet decal bakes."""

import json
import os

import bpy


REPO = "/Users/koshy/Tarsiege-URP"
BLEND = os.path.join(
    REPO, "Tools/blender/generated/official-armor/OFFICIAL_Medium.blend")
SOURCE = os.path.join(
    REPO, "Artifacts/reviews/roamer-medium-head-pbr/HEAD_ATLAS_GEOMETRY.json")
OUTPUT = os.path.join(
    REPO, "Artifacts/reviews/roamer-medium-head-decals/HEAD_DECAL_PROJECTION.json")


bpy.ops.wm.open_mainfile(filepath=BLEND)
with open(SOURCE, "r", encoding="utf-8") as handle:
    atlas = json.load(handle)

triangles = []
for source in atlas["triangles"]:
    obj = bpy.data.objects[source["object"]]
    polygon = obj.data.polygons[source["face"]]
    if len(polygon.vertices) != 3:
        raise RuntimeError("Decal projection requires triangular head faces")
    uv_layer = obj.data.uv_layers.active.data
    current_uv = [list(uv_layer[index].uv) for index in polygon.loop_indices]
    error = max(abs(current_uv[corner][axis] - source["uv"][corner][axis])
                for corner in range(3) for axis in range(2))
    if error > 1e-6:
        raise RuntimeError(
            f"Head atlas UV drifted before decal projection: {obj.name}:{polygon.index}")
    normal_matrix = obj.matrix_world.to_3x3()
    triangles.append({
        "object": obj.name,
        "face": polygon.index,
        "zone": source["zone"],
        "uv": current_uv,
        "world": [list(obj.matrix_world @ obj.data.vertices[index].co)
                  for index in polygon.vertices],
        "normal": list((normal_matrix @ polygon.normal).normalized()),
    })

os.makedirs(os.path.dirname(OUTPUT), exist_ok=True)
payload = {
    "atlas_size": atlas["atlas_size"],
    "uv_margin_pixels": atlas["uv_margin_pixels"],
    "triangle_count": len(triangles),
    "triangles": triangles,
}
with open(OUTPUT, "w", encoding="utf-8") as handle:
    json.dump(payload, handle, indent=2, sort_keys=True)
    handle.write("\n")
print("HEAD_DECAL_PROJECTION=" + json.dumps({
    "path": OUTPUT,
    "triangle_count": len(triangles),
}, sort_keys=True))
