"""Restore the actual integrated source Hunter helmet onto the refined body."""

import bmesh
import bpy
import os
from mathutils import Matrix


REPO = "/Users/koshy/Tarsiege-URP"
SOURCE_BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter",
    "SK_Hunter_OriginalTarget_HeadReverted.blend")
OUTPUT_BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter",
    "SK_Hunter_OriginalTarget_TrueHead.blend")
SOURCE_OBJECT = "Hunter_LOD0_LiveWork"
HEAD_OBJECT = "HunterOriginalSource_Helmet"


def extract_head(source, armature):
    old = bpy.data.objects.get(HEAD_OBJECT)
    if old is not None:
        bpy.data.objects.remove(old, do_unlink=True)
    head = source.copy()
    head.data = source.data.copy()
    head.name = HEAD_OBJECT
    head.data.name = HEAD_OBJECT + "_Mesh"
    bpy.context.scene.collection.objects.link(head)
    head.parent = armature
    head.matrix_parent_inverse = Matrix.Identity(4)
    head.location = (0.0, 0.0, 0.0)
    head.rotation_euler = (0.0, 0.0, 0.0)
    head.scale = (1.0, 1.0, 1.0)

    head_group = head.vertex_groups.get("head.x")
    if head_group is None:
        raise RuntimeError("Source Hunter has no head.x skin group")
    mesh = head.data
    bm = bmesh.new()
    bm.from_mesh(mesh)
    deform = bm.verts.layers.deform.active
    remove = []
    for vertex in bm.verts:
        weight = vertex[deform].get(head_group.index, 0.0)
        # The head group owns the helmet shell.  The small Z fallback retains
        # the lowest pointed chin vertices where weighting blends into neck.
        if weight < .42 and vertex.co.z < 151.0:
            remove.append(vertex)
    bmesh.ops.delete(bm, geom=remove, context="VERTS")
    bm.to_mesh(mesh)
    bm.free()
    mesh.update()

    head.data.materials.clear()
    head.data.materials.append(
        bpy.data.materials["OriginalTarget_Hunter_Gale_PBR"])
    for polygon in head.data.polygons:
        polygon.material_index = 0
        polygon.use_smooth = True
    for modifier in list(head.modifiers):
        if modifier.type == "ARMATURE":
            modifier.object = armature
    if not any(modifier.type == "ARMATURE" for modifier in head.modifiers):
        modifier = head.modifiers.new("Original Hunter head rig", "ARMATURE")
        modifier.object = armature
    head.hide_viewport = False
    head.hide_render = False
    head["true_original_hunter_head"] = True
    return head


def main():
    if os.path.abspath(bpy.data.filepath) != os.path.abspath(SOURCE_BLEND):
        bpy.ops.wm.open_mainfile(filepath=SOURCE_BLEND)
    source = bpy.data.objects.get(SOURCE_OBJECT)
    armature = bpy.data.objects.get("root")
    if source is None or armature is None:
        raise RuntimeError("Original Hunter source and root armature are required")
    for obj in bpy.data.objects:
        if (obj.name.startswith("HunterFresh_Helmet_") or
                obj.name.startswith("HunterLeft_Helmet_") or
                obj.name.startswith("HunterParity_Plate_Helmet_")):
            obj.hide_viewport = True
            obj.hide_render = True
    source.hide_viewport = True
    source.hide_render = True
    head = extract_head(source, armature)
    bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)
    return {"blend": OUTPUT_BLEND, "head": head.name,
            "vertices": len(head.data.vertices),
            "faces": len(head.data.polygons)}


if __name__ == "__main__":
    print(main())
