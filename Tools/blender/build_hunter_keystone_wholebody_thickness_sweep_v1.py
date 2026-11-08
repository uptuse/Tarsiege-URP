#!/usr/bin/env -S blender --background --python
"""Ten whole-armor relief candidates: 5–50% (0.5–5 mm outward)."""

import json
import runpy
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneTorsoFoundationV1.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneWholeBodyThicknessSweepV1.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-wholebody-thickness-sweep-v1"

PLATE_OBJECTS = (
    "STYLE_01_KEYSTONE_AbdomenKey",
    "STYLE_01_KEYSTONE_BeltV2",
    "STYLE_01_KEYSTONE_ChestKeystone",
    "STYLE_01_KEYSTONE_ForearmClean_L",
    "STYLE_01_KEYSTONE_ForearmClean_R",
    "STYLE_01_KEYSTONE_PelvicBridgeV3",
    "STYLE_01_KEYSTONE_ShoulderClean_L",
    "STYLE_01_KEYSTONE_ShoulderClean_R",
    "STYLE_01_KEYSTONE_TorsoFoundation",
)


def sculpt_object_world_relief(obj, relief_world_m):
    scales = obj.matrix_world.to_scale()
    mean_scale = sum(abs(value) for value in scales) / 3.0
    if mean_scale < 1e-8:
        raise RuntimeError("Degenerate object scale: " + obj.name)
    local_relief = relief_world_m / mean_scale
    for vertex in obj.data.vertices:
        vertex.co += vertex.normal.normalized() * local_relief
    obj.data.update()
    return local_relief


def evaluated_plate_copy(source, name, collection, depsgraph):
    """Freeze the approved modifier result so later relief cannot cross a cutter."""
    evaluated = source.evaluated_get(depsgraph)
    mesh = bpy.data.meshes.new_from_object(
        evaluated, preserve_all_data_layers=True, depsgraph=depsgraph)
    mesh.name = name + "_Mesh"
    plate = bpy.data.objects.new(name, mesh)
    collection.objects.link(plate)
    plate.matrix_world = source.matrix_world.copy()
    return plate


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    leg_helpers = runpy.run_path(
        str(REPO / "Tools/blender/build_hunter_keystone_leg_thickness_sweep_v1.py"),
        run_name="wholebody_leg_helpers")
    uv_helpers = runpy.run_path(
        str(REPO / "Tools/blender/build_hunter_light_component_library_v1.py"),
        run_name="wholebody_uv_helpers")

    source_body = bpy.data.objects["Hunter_LOD0"]
    islands = uv_helpers["uv_face_islands"](source_body)
    source_plates = [bpy.data.objects[name] for name in PLATE_OBJECTS]
    depsgraph = bpy.context.evaluated_depsgraph_get()
    source_body.hide_render = True
    source_body.hide_viewport = True
    for source_plate in source_plates:
        source_plate.hide_render = True
        source_plate.hide_viewport = True

    report = []
    for percent in range(5, 51, 5):
        collection = bpy.data.collections.new(f"WHOLE_BODY_T{percent:02d}")
        bpy.context.scene.collection.children.link(collection)

        body = source_body.copy()
        body.data = source_body.data.copy()
        body.name = f"Hunter_LOD0_WholeBody_T{percent:02d}"
        body.data.name = body.name + "_Mesh"
        collection.objects.link(body)
        cleaned = leg_helpers["configure_regions"](body, islands)
        relief_world_m = percent * .0001
        moved, full_weight = leg_helpers["sculpt_plate_relief"](
            body, relief_world_m * 100.0)  # body coordinates are centimeters
        body.hide_render = True
        body.hide_viewport = percent != 25
        body["wholebody_relief_percent"] = percent
        body["wholebody_relief_mm"] = relief_world_m * 1000.0
        body["candidate_role"] = "segmented_body"

        plate_records = []
        for source_plate in source_plates:
            plate = evaluated_plate_copy(
                source_plate, source_plate.name + f"_T{percent:02d}",
                collection, depsgraph)
            local_relief = sculpt_object_world_relief(plate, relief_world_m)
            plate.hide_render = True
            plate.hide_viewport = percent != 25
            plate["wholebody_relief_percent"] = percent
            plate["wholebody_relief_mm"] = relief_world_m * 1000.0
            plate["candidate_role"] = "armor_plate"
            plate["source_plate"] = source_plate.name
            plate["review_mesh"] = "Frozen evaluated neutral-pose proof"
            plate_records.append({
                "name": plate.name,
                "source": source_plate.name,
                "local_relief": local_relief,
            })

        report.append({
            "percent": percent,
            "relief_mm": relief_world_m * 1000.0,
            "body": body.name,
            "leg_vertices_moved": moved,
            "leg_full_weight_vertices": full_weight,
            "ankle_faces_cleaned": len(cleaned),
            "plates": plate_records,
        })

    bpy.context.scene["hunter_revision"] = "LightKeystoneWholeBodyThicknessSweepV1"
    bpy.context.scene["wholebody_thickness_candidate_count"] = len(report)
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    metrics = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "candidates": report,
        "plate_sources": list(PLATE_OBJECTS),
        "plate_count_per_candidate": len(PLATE_OBJECTS),
        "ankle_cleanup_preserved": True,
        "geometry_added": False,
        "height_scaled": False,
        "width_scaled": False,
        "helmet_changed": False,
        "hands_changed": False,
        "uvs_preserved": True,
        "source_weights_preserved": True,
        "review_plate_meshes_rigged": False,
        "review_plate_meshes": "Frozen evaluated neutral-pose copies; rigged sources preserved",
    }
    (ARTIFACT_DIR / "metrics.json").write_text(json.dumps(metrics, indent=2, sort_keys=True))
    return metrics


if __name__ == "__main__":
    print("HUNTER_KEYSTONE_WHOLEBODY_THICKNESS_SWEEP_V1", json.dumps(main(), sort_keys=True))
