#!/usr/bin/env -S blender --background --python
"""Segment current Light legs on complete authored UV-panel islands."""

import json
import runpy
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneTorsoFoundationV1.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneSegmentedLegsV2.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-segmented-legs-v2"

# Mirrored authored islands.  These are whole UV panels, not spatially chopped
# subsets.  Their borders therefore follow the model's original intentional seams.
ISLAND_ROLES = {
    28: 1, 53: 1,                 # primary quad shells
    29: 2, 30: 2, 54: 2, 55: 2, # front/upper knee articulation
    32: 3, 57: 3,                 # continuous lower-leg shells
    31: 4, 56: 4,                 # rear/side knee flex
}

ROLE_NAMES = (
    "Base flex",
    "Quad shell",
    "Knee articulation",
    "Lower-leg shell",
    "Rear knee flex",
    "Boot",
)


def placeholder_material(name):
    material = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    material.diffuse_color = (.16, .18, .19, 1.0)
    return material


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))

    helpers = runpy.run_path(
        str(REPO / "Tools/blender/build_hunter_light_component_library_v1.py"),
        run_name="uv_panel_helpers")
    source = bpy.data.objects["Hunter_LOD0"]
    islands = helpers["uv_face_islands"](source)

    segmented = source.copy()
    segmented.data = source.data.copy()
    segmented.name = "Hunter_LOD0_SegmentedLegs"
    segmented.data.name = "Hunter_LOD0_SegmentedLegsV2_Mesh"
    source.users_collection[0].objects.link(segmented)
    segmented.data.materials.clear()
    for role in ROLE_NAMES:
        segmented.data.materials.append(placeholder_material("SEGMENT_ROLE_" + role.replace(" ", "_")))
    for polygon in segmented.data.polygons:
        polygon.material_index = 0

    attribute = segmented.data.attributes.get("keystone_leg_region")
    if attribute is None:
        attribute = segmented.data.attributes.new("keystone_leg_region", "INT", "FACE")
    for datum in attribute.data:
        datum.value = 0

    report = {}
    assigned = set()
    for island_id, role in ISLAND_ROLES.items():
        face_indices = islands[island_id]
        for face_index in face_indices:
            segmented.data.polygons[face_index].material_index = role
            attribute.data[face_index].value = role
        assigned.update(face_indices)
        centers = [source.matrix_world @ source.data.polygons[index].center for index in face_indices]
        report[str(island_id)] = {
            "faces": len(face_indices),
            "role": ROLE_NAMES[role],
            "centroid": [round(sum(point[axis] for point in centers) / len(centers), 3)
                         for axis in range(3)],
            "whole_authored_uv_island": True,
        }

    segmented["construction"] = "Current mesh segmented on complete authored UV islands"
    segmented["source_body"] = source.name
    segmented["geometry_added"] = False
    segmented["vertices_moved"] = False
    segmented["uvs_preserved"] = True
    segmented["weights_preserved"] = True
    segmented["region_attribute"] = "keystone_leg_region"
    segmented["selected_uv_islands"] = sorted(ISLAND_ROLES)

    source.hide_render = True
    source.hide_viewport = True
    segmented.hide_render = False
    segmented.hide_viewport = False
    bpy.context.scene["hunter_revision"] = "LightKeystoneSegmentedLegsV2"

    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    metrics = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "segmented_object": segmented.name,
        "source_backup": source.name,
        "selected_islands": report,
        "assigned_faces": len(assigned),
        "geometry_added": False,
        "vertices_moved": False,
        "whole_uv_islands_only": True,
        "editable_by_material_slot": True,
        "editable_by_face_attribute": "keystone_leg_region",
    }
    (ARTIFACT_DIR / "metrics.json").write_text(json.dumps(metrics, indent=2, sort_keys=True))
    return metrics


if __name__ == "__main__":
    print("HUNTER_KEYSTONE_SEGMENTED_LEGS_V2", json.dumps(main(), sort_keys=True))
