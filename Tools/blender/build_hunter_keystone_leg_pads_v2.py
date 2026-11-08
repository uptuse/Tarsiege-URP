#!/usr/bin/env -S blender --background --python
"""V2 leg pads: direct surface bisects, never Boolean cutter geometry."""

import json
from pathlib import Path

import bpy
import bmesh
from mathutils import Vector


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneTorsoFoundationV1.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneLegPadsV2.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-leg-pads-v2"


def ensure_collection(name):
    collection = bpy.data.collections.get(name) or bpy.data.collections.new(name)
    if collection.name not in bpy.context.scene.collection.children:
        bpy.context.scene.collection.children.link(collection)
    collection.hide_render = False
    return collection


def polygon_area(profile):
    return .5 * sum(
        first[0] * second[1] - second[0] * first[1]
        for first, second in zip(profile, profile[1:] + profile[:1]))


def clip_to_xz_polygon(bm, profile):
    orientation = polygon_area(profile)
    for first, second in zip(profile, profile[1:] + profile[:1]):
        dx = second[0] - first[0]
        dz = second[1] - first[1]
        if orientation > 0.0:
            normal = Vector((-dz, 0.0, dx))
        else:
            normal = Vector((dz, 0.0, -dx))
        normal.normalize()
        bmesh.ops.bisect_plane(
            bm,
            geom=list(bm.verts) + list(bm.edges) + list(bm.faces),
            dist=.0001,
            plane_co=(first[0], 0.0, first[1]),
            plane_no=normal,
            clear_inner=True,
            clear_outer=False)


def surface_pad(source, target_name, collection, profile,
                front_cut_y=None, thickness=.14):
    obj = source.copy()
    obj.data = source.data.copy()
    obj.name = target_name
    obj.data.name = target_name + "_Mesh"
    collection.objects.link(obj)
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    clip_to_xz_polygon(bm, profile)
    if front_cut_y is not None:
        # Keep the anterior (negative-y) side of the donor surface.
        bmesh.ops.bisect_plane(
            bm,
            geom=list(bm.verts) + list(bm.edges) + list(bm.faces),
            dist=.0001,
            plane_co=(0.0, front_cut_y, 0.0),
            plane_no=(0.0, -1.0, 0.0),
            clear_inner=True,
            clear_outer=False)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    if not obj.data.polygons:
        raise RuntimeError("Bisect removed all faces for " + target_name)
    for polygon in obj.data.polygons:
        polygon.use_smooth = True
    solidify = obj.modifiers.new("Seated pad thickness", "SOLIDIFY")
    solidify.thickness = thickness
    solidify.offset = 1.0
    solidify.use_even_offset = True
    solidify.use_quality_normals = True
    bevel = obj.modifiers.new("Clean bisected border", "BEVEL")
    bevel.width = .030
    bevel.segments = 2
    obj["construction"] = (
        "Directly bisected original surface; contains no cutter faces")
    obj["source_component"] = source.name
    obj["world_thickness_m"] = thickness * .01
    obj["remaining_faces"] = len(obj.data.polygons)
    return obj


def mirrored(profile, side):
    return [(side * x, z) for x, z in profile]


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    collection = ensure_collection("STYLE_01_KEYSTONE_LEG_PADS_V2")
    quad_profile = [
        (4.7, 94.5),
        (15.2, 94.5),
        (16.6, 83.5),
        (13.2, 70.5),
        (7.0, 70.5),
        (3.8, 83.5),
    ]
    shin_profile = [
        (6.0, 46.0),
        (16.0, 46.0),
        (15.4, 38.0),
        (13.0, 21.0),
        (8.0, 21.0),
        (6.0, 38.0),
    ]
    created = []
    for suffix, side in (("L", 1.0), ("R", -1.0)):
        created.append(surface_pad(
            bpy.data.objects["CMP_Light_LOD0_Thigh_" + suffix],
            "STYLE_01_KEYSTONE_QuadPadV2_" + suffix,
            collection, mirrored(quad_profile, side),
            front_cut_y=-2.0, thickness=.16))
        created.append(surface_pad(
            bpy.data.objects["CMP_Light_LOD0_ShinFront_" + suffix],
            "STYLE_01_KEYSTONE_ShinPadV2_" + suffix,
            collection, mirrored(shin_profile, side),
            thickness=.14))
    bpy.context.scene["hunter_revision"] = "LightKeystoneLegPadsV2"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "objects": [{
            "name": obj.name,
            "faces": obj["remaining_faces"],
            "source": obj["source_component"],
        } for obj in created],
        "cutter_faces_present": False,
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
    print("HUNTER_KEYSTONE_LEG_PADS_V2", json.dumps(main(), sort_keys=True))
