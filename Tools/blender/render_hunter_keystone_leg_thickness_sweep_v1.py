#!/usr/bin/env -S blender --background --python
"""Render labeled front and three-quarter proofs for the ten relief candidates."""

import math
import runpy
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
BLEND = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneLegThicknessSweepV1.blend"
OUTPUT = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-leg-thickness-sweep-v1"


def make_label(camera, material):
    curve = bpy.data.curves.new("ThicknessLabel", "FONT")
    curve.align_x = "CENTER"
    curve.align_y = "CENTER"
    curve.size = .060
    curve.extrude = 0.0
    label = bpy.data.objects.new("ThicknessLabel", curve)
    bpy.context.scene.collection.objects.link(label)
    label.data.materials.append(material)
    label.parent = camera
    label.location = (0.0, .54, -1.0)
    label.rotation_euler = (0.0, 0.0, 0.0)
    return label


def main():
    helper = runpy.run_path(
        str(REPO / "Tools/blender/render_hunter_pbr_proof.py"), run_name="helper")
    materials = runpy.run_path(
        str(REPO / "Tools/blender/render_hunter_upperbody_finalists_v3.py"),
        run_name="materials")
    helper["setup_scene"].__globals__["BLEND"] = str(BLEND)
    scene, camera = helper["setup_scene"]()
    scene.render.resolution_x = 520
    scene.render.resolution_y = 700
    scene.render.resolution_percentage = 100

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
    label_material = materials["material"](
        "Proof_Label", (.72, 1.0, .96, 1.0), .0, .45)

    for obj in scene.objects:
        if obj.type == "MESH":
            obj.hide_render = True
    candidates = sorted(
        [obj for obj in scene.objects if obj.name.startswith("Hunter_LOD0_SegmentedLegs_T")],
        key=lambda obj: obj["plate_relief_percent"])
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
        elif obj.name.startswith("STYLE_01_KEYSTONE_"):
            obj.hide_render = False
            materials["assign"](obj, upper_material)

    label = make_label(camera, label_material)
    views = {
        "front": ((0.0, -2.02, .76), (0.0, 0.0, .53), 72),
        "threequarter": ((1.34, -1.58, .78), (0.0, 0.0, .53), 72),
    }
    OUTPUT.mkdir(parents=True, exist_ok=True)
    rendered = []
    for candidate in candidates:
        indices = [polygon.material_index for polygon in candidate.data.polygons]
        candidate.data.materials.clear()
        for material in (
                host_material, upper_material, knee_material,
                upper_material, calf_material, boot_material):
            candidate.data.materials.append(material)
        for polygon, material_index in zip(candidate.data.polygons, indices):
            polygon.material_index = material_index
        candidate.hide_render = False
        percent = candidate["plate_relief_percent"]
        label.data.body = f"{percent:02d}%   •   {candidate['plate_relief_mm']:.1f} mm"
        for view_name, (position, target, lens) in views.items():
            camera.location = position
            camera.data.lens = lens
            helper["look_at"](camera, target)
            path = OUTPUT / f"T{percent:02d}_{view_name}.png"
            scene.render.filepath = str(path)
            bpy.ops.render.render(write_still=True)
            rendered.append(str(path))
        candidate.hide_render = True
    return {"blend": str(BLEND), "renders": rendered}


if __name__ == "__main__":
    print(main())
