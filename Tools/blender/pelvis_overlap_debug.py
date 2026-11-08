#!/usr/bin/env -S blender --background --python
"""Read-only localization of Hunter pelvis posed-overlap failures."""

import math
import os

import bpy
from mathutils import Euler
from mathutils.bvhtree import BVHTree


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter", "SK_Hunter_PelvisV2.blend")


def main():
    bpy.ops.wm.open_mainfile(filepath=BLEND)
    body = bpy.data.objects["Hunter_LOD0"]
    armature = bpy.data.objects["root"]
    shells = [obj for obj in bpy.data.objects if obj.type == "MESH" and
              obj.name.startswith("HunterPanel_Pelvis") and
              obj.name.endswith("_LOD0")]
    poses = {
        "flex75_abduct25": {
            "thigh_stretch.l": Euler((math.radians(-75), 0,
                                      math.radians(25)), "XYZ"),
            "thigh_stretch.r": Euler((math.radians(-75), 0,
                                      math.radians(-25)), "XYZ"),
        },
        "crouch45": {
            "thigh_stretch.l": Euler((math.radians(-45), 0, 0), "XYZ"),
            "thigh_stretch.r": Euler((math.radians(-45), 0, 0), "XYZ"),
        },
    }
    dg = bpy.context.evaluated_depsgraph_get()
    for pose_name, rotations in poses.items():
        for bone_name, rotation in rotations.items():
            bone = armature.pose.bones[bone_name]
            bone.rotation_mode = "XYZ"
            bone.rotation_euler = rotation
        dg.update()
        body_bvh = BVHTree.FromObject(body, dg)
        for shell in shells:
            evaluated = shell.evaluated_get(dg)
            mesh = evaluated.to_mesh()
            pairs = body_bvh.overlap(BVHTree.FromObject(shell, dg))
            indices = sorted(set(pair[1] for pair in pairs))
            centers = [mesh.polygons[index].center for index in indices]
            if centers:
                print(pose_name, shell.name, "pairs", len(pairs),
                      "shell_faces", len(indices),
                      "x", round(min(c.x for c in centers), 3),
                      round(max(c.x for c in centers), 3),
                      "y", round(min(c.y for c in centers), 3),
                      round(max(c.y for c in centers), 3),
                      "z", round(min(c.z for c in centers), 3),
                      round(max(c.z for c in centers), 3),
                      "indices", indices)
            evaluated.to_mesh_clear()
        for bone in armature.pose.bones:
            bone.rotation_euler = Euler((0, 0, 0), "XYZ")
            bone.rotation_quaternion = (1, 0, 0, 0)
        dg.update()


if __name__ == "__main__":
    main()
