#!/usr/bin/env -S blender --background --python
"""Fit the authored Medium hip shells to the selected Light Keystone armor."""

import json
from pathlib import Path

import bpy
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_UpperBodyFinalistsV5.blend"
DONOR = REPO / "Tools/blender/generated/official-armor/OFFICIAL_Medium.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneHipV2.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-hip-v2"

DONORS = {
    "MEDIUM_01_HipShell_L": {
        "name": "STYLE_01_KEYSTONE_HipShell_R",
        "thigh": "CMP_Light_LOD0_Thigh_R",
        "bbox": ((-.158, -.145, .875), (-.044, .045, 1.000)),
    },
    "MEDIUM_02_HipShell_R": {
        "name": "STYLE_01_KEYSTONE_HipShell_L",
        "thigh": "CMP_Light_LOD0_Thigh_L",
        "bbox": ((.044, -.145, .875), (.158, .045, 1.000)),
    },
}


def ensure_collection(name):
    collection = bpy.data.collections.get(name) or bpy.data.collections.new(name)
    if collection.name not in bpy.context.scene.collection.children:
        bpy.context.scene.collection.children.link(collection)
    collection.hide_render = False
    return collection


def target_bvh(thigh_name):
    vertices = []
    faces = []
    for name in ("CMP_Light_LOD0_Pelvis", thigh_name):
        obj = bpy.data.objects[name]
        matrix = obj.matrix_world
        base = len(vertices)
        vertices.extend(matrix @ vertex.co for vertex in obj.data.vertices)
        faces.extend(tuple(base + index for index in polygon.vertices)
                     for polygon in obj.data.polygons)
    return BVHTree.FromPolygons(vertices, faces)


def remap(value, source_min, source_max, target_min, target_max):
    t = (value - source_min) / (source_max - source_min)
    return target_min + (target_max - target_min) * t


def fit_shell(obj, spec, collection):
    source_matrix = obj.matrix_world.copy()
    source_points = [source_matrix @ vertex.co for vertex in obj.data.vertices]
    source_min = Vector(tuple(min(point[i] for point in source_points)
                              for i in range(3)))
    source_max = Vector(tuple(max(point[i] for point in source_points)
                              for i in range(3)))
    target_min = Vector(spec["bbox"][0])
    target_max = Vector(spec["bbox"][1])
    fitted = []
    for point in source_points:
        mapped = Vector(tuple(remap(point[i], source_min[i], source_max[i],
                                    target_min[i], target_max[i])
                              for i in range(3)))
        fitted.append(mapped)

    obj.parent = None
    obj.matrix_world = Matrix.Identity(4)
    obj.data = obj.data.copy()
    for vertex, position in zip(obj.data.vertices, fitted):
        vertex.co = position
    obj.name = spec["name"]
    obj.data.name = obj.name + "_Mesh"
    for modifier in list(obj.modifiers):
        obj.modifiers.remove(modifier)
    obj.vertex_groups.clear()
    for old_collection in list(obj.users_collection):
        old_collection.objects.unlink(obj)
    collection.objects.link(obj)
    for polygon in obj.data.polygons:
        polygon.use_smooth = True
    solidify = obj.modifiers.new("Medium-family fitted thickness", "SOLIDIFY")
    solidify.thickness = .0032
    solidify.offset = 1.0
    solidify.use_even_offset = True
    bevel = obj.modifiers.new("Medium-family edge softening", "BEVEL")
    bevel.width = .00065
    bevel.segments = 2
    obj["construction"] = "Authored Medium hip shell landmark-cage fitted to Light"
    obj["donor"] = str(DONOR)
    obj["target_thigh"] = spec["thigh"]
    obj["host_offset_m"] = .004
    return obj


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    collection = ensure_collection("STYLE_01_KEYSTONE_HIPS_V2")
    with bpy.data.libraries.load(str(DONOR), link=False) as (available, loaded):
        loaded.objects = [name for name in DONORS if name in available.objects]
    if len(loaded.objects) != len(DONORS):
        raise RuntimeError("Medium hip-shell donors missing")
    fitted = []
    for obj in loaded.objects:
        if obj is None:
            continue
        bpy.context.scene.collection.objects.link(obj)
        fitted.append(fit_shell(obj, DONORS[obj.name], collection))
    bpy.context.scene["hunter_revision"] = "LightKeystoneHipV2MediumDonor"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    report = {
        "source": str(SOURCE),
        "donor": str(DONOR),
        "output": str(OUTPUT),
        "objects": [obj.name for obj in fitted],
        "method": "landmark cage fit preserving donor panel topology",
        "belt_added": False,
        "center_crotch_covered": False,
    }
    (ARTIFACT_DIR / "metrics.json").write_text(
        json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_KEYSTONE_HIP_V2", json.dumps(main(), sort_keys=True))
