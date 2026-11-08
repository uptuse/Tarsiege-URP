#!/usr/bin/env -S blender --background --python
"""Render full-body and close hip proofs for Keystone Hip V1."""

import runpy
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
BLEND = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneHipV1.blend"
OUTPUT = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-hip-v1"


def main():
    helper = runpy.run_path(
        str(REPO / "Tools/blender/render_hunter_pbr_proof.py"), run_name="helper")
    materials = runpy.run_path(
        str(REPO / "Tools/blender/render_hunter_upperbody_finalists_v3.py"),
        run_name="materials")
    helper["setup_scene"].__globals__["BLEND"] = str(BLEND)
    scene, camera = helper["setup_scene"]()
    scene.render.resolution_x = 720
    scene.render.resolution_y = 900
    camera.data.lens = 66

    host_material = materials["material"](
        "Host_Matte", (.105, .135, .145, 1.0), .05, .72)
    upper_material = materials["material"](
        "Keystone_Upper", (.045, .42, .38, 1.0), .10, .53)
    hip_material = materials["material"](
        "Keystone_Hips", (.085, .58, .49, 1.0), .08, .50)
    belt_material = materials["material"](
        "Keystone_Belt", (.018, .105, .105, 1.0), .12, .58)
    panel_material = materials["material"](
        "Keystone_PelvicPanel", (.030, .29, .27, 1.0), .10, .56)

    for obj in scene.objects:
        if obj.type == "MESH":
            obj.hide_render = True
    host = bpy.data.objects["Hunter_LOD0"]
    host.hide_render = False
    materials["assign"](host, host_material)
    for obj in scene.objects:
        if obj.type != "MESH":
            continue
        if obj.name == "STYLE_01_KEYSTONE_Belt":
            obj.hide_render = False
            materials["assign"](obj, belt_material)
        elif obj.name == "STYLE_01_KEYSTONE_PelvicPanel":
            obj.hide_render = False
            materials["assign"](obj, panel_material)
        elif (obj.name.startswith("STYLE_01_KEYSTONE_Hip") or
                obj.name.startswith("STYLE_01_KEYSTONE_UpperHip")):
            obj.hide_render = False
            materials["assign"](obj, hip_material)
        elif obj.name.startswith("STYLE_01_KEYSTONE_"):
            obj.hide_render = False
            materials["assign"](obj, upper_material)

    views = {
        "full_front": ((0.0, -3.35, 1.30), (0.0, 0.0, .91), 64),
        "full_threequarter": ((2.55, -2.65, 1.34), (0.0, 0.0, .93), 64),
        "full_side": ((3.42, 0.0, 1.30), (0.0, 0.0, .91), 64),
        "full_back": ((0.0, 3.35, 1.30), (0.0, 0.0, .91), 64),
        "hip_front": ((0.0, -1.40, 1.02), (0.0, 0.0, .95), 82),
        "hip_threequarter": ((.85, -1.12, 1.04), (0.0, 0.0, .95), 82),
        "hip_side": ((1.38, 0.0, 1.02), (0.0, 0.0, .95), 82),
        "hip_back": ((0.0, 1.40, 1.02), (0.0, 0.0, .95), 82),
    }
    OUTPUT.mkdir(parents=True, exist_ok=True)
    for name, (position, target, lens) in views.items():
        camera.location = position
        camera.data.lens = lens
        helper["look_at"](camera, target)
        scene.render.filepath = str(OUTPUT / (name + ".png"))
        bpy.ops.render.render(write_still=True)
    return {"blend": str(BLEND), "renders": list(views)}


if __name__ == "__main__":
    print(main())
