#!/usr/bin/env -S blender --background --python
"""Render before/after proofs for native armor relief and calf slimming."""

import runpy
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
BLEND = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_GaleRaisedArmorSlimCalfV1.blend"
OUTPUT = REPO / "Artifacts/concepts/light-hunter-rescue/gale-raised-armor-slim-calf-v1"


def main():
    helper = runpy.run_path(str(REPO / "Tools/blender/render_hunter_pbr_proof.py"), run_name="helper")
    helper["setup_scene"].__globals__["BLEND"] = str(BLEND)
    scene, camera = helper["setup_scene"]()
    scene.render.resolution_x = 620
    scene.render.resolution_y = 820
    scene.render.resolution_percentage = 100
    body = bpy.data.objects["Hunter_LOD0_BackWaistV1"]
    keys = body.data.shape_keys.key_blocks

    for obj in scene.objects:
        if obj.type == "MESH":
            obj.hide_render = obj != body
    body.hide_render = False

    full_views = {
        "front": ((0.0, -3.35, 1.30), (0.0, 0.0, .91), 64),
        "threequarter": ((2.55, -2.65, 1.34), (0.0, 0.0, .93), 64),
        "side": ((3.35, 0.0, 1.30), (0.0, 0.0, .91), 64),
        "back": ((0.0, 3.35, 1.30), (0.0, 0.0, .91), 64),
    }
    detail_views = {
        "upper_front": ((0.0, -2.05, 1.30), (0.0, 0.0, 1.27), 72),
        "upper_threequarter": ((1.55, -1.65, 1.32), (0.0, 0.0, 1.26), 72),
        "calves_front": ((0.0, -2.10, .48), (0.0, 0.0, .43), 74),
        "calves_threequarter": ((1.55, -1.65, .50), (0.0, 0.0, .43), 74),
    }
    OUTPUT.mkdir(parents=True, exist_ok=True)
    renders = []
    for state, value in (("before", 0.0), ("after", 1.0)):
        keys["CalfSlim_V1"].value = value
        keys["UpperArmorRelief_V1"].value = value
        for name, (position, target, lens) in {**full_views, **detail_views}.items():
            camera.location = position
            camera.data.lens = lens
            helper["look_at"](camera, target)
            path = OUTPUT / f"{state}_{name}.png"
            scene.render.filepath = str(path)
            bpy.ops.render.render(write_still=True)
            renders.append(str(path))
    keys["CalfSlim_V1"].value = 1.0
    keys["UpperArmorRelief_V1"].value = 1.0
    return {"blend": str(BLEND), "renders": renders}


if __name__ == "__main__":
    print(main())
