"""Build bounded render and collision FBXs for the Obsidian Citadel feel test.

The Meshy source remains untouched. This script imports it in a clean headless
Blender session, creates a UV-preserving decimated render copy, derives a lower
density collision copy, and exports each as an independent FBX for Unity.
"""

import argparse
import os
import sys

import bpy


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    parser = argparse.ArgumentParser()
    parser.add_argument("--source", required=True)
    parser.add_argument("--visual", required=True)
    parser.add_argument("--collision", required=True)
    parser.add_argument("--visual-tris", type=int, default=100_000)
    parser.add_argument("--collision-tris", type=int, default=10_000)
    return parser.parse_args(argv)


def clear_scene():
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    for datablocks in (bpy.data.meshes, bpy.data.materials, bpy.data.cameras,
                       bpy.data.lights, bpy.data.armatures):
        for block in list(datablocks):
            if block.users == 0:
                datablocks.remove(block)


def triangle_count(obj):
    return sum(max(1, len(poly.vertices) - 2) for poly in obj.data.polygons)


def import_joined(source):
    clear_scene()
    bpy.ops.import_scene.fbx(filepath=source)
    meshes = [obj for obj in bpy.context.scene.objects if obj.type == "MESH"]
    if not meshes:
        raise RuntimeError("FBX contains no mesh objects: " + source)

    bpy.ops.object.select_all(action="DESELECT")
    for obj in meshes:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()

    source_obj = bpy.context.view_layer.objects.active
    source_obj.name = "ObsidianCitadel_SOURCE"
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    return source_obj


def duplicate_decimated(source_obj, name, target):
    obj = source_obj.copy()
    obj.data = source_obj.data.copy()
    bpy.context.collection.objects.link(obj)
    obj.name = name
    obj.data.name = name

    current = triangle_count(obj)
    if current > target:
        modifier = obj.modifiers.new("BoundedDecimate", "DECIMATE")
        modifier.decimate_type = "COLLAPSE"
        modifier.ratio = max(0.0001, min(1.0, target / current))
        modifier.use_collapse_triangulate = True
        bpy.context.view_layer.objects.active = obj
        obj.select_set(True)
        bpy.ops.object.modifier_apply(modifier=modifier.name)
        obj.select_set(False)
    return obj


def export_fbx(obj, target):
    os.makedirs(os.path.dirname(target), exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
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
        use_triangles=True,
    )
    obj.select_set(False)


def main():
    args = parse_args()
    source = import_joined(os.path.abspath(args.source))
    source_count = triangle_count(source)

    visual = duplicate_decimated(
        source, "ObsidianCitadel_VISUAL_100K", args.visual_tris
    )
    visual_count = triangle_count(visual)
    export_fbx(visual, os.path.abspath(args.visual))

    collision = duplicate_decimated(
        visual, "ObsidianCitadel_COLLISION_10K", args.collision_tris
    )
    collision.data.materials.clear()
    collision_count = triangle_count(collision)
    export_fbx(collision, os.path.abspath(args.collision))

    print(
        "[decimate_citadel] "
        f"source={source_count:,} visual={visual_count:,} "
        f"collision={collision_count:,}"
    )
    print("[decimate_citadel] visual=" + os.path.abspath(args.visual))
    print("[decimate_citadel] collision=" + os.path.abspath(args.collision))


if __name__ == "__main__":
    main()
