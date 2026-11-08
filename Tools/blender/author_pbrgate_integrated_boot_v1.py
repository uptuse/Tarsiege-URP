#!/usr/bin/env -S blender --background --python
"""Resurface the selected +30% PBR-Gate boots into one clean foot envelope.

The original two 623-vertex boot islands stay in the Hunter mesh, retaining
their topology, UVs, material assignment, vertex groups, and armature weights.
Only their positions are fitted to a deliberately authored, human-foot-shaped
guide volume.  The rest of Hunter_LOD0 is checked for bit-identical positions.
"""

from collections import defaultdict
import json
from pathlib import Path

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/ankle-variants/SK_Hunter_PBRGate_AnklePlus30V1.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_PBRGate_AnklePlus30_IntegratedBootV1.blend"
METRICS = REPO / "Artifacts/concepts/light-hunter-rescue/pbrgate-ankle-plus30-integrated-boot-v1/metrics.json"
BODY_NAME = "Hunter_LOD0"

# Front is negative Y in the source.  Each tuple is
# (Y, full width, top Z, floor/sole Z).  These are authored silhouette points,
# not a random deformation: compact heel, human-width forefoot, low toe, and a
# collar that overlaps the selected +30% ankle by roughly 30 mm.
STATIONS = (
    (-0.1346, 0.060, 0.038, 0.010),
    (-0.1280, 0.112, 0.050, 0.004),
    (-0.1120, 0.142, 0.058, 0.000),
    (-0.0820, 0.152, 0.066, 0.000),
    (-0.0400, 0.150, 0.076, 0.000),
    ( 0.0050, 0.140, 0.092, 0.000),
    ( 0.0450, 0.130, 0.125, 0.000),
    ( 0.0760, 0.122, 0.158, 0.000),
    ( 0.1050, 0.120, 0.162, 0.000),
    ( 0.1320, 0.116, 0.150, 0.002),
    ( 0.1468, 0.086, 0.108, 0.012),
)

# Rounded rectangular X/Z section.  The broad, nearly-flat crown gives the
# instep an armored read; the four low points create a single controlled sole.
SECTION = (
    (-0.42, 0.00), (-0.49, 0.08), (-0.50, 0.43), (-0.46, 0.73),
    (-0.33, 0.91), (-0.16, 0.98), (0.00, 1.00), (0.16, 0.98),
    (0.33, 0.91), (0.46, 0.73), (0.50, 0.43), (0.49, 0.08),
    (0.42, 0.00), (0.20, -0.015), (0.00, -0.018), (-0.20, -0.015),
)


def bounds(points):
    return {
        "min": [min(point[axis] for point in points) for axis in range(3)],
        "max": [max(point[axis] for point in points) for axis in range(3)],
    }


def connected_components(mesh):
    adjacency = defaultdict(set)
    for edge in mesh.edges:
        a, b = edge.vertices
        adjacency[a].add(b)
        adjacency[b].add(a)
    seen = set()
    components = []
    for vertex in mesh.vertices:
        if vertex.index in seen:
            continue
        stack = [vertex.index]
        seen.add(vertex.index)
        component = []
        while stack:
            index = stack.pop()
            component.append(index)
            for neighbor in adjacency[index]:
                if neighbor not in seen:
                    seen.add(neighbor)
                    stack.append(neighbor)
        components.append(component)
    return components


def guide_mesh(center_x):
    vertices = []
    faces = []
    ring_size = len(SECTION)
    for y, width, top, floor in STATIONS:
        height = top - floor
        for x_factor, z_factor in SECTION:
            vertices.append((center_x + x_factor * width, y,
                             floor + z_factor * height))
    for station in range(len(STATIONS) - 1):
        start = station * ring_size
        next_start = (station + 1) * ring_size
        for ring_index in range(ring_size):
            following = (ring_index + 1) % ring_size
            faces.append((start + ring_index, start + following,
                          next_start + following, next_start + ring_index))
    # End caps.  Reversed front winding, normal rear winding.
    faces.append(tuple(reversed(range(ring_size))))
    rear = (len(STATIONS) - 1) * ring_size
    faces.append(tuple(rear + index for index in range(ring_size)))
    return vertices, faces


def nearest_surface_bvh(center_x):
    vertices, faces = guide_mesh(center_x)
    return BVHTree.FromPolygons([Vector(vertex) for vertex in vertices], faces), vertices


def mirror_error(left_points, right_points):
    right_tree = BVHTree.FromPolygons([], []) if False else None
    # Vertex ordering in the vendor's mirrored islands is not guaranteed, so use
    # nearest mirrored-point distance as the symmetry metric.
    mirrored = [Vector((-point.x, point.y, point.z)) for point in right_points]
    maximum = 0.0
    mean = 0.0
    for point in left_points:
        distance = min((point - candidate).length for candidate in mirrored)
        maximum = max(maximum, distance)
        mean += distance
    return {"mean_m": mean / len(left_points), "max_m": maximum}


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    body = bpy.data.objects[BODY_NAME]
    mesh = body.data
    world = body.matrix_world
    inverse = world.inverted()
    source_positions = [vertex.co.copy() for vertex in mesh.vertices]

    boots = []
    for component in connected_components(mesh):
        points = [world @ mesh.vertices[index].co for index in component]
        box = bounds(points)
        if len(component) == 623 and box["min"][2] < .002 and box["max"][2] < .16:
            boots.append((component, box))
    if len(boots) != 2:
        raise RuntimeError("Expected exactly two original boot islands")

    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "method": "original boot topology fitted to a clean authored guide volume",
        "preserved": ["+30% ankle", "all non-boot positions", "topology", "UVs",
                      "vertex groups", "skin weights", "materials", "floor contact"],
        "boots": {},
    }
    side_points = {}
    all_boot_indices = set()
    for component, source_box in boots:
        all_boot_indices.update(component)
        center_x = (source_box["min"][0] + source_box["max"][0]) * .5
        side = "left" if center_x > 0.0 else "right"
        bvh, guide_vertices = nearest_surface_bvh(center_x)
        misses = 0
        for index in component:
            point = world @ mesh.vertices[index].co
            nearest, normal, polygon_index, distance = bvh.find_nearest(point)
            if nearest is None:
                misses += 1
                continue
            mesh.vertices[index].co = inverse @ nearest
        mesh.update()
        result_points = [world @ mesh.vertices[index].co for index in component]
        side_points[side] = result_points
        result_box = bounds(result_points)
        report["boots"][side] = {
            "vertex_count": len(component),
            "source_bounds_m": source_box,
            "result_bounds_m": result_box,
            "guide_bounds_m": bounds([Vector(point) for point in guide_vertices]),
            "projection_misses": misses,
        }

    escaped = [index for index, vertex in enumerate(mesh.vertices)
               if index not in all_boot_indices and vertex.co != source_positions[index]]
    if escaped:
        raise RuntimeError("Boot operation changed non-boot vertices: %s" % escaped[:10])

    # QA after the fit.
    boot_face_areas = []
    for polygon in mesh.polygons:
        if all(index in all_boot_indices for index in polygon.vertices):
            boot_face_areas.append(polygon.area)
            polygon.use_smooth = True
    floor = min(point.z for points in side_points.values() for point in points)
    report["qa"] = {
        "non_boot_changed_vertex_count": len(escaped),
        "topology_counts": {
            "vertices": len(mesh.vertices), "edges": len(mesh.edges),
            "polygons": len(mesh.polygons),
        },
        "minimum_boot_face_area_m2": min(boot_face_areas),
        "near_zero_boot_faces": sum(area < 1e-10 for area in boot_face_areas),
        "floor_z_m": floor,
        "mirror_error": mirror_error(side_points["left"], side_points["right"]),
    }

    body["boot_revision"] = "IntegratedBootV1: clean human-foot envelope on +30% ankles"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    METRICS.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    METRICS.write_text(json.dumps(report, indent=2, sort_keys=True))
    print("PBRGATE_INTEGRATED_BOOT_V1", json.dumps(report, sort_keys=True))


if __name__ == "__main__":
    main()
