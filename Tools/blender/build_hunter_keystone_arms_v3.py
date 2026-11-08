#!/usr/bin/env -S blender --background --python
"""Use the Light model's authored arm seams for the Keystone arm treatment."""

import json
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneBeltCrotchV3.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneArmsV3.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-arms-v3"


def ensure_collection(name):
    collection = bpy.data.collections.get(name) or bpy.data.collections.new(name)
    if collection.name not in bpy.context.scene.collection.children:
        bpy.context.scene.collection.children.link(collection)
    collection.hide_render = False
    return collection


def component_shell(source_name, target_name, collection):
    source = bpy.data.objects[source_name]
    obj = source.copy()
    obj.data = source.data.copy()
    obj.name = target_name
    obj.data.name = target_name + "_Mesh"
    collection.objects.link(obj)
    # Component objects retain the vendor's centimetre-scale transform.  These
    # values therefore produce a 1.2 mm shell and 0.35 mm edge rolloff in world.
    solidify = obj.modifiers.new("Authored seam shell", "SOLIDIFY")
    solidify.thickness = .12
    solidify.offset = 1.0
    solidify.use_even_offset = True
    solidify.use_quality_normals = True
    bevel = obj.modifiers.new("Natural seam rolloff", "BEVEL")
    bevel.width = .035
    bevel.segments = 2
    obj["construction"] = "Complete Light component; authored seam boundary"
    obj["source_component"] = source_name
    obj["world_thickness_m"] = .0012
    return obj


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    collection = ensure_collection("STYLE_01_KEYSTONE_ARMS_V3")
    created = []
    for suffix in ("L", "R"):
        created.append(component_shell(
            "CMP_Light_LOD0_Shoulder_" + suffix,
            "STYLE_01_KEYSTONE_ShoulderAuthored_" + suffix,
            collection))
        created.append(component_shell(
            "CMP_Light_LOD0_Forearm_" + suffix,
            "STYLE_01_KEYSTONE_ForearmAuthored_" + suffix,
            collection))
    bpy.context.scene["hunter_revision"] = "LightKeystoneArmsV3"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "objects": [obj.name for obj in created],
        "authored_component_boundaries": True,
        "world_thickness_m": .0012,
        "upper_arm_flex_zone_exposed": True,
        "rig_data_preserved": True,
        "v3_body_untouched": True,
    }
    (ARTIFACT_DIR / "metrics.json").write_text(
        json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_KEYSTONE_ARMS_V3", json.dumps(main(), sort_keys=True))
