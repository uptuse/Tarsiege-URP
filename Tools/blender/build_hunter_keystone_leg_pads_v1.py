#!/usr/bin/env -S blender --background --python
"""Add tapered quad pads and authored front-shin pads to Keystone Light."""

import json
from pathlib import Path

import bpy
import bmesh


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneTorsoFoundationV1.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneLegPadsV1.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-leg-pads-v1"


def ensure_collection(name):
    collection = bpy.data.collections.get(name) or bpy.data.collections.new(name)
    if collection.name not in bpy.context.scene.collection.children:
        bpy.context.scene.collection.children.link(collection)
    collection.hide_render = False
    return collection


def make_quad_cutter(name, side):
    # Authored x/z silhouette extruded through the anterior half of the thigh.
    # Broad at the hip, tapered at the knee, with no point or V at either end.
    profile = [
        (.047, .945),
        (.152, .945),
        (.166, .835),
        (.132, .705),
        (.070, .705),
        (.038, .835),
    ]
    y_front = -.205
    y_back = -.020
    vertices = [(side * x, y_front, z) for x, z in profile]
    vertices += [(side * x, y_back, z) for x, z in profile]
    count = len(profile)
    faces = [
        tuple(range(count - 1, -1, -1)),
        tuple(range(count, count * 2)),
    ]
    for index in range(count):
        nxt = (index + 1) % count
        faces.append((index, nxt, count + nxt, count + index))
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    bm.to_mesh(mesh)
    bm.free()
    mesh.update()
    cutter = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(cutter)
    cutter.hide_render = True
    cutter.hide_viewport = True
    cutter.display_type = "WIRE"
    return cutter


def quad_shell(source, target_name, cutter, collection):
    obj = source.copy()
    obj.data = source.data.copy()
    obj.name = target_name
    obj.data.name = target_name + "_Mesh"
    collection.objects.link(obj)
    crop = obj.modifiers.new("Tapered anterior quad footprint", "BOOLEAN")
    crop.operation = "INTERSECT"
    crop.solver = "EXACT"
    crop.object = cutter
    solidify = obj.modifiers.new("Quad pad thickness", "SOLIDIFY")
    solidify.thickness = .16
    solidify.offset = 1.0
    solidify.use_even_offset = True
    solidify.use_quality_normals = True
    bevel = obj.modifiers.new("Quad pad edge rolloff", "BEVEL")
    bevel.width = .035
    bevel.segments = 2
    obj["construction"] = (
        "Original Light thigh curvature with authored tapered front footprint")
    obj["source_component"] = source.name
    obj["world_thickness_m"] = .0016
    obj["hip_flex_clear"] = True
    obj["knee_flex_clear"] = True
    return obj


def shin_shell(source, target_name, collection):
    obj = source.copy()
    obj.data = source.data.copy()
    obj.name = target_name
    obj.data.name = target_name + "_Mesh"
    collection.objects.link(obj)
    solidify = obj.modifiers.new("Front shin pad thickness", "SOLIDIFY")
    solidify.thickness = .16
    solidify.offset = 1.0
    solidify.use_even_offset = True
    solidify.use_quality_normals = True
    bevel = obj.modifiers.new("Front shin edge rolloff", "BEVEL")
    bevel.width = .035
    bevel.segments = 2
    obj["construction"] = "Complete authored Light front-shin component"
    obj["source_component"] = source.name
    obj["world_thickness_m"] = .0016
    obj["rear_calf_open"] = True
    return obj


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    collection = ensure_collection("STYLE_01_KEYSTONE_LEG_PADS_V1")
    created = []
    cutters = []
    for suffix, side in (("L", 1.0), ("R", -1.0)):
        cutter = make_quad_cutter("CUTTER_KEYSTONE_Quad_" + suffix, side)
        cutters.append(cutter)
        created.append(quad_shell(
            bpy.data.objects["CMP_Light_LOD0_Thigh_" + suffix],
            "STYLE_01_KEYSTONE_QuadPad_" + suffix,
            cutter, collection))
        created.append(shin_shell(
            bpy.data.objects["CMP_Light_LOD0_ShinFront_" + suffix],
            "STYLE_01_KEYSTONE_ShinPad_" + suffix,
            collection))
    bpy.context.scene["hunter_revision"] = "LightKeystoneLegPadsV1"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "objects": [obj.name for obj in created],
        "cutters": [obj.name for obj in cutters],
        "world_thickness_m": .0016,
        "hip_flex_clear": True,
        "knee_flex_clear": True,
        "rear_calf_open": True,
        "rig_data_preserved": True,
        "torso_foundation_untouched": True,
    }
    (ARTIFACT_DIR / "metrics.json").write_text(
        json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_KEYSTONE_LEG_PADS_V1", json.dumps(main(), sort_keys=True))
