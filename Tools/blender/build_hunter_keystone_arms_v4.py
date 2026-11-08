#!/usr/bin/env -S blender --background --python
"""Keystone arms V4: clean-cut shoulder caps plus authored forearm shells."""

import json
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneBeltCrotchV3.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneArmsV4.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-arms-v4"


def ensure_collection(name):
    collection = bpy.data.collections.get(name) or bpy.data.collections.new(name)
    if collection.name not in bpy.context.scene.collection.children:
        bpy.context.scene.collection.children.link(collection)
    collection.hide_render = False
    return collection


def make_cutter(name, location):
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=location)
    cutter = bpy.context.object
    cutter.name = name
    cutter.dimensions = (.19, .34, .19)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    cutter.hide_render = True
    cutter.hide_viewport = True
    cutter.display_type = "WIRE"
    return cutter


def shoulder_shell(source_name, target_name, cutter, collection):
    source = bpy.data.objects[source_name]
    obj = source.copy()
    obj.data = source.data.copy()
    obj.name = target_name
    obj.data.name = target_name + "_Mesh"
    collection.objects.link(obj)
    boolean = obj.modifiers.new("Clean deltoid footprint", "BOOLEAN")
    boolean.operation = "INTERSECT"
    boolean.solver = "EXACT"
    boolean.object = cutter
    solidify = obj.modifiers.new("Fitted shoulder thickness", "SOLIDIFY")
    solidify.thickness = .14
    solidify.offset = 1.0
    solidify.use_even_offset = True
    solidify.use_quality_normals = True
    bevel = obj.modifiers.new("Shoulder edge rolloff", "BEVEL")
    bevel.width = .045
    bevel.segments = 2
    obj["construction"] = (
        "Original Light shoulder curvature intersected by clean deltoid volume")
    obj["source_component"] = source_name
    obj["world_thickness_m"] = .0014
    return obj


def forearm_shell(source_name, target_name, collection):
    source = bpy.data.objects[source_name]
    obj = source.copy()
    obj.data = source.data.copy()
    obj.name = target_name
    obj.data.name = target_name + "_Mesh"
    collection.objects.link(obj)
    solidify = obj.modifiers.new("Authored forearm seam shell", "SOLIDIFY")
    solidify.thickness = .10
    solidify.offset = 1.0
    solidify.use_even_offset = True
    solidify.use_quality_normals = True
    bevel = obj.modifiers.new("Forearm edge rolloff", "BEVEL")
    bevel.width = .03
    bevel.segments = 2
    obj["construction"] = "Complete Light forearm component; authored seams"
    obj["source_component"] = source_name
    obj["world_thickness_m"] = .0010
    return obj


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    collection = ensure_collection("STYLE_01_KEYSTONE_ARMS_V4")
    created = []
    cutters = []
    for suffix, side in (("L", 1.0), ("R", -1.0)):
        cutter = make_cutter(
            "CUTTER_KEYSTONE_Shoulder_" + suffix,
            (side * .205, .040, 1.455))
        cutters.append(cutter)
        created.append(shoulder_shell(
            "CMP_Light_LOD0_Shoulder_" + suffix,
            "STYLE_01_KEYSTONE_ShoulderClean_" + suffix,
            cutter, collection))
        created.append(forearm_shell(
            "CMP_Light_LOD0_Forearm_" + suffix,
            "STYLE_01_KEYSTONE_ForearmClean_" + suffix,
            collection))
    bpy.context.scene["hunter_revision"] = "LightKeystoneArmsV4"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "objects": [obj.name for obj in created],
        "cutters": [obj.name for obj in cutters],
        "shoulder_boundary": "clean deltoid volume intersection",
        "forearm_boundary": "original authored component seams",
        "upper_arm_flex_zone_exposed": True,
        "rig_data_preserved": True,
        "v3_body_untouched": True,
    }
    (ARTIFACT_DIR / "metrics.json").write_text(
        json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_KEYSTONE_ARMS_V4", json.dumps(main(), sort_keys=True))
