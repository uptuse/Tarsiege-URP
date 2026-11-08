#!/usr/bin/env -S blender --background --python
"""Replace the rejected Hunter kitbash shoes with clean integrated boots.

This pass keeps the approved +30% ankle and the entire upper model.  The two
old 623-vertex shoe islands are removed and replaced inside Hunter_LOD0 by two
mirrored, clean, manifold boots authored around the existing foot bones.  The
lowest ankle flange is seated into each boot rather than left as a floating lip.
"""

from collections import defaultdict
import json
from pathlib import Path

import bmesh
import bpy
from mathutils import Vector


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/ankle-variants/SK_Hunter_PBRGate_AnklePlus30V1.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_PBRGate_AnklePlus30_IntegratedBootV2.blend"
METRICS = REPO / "Artifacts/concepts/light-hunter-rescue/pbrgate-ankle-plus30-integrated-boot-v2/metrics.json"
BODY_NAME = "Hunter_LOD0"
ARMATURE_NAME = "root"

# Front is negative Y.  These longitudinal stations deliberately keep the
# donor-sized 281 mm footprint while creating a lower toe, human forefoot,
# close instep, compact heel, and a 30 mm overlap beneath the +30% ankle.
# Tuple: (Y, full width, top Z, floor Z).
STATIONS = (
    (-0.1346, 0.106, 0.044, 0.012),
    (-0.1260, 0.136, 0.051, 0.004),
    (-0.1080, 0.146, 0.059, 0.000),
    (-0.0800, 0.150, 0.066, 0.000),
    (-0.0420, 0.146, 0.076, 0.000),
    ( 0.0020, 0.138, 0.093, 0.000),
    ( 0.0410, 0.130, 0.122, 0.000),
    ( 0.0710, 0.124, 0.153, 0.000),
    ( 0.0980, 0.122, 0.163, 0.000),
    ( 0.1240, 0.116, 0.153, 0.003),
    ( 0.1420, 0.102, 0.128, 0.008),
    ( 0.1468, 0.078, 0.100, 0.015),
)

# Rounded armored cross-section with a controlled integrated sole lip.  The
# flat crown and side breaks read like the upper armor without stacked parts.
SECTION = (
    (-0.44, 0.00), (-0.51, 0.035), (-0.52, 0.12), (-0.50, 0.20),
    (-0.49, 0.46), (-0.45, 0.74), (-0.32, 0.91), (-0.16, 0.98),
    ( 0.00, 1.00), ( 0.16, 0.98), ( 0.32, 0.91), ( 0.45, 0.74),
    ( 0.49, 0.46), ( 0.50, 0.20), ( 0.52, 0.12), ( 0.51, 0.035),
    ( 0.44, 0.00), ( 0.22, 0.00), ( 0.00, 0.00), (-0.22, 0.00),
)


def clamp01(value):
    return max(0.0, min(1.0, value))


def smoothstep(value):
    value = clamp01(value)
    return value * value * (3.0 - 2.0 * value)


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


def foot_center_x(armature, side, y):
    bone = armature.data.bones["foot." + side]
    head = armature.matrix_world @ bone.head_local
    tail = armature.matrix_world @ bone.tail_local
    denominator = tail.y - head.y
    blend = clamp01((y - head.y) / denominator) if abs(denominator) > 1e-8 else 0.0
    return head.x + (tail.x - head.x) * blend


def weight_map(y, z, side):
    toe = smoothstep((0.015 - y) / 0.125)
    collar = smoothstep((z - 0.102) / 0.055) * smoothstep((y - 0.015) / 0.065)
    toe_weight = 0.72 * toe * (1.0 - collar)
    leg_weight = 0.42 * collar
    foot_weight = max(0.0, 1.0 - toe_weight - leg_weight)
    return {
        "foot." + side: foot_weight,
        "toes_01." + side: toe_weight,
        "leg_twist." + side: leg_weight,
    }


def add_boot(bm, body, armature, inverse, side):
    deform = bm.verts.layers.deform.verify()
    group_indices = {group.name: group.index for group in body.vertex_groups}
    rings = []
    created = []
    for y, width, top, floor in STATIONS:
        center_x = foot_center_x(armature, side, y)
        height = top - floor
        ring = []
        for x_factor, z_factor in SECTION:
            world_point = Vector((center_x + x_factor * width, y,
                                  floor + z_factor * height))
            vertex = bm.verts.new(inverse @ world_point)
            deform_weights = vertex[deform]
            for group_name, weight in weight_map(y, world_point.z, side).items():
                if weight > 1e-6:
                    deform_weights[group_indices[group_name]] = weight
            ring.append(vertex)
            created.append(vertex)
        rings.append(ring)

    faces = []
    ring_size = len(SECTION)
    for station in range(len(rings) - 1):
        for ring_index in range(ring_size):
            following = (ring_index + 1) % ring_size
            face = bm.faces.new((rings[station][ring_index],
                                 rings[station][following],
                                 rings[station + 1][following],
                                 rings[station + 1][ring_index]))
            face.smooth = True
            faces.append(face)

    for ring, reverse in ((rings[0], True), (rings[-1], False)):
        center = sum((vertex.co for vertex in ring), Vector()) / len(ring)
        center_vertex = bm.verts.new(center)
        created.append(center_vertex)
        center_weights = center_vertex[deform]
        world_center = body.matrix_world @ center
        for group_name, weight in weight_map(world_center.y, world_center.z, side).items():
            if weight > 1e-6:
                center_weights[group_indices[group_name]] = weight
        ordered = list(reversed(ring)) if reverse else ring
        for index in range(ring_size):
            following = (index + 1) % ring_size
            face = bm.faces.new((center_vertex, ordered[index], ordered[following]))
            face.smooth = True
            faces.append(face)
    return created, faces


def seat_ankle_flange(bm, body, armature, boot_original_vertices):
    """Collapse only the old lowest flange into the new boot collar envelope."""
    world = body.matrix_world
    inverse = world.inverted()
    changed = []
    for vertex in bm.verts:
        if vertex in boot_original_vertices:
            continue
        point = world @ vertex.co
        if not (0.125 <= point.z <= 0.176) or abs(point.x) > .30:
            continue
        side = "l" if point.x > 0.0 else "r"
        bone = armature.data.bones["foot." + side]
        center = armature.matrix_world @ bone.head_local
        dx = point.x - center.x
        dy = point.y - center.y
        radius_x = 0.064
        radius_y = 0.062
        ellipse = ((dx / radius_x) ** 2 + (dy / radius_y) ** 2) ** .5
        if ellipse <= 1.0:
            continue
        target = point.copy()
        target.x = center.x + dx / ellipse
        target.y = center.y + dy / ellipse
        # Full at the boot overlap, smoothly release before the ankle shaft.
        influence = 1.0 - smoothstep((point.z - .148) / (.176 - .148))
        point = point.lerp(target, influence)
        vertex.co = inverse @ point
        changed.append(vertex)
    return changed


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    body = bpy.data.objects[BODY_NAME]
    armature = bpy.data.objects[ARMATURE_NAME]
    mesh = body.data
    world = body.matrix_world
    inverse = world.inverted()

    old_boot_indices = set()
    old_boot_report = {}
    for component in connected_components(mesh):
        points = [world @ mesh.vertices[index].co for index in component]
        box = bounds(points)
        if len(component) == 623 and box["min"][2] < .002 and box["max"][2] < .16:
            old_boot_indices.update(component)
            side = "left" if sum(point.x for point in points) > 0.0 else "right"
            old_boot_report[side] = {"vertex_count": len(component), "bounds_m": box}
    if len(old_boot_indices) != 1246:
        raise RuntimeError("Expected the two original 623-vertex boot islands")

    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.verts.ensure_lookup_table()
    original_non_boot = {index: bm.verts[index].co.copy()
                         for index in range(len(mesh.vertices))
                         if index not in old_boot_indices}
    old_boot_vertices = {bm.verts[index] for index in old_boot_indices}

    flange_changed = seat_ankle_flange(
        bm, body, armature, old_boot_vertices)
    bmesh.ops.delete(bm, geom=list(old_boot_vertices), context="VERTS")

    created = {}
    for side, report_side in (("l", "left"), ("r", "right")):
        vertices, faces = add_boot(bm, body, armature, inverse, side)
        created[report_side] = {"vertices": vertices, "faces": faces}

    bm.normal_update()
    # Validate untouched non-boot geometry, allowing only the explicitly seated
    # lowest flange to differ.
    flange_set = set(flange_changed)
    unexpected = []
    for index, source_position in original_non_boot.items():
        vertex = next((candidate for candidate in bm.verts
                       if candidate.index == index), None)
        if vertex is not None and vertex not in flange_set and vertex.co != source_position:
            unexpected.append(index)

    report = {
        "source": str(SOURCE), "output": str(OUTPUT),
        "old_boots": old_boot_report,
        "new_boots": {},
        "ankle_flange_vertices_seated": len(flange_changed),
        "unexpected_non_boot_changes": unexpected,
        "preserved": ["selected +30% ankle above the overlap", "upper body",
                      "armature", "materials", "all existing UVs and weights"],
    }
    for side, data in created.items():
        points = [world @ vertex.co for vertex in data["vertices"]]
        manifold_failures = sum(1 for edge in {edge for face in data["faces"] for edge in face.edges}
                                if len(edge.link_faces) != 2)
        report["new_boots"][side] = {
            "vertex_count": len(data["vertices"]),
            "face_count": len(data["faces"]),
            "bounds_m": bounds(points),
            "manifold_edge_failures": manifold_failures,
        }

    bm.to_mesh(mesh)
    bm.free()
    mesh.update()
    for polygon in mesh.polygons:
        polygon.use_smooth = True

    areas = [polygon.area for polygon in mesh.polygons]
    report["qa"] = {
        "topology_counts": {"vertices": len(mesh.vertices), "edges": len(mesh.edges),
                            "polygons": len(mesh.polygons)},
        "zero_area_faces": sum(area < 1e-10 for area in areas),
        "floor_z_m": min((world @ vertex.co).z for vertex in mesh.vertices),
    }
    body["boot_revision"] = "IntegratedBootV2: clean authored boot replacement"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    METRICS.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    METRICS.write_text(json.dumps(report, indent=2, sort_keys=True))
    print("PBRGATE_INTEGRATED_BOOT_V2", json.dumps(report, sort_keys=True))


if __name__ == "__main__":
    main()
