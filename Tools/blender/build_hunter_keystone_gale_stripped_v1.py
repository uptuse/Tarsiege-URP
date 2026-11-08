#!/usr/bin/env -S blender --background --python
"""Remove overlay/donor shells while preserving the raised host and Gale skin."""

import json
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneGaleFamilySkinV1.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_GaleFamilyStrippedV1.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/gale-family-stripped-v1"


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))

    body = bpy.data.objects["Hunter_LOD0_BackWaistV1"]
    removed = []
    for obj in list(bpy.data.objects):
        if (obj.type == "MESH" and obj.name.endswith("_BackWaistV1")
                and obj.get("candidate_role") == "armor_plate"):
            removed.append({
                "name": obj.name,
                "source_plate": obj.get("source_plate", ""),
                "material": obj.data.materials[0].name if obj.data.materials else None,
            })
            bpy.data.objects.remove(obj, do_unlink=True)

    if len(removed) != 9:
        raise RuntimeError(f"Expected to remove 9 overlay/donor shells, removed {len(removed)}")

    body.hide_viewport = False
    body.hide_render = False
    body["candidate_role"] = "stripped_raised_host"
    body["overlay_shells_removed"] = len(removed)
    body["raised_segmented_leg_relief_preserved"] = True
    body["proportion_pass_preserved"] = True
    body["family_material_language_preserved"] = True

    bpy.context.scene["hunter_revision"] = "LightGaleFamilyStrippedV1"
    bpy.context.scene["overlay_shells_removed"] = len(removed)
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))

    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "removed": removed,
        "removed_count": len(removed),
        "geometry_changed_on_host": False,
        "host_vertex_count": len(body.data.vertices),
        "host_face_count": len(body.data.polygons),
        "raised_segmented_leg_relief_preserved": True,
        "upper_back_and_waist_proportions_preserved": True,
        "gale_family_materials_preserved": [m.name for m in body.data.materials],
    }
    (ARTIFACT_DIR / "strip_manifest.json").write_text(json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_GALE_FAMILY_STRIPPED_V1", json.dumps(main(), sort_keys=True))
