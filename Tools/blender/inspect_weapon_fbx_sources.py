"""Print normalized mesh bounds for candidate weapon FBX files.

Usage:
  blender -b --python Tools/blender/inspect_weapon_fbx_sources.py -- file.fbx ...
"""

import sys
from pathlib import Path

import bpy
from mathutils import Vector


def clear_scene():
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)


def inspect(path):
    clear_scene()
    try:
        bpy.ops.import_scene.fbx(filepath=str(path), use_anim=False)
    except Exception as exc:
        print("SOURCE|%s|IMPORT_ERROR=%s" % (path, exc))
        return
    meshes = [obj for obj in bpy.context.scene.objects if obj.type == "MESH"]
    corners = [obj.matrix_world @ Vector(corner) for obj in meshes for corner in obj.bound_box]
    if not corners:
        print("SOURCE|%s|NO_MESH" % path)
        return
    minimum = Vector((min(v.x for v in corners), min(v.y for v in corners), min(v.z for v in corners)))
    maximum = Vector((max(v.x for v in corners), max(v.y for v in corners), max(v.z for v in corners)))
    size = maximum - minimum
    ranked = sorted(meshes, key=lambda obj: obj.dimensions.length, reverse=True)
    print("SOURCE|%s|meshes=%d|bounds=%.4f,%.4f,%.4f|largest=%s" % (
        path, len(meshes), size.x, size.y, size.z,
        ",".join("%s(%.3f,%.3f,%.3f)" % (obj.name, obj.dimensions.x, obj.dimensions.y, obj.dimensions.z)
                 for obj in ranked[:8])))


values = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
for value in values:
    inspect(Path(value).resolve())
