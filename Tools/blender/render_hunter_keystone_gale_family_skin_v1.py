#!/usr/bin/env -S blender --background --python
"""Render the Gale family material transfer without overriding its materials."""

import runpy
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
BLEND = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneGaleFamilySkinV1.blend"
OUTPUT = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-gale-family-skin-v1"


def main():
    helper = runpy.run_path(str(REPO / "Tools/blender/render_hunter_pbr_proof.py"), run_name="helper")
    helper["setup_scene"].__globals__["BLEND"] = str(BLEND)
    scene, camera = helper["setup_scene"]()
    scene.render.resolution_x = 620
    scene.render.resolution_y = 820
    scene.render.resolution_percentage = 100

    body = bpy.data.objects["Hunter_LOD0_BackWaistV1"]
    plates = [
        obj for obj in scene.objects
        if obj.type == "MESH" and obj.name.endswith("_BackWaistV1")
        and obj.get("candidate_role") == "armor_plate"
    ]
    for obj in scene.objects:
        if obj.type == "MESH":
            obj.hide_render = obj not in [body, *plates]
    body.hide_render = False
    for plate in plates:
        plate.hide_render = False

    views = {
        "front": ((0.0, -3.35, 1.30), (0.0, 0.0, .91), 64),
        "threequarter": ((2.55, -2.65, 1.34), (0.0, 0.0, .93), 64),
        "side": ((3.35, 0.0, 1.30), (0.0, 0.0, .91), 64),
        "back": ((0.0, 3.35, 1.30), (0.0, 0.0, .91), 64),
    }
    OUTPUT.mkdir(parents=True, exist_ok=True)
    renders = []
    for name, (position, target, lens) in views.items():
        camera.location = position
        camera.data.lens = lens
        helper["look_at"](camera, target)
        path = OUTPUT / f"gale_family_{name}.png"
        scene.render.filepath = str(path)
        bpy.ops.render.render(write_still=True)
        renders.append(str(path))
    return {"blend": str(BLEND), "renders": renders}


if __name__ == "__main__":
    print(main())
