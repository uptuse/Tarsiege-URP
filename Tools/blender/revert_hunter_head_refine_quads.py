"""Restore the pre-reference Hunter helmet and flatten the quad armor swell."""

import bpy
import os
from mathutils import Matrix, Vector


REPO = "/Users/koshy/Tarsiege-URP"
SOURCE_BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter",
    "SK_Hunter_OriginalTargetRefined.blend")
OUTPUT_BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter",
    "SK_Hunter_OriginalTarget_HeadReverted.blend")
SOURCE_BODY = "HunterTarget_Body"
BODY_NAME = "HunterOriginalHead_Body"


def smoothstep(low, high, value):
    amount = max(0.0, min(1.0, (value - low) / max(high - low, 1e-8)))
    return amount * amount * (3.0 - 2.0 * amount)


def group_weight(obj, vertex, prefixes):
    return min(1.0, sum(
        link.weight for link in vertex.groups
        if obj.vertex_groups[link.group].name.startswith(prefixes)))


def point_on_segment(point, start, end):
    axis = end - start
    amount = (point - start).dot(axis) / max(axis.length_squared, 1e-8)
    return start + axis * max(0.0, min(1.0, amount))


def flatten_quads(body, armature):
    changed = []
    for vertex in body.data.vertices:
        if not 61.0 <= vertex.co.z <= 92.0:
            continue
        side = ".l" if vertex.co.x >= 0.0 else ".r"
        weight = group_weight(
            body, vertex, ("thigh_stretch" + side,
                           "thigh_twist" + side,
                           "thigh_twist_2" + side))
        if weight <= 1e-5:
            continue
        vertical = min(smoothstep(61.0, 68.0, vertex.co.z),
                       1.0 - smoothstep(89.0, 91.5, vertex.co.z))
        influence = weight * vertical
        if influence <= 1e-5:
            continue
        bone = armature.data.bones["thigh_stretch" + side]
        axis = point_on_segment(vertex.co, bone.head_local, bone.tail_local)
        local = vertex.co - axis
        before = vertex.co.copy()

        # The source quadriceps form a round forward football.  The ImageGen
        # target uses a flatter armored front plane and a restrained outer
        # sweep.  Only those two directions move; inner thigh and hamstring
        # volume remain available for deformation.
        if local.y < 0.0:
            local.y *= 1.0 - .24 * influence
        outward = local.x > 0.0 if side == ".l" else local.x < 0.0
        if outward:
            local.x *= 1.0 - .16 * influence
        vertex.co = axis + local
        displacement = (vertex.co - before).length
        if displacement > 1e-5:
            changed.append(displacement)
    body.data.update()
    return {"changed_vertices": len(changed),
            "max_displacement_cm": max(changed) if changed else 0.0}


def set_materials(obj, materials):
    obj.data.materials.clear()
    for material in materials:
        obj.data.materials.append(material)
    for polygon in obj.data.polygons:
        polygon.material_index = min(polygon.material_index,
                                     len(materials) - 1)


def restore_original_head():
    green = bpy.data.materials["OriginalTarget_GaleArmor"]
    dark = bpy.data.materials["OriginalTarget_Flex"]
    steel = bpy.data.materials["OriginalTarget_Steel"]
    cyan = bpy.data.materials["OriginalTarget_Cyan"]
    restored = []
    for obj in bpy.data.objects:
        if obj.name.startswith("HunterLeft_Helmet_"):
            obj.hide_viewport = True
            obj.hide_render = True
        if not obj.name.startswith("HunterFresh_Helmet_"):
            continue
        obj.hide_viewport = False
        obj.hide_render = False
        suffix = obj.name[len("HunterFresh_Helmet_"):]
        if suffix.startswith("Visor_"):
            set_materials(obj, [cyan])
        elif suffix == "Shell":
            set_materials(obj, [green, dark])
        elif suffix == "Brow":
            set_materials(obj, [steel])
        else:
            set_materials(obj, [green])
        obj["restored_original_head"] = True
        restored.append(obj.name)
    if not restored:
        raise RuntimeError("Fresh helmet checkpoint is missing")
    return restored


def main():
    if os.path.abspath(bpy.data.filepath) != os.path.abspath(SOURCE_BLEND):
        bpy.ops.wm.open_mainfile(filepath=SOURCE_BLEND)
    old = bpy.data.objects.get(BODY_NAME)
    if old is not None:
        bpy.data.objects.remove(old, do_unlink=True)
    source = bpy.data.objects.get(SOURCE_BODY)
    armature = bpy.data.objects.get("root")
    if source is None or armature is None:
        raise RuntimeError("Refined body and root armature are required")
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
    quad_metrics = flatten_quads(body, armature)
    restored = restore_original_head()
    bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)
    return {"blend": OUTPUT_BLEND, "body": body.name,
            "head": restored, "quad_metrics": quad_metrics}


if __name__ == "__main__":
    print(main())
