#!/usr/bin/env -S blender --background --python
"""Ten sculpted plate-relief candidates on the current segmented Light legs."""

import collections
import json
import runpy
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneTorsoFoundationV1.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneLegThicknessSweepV1.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-leg-thickness-sweep-v1"

ISLAND_ROLES = {
    28: 1, 53: 1,                 # quad shells
    29: 2, 30: 2, 54: 2, 55: 2, # knee articulation
    32: 3, 57: 3,                 # lower-leg shells
    31: 4, 56: 4,                 # rear knee flex
}
PLATE_ROLES = {1, 2, 3}
ROLE_NAMES = (
    "Base flex", "Quad shell", "Knee articulation",
    "Lower-leg shell", "Rear knee flex", "Boot")
ANKLE_CLEANUP_Z_CM = 22.0


def placeholder_material(name):
    material = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    material.diffuse_color = (.16, .18, .19, 1.0)
    return material


def configure_regions(obj, islands):
    obj.data.materials.clear()
    for role in ROLE_NAMES:
        obj.data.materials.append(placeholder_material("SEGMENT_ROLE_" + role.replace(" ", "_")))
    for polygon in obj.data.polygons:
        polygon.material_index = 0
    for island_id, role in ISLAND_ROLES.items():
        for face_index in islands[island_id]:
            obj.data.polygons[face_index].material_index = role

    # The lower-leg UV shell continues beneath the boot collar.  Reclassify that
    # covered tail as boot instead of leaving turquoise triangular spill.
    cleaned = []
    for island_id in (32, 57):
        for face_index in islands[island_id]:
            polygon = obj.data.polygons[face_index]
            if polygon.center.z < ANKLE_CLEANUP_Z_CM:
                polygon.material_index = 5
                cleaned.append(face_index)

    attribute = obj.data.attributes.get("keystone_leg_region")
    if attribute is None:
        attribute = obj.data.attributes.new("keystone_leg_region", "INT", "FACE")
    for polygon in obj.data.polygons:
        attribute.data[polygon.index].value = polygon.material_index
    return cleaned


def sculpt_plate_relief(obj, strength_cm):
    total = collections.Counter()
    selected = collections.Counter()
    for polygon in obj.data.polygons:
        for vertex_index in polygon.vertices:
            total[vertex_index] += 1
            if polygon.material_index in PLATE_ROLES:
                selected[vertex_index] += 1
    moved = 0
    full_weight = 0
    for vertex in obj.data.vertices:
        if not selected[vertex.index]:
            continue
        # Shared seam vertices get a proportional falloff; plate interiors receive
        # the full offset.  This keeps the sculpt welded and avoids a hard shelf.
        weight = selected[vertex.index] / total[vertex.index]
        normal = vertex.normal.normalized()
        vertex.co += normal * (strength_cm * weight)
        moved += 1
        full_weight += weight >= .999
    obj.data.update()
    return moved, full_weight


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    helpers = runpy.run_path(
        str(REPO / "Tools/blender/build_hunter_light_component_library_v1.py"),
        run_name="uv_panel_helpers")
    source = bpy.data.objects["Hunter_LOD0"]
    islands = helpers["uv_face_islands"](source)

    collection = bpy.data.collections.get("KEYSTONE_LEG_THICKNESS_SWEEP_V1")
    if collection is None:
        collection = bpy.data.collections.new("KEYSTONE_LEG_THICKNESS_SWEEP_V1")
        bpy.context.scene.collection.children.link(collection)

    source.hide_render = True
    source.hide_viewport = True
    candidates = []
    cleanup_count = None
    for percent in range(5, 51, 5):
        candidate = source.copy()
        candidate.data = source.data.copy()
        candidate.name = f"Hunter_LOD0_SegmentedLegs_T{percent:02d}"
        candidate.data.name = candidate.name + "_Mesh"
        collection.objects.link(candidate)
        cleaned = configure_regions(candidate, islands)
        cleanup_count = len(cleaned)
        strength_cm = percent / 100.0
        moved, full_weight = sculpt_plate_relief(candidate, strength_cm)
        candidate.hide_render = True
        candidate.hide_viewport = percent != 25
        candidate["plate_relief_percent"] = percent
        candidate["plate_relief_cm"] = strength_cm
        candidate["plate_relief_mm"] = strength_cm * 10.0
        candidate["construction"] = "Current welded mesh sculpted along vertex normals"
        candidate["geometry_added"] = False
        candidate["ankle_spill_cleaned"] = True
        candidate["ankle_cleanup_z_cm"] = ANKLE_CLEANUP_Z_CM
        candidate["moved_vertices"] = moved
        candidate["full_weight_vertices"] = full_weight
        candidates.append(candidate)

    bpy.context.scene["hunter_revision"] = "LightKeystoneLegThicknessSweepV1"
    bpy.context.scene["thickness_candidate_count"] = len(candidates)
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    metrics = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "candidates": [{
            "name": obj.name,
            "percent": obj["plate_relief_percent"],
            "relief_mm": obj["plate_relief_mm"],
            "moved_vertices": obj["moved_vertices"],
        } for obj in candidates],
        "ankle_cleanup": {
            "cutoff_z_cm": ANKLE_CLEANUP_Z_CM,
            "reclassified_faces": cleanup_count,
            "geometry_deleted": False,
        },
        "geometry_added": False,
        "height_changed": False,
        "width_scaled": False,
        "weights_preserved": True,
        "uvs_preserved": True,
    }
    (ARTIFACT_DIR / "metrics.json").write_text(json.dumps(metrics, indent=2, sort_keys=True))
    return metrics


if __name__ == "__main__":
    print("HUNTER_KEYSTONE_LEG_THICKNESS_SWEEP_V1", json.dumps(main(), sort_keys=True))
