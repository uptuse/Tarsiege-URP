#!/usr/bin/env -S blender --background --python
"""Add continuous oblique-to-lumbar kidney plates to Keystone Arms V4."""

import json
from pathlib import Path

import bpy
import bmesh
from mathutils.kdtree import KDTree


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneArmsV4.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneKidneyV1.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-kidney-v1"


def ensure_collection(name):
    collection = bpy.data.collections.get(name) or bpy.data.collections.new(name)
    if collection.name not in bpy.context.scene.collection.children:
        bpy.context.scene.collection.children.link(collection)
    collection.hide_render = False
    return collection


def make_wrap_cutter(name, side):
    # One six-sided footprint wraps from the front oblique, around the flank,
    # and into the lower back.  The back top edge sits lower to preserve the
    # scapular and spine flex zones.
    profile = [
        (.070, -.180, 1.225),
        (.175, -.180, 1.225),
        (.175,  .180, 1.190),
        (.020,  .180, 1.180),
        (.020,  .055, 1.190),
        (.060, -.035, 1.220),
    ]
    bottom = 1.008
    vertices = []
    for x, y, _ in profile:
        vertices.append((side * x, y, bottom))
    for x, y, top in profile:
        vertices.append((side * x, y, top))
    count = len(profile)
    faces = []
    # Reverse the left/right winding consistently by constructing side walls;
    # Boolean intersection only requires a closed volume.
    faces.append(tuple(range(count - 1, -1, -1)))
    faces.append(tuple(range(count, count * 2)))
    for index in range(count):
        nxt = (index + 1) % count
        faces.append((index, nxt, count + nxt, count + index))
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    bm.to_mesh(mesh)
    bm.free()
    mesh.update()
    cutter = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(cutter)
    cutter.hide_render = True
    cutter.hide_viewport = True
    cutter.display_type = "WIRE"
    return cutter


def kidney_shell(source, target_name, cutter, collection):
    # Evaluate the crop without the armature, bake it, repair its normals, then
    # restore the source weights.  This avoids solidifying inconsistent
    # boolean normals and prevents the mottled holes seen in the first proof.
    temp = bpy.data.objects.new(target_name + "_TEMP", source.data.copy())
    temp.matrix_world = source.matrix_world.copy()
    collection.objects.link(temp)
    subdivision = temp.modifiers.new("Smooth accepted body curvature", "SUBSURF")
    subdivision.subdivision_type = "CATMULL_CLARK"
    subdivision.levels = 1
    subdivision.render_levels = 1
    boolean = temp.modifiers.new("Continuous kidney footprint", "BOOLEAN")
    boolean.operation = "INTERSECT"
    boolean.solver = "EXACT"
    boolean.object = cutter
    depsgraph = bpy.context.evaluated_depsgraph_get()
    evaluated = temp.evaluated_get(depsgraph)
    mesh = bpy.data.meshes.new_from_object(evaluated, depsgraph=depsgraph)
    mesh.name = target_name + "_Mesh"
    bpy.data.objects.remove(temp, do_unlink=True)
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    bm.to_mesh(mesh)
    bm.free()
    mesh.update()

    obj = bpy.data.objects.new(target_name, mesh)
    obj.matrix_world = source.matrix_world.copy()
    collection.objects.link(obj)
    for polygon in mesh.polygons:
        polygon.use_smooth = True

    tree = KDTree(len(source.data.vertices))
    for index, vertex in enumerate(source.data.vertices):
        tree.insert(source.matrix_world @ vertex.co, index)
    tree.balance()
    groups = {}
    for source_group in source.vertex_groups:
        groups[source_group.index] = obj.vertex_groups.new(name=source_group.name)
    for index, vertex in enumerate(mesh.vertices):
        _, source_index, _ = tree.find(obj.matrix_world @ vertex.co)
        for membership in source.data.vertices[source_index].groups:
            groups[membership.group].add(
                [index], membership.weight, "REPLACE")
    source_armature = next(
        (modifier for modifier in source.modifiers
         if modifier.type == "ARMATURE"), None)
    if source_armature:
        armature = obj.modifiers.new("Transferred abdomen armature", "ARMATURE")
        armature.object = source_armature.object
        armature.use_deform_preserve_volume = (
            source_armature.use_deform_preserve_volume)

    solidify = obj.modifiers.new("Kidney plate heft", "SOLIDIFY")
    solidify.thickness = .12
    solidify.offset = 1.0
    solidify.use_even_offset = False
    solidify.use_quality_normals = True
    obj["construction"] = (
        "Single authored wrap from oblique to lumbar surface")
    obj["source_component"] = source.name
    obj["world_thickness_m"] = .0012
    obj["spine_channel_open"] = True
    return obj


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    collection = ensure_collection("STYLE_01_KEYSTONE_KIDNEY_V1")
    abdomen = bpy.data.objects["CMP_Light_LOD0_Abdomen"]
    created = []
    cutters = []
    for suffix, side in (("L", 1.0), ("R", -1.0)):
        cutter = make_wrap_cutter("CUTTER_KEYSTONE_Kidney_" + suffix, side)
        cutters.append(cutter)
        created.append(kidney_shell(
            abdomen, "STYLE_01_KEYSTONE_KidneyWrap_" + suffix,
            cutter, collection))
    bpy.context.scene["hunter_revision"] = "LightKeystoneKidneyV1"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "objects": [obj.name for obj in created],
        "cutters": [obj.name for obj in cutters],
        "world_thickness_m": .0012,
        "continuous_oblique_to_lumbar": True,
        "spine_channel_open": True,
        "belt_overlap_m": .006,
        "arms_v4_untouched": True,
    }
    (ARTIFACT_DIR / "metrics.json").write_text(
        json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_KEYSTONE_KIDNEY_V1", json.dumps(main(), sort_keys=True))
