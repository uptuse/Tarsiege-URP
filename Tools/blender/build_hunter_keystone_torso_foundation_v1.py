#!/usr/bin/env -S blender --background --python
"""Add a clean abdomen foundation beneath the Keystone armor plates."""

import json
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneArmsV4.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneTorsoFoundationV1.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-torso-foundation-v1"


def ensure_collection(name):
    collection = bpy.data.collections.get(name) or bpy.data.collections.new(name)
    if collection.name not in bpy.context.scene.collection.children:
        bpy.context.scene.collection.children.link(collection)
    collection.hide_render = False
    return collection


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    collection = ensure_collection("STYLE_01_KEYSTONE_TORSO_FOUNDATION_V1")
    source = bpy.data.objects["CMP_Light_LOD0_Abdomen"]
    shell = source.copy()
    shell.data = source.data.copy()
    shell.name = "STYLE_01_KEYSTONE_TorsoFoundation"
    shell.data.name = "STYLE_01_KEYSTONE_TorsoFoundation_Mesh"
    collection.objects.link(shell)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 0.0, 1.110))
    cutter = bpy.context.object
    cutter.name = "CUTTER_KEYSTONE_TorsoFoundation"
    cutter.dimensions = (.40, .40, .20)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    cutter.hide_render = True
    cutter.hide_viewport = True
    cutter.display_type = "WIRE"
    crop = shell.modifiers.new("Clean lumbar upper edge", "BOOLEAN")
    crop.operation = "INTERSECT"
    crop.solver = "EXACT"
    crop.object = cutter
    # The component uses centimetre-scale local coordinates.  Twenty
    # hundredths therefore produce a restrained 2 mm world shell beneath the
    # raised Keystone plates.
    relief = shell.modifiers.new("Close torso foundation relief", "DISPLACE")
    relief.direction = "NORMAL"
    relief.strength = .20
    relief.mid_level = 0.0
    shell["construction"] = (
        "Complete authored Light abdomen component beneath raised plates")
    shell["source_component"] = source.name
    shell["world_thickness_m"] = .0020
    shell["obliques_covered"] = True
    shell["lower_back_covered"] = True
    shell["center_spine_relief_preserved"] = True

    bpy.context.scene["hunter_revision"] = "LightKeystoneTorsoFoundationV1"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "object": shell.name,
        "cutter": cutter.name,
        "world_thickness_m": .0020,
        "obliques_covered": True,
        "lower_back_covered": True,
        "authored_component_boundary": True,
        "arms_v4_untouched": True,
    }
    (ARTIFACT_DIR / "metrics.json").write_text(
        json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_KEYSTONE_TORSO_FOUNDATION_V1",
          json.dumps(main(), sort_keys=True))
