#!/usr/bin/env -S blender --background --python
"""Create Keystone hip caps from the Medium upper-thigh armor silhouette."""

import json
from pathlib import Path

import bmesh
import bpy
from mathutils import Matrix, Vector


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_UpperBodyFinalistsV5.blend"
DONOR = REPO / "Tools/blender/generated/official-armor/OFFICIAL_Medium.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneHipV3.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-hip-v3"
CUT_HEIGHT = .820

DONORS = {
    "MEDIUM_03_ThighShell_L": {
        "name": "STYLE_01_KEYSTONE_UpperHip_R",
        "bbox": ((-.175, -.145, .575), (-.030, .055, .995)),
    },
    "MEDIUM_04_ThighShell_R": {
        "name": "STYLE_01_KEYSTONE_UpperHip_L",
        "bbox": ((.030, -.145, .575), (.175, .055, .995)),
    },
}


def ensure_collection(name):
    collection = bpy.data.collections.get(name) or bpy.data.collections.new(name)
    if collection.name not in bpy.context.scene.collection.children:
        bpy.context.scene.collection.children.link(collection)
    collection.hide_render = False
    return collection


def remap(value, source_min, source_max, target_min, target_max):
    t = (value - source_min) / (source_max - source_min)
    return target_min + (target_max - target_min) * t


def fit_and_cut(obj, spec, collection):
    matrix = obj.matrix_world.copy()
    source_points = [matrix @ vertex.co for vertex in obj.data.vertices]
    source_min = Vector(tuple(min(point[i] for point in source_points)
                              for i in range(3)))
    source_max = Vector(tuple(max(point[i] for point in source_points)
                              for i in range(3)))
    target_min = Vector(spec["bbox"][0])
    target_max = Vector(spec["bbox"][1])
    fitted = [Vector(tuple(remap(point[i], source_min[i], source_max[i],
                                 target_min[i], target_max[i])
                           for i in range(3)))
              for point in source_points]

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

    # Bisect first, then delete only vertices below the new horizontal hem.
    # This gives the hip cap a deliberate, planar lower termination instead of
    # leaving a jagged face-selection boundary.
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.bisect_plane(
        bm, geom=list(bm.verts) + list(bm.edges) + list(bm.faces),
        plane_co=Vector((0.0, 0.0, CUT_HEIGHT)),
        plane_no=Vector((0.0, 0.0, 1.0)), dist=.00001)
    below = [vertex for vertex in bm.verts if vertex.co.z < CUT_HEIGHT - .00001]
    bmesh.ops.delete(bm, geom=below, context="VERTS")
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()

    for old_collection in list(obj.users_collection):
        old_collection.objects.unlink(obj)
    collection.objects.link(obj)
    for polygon in obj.data.polygons:
        polygon.use_smooth = True
    solidify = obj.modifiers.new("Keystone hip-cap thickness", "SOLIDIFY")
    solidify.thickness = .0030
    solidify.offset = 1.0
    solidify.use_even_offset = True
    bevel = obj.modifiers.new("Keystone hip-cap edge", "BEVEL")
    bevel.width = .0007
    bevel.segments = 2
    obj["construction"] = "Upper Medium thigh shell cage-fitted to Light landmarks"
    obj["donor"] = str(DONOR)
    obj["cut_height_m"] = CUT_HEIGHT
    return obj


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    collection = ensure_collection("STYLE_01_KEYSTONE_HIPS_V3")
    with bpy.data.libraries.load(str(DONOR), link=False) as (available, loaded):
        loaded.objects = [name for name in DONORS if name in available.objects]
    if len(loaded.objects) != len(DONORS):
        raise RuntimeError("Medium thigh-shell donors missing")
    objects = []
    for obj in loaded.objects:
        if obj is None:
            continue
        bpy.context.scene.collection.objects.link(obj)
        objects.append(fit_and_cut(obj, DONORS[obj.name], collection))
    bpy.context.scene["hunter_revision"] = "LightKeystoneHipV3UpperThighDonor"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    report = {
        "source": str(SOURCE),
        "donor": str(DONOR),
        "output": str(OUTPUT),
        "objects": [obj.name for obj in objects],
        "cut_height_m": CUT_HEIGHT,
        "belt_added": False,
        "center_crotch_covered": False,
        "method": "upper Medium thigh-shell landmark cage fit and planar cut",
    }
    (ARTIFACT_DIR / "metrics.json").write_text(
        json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_KEYSTONE_HIP_V3", json.dumps(main(), sort_keys=True))
