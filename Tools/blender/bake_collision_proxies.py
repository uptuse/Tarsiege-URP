"""Bake decimated COLLISION proxy meshes for arbitrary model files.

Generic worker for CollisionProxyForge: the forge scans prefabs for
MeshColliders above its triangle budget, writes a job manifest, and runs this
once — one Blender boot bakes every proxy. Render meshes are never touched;
each output FBX contains a single joined, transform-applied, decimated mesh in
the source model's local frame, so a prefab can carry ONE root collider.

Usage:
  blender --background --python Tools/blender/bake_collision_proxies.py -- \
      --jobs /path/to/jobs.json

jobs.json: [ {"src": "/abs/model.fbx", "out": "/abs/model_COL.fbx",
              "budget": 12000}, ... ]
Emits one "[collision_proxy] OK|FAIL <out> ..." line per job on stdout.
"""

import argparse
import json
import os
import sys

import bpy


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    parser = argparse.ArgumentParser()
    parser.add_argument("--jobs", required=True)
    return parser.parse_args(argv)


def clear_scene():
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    for blocks in (bpy.data.meshes, bpy.data.materials):
        for block in list(blocks):
            if block.users == 0:
                blocks.remove(block)


def triangles(obj):
    return sum(max(1, len(poly.vertices) - 2) for poly in obj.data.polygons)


def import_model(path):
    ext = os.path.splitext(path)[1].lower()
    if ext == ".fbx":
        bpy.ops.import_scene.fbx(filepath=path)
    elif ext == ".obj":
        bpy.ops.wm.obj_import(filepath=path)
    elif ext in (".glb", ".gltf"):
        bpy.ops.import_scene.gltf(filepath=path)
    else:
        raise RuntimeError("unsupported model format: " + ext)


def bake(src, out, budget):
    clear_scene()
    import_model(src)
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    if not meshes:
        raise RuntimeError("no mesh objects")

    # Prefer authored LOD0s so lower LOD copies don't thicken the shell.
    lod0 = [o for o in meshes if "_LOD0" in o.name.upper()]
    if lod0:
        for o in meshes:
            if o not in lod0:
                bpy.data.objects.remove(o, do_unlink=True)
        meshes = lod0

    bpy.ops.object.select_all(action="DESELECT")
    for o in meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    name = os.path.splitext(os.path.basename(out))[0]
    obj.name = name
    obj.data.name = name

    # Bake object transforms into vertices: the proxy must sit exactly where the
    # render geometry sits in MODEL space, because the prefab gets one root
    # collider with no per-part transforms.
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    before = triangles(obj)
    if before > budget:
        mod = obj.modifiers.new("CollisionDecimate", "DECIMATE")
        mod.decimate_type = "COLLAPSE"
        mod.ratio = max(0.0001, budget / before)
        mod.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier=mod.name)

    os.makedirs(os.path.dirname(out), exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.ops.export_scene.fbx(
        filepath=out,
        use_selection=True,
        object_types={"MESH"},
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_UNITS",
        add_leaf_bones=False,
        bake_anim=False,
        path_mode="STRIP",
        mesh_smooth_type="OFF",
    )
    return before, triangles(obj)


def main():
    args = parse_args()
    with open(args.jobs) as fh:
        jobs = json.load(fh)
    for job in jobs:
        try:
            before, after = bake(job["src"], job["out"], int(job["budget"]))
            print(f"[collision_proxy] OK {job['out']} {before}->{after}")
        except Exception as exc:  # noqa: BLE001 - report and continue the batch
            print(f"[collision_proxy] FAIL {job['out']} {exc}")


if __name__ == "__main__":
    main()
