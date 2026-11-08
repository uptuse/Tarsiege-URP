#!/usr/bin/env -S blender --background --python
"""Render full-body and close proofs for the Keystone V2 girdle."""

import runpy
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
BLEND = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneBeltCrotchV2.blend"
OUTPUT = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-belt-crotch-v2"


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
    belt_material = materials["material"](
        "Keystone_BeltV2", (.018, .105, .105, 1.0), .12, .58)
    panel_material = materials["material"](
        "Keystone_PelvicPanelV2", (.025, .22, .21, 1.0), .10, .58)
    knee_material = materials["material"](
        "Keystone_Knee", (.035, .29, .28, 1.0), .10, .58)
    calf_material = materials["material"](
        "Keystone_CalfFlex", (.055, .09, .105, 1.0), .03, .78)
    boot_material = materials["material"](
        "Keystone_Boot", (.16, .20, .22, 1.0), .08, .66)

    for obj in scene.objects:
        if obj.type == "MESH":
            obj.hide_render = True
    host = bpy.data.objects.get("Hunter_LOD0_SegmentedLegs") or bpy.data.objects["Hunter_LOD0"]
    host.hide_render = False
    if host.name == "Hunter_LOD0_SegmentedLegs":
        face_material_indices = [polygon.material_index for polygon in host.data.polygons]
        host.data.materials.clear()
        for material in (
                host_material, upper_material, knee_material,
                upper_material, calf_material, boot_material):
            host.data.materials.append(material)
        for polygon, material_index in zip(host.data.polygons, face_material_indices):
            polygon.material_index = material_index
    else:
        materials["assign"](host, host_material)
    for obj in scene.objects:
        if obj.type != "MESH":
            continue
        if obj.name == "STYLE_01_KEYSTONE_BeltV2":
            obj.hide_render = False
            materials["assign"](obj, belt_material)
        elif (obj.name == "STYLE_01_KEYSTONE_PelvicPanelV2" or
              obj.name.startswith("STYLE_01_KEYSTONE_PelvicBridge")):
            obj.hide_render = False
            materials["assign"](obj, panel_material)
        elif obj.name == "STYLE_01_KEYSTONE_TorsoFoundation":
            obj.hide_render = False
            materials["assign"](obj, panel_material)
        elif "Inset" in obj.name:
            obj.hide_render = False
            materials["assign"](obj, panel_material)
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
        "arms_front": ((0.0, -2.05, 1.46), (0.0, 0.02, 1.30), 74),
        "arms_threequarter": ((1.45, -1.58, 1.48), (0.04, 0.02, 1.30), 74),
        "arms_side": ((2.08, 0.0, 1.46), (0.05, 0.02, 1.30), 74),
        "arms_back": ((0.0, 2.05, 1.46), (0.0, 0.02, 1.30), 74),
        "waist_front": ((0.0, -1.62, 1.22), (0.0, 0.01, 1.10), 82),
        "waist_threequarter": ((1.02, -1.30, 1.23), (0.0, 0.01, 1.10), 82),
        "waist_side": ((1.62, 0.0, 1.22), (0.0, 0.01, 1.10), 82),
        "waist_back": ((0.0, 1.62, 1.22), (0.0, 0.01, 1.10), 82),
        "legs_front": ((0.0, -2.02, .76), (0.0, 0.0, .53), 72),
        "legs_threequarter": ((1.34, -1.58, .78), (0.0, 0.0, .53), 72),
        "legs_side": ((2.02, 0.0, .76), (0.0, 0.0, .53), 72),
        "legs_back": ((0.0, 2.02, .76), (0.0, 0.0, .53), 72),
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
