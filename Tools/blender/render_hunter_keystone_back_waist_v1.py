#!/usr/bin/env -S blender --background --python
"""Render same-angle before/after proofs for the upper-back and waist pass."""

import runpy
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
BLEND = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneBackWaistV1.blend"
OUTPUT = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-back-waist-v1"


def assign_review_materials(body, plates, materials):
    host_material = materials["material"]("Host_Matte", (.105, .135, .145, 1.0), .05, .72)
    upper_material = materials["material"]("Keystone_Upper", (.045, .42, .38, 1.0), .10, .53)
    belt_material = materials["material"]("Keystone_BeltV2", (.018, .105, .105, 1.0), .12, .58)
    panel_material = materials["material"]("Keystone_PelvicPanelV2", (.025, .22, .21, 1.0), .10, .58)
    knee_material = materials["material"]("Keystone_Knee", (.035, .29, .28, 1.0), .10, .58)
    calf_material = materials["material"]("Keystone_CalfFlex", (.055, .09, .105, 1.0), .03, .78)
    boot_material = materials["material"]("Keystone_Boot", (.16, .20, .22, 1.0), .08, .66)
    indices = [polygon.material_index for polygon in body.data.polygons]
    body.data.materials.clear()
    for material in (host_material, upper_material, knee_material, upper_material, calf_material, boot_material):
        body.data.materials.append(material)
    for polygon, material_index in zip(body.data.polygons, indices):
        polygon.material_index = material_index
    for plate in plates:
        source_name = plate.get("source_plate", "")
        if "Belt" in source_name:
            materials["assign"](plate, belt_material)
        elif "PelvicBridge" in source_name or "TorsoFoundation" in source_name:
            materials["assign"](plate, panel_material)
        else:
            materials["assign"](plate, upper_material)


def main():
    helper = runpy.run_path(str(REPO / "Tools/blender/render_hunter_pbr_proof.py"), run_name="helper")
    materials = runpy.run_path(str(REPO / "Tools/blender/render_hunter_upperbody_finalists_v3.py"), run_name="materials")
    helper["setup_scene"].__globals__["BLEND"] = str(BLEND)
    scene, camera = helper["setup_scene"]()
    scene.render.resolution_x = 560
    scene.render.resolution_y = 760
    scene.render.resolution_percentage = 100

    for obj in scene.objects:
        if obj.type == "MESH":
            obj.hide_render = True

    candidates = {
        "before": (
            bpy.data.objects["Hunter_LOD0_WholeBody_T25"],
            [obj for obj in scene.objects if obj.type == "MESH" and obj.name.endswith("_T25") and obj.get("candidate_role") == "armor_plate"],
        ),
        "after": (
            bpy.data.objects["Hunter_LOD0_BackWaistV1"],
            [obj for obj in scene.objects if obj.type == "MESH" and obj.name.endswith("_BackWaistV1") and obj.get("candidate_role") == "armor_plate"],
        ),
    }
    views = {
        "front": ((0.0, -3.35, 1.30), (0.0, 0.0, .91), 64),
        "threequarter": ((2.55, -2.65, 1.34), (0.0, 0.0, .93), 64),
        "side": ((3.35, 0.0, 1.30), (0.0, 0.0, .91), 64),
        "back": ((0.0, 3.35, 1.30), (0.0, 0.0, .91), 64),
    }
    OUTPUT.mkdir(parents=True, exist_ok=True)
    rendered = []
    for candidate_name, (body, plates) in candidates.items():
        assign_review_materials(body, plates, materials)
        body.hide_render = False
        for plate in plates:
            plate.hide_render = False
        for view_name, (position, target, lens) in views.items():
            camera.location = position
            camera.data.lens = lens
            helper["look_at"](camera, target)
            path = OUTPUT / f"{candidate_name}_{view_name}.png"
            scene.render.filepath = str(path)
            bpy.ops.render.render(write_still=True)
            rendered.append(str(path))
        body.hide_render = True
        for plate in plates:
            plate.hide_render = True
    return {"blend": str(BLEND), "renders": rendered}


if __name__ == "__main__":
    print(main())
