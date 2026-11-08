#!/usr/bin/env -S blender --background --python
"""Render corrected upper-body finalists with a clipping-readable clay pass."""

import os
import runpy
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
BLEND = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_UpperBodyFinalistsV3.blend"
OUTPUT = REPO / "Artifacts/concepts/light-hunter-rescue/upperbody-finalists-v3"
HELPER = REPO / "Tools/blender/render_hunter_pbr_proof.py"

STYLES = {
    "01_keystone": "STYLE_01_KEYSTONE_",
    "10_family_full": "STYLE_10_FAMILY_FULL_",
}

VIEWS = {
    "front": ((0.0, -2.15, 1.34), (0.0, 0.0, 1.30)),
    "threequarter": ((1.34, -1.80, 1.38), (0.0, 0.0, 1.30)),
    "side": ((2.15, 0.0, 1.34), (0.0, 0.0, 1.29)),
}


def material(name, color, metallic, roughness):
    value = bpy.data.materials.new(name)
    value.use_nodes = True
    shader = value.node_tree.nodes.get("Principled BSDF")
    shader.inputs["Base Color"].default_value = color
    shader.inputs["Metallic"].default_value = metallic
    shader.inputs["Roughness"].default_value = roughness
    return value


def assign(obj, value):
    obj.data.materials.clear()
    obj.data.materials.append(value)


def main():
    helper = runpy.run_path(str(HELPER), run_name="hunter_render_helper")
    helper["setup_scene"].__globals__["BLEND"] = str(BLEND)
    scene, camera = helper["setup_scene"]()
    scene.render.resolution_x = 720
    scene.render.resolution_y = 840
    scene.render.resolution_percentage = 100
    camera.data.lens = 74

    base = material("LightHost_Matte", (.105, .135, .145, 1.0), .05, .72)
    armor = material("FamilyPlate_Matte", (.045, .42, .38, 1.0), .10, .53)
    edge = material("FamilyPlate_Edge", (.12, .68, .59, 1.0), .08, .48)

    for obj in scene.objects:
        if obj.type == "MESH":
            obj.hide_render = True
    host = bpy.data.objects.get("Hunter_LOD0")
    if host is None:
        raise RuntimeError("Hunter_LOD0 missing")
    host.hide_render = False
    assign(host, base)

    OUTPUT.mkdir(parents=True, exist_ok=True)
    for style, prefix in STYLES.items():
        for collection in bpy.data.collections:
            if collection.name.startswith("STYLE_"):
                collection.hide_render = False
        plates = [obj for obj in scene.objects
                  if obj.type == "MESH" and obj.name.startswith(prefix)]
        if not plates:
            raise RuntimeError("No plates for " + style)
        for obj in scene.objects:
            if obj.type == "MESH" and obj.name.startswith("STYLE_"):
                obj.hide_render = True
        for index, obj in enumerate(sorted(plates, key=lambda item: item.name)):
            obj.hide_render = False
            assign(obj, armor if index % 2 == 0 else edge)

        destination = OUTPUT / style
        destination.mkdir(parents=True, exist_ok=True)
        for view_name, (position, target) in VIEWS.items():
            camera.location = position
            helper["look_at"](camera, target)
            scene.render.filepath = str(destination / (view_name + ".png"))
            bpy.ops.render.render(write_still=True)

    return {"blend": str(BLEND), "styles": list(STYLES), "views": list(VIEWS)}


if __name__ == "__main__":
    print(main())
