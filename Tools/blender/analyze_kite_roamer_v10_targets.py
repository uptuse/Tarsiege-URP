#!/usr/bin/env -S blender --background --python
"""Read-only geometry measurements for the Kite/Roamer V10 reconstruction."""

import collections
import json
import math
import statistics

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree


CURRENT = "Kite_Roamer_Donor_PelvisAndLegs"
ARCHIVE = "Kite_Roamer_Donor_PelvisAndLegs_PreDepthFitArchive"
BODY = "HunterOriginalHead_Body"


def world_points(obj, matrix=None):
    matrix = matrix or obj.matrix_world
    return [matrix @ vertex.co for vertex in obj.data.vertices]


def percentile(values, fraction):
    values = sorted(values)
    position = (len(values) - 1) * fraction
    low = int(position)
    high = min(low + 1, len(values) - 1)
    blend = position - low
    return values[low] * (1.0 - blend) + values[high] * blend


def section(points, z, x=None, z_band=0.005, x_band=0.0075):
    selected = [point for point in points
                if abs(point.z - z) <= z_band and
                (x is None or abs(abs(point.x) - x) <= x_band)]
    if len(selected) < 3:
        return None
    ys = [point.y for point in selected]
    return {
        "count": len(selected),
        "front": round(percentile(ys, .02), 5),
        "back": round(percentile(ys, .98), 5),
        "depth": round(percentile(ys, .98) - percentile(ys, .02), 5),
    }


def boundary_ids(obj):
    edge_faces = collections.Counter()
    for polygon in obj.data.polygons:
        for edge in polygon.edge_keys:
            edge_faces[tuple(sorted(edge))] += 1
    edges = [edge for edge, count in edge_faces.items() if count == 1]
    return sorted({index for edge in edges for index in edge})


def body_bvh(obj):
    depsgraph = bpy.context.evaluated_depsgraph_get()
    evaluated = obj.evaluated_get(depsgraph)
    mesh = evaluated.to_mesh()
    vertices = [obj.matrix_world @ vertex.co for vertex in mesh.vertices]
    faces = [tuple(polygon.vertices) for polygon in mesh.polygons]
    bvh = BVHTree.FromPolygons(vertices, faces, all_triangles=False)
    return evaluated, bvh


def main():
    current = bpy.data.objects[CURRENT]
    archive = bpy.data.objects[ARCHIVE]
    body = bpy.data.objects[BODY]
    current_points = world_points(current)
    # The archive object retained a stale copied parent transform. Its mesh data is
    # still in the donor's local space, so compare it through the live donor matrix.
    archive_points = world_points(archive, current.matrix_world)

    result = {"sections": {}}
    for z in [0.74 + .01 * index for index in range(38)]:
        key = "%.3f" % z
        result["sections"][key] = {
            "current_center": section(current_points, z),
            "current_x55": section(current_points, z, .055),
            "archive_center": section(archive_points, z),
            "archive_x55": section(archive_points, z, .055),
        }

    ids = boundary_ids(current)
    evaluated, bvh = body_bvh(body)
    distances = []
    boundary = []
    for index in ids:
        point = current.matrix_world @ current.data.vertices[index].co
        nearest = bvh.find_nearest(point)
        distance = nearest[3] if nearest else math.inf
        distances.append(distance)
        boundary.append({
            "index": index,
            "x": round(point.x, 5),
            "y": round(point.y, 5),
            "z": round(point.z, 5),
            "distance": round(distance, 5),
        })
    evaluated.to_mesh_clear()
    result["boundary"] = {
        "count": len(ids),
        "z_min": min(item["z"] for item in boundary),
        "z_max": max(item["z"] for item in boundary),
        "distance_min": round(min(distances), 5),
        "distance_median": round(statistics.median(distances), 5),
        "distance_max": round(max(distances), 5),
        "vertices": boundary,
    }
    print("V10_TARGETS_JSON")
    print(json.dumps(result, indent=2, sort_keys=True))


if __name__ == "__main__":
    main()
