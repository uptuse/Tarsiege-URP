"""Export the original Kite helmet's central crown plate as UV triangles.

Run with Blender against the signed-off stitched-head source blend.  The mask
is selected in model space so the authored seams, rather than a painted stripe,
define the edge of the darker center plate.
"""

from __future__ import annotations

import json
from pathlib import Path

import bpy


ROOT = Path(bpy.path.abspath("//")).parents[3]
OUTPUT = ROOT / "Tools/blender/generated/light-from-medium/kite_crown_center_plate_uv.json"
OBJECT_NAME = "LFM_V3_Meshy_ShellNeck_LOD0"


def is_center_plate(center) -> bool:
    # The stitched shell uses Z-up model coordinates.  This selects the raised
    # central crown/forehead plate while excluding the side shells and rear cap.
    width = 0.024 + max(0.0, 1.742 - center.z) * 0.20
    return (
        center.z >= 1.690
        and -0.122 <= center.y <= 0.055
        and abs(center.x) <= width
    )


def main() -> None:
    obj = bpy.data.objects[OBJECT_NAME]
    mesh = obj.data
    uv_layer = mesh.uv_layers.active.data
    mesh.calc_loop_triangles()

    triangles = []
    selected_polygons = set()
    for triangle in mesh.loop_triangles:
        center = sum(
            (mesh.vertices[index].co for index in triangle.vertices),
            start=mesh.vertices[triangle.vertices[0]].co.copy() * 0.0,
        ) / 3.0
        if not is_center_plate(center):
            continue
        selected_polygons.add(triangle.polygon_index)
        triangles.append(
            [[uv_layer[index].uv.x, uv_layer[index].uv.y] for index in triangle.loops]
        )

    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    OUTPUT.write_text(
        json.dumps(
            {
                "object": OBJECT_NAME,
                "selected_polygons": len(selected_polygons),
                "triangles": triangles,
            },
            indent=2,
        )
        + "\n"
    )
    print(json.dumps({"output": str(OUTPUT), "triangles": len(triangles)}))


main()
