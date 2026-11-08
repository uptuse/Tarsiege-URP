"""Refine the parity Hunter's remaining body volumes toward the ImageGen target.

The approved torso, pelvis, belt, and copied helmet are invariants.  Limb edits
are radial contractions around the actual rest-pose bone axes, which preserves
joint centres, length, UVs, skinning, and left/right symmetry.  Two overlapping
weighted ankle cuffs close the only unresolved armor-to-boot transition.
"""

import bpy
import os
import runpy
from mathutils import Matrix, Vector


REPO = "/Users/koshy/Tarsiege-URP"
SOURCE_BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter",
    "SK_Hunter_OriginalTargetReview.blend")
OUTPUT_BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter",
    "SK_Hunter_OriginalTargetRefined.blend")
FULLBODY_SCRIPT = os.path.join(
    REPO, "Tools", "blender", "author_hunter_fullbody_clean.py")
SOURCE_BODY = "HunterLeft_Body"
BODY_NAME = "HunterTarget_Body"
PREFIX = "HunterTarget_Plate_"
PELVIS_LOCK = (91.5, 100.5)


def group_weight(obj, vertex, names):
    total = 0.0
    for link in vertex.groups:
        group_name = obj.vertex_groups[link.group].name
        if any(group_name == name or group_name.startswith(name)
               for name in names):
            total += link.weight
    return min(1.0, total)


def point_on_segment(point, start, end):
    axis = end - start
    factor = (point - start).dot(axis) / max(axis.length_squared, 1e-8)
    return start + axis * max(0.0, min(1.0, factor))


def contract_about_bone(vertex, body, armature, bone_name, groups, scale):
    weight = group_weight(body, vertex, groups)
    if weight <= 1e-5:
        return
    bone = armature.data.bones[bone_name]
    axis_point = point_on_segment(vertex.co, bone.head_local, bone.tail_local)
    amount = weight * (1.0 - scale)
    vertex.co = vertex.co.lerp(axis_point, amount)


def refine_body(body, armature):
    before = [vertex.co.copy() for vertex in body.data.vertices]
    for vertex in body.data.vertices:
        original = vertex.co.copy()
        if PELVIS_LOCK[0] <= original.z <= PELVIS_LOCK[1]:
            continue
        side = ".l" if original.x >= 0.0 else ".r"

        # The target has athletic armor, not the source's inflated robotic
        # muscle bellies.  Each contraction is around its own bone axis, so no
        # joint is displaced and no limb is shortened.
        contract_about_bone(vertex, body, armature, "shoulder" + side,
                            ("shoulder" + side,), .95)
        contract_about_bone(vertex, body, armature, "arm_stretch" + side,
                            ("arm_stretch" + side, "arm_twist" + side), .94)
        contract_about_bone(vertex, body, armature, "forearm_stretch" + side,
                            ("forearm_stretch" + side,
                             "forearm_twist" + side), .92)
        contract_about_bone(vertex, body, armature, "hand" + side,
                            ("hand" + side, "c_index", "c_middle",
                             "c_pinky", "c_ring", "c_thumb"), .80)
        contract_about_bone(vertex, body, armature, "thigh_stretch" + side,
                            ("thigh_stretch" + side,
                             "thigh_twist" + side), .86)
        contract_about_bone(vertex, body, armature, "leg_stretch" + side,
                            ("leg_stretch" + side, "leg_twist" + side), .89)

        # Resolve the last sneaker/hoof read without replacing the weighted
        # foot.  Scale about each boot's own centre, keeping the broad target
        # toe but reducing the source's lateral and rearward overhang.
        foot = group_weight(body, vertex, ("foot" + side, "toes_01" + side))
        if foot > 1e-5 and original.z <= 16.5:
            sign = 1.0 if original.x >= 0.0 else -1.0
            centre = Vector((sign * 14.6, -2.4, 7.0))
            local = vertex.co - centre
            local.x *= 1.0 - .16 * foot
            local.y *= 1.0 - .10 * foot
            local.z *= 1.0 - .04 * foot
            vertex.co = centre + local

    body.data.update()
    displacements = [(vertex.co - before[vertex.index]).length
                     for vertex in body.data.vertices]
    return {
        "changed_vertices": sum(value > 1e-5 for value in displacements),
        "max_displacement_cm": max(displacements),
        "pelvis_max_delta_cm": max(
            (body.data.vertices[index].co - before[index]).length
            for index, co in enumerate(before)
            if PELVIS_LOCK[0] <= co.z <= PELVIS_LOCK[1]),
    }


def main():
    if os.path.abspath(bpy.data.filepath) != os.path.abspath(SOURCE_BLEND):
        bpy.ops.wm.open_mainfile(filepath=SOURCE_BLEND)
    for obj in list(bpy.data.objects):
        if obj.name == BODY_NAME or obj.name.startswith(PREFIX):
            bpy.data.objects.remove(obj, do_unlink=True)
    source = bpy.data.objects.get(SOURCE_BODY)
    armature = bpy.data.objects.get("root")
    if source is None or armature is None:
        raise RuntimeError("Original-target body branch and root are required")
    body = source.copy()
    body.data = source.data.copy()
    body.name = BODY_NAME
    body.data.name = BODY_NAME + "_Mesh"
    bpy.context.scene.collection.objects.link(body)
    body.parent = armature
    body.matrix_parent_inverse = Matrix.Identity(4)
    body.hide_viewport = False
    body.hide_render = False
    source.hide_viewport = True
    source.hide_render = True
    metrics = refine_body(body, armature)

    helpers = runpy.run_path(FULLBODY_SCRIPT)
    ankle_collar = helpers["ankle_collar"]
    helper_globals = ankle_collar.__globals__
    helper_globals["PREFIX"] = PREFIX
    cuffs = [ankle_collar("AnkleCuff_L", 1.0, body),
             ankle_collar("AnkleCuff_R", -1.0, body)]
    for cuff in cuffs:
        cuff["original_target_fitted"] = True
        cuff.data.materials.clear()
        cuff.data.materials.append(
            bpy.data.materials["OriginalTarget_Flex"])
        cuff.data.materials.append(
            bpy.data.materials["OriginalTarget_Flex"])

    bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)
    return {"blend": OUTPUT_BLEND, "body": body.name,
            "cuffs": [cuff.name for cuff in cuffs], "metrics": metrics}


if __name__ == "__main__":
    print(main())
