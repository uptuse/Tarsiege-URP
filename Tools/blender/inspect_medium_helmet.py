#!/usr/bin/env -S blender --background --python
"""Print compact geometry facts for the canonical Medium helmet."""

import json
import os

import bpy


REPO = "/Users/koshy/Tarsiege-URP"
BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "official-armor",
    "OFFICIAL_Medium.blend")


def world_bounds(obj, vertex_indices=None):
    mesh = obj.data
    indices = vertex_indices if vertex_indices is not None else range(len(mesh.vertices))
    points = [obj.matrix_world @ mesh.vertices[index].co for index in indices]
    return {
        "min": [min(point[axis] for point in points) for axis in range(3)],
        "max": [max(point[axis] for point in points) for axis in range(3)],
        "count": len(points),
    }


bpy.ops.wm.open_mainfile(filepath=BLEND)
bpy.context.view_layer.update()
scene = bpy.context.scene

objects = []
for obj in sorted((item for item in scene.objects if item.type == "MESH"), key=lambda item: item.name):
    entry = {
        "name": obj.name,
        "vertices": len(obj.data.vertices),
        "polygons": len(obj.data.polygons),
        "materials": [slot.material.name if slot.material else None for slot in obj.material_slots],
        "bounds": world_bounds(obj),
    }
    objects.append(entry)

base = bpy.data.objects["MEDIUM_BaseBody"]
mesh = base.data
head_faces = []
material_head_faces = {}
material_head_vertices = {}
for polygon in mesh.polygons:
    points = [base.matrix_world @ mesh.vertices[index].co for index in polygon.vertices]
    center_z = sum(point.z for point in points) / len(points)
    if center_z < 1.48:
        continue
    head_faces.append(polygon.index)
    material = base.material_slots[polygon.material_index].material
    material_name = material.name if material else "<none>"
    material_head_faces.setdefault(material_name, []).append(polygon.index)
    material_head_vertices.setdefault(material_name, set()).update(polygon.vertices)

head_materials = {}
for material_name, faces in material_head_faces.items():
    head_materials[material_name] = {
        "faces": len(faces),
        "bounds": world_bounds(base, sorted(material_head_vertices[material_name])),
        "sample_faces": faces[:24],
    }

props = {
    key: scene[key]
    for key in scene.keys()
    if key.startswith("approved_") or key.startswith("official_")
}

head_bins = []
for low in (1.62, 1.65, 1.68, 1.71, 1.74, 1.77, 1.80):
    points = [
        base.matrix_world @ vertex.co for vertex in mesh.vertices
        if low <= (base.matrix_world @ vertex.co).z < low + 0.03
        and (base.matrix_world @ vertex.co).y <= 0.12
    ]
    head_bins.append({
        "z": [low, low + 0.03],
        "count": len(points),
        "max_abs_x": max((abs(point.x) for point in points), default=None),
        "min_y": min((point.y for point in points), default=None),
        "max_y": max((point.y for point in points), default=None),
    })

candidate_envelopes = {}
for name, predicate in {
    "visor_tight": lambda p: abs(p.x) <= 0.165 and p.y <= -0.105 and 1.645 <= p.z <= 1.688,
    "brow_front": lambda p: abs(p.x) <= 0.190 and p.y <= -0.040 and 1.675 <= p.z <= 1.738,
    "forehead_front": lambda p: abs(p.x) <= 0.190 and p.y <= 0.060 and 1.716 <= p.z <= 1.824,
    "temple_shell": lambda p: 0.090 <= abs(p.x) <= 0.240 and p.y <= 0.150 and 1.630 <= p.z <= 1.800,
}.items():
    indices = [
        vertex.index for vertex in mesh.vertices
        if predicate(base.matrix_world @ vertex.co)
    ]
    candidate_envelopes[name] = {
        "indices": indices,
        "bounds": world_bounds(base, indices),
    }

edge_faces = {}
for polygon in mesh.polygons:
    for index in range(len(polygon.vertices)):
        key = tuple(sorted((polygon.vertices[index], polygon.vertices[(index + 1) % len(polygon.vertices)])))
        edge_faces.setdefault(key, []).append(polygon.index)
head_boundary_edges = []
for edge in mesh.edges:
    linked_faces = edge_faces.get(edge.key, [])
    if len(linked_faces) != 1:
        continue
    points = [base.matrix_world @ mesh.vertices[index].co for index in edge.vertices]
    midpoint = (points[0] + points[1]) * 0.5
    if 0.105 <= abs(midpoint.x) <= 0.260 and midpoint.y <= 0.080 and 1.610 <= midpoint.z <= 1.810:
        head_boundary_edges.append({
            "vertices": list(edge.vertices),
            "points": [list(point) for point in points],
            "face": linked_faces[0],
        })

print("MEDIUM_HELMET_INSPECTION=" + json.dumps({
    "scene_properties": props,
    "head_bins": head_bins,
    "objects": objects,
    "base_head_face_count": len(head_faces),
    "base_head_materials": head_materials,
    "candidate_envelopes": candidate_envelopes,
    "head_boundary_edges": head_boundary_edges,
}, sort_keys=True, default=str))
