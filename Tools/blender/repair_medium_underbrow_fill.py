#!/usr/bin/env -S blender --background --python
"""Weld a white shell bridge beneath the Medium graphite brow."""

import json
import os
import shutil

import bpy
import bmesh
from mathutils import Vector


REPO = "/Users/koshy/Tarsiege-URP"
BLENDS = (
    os.path.join(REPO, "Tools/blender/generated/official-armor/OFFICIAL_Medium.blend"),
    os.path.join(REPO, "Tools/blender/generated/official-armor/OFFICIAL_Medium_vs_Heavy.blend"),
)
AUDIT = os.path.join(
    REPO, "Artifacts/reviews/official-medium-helmet-controlled-pass/UNDERBROW_FILL_AUDIT.json")
BASE_OBJECT = "MEDIUM_BaseBody"
RIGHT_OUTLINE = (34, 33, 31, 29, 28, 49, 43)


def topology(obj):
    return [len(obj.data.vertices), len(obj.data.edges), len(obj.data.polygons)]


def mirror_map(obj, indices):
    points = {
        vertex.index: vertex.co.copy()
        for vertex in obj.data.vertices
    }
    result = {}
    for index in indices:
        point = points[index]
        target = Vector((-point.x, point.y, point.z))
        mirrored = min(points, key=lambda item: (points[item] - target).length)
        error = (points[mirrored] - target).length
        if error > 2.0e-5:
            raise RuntimeError(
                "Under-brow outline lost symmetry: {} -> {} ({})".format(
                    index, mirrored, error))
        result[index] = mirrored
    return result


def ensure_outward_winding(obj):
    flipped = []
    for polygon in obj.data.polygons:
        if polygon.index < 14844:
            continue
        expected = Vector((1.0 if polygon.center.x >= 0.0 else -1.0, -1.0, 0.0))
        if polygon.normal.dot(expected) < 0.0:
            polygon.flip()
            flipped.append(polygon.index)
    if flipped:
        obj.data.update(calc_edges=True)
    return flipped


def apply_fill(scene):
    obj = scene.objects[BASE_OBJECT]
    if scene.get("approved_medium_underbrow_fill"):
        if topology(obj) != [7426, 22288, 14858]:
            raise RuntimeError("Applied under-brow marker has unexpected topology")
        flipped = ensure_outward_winding(obj)
        if flipped:
            for key in ("approved_medium_head_pbr", "approved_medium_head_pbr_audit"):
                if key in scene:
                    del scene[key]
        return {
            "before_topology": [7424, 22266, 14844],
            "after_topology": topology(obj),
            "already_applied": True,
            "black_brow_vertices_moved": 0,
            "separate_objects_added": 0,
            "outward_faces_flipped": flipped,
        }
    before = topology(obj)
    old_vertices = len(obj.data.vertices)
    old_faces = len(obj.data.polygons)
    mirror = mirror_map(obj, RIGHT_OUTLINE)
    left_outline = [mirror[index] for index in RIGHT_OUTLINE]

    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.verts.ensure_lookup_table()
    right_center = (
        sum((bm.verts[index].co for index in RIGHT_OUTLINE), Vector()) /
        len(RIGHT_OUTLINE))
    left_center = (
        sum((bm.verts[index].co for index in left_outline), Vector()) /
        len(left_outline))
    right_normal = sum(
        (bm.verts[index].normal for index in RIGHT_OUTLINE), Vector()).normalized()
    left_normal = sum(
        (bm.verts[index].normal for index in left_outline), Vector()).normalized()
    right_center = bm.verts.new(right_center + right_normal * .006)
    left_center = bm.verts.new(left_center + left_normal * .006)
    bm.verts.ensure_lookup_table()
    for offset, index in enumerate(RIGHT_OUTLINE):
        following = RIGHT_OUTLINE[(offset + 1) % len(RIGHT_OUTLINE)]
        bm.faces.new([right_center, bm.verts[index], bm.verts[following]])
        bm.faces.new([
            left_center, bm.verts[mirror[following]], bm.verts[mirror[index]]])
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update(calc_edges=True)

    new_vertices = list(range(old_vertices, len(obj.data.vertices)))
    new_faces = list(range(old_faces, len(obj.data.polygons)))
    if len(new_vertices) != 2 or len(new_faces) != 14:
        raise RuntimeError(
            "Under-brow topology mismatch: vertices={} faces={}".format(
                new_vertices, new_faces))
    obj.vertex_groups["head.x"].add(new_vertices, 1.0, "REPLACE")
    for face_index in new_faces:
        obj.data.polygons[face_index].use_smooth = True
    flipped = ensure_outward_winding(obj)

    for key in ("approved_medium_head_pbr", "approved_medium_head_pbr_audit"):
        if key in scene:
            del scene[key]
    scene["approved_medium_underbrow_fill"] = (
        "v1 welded white shell bridge below locked graphite brow")
    scene["official_revision"] = "Medium_v8_UnderbrowShellFill"
    return {
        "before_topology": before,
        "after_topology": topology(obj),
        "new_vertices": new_vertices,
        "new_faces": new_faces,
        "right_outline": list(RIGHT_OUTLINE),
        "left_outline": left_outline,
        "black_brow_vertices_moved": 0,
        "separate_objects_added": 0,
        "new_vertex_weight": "head.x=1.0",
        "outward_faces_flipped": flipped,
    }


def main():
    os.makedirs(os.path.dirname(AUDIT), exist_ok=True)
    audits = {}
    for path in BLENDS:
        backup = "/tmp/" + os.path.basename(path) + ".pre_underbrow_fill"
        shutil.copy2(path, backup)
        bpy.ops.wm.open_mainfile(filepath=path)
        result = apply_fill(bpy.context.scene)
        result["backup"] = backup
        bpy.ops.wm.save_as_mainfile(filepath=path)
        audits[path] = result
    with open(AUDIT, "w", encoding="utf-8") as handle:
        json.dump({
            "edit": "APPENDED_WELDED_SHELL_FACES",
            "surface": "white ceramic under-brow only",
            "black_brow_unchanged": True,
            "visor_unchanged": True,
            "scenes": audits,
        }, handle, indent=2, sort_keys=True)
        handle.write("\n")
    print("UNDERBROW_FILL_AUDIT=" + json.dumps(audits, sort_keys=True))


if __name__ == "__main__":
    main()
