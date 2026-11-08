#!/usr/bin/env -S blender --background --python
"""Report the existing Medium eye-band faces for a pattern-only visor pass."""

import json
import os

import bpy

REPO = "/Users/koshy/Tarsiege-URP"
OFFICIAL_MEDIUM = os.path.join(
    REPO, "Tools/blender/generated/official-armor/OFFICIAL_Medium.blend")
EYE_FACES = {
    22, 24, 31, 32, 33, 34, 35, 36, 38, 39, 40,
    775, 777, 784, 785, 786, 787, 788, 789, 791, 792, 793,
    8267, 8269, 8276, 8277, 8278, 8279, 8280, 8282, 8283,
    8896, 8898, 8905, 8906, 8907, 8908, 8909, 8911, 8912,
}
VISOR_FACES = {72, 75, 428, 819, 822, 8007, 8010, 8631, 8634, 8935}


bpy.ops.wm.open_mainfile(filepath=OFFICIAL_MEDIUM)
obj = bpy.data.objects["MEDIUM_BaseBody"]
mesh = obj.data
rows = []
for polygon in mesh.polygons:
    face_index = polygon.index
    points = [obj.matrix_world @ mesh.vertices[index].co
              for index in polygon.vertices]
    center = [sum(point[axis] for point in points) / len(points)
              for axis in range(3)]
    if not (abs(center[0]) <= .09 and center[1] <= -.12 and
            1.645 <= center[2] <= 1.690):
        continue
    rows.append({
        "face": face_index,
        "center": center,
        "min": [min(point[axis] for point in points) for axis in range(3)],
        "max": [max(point[axis] for point in points) for axis in range(3)],
        "vertices": list(polygon.vertices),
        "material": obj.material_slots[polygon.material_index].material.name,
        "set": ("visor" if face_index in VISOR_FACES else
                "legacy_eye" if face_index in EYE_FACES else "candidate"),
    })
print("MEDIUM_EYE_FACES=" + json.dumps(rows, sort_keys=True))
