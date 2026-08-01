"""Build bounded four-level Unity LOD FBXs from staged Poly Haven scans.

Usage:
  blender --background --python Tools/blender/decimate_cliffs.py -- \
      --project /path/to/Tarsiege-URP [--slug mountainside ...]

Raw sources remain outside Assets/ in ThirdPartyStaging/PolyHavenModels. The
exported FBXs contain only LOD0-LOD3 render meshes; source-density geometry is
never referenced by Unity.
"""

import argparse
import os
import sys

import bpy


BUDGETS = {
    "coastal_cliff_04": (110_000, 38_000, 12_000, 3_000),
    "coastal_cliff_02": (100_000, 34_000, 11_000, 2_700),
    "mountainside": (60_000, 20_000, 6_000, 1_500),
    "rock_face_01": (20_000, 5_000, 1_250, 300),
    "rock_face_02": (26_000, 6_500, 1_600, 400),
    "boulder_01": (18_000, 5_000, 1_300, 320),
    "coast_rocks_05": (28_000, 8_000, 2_000, 500),
}


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    parser = argparse.ArgumentParser()
    parser.add_argument("--project", required=True)
    parser.add_argument("--slug", action="append", choices=sorted(BUDGETS))
    return parser.parse_args(argv)


def clear_scene():
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    for datablocks in (bpy.data.meshes, bpy.data.materials, bpy.data.cameras, bpy.data.lights):
        for block in list(datablocks):
            if block.users == 0:
                datablocks.remove(block)


def triangles(obj):
    return sum(max(1, len(poly.vertices) - 2) for poly in obj.data.polygons)


def joined_source(slug, source):
    clear_scene()
    bpy.ops.import_scene.fbx(filepath=source)
    meshes = [obj for obj in bpy.context.scene.objects if obj.type == "MESH"]
    if not meshes:
        raise RuntimeError(f"{slug}: FBX contains no mesh objects")

    # Sources that already contain authored LODs still go through the same bounded
    # reducer. Start from the densest mesh(s), excluding lower authored copies.
    lod0 = [obj for obj in meshes if "_LOD0" in obj.name.upper()]
    if lod0:
        meshes = lod0
    bpy.ops.object.select_all(action="DESELECT")
    for obj in meshes:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    source_obj = bpy.context.view_layer.objects.active
    source_obj.name = slug + "_SOURCE"
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    return source_obj


def make_lod(source_obj, name, target):
    obj = source_obj.copy()
    obj.data = source_obj.data.copy()
    bpy.context.collection.objects.link(obj)
    obj.name = name
    obj.data.name = name
    current = triangles(obj)
    if current > target:
        modifier = obj.modifiers.new("BoundedDecimate", "DECIMATE")
        modifier.decimate_type = "COLLAPSE"
        modifier.ratio = max(0.0001, target / current)
        modifier.use_collapse_triangulate = True
        bpy.context.view_layer.objects.active = obj
        obj.select_set(True)
        bpy.ops.object.modifier_apply(modifier=modifier.name)
        obj.select_set(False)
    return obj


def build(project, slug):
    source = os.path.join(
        project, "ThirdPartyStaging", "PolyHavenModels", slug + ".fbx"
    )
    target = os.path.join(project, "Assets", "Meshes", "External", slug + "_lod.fbx")
    if not os.path.isfile(source):
        print(f"[decimate_cliffs] {slug}: source missing, skipped")
        return

    source_obj = joined_source(slug, source)
    lods = [
        make_lod(source_obj, f"{slug}_LOD{index}", budget)
        for index, budget in enumerate(BUDGETS[slug])
    ]
    bpy.data.objects.remove(source_obj, do_unlink=True)

    bpy.ops.object.select_all(action="DESELECT")
    for obj in lods:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = lods[0]
    os.makedirs(os.path.dirname(target), exist_ok=True)
    bpy.ops.export_scene.fbx(
        filepath=target,
        use_selection=True,
        object_types={"MESH"},
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_UNITS",
        add_leaf_bones=False,
        bake_anim=False,
        path_mode="STRIP",
        mesh_smooth_type="FACE",
    )
    counts = [triangles(obj) for obj in lods]
    print(f"[decimate_cliffs] {slug}: {counts} -> {target}")


def main():
    args = parse_args()
    project = os.path.abspath(args.project)
    for slug in args.slug or BUDGETS:
        build(project, slug)


if __name__ == "__main__":
    main()
