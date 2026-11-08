#!/usr/bin/env -S blender --background --python
"""Rasterize Hunter UV triangles by anatomical region for authored decal work."""

import bpy
import os
import sys

sys.path.append("/Users/koshy/Library/Python/3.13/lib/python/site-packages")
from PIL import Image, ImageDraw


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
FBX = os.path.join(REPO, "Assets", "Meshes", "Character", "SK_Hunter_Human.fbx")
OUTPUT = os.path.join(
    REPO, "Artifacts", "concepts", "light-hunter-rescue", "uv-authoring",
    "hunter_uv_regions.png")
SIZE = 2048

REGIONS = {
    "head": ((220, 65, 65), ("head", "neck", "c_subneck")),
    "torso": ((55, 150, 225), ("root", "spine_")),
    "left_arm": ((65, 205, 115), ("shoulder.l", "arm_", "forearm_", "hand.l")),
    "right_arm": ((30, 125, 70), ("shoulder.r", "arm_", "forearm_", "hand.r")),
    "left_leg": ((235, 165, 45), ("thigh_stretch.l", "thigh_twist.l", "leg_stretch.l",
                                         "leg_twist.l", "foot.l", "toes_01.l")),
    "right_leg": ((235, 95, 40), ("thigh_stretch.r", "thigh_twist.r", "leg_stretch.r",
                                          "leg_twist.r", "foot.r", "toes_01.r")),
}


def region_for(obj, polygon):
    scores = {name: 0.0 for name in REGIONS}
    for vertex_index in polygon.vertices:
        vertex = obj.data.vertices[vertex_index]
        for link in vertex.groups:
            group_name = obj.vertex_groups[link.group].name
            for region, (_, prefixes) in REGIONS.items():
                if any(group_name.startswith(prefix) for prefix in prefixes):
                    scores[region] += link.weight
    return max(scores, key=scores.get)


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=FBX)
    obj = next(item for item in bpy.context.scene.objects
               if item.type == "MESH" and "LOD0" in item.name)
    uv = obj.data.uv_layers.active.data
    image = Image.new("RGB", (SIZE, SIZE), (12, 12, 16))
    draw = ImageDraw.Draw(image)
    for polygon in obj.data.polygons:
        color = REGIONS[region_for(obj, polygon)][0]
        points = []
        for loop_index in polygon.loop_indices:
            coord = uv[loop_index].uv
            points.append((round(coord.x * (SIZE - 1)),
                           round((1.0 - coord.y) * (SIZE - 1))))
        draw.polygon(points, fill=color)
        draw.line(points + [points[0]], fill=(6, 6, 8), width=1)
    os.makedirs(os.path.dirname(OUTPUT), exist_ok=True)
    image.save(OUTPUT)
    print("wrote", OUTPUT)


if __name__ == "__main__":
    main()
