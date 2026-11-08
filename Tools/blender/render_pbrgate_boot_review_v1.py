#!/usr/bin/env -S blender --background --python
"""Render close review angles for the +30% integrated Hunter boot derivative."""

import importlib.util
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
BLEND = REPO / "Tools/blender/generated/hunter/SK_Hunter_PBRGate_AnklePlus30_MediumBootV1.blend"
OUTPUT = REPO / "Artifacts/concepts/light-hunter-rescue/pbrgate-ankle-plus30-medium-boot-v1"
HELPER = REPO / "Tools/blender/render_hunter_pbr_proof.py"

VIEWS = {
    "front": ((0.0, -1.34, .31), (0.0, .00, .17)),
    "threequarter": ((1.02, -1.08, .31), (0.0, .00, .17)),
    "side": ((1.42, .00, .31), (0.0, .00, .17)),
    "back": ((0.0, 1.34, .31), (0.0, .00, .17)),
}


def main():
    spec = importlib.util.spec_from_file_location("hunter_pbr_render_helpers", HELPER)
    helper = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(helper)
    helper.BLEND = str(BLEND)
    scene, camera = helper.setup_scene()
    scene.render.resolution_x = 760
    scene.render.resolution_y = 680
    camera.data.lens = 68

    body = bpy.data.objects["Hunter_LOD0"]
    for polygon in body.data.polygons:
        polygon.use_smooth = True

    for team_name, values in helper.TEAMS.items():
        body.data.materials.clear()
        body.data.materials.append(helper.body_material(team_name, values))
        team_output = OUTPUT / team_name
        team_output.mkdir(parents=True, exist_ok=True)
        for view_name, (position, target) in VIEWS.items():
            camera.location = position
            helper.look_at(camera, target)
            scene.render.filepath = str(team_output / (view_name + ".png"))
            bpy.ops.render.render(write_still=True)

    result = {"blend": str(BLEND), "output": str(OUTPUT),
              "teams": list(helper.TEAMS), "views": list(VIEWS)}
    return result


if __name__ == "__main__":
    print(main())
