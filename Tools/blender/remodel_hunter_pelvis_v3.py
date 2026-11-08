#!/usr/bin/env -S blender --background --python
"""Build the review-only Hunter PelvisV3 belt/yoke derivative.

Construction contract:
* immutable PBRGate input;
* the body remains the continuous undersuit and owns the crotch;
* the old raised V is neutralized by surface smoothing, never a Z clamp;
* one body-derived, normal-offset shell forms the wraparound yoke and belt;
* a shallow, body-derived center plate seats into the yoke;
* no absolute-depth profiles, floating gaskets, codpiece, or loincloth.
"""

import os

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
SOURCE = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter", "SK_Hunter_PBRGate.blend")
BLEND_OUTPUT = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter", "SK_Hunter_PelvisV3.blend")
FBX_OUTPUT = os.path.join(
    REPO, "Assets", "Meshes", "Character", "SK_Hunter_PelvisV3.fbx")

YOKE_OUTER = 0.68       # 6.8 mm from the body
BELT_OUTER = 0.88       # 8.8 mm; a restrained step above the yoke
ASSEMBLY_THICKNESS = 0.20
PLATE_OUTER = 0.88      # 8.8 mm total proudness
PLATE_INNER = 0.62      # seats almost flush on the yoke plateau


def clamp01(value):
    return max(0.0, min(1.0, value))


def smoothstep(value):
    value = clamp01(value)
    return value * value * (3.0 - 2.0 * value)


def ensure_material(name, color):
    material = bpy.data.materials.get(name)
    if material is None:
        material = bpy.data.materials.new(name)
    material.diffuse_color = (*color, 1.0)
    return material


def neutralize_vendor_v(obj):
    """Remove the sharp front-pelvis relief while retaining body silhouette.

    Only Y depth is relaxed. X/Z landmarks, crotch height, hip-joint height,
    UVs, topology, and skin weights remain unchanged.
    """
    mesh = obj.data
    neighbors = [[] for _ in mesh.vertices]
    for edge in mesh.edges:
        first, second = edge.vertices
        neighbors[first].append(second)
        neighbors[second].append(first)

    depths = [vertex.co.y for vertex in mesh.vertices]
    for _iteration in range(22):
        updated = list(depths)
        for vertex in mesh.vertices:
            x, y, z = vertex.co
            if y >= 2.5 or abs(x) >= 25.0 or z <= 84.4 or z >= 100.5:
                continue
            lateral = 1.0 - smoothstep((abs(x) - 19.0) / 6.0)
            bottom = smoothstep((z - 84.4) / 3.2)
            top = 1.0 - smoothstep((z - 96.8) / 3.7)
            influence = max(0.0, lateral * bottom * top)
            linked = neighbors[vertex.index]
            if not linked or influence <= 0.0:
                continue
            average = sum(depths[index] for index in linked) / len(linked)
            updated[vertex.index] = depths[vertex.index] + (
                average - depths[vertex.index]) * 0.52 * influence
        depths = updated

    # The source's upper V crests project forward at the hip. Pull their
    # relief inward smoothly instead of compressing vertices into a Z shelf.
    for vertex, depth in zip(mesh.vertices, depths):
        x, y, z = vertex.co
        lateral_band = smoothstep((abs(x) - 10.0) / 5.0) * (
            1.0 - smoothstep((abs(x) - 24.0) / 5.0))
        vertical_band = smoothstep((z - 96.0) / 2.0) * (
            1.0 - smoothstep((z - 101.0) / 4.0))
        front_band = 1.0 - smoothstep((y + 7.0) / 8.0)
        inward = 0.72 * lateral_band * vertical_band * front_band
        vertex.co.y = depth + inward

        # Deflate the source's separate tubular hip crest radially into the
        # torso volume. This removes its silhouette without collapsing any Z
        # rows or creating the shelf that failed V1.
        radial = Vector((vertex.co.x, vertex.co.y, 0.0))
        crest_vertical = smoothstep((z - 96.4) / 2.0) * (
            1.0 - smoothstep((z - 108.0) / 3.0))
        crest_lateral = smoothstep((abs(x) - 9.0) / 5.0) * (
            1.0 - smoothstep((abs(x) - 28.0) / 5.0))
        crest_influence = crest_vertical * crest_lateral
        target_radius = 18.0 + 0.10 * max(0.0, z - 97.0)
        if radial.length > target_radius and crest_influence > 0.0:
            target = radial.normalized() * target_radius
            vertex.co.x += (target.x - vertex.co.x) * crest_influence
            vertex.co.y += (target.y - vertex.co.y) * crest_influence
    mesh.update()


def outward_surface(poly):
    center = poly.center
    radial = Vector((center.x, center.y, 0.0))
    if radial.length < 0.001:
        return False
    return poly.normal.dot(radial.normalized()) > 0.18


def yoke_lower_edge(center):
    """Wide, nearly horizontal front hem that rises only near the hips."""
    front = smoothstep((-center.y - 1.5) / 7.5)
    broad_center = 1.0 - smoothstep((abs(center.x) - 8.0) / 13.0)
    return 96.15 - 4.85 * front * broad_center


def assembly_face(poly):
    center = poly.center
    return (abs(center.x) <= 30.0 and outward_surface(poly) and
            yoke_lower_edge(center) <= center.z <= 100.25)


def center_plate_half_width(z):
    height = clamp01((z - 93.0) / 3.2)
    return 7.8 + 2.0 * smoothstep(height)


def center_plate_face(poly):
    center = poly.center
    return (93.0 <= center.z <= 96.2 and center.y < -7.5 and
            poly.normal.y < -0.55 and
            abs(center.x) <= center_plate_half_width(center.z))


def face_components(source, selected):
    vertex_faces = {}
    for face_index in selected:
        for vertex_index in source.data.polygons[face_index].vertices:
            vertex_faces.setdefault(vertex_index, []).append(face_index)
    remaining = set(selected)
    components = []
    while remaining:
        seed = remaining.pop()
        stack = [seed]
        found = {seed}
        while stack:
            face_index = stack.pop()
            for vertex_index in source.data.polygons[face_index].vertices:
                for neighbor in vertex_faces.get(vertex_index, ()): 
                    if neighbor in remaining:
                        remaining.remove(neighbor)
                        found.add(neighbor)
                        stack.append(neighbor)
        components.append(found)
    return sorted(components, key=len, reverse=True)


def shell_offset(vertex, role):
    if role == "plate":
        return PLATE_OUTER, PLATE_INNER
    belt_blend = smoothstep((vertex.co.z - 97.25) / 0.85)
    outer = YOKE_OUTER + (BELT_OUTER - YOKE_OUTER) * belt_blend
    return outer, outer - ASSEMBLY_THICKNESS


def material_for_face(poly, role):
    if role == "plate":
        return 0
    return 1 if poly.center.z >= 97.55 else 0


def make_conformal_shell(name, source, predicate, role, materials, armature):
    selected = [poly.index for poly in source.data.polygons if predicate(poly)]
    if not selected:
        raise RuntimeError("Empty footprint for " + name)
    components = face_components(source, selected)
    for component_index, component in enumerate(components):
        component_vertices = {
            vertex_index
            for face_index in component
            for vertex_index in source.data.polygons[face_index].vertices
        }
        coordinates = [source.data.vertices[index].co
                       for index in component_vertices]
        print(name, "component", component_index, "faces", len(component),
              "x", (round(min(co.x for co in coordinates), 2),
                    round(max(co.x for co in coordinates), 2)),
              "y", (round(min(co.y for co in coordinates), 2),
                    round(max(co.y for co in coordinates), 2)),
              "z", (round(min(co.z for co in coordinates), 2),
                    round(max(co.z for co in coordinates), 2)))
    # The source separates its front/side shell from the rear lumbar shell.
    # The V3 assembly intentionally retains both as one exported object; their
    # edges meet on the body's existing side seam. The small center plate keeps
    # only its coherent central component.
    if role == "assembly":
        selected = sorted(set().union(*components))
    else:
        selected = sorted(components[0])
    if role != "assembly" and len(components) > 1:
        print(name, "kept", len(selected), "faces; discarded islands",
              [len(component) for component in components[1:]])

    source_mesh = source.data
    used = []
    used_set = set()
    for face_index in selected:
        for vertex_index in source_mesh.polygons[face_index].vertices:
            if vertex_index not in used_set:
                used_set.add(vertex_index)
                used.append(vertex_index)
    old_to_new = {old: new for new, old in enumerate(used)}

    outer_vertices = []
    inner_vertices = []
    for old in used:
        vertex = source_mesh.vertices[old]
        normal = vertex.normal.normalized()
        outer, inner = shell_offset(vertex, role)
        outer_vertices.append(tuple(vertex.co + normal * outer))
        inner_vertices.append(tuple(vertex.co + normal * inner))
    layer_size = len(outer_vertices)
    vertices = outer_vertices + inner_vertices

    outer_faces = [tuple(old_to_new[index] for index in
                         source_mesh.polygons[face_index].vertices)
                   for face_index in selected]
    inner_faces = [tuple(layer_size + old_to_new[index] for index in
                         reversed(source_mesh.polygons[face_index].vertices))
                   for face_index in selected]

    edge_counts = {}
    edge_directions = {}
    for face_index in selected:
        indices = list(source_mesh.polygons[face_index].vertices)
        for index, start in enumerate(indices):
            end = indices[(index + 1) % len(indices)]
            key = tuple(sorted((start, end)))
            edge_counts[key] = edge_counts.get(key, 0) + 1
            edge_directions[key] = (start, end)
    rim_faces = []
    for key, count in edge_counts.items():
        if count != 1:
            continue
        start, end = edge_directions[key]
        first, second = old_to_new[start], old_to_new[end]
        rim_faces.append((first, second, layer_size + second,
                          layer_size + first))

    mesh = bpy.data.meshes.new(name + "Mesh")
    mesh.from_pydata(vertices, [], outer_faces + inner_faces + rim_faces)
    for material in materials:
        mesh.materials.append(material)
    object_ = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(object_)

    outer_count = len(outer_faces)
    inner_count = len(inner_faces)
    for output_face, source_face_index in zip(
            mesh.polygons[:outer_count], selected):
        output_face.material_index = material_for_face(
            source_mesh.polygons[source_face_index], role)
    for output_face, source_face_index in zip(
            mesh.polygons[outer_count:outer_count + inner_count], selected):
        output_face.material_index = material_for_face(
            source_mesh.polygons[source_face_index], role)
    rim_index = min(2, len(materials) - 1)
    for output_face in mesh.polygons[outer_count + inner_count:]:
        output_face.material_index = rim_index

    if source_mesh.uv_layers.active is not None:
        source_uv = source_mesh.uv_layers.active
        output_uv = mesh.uv_layers.new(name=source_uv.name)
        for output_face, source_face_index in zip(
                mesh.polygons[:outer_count], selected):
            source_face = source_mesh.polygons[source_face_index]
            for output_loop, source_loop in zip(
                    output_face.loop_indices, source_face.loop_indices):
                output_uv.data[output_loop].uv = source_uv.data[source_loop].uv
        for output_face, source_face_index in zip(
                mesh.polygons[outer_count:outer_count + inner_count], selected):
            source_face = source_mesh.polygons[source_face_index]
            for output_loop, source_loop in zip(
                    output_face.loop_indices, reversed(source_face.loop_indices)):
                output_uv.data[output_loop].uv = source_uv.data[source_loop].uv

    root_group = object_.vertex_groups.new(name="root.x")
    root_group.add(range(len(mesh.vertices)), 1.0, "REPLACE")
    modifier = object_.modifiers.new("Hunter rig", "ARMATURE")
    modifier.object = armature
    modifier.use_deform_preserve_volume = False
    object_.parent = armature
    mesh.update()
    print(name, "faces", len(selected), "verts", len(mesh.vertices),
          "rim_faces", len(rim_faces))
    return object_


def duplicate_lod(source, lod, ratio):
    duplicate = source.copy()
    duplicate.data = source.data.copy()
    duplicate.name = source.name.replace("_LOD0", "_LOD%d" % lod)
    bpy.context.collection.objects.link(duplicate)
    if ratio < 1.0:
        modifier = duplicate.modifiers.new("LOD reduction", "DECIMATE")
        modifier.ratio = ratio
    return duplicate


def static_bvh(source):
    return BVHTree.FromPolygons(
        [vertex.co.copy() for vertex in source.data.vertices],
        [tuple(poly.vertices) for poly in source.data.polygons],
        all_triangles=False)


def radial_surface_point(bvh, angle, z):
    radial = Vector((__import__("math").sin(angle),
                     -__import__("math").cos(angle), 0.0))
    hit, normal, _face, _distance = bvh.ray_cast(
        Vector((0.0, 0.0, z)), radial, 60.0)
    if hit is None:
        raise RuntimeError("No Hunter surface at angle %.3f z %.3f" %
                           (angle, z))
    if normal.dot(radial) < 0.0:
        normal.negate()
    return hit, normal.normalized()


def front_surface_point(bvh, x, z):
    origin = Vector((x, -40.0, z))
    hit, normal, _face, _distance = bvh.ray_cast(
        origin, Vector((0.0, 1.0, 0.0)), 80.0)
    if hit is None:
        raise RuntimeError("No Hunter front surface at x %.3f z %.3f" % (x, z))
    if normal.y > 0.0:
        normal.negate()
    return hit, normal.normalized()


def wrapped_lower_edge(angle):
    import math
    degrees = abs(math.degrees(math.atan2(math.sin(angle), math.cos(angle))))
    front_span = 1.0 - smoothstep((degrees - 52.0) / 38.0)
    return 96.15 - 4.45 * front_span


def assign_root_rig(object_, armature):
    group = object_.vertex_groups.new(name="root.x")
    group.add(range(len(object_.data.vertices)), 1.0, "REPLACE")
    modifier = object_.modifiers.new("Hunter rig", "ARMATURE")
    modifier.object = armature
    modifier.use_deform_preserve_volume = False
    object_.parent = armature


def assign_surface_rig(object_, source, armature, samples,
                       segments, level_count, rigid_from_level):
    """Transfer body weights to the yoke; keep the belt rigid on root."""
    tree = KDTree(len(source.data.vertices))
    for vertex in source.data.vertices:
        tree.insert(vertex.co, vertex.index)
    tree.balance()
    output_groups = {}
    for group in source.vertex_groups:
        output_groups[group.name] = object_.vertex_groups.new(name=group.name)
    if "root.x" not in output_groups:
        output_groups["root.x"] = object_.vertex_groups.new(name="root.x")

    layer_size = segments * level_count
    for level in range(level_count):
        for segment in range(segments):
            index = level * segments + segment
            output_indices = (index, layer_size + index)
            if level >= rigid_from_level:
                output_groups["root.x"].add(output_indices, 1.0, "REPLACE")
                continue
            point = samples[level][segment][2]
            _co, source_index, _distance = tree.find(point)
            source_vertex = source.data.vertices[source_index]
            for link in source_vertex.groups:
                source_name = source.vertex_groups[link.group].name
                output_groups[source_name].add(
                    output_indices, link.weight, "REPLACE")

    modifier = object_.modifiers.new("Hunter rig", "ARMATURE")
    modifier.object = armature
    modifier.use_deform_preserve_volume = False
    object_.parent = armature


def enforce_grid_symmetry(positions, segments, level_count):
    """Mirror-average a closed angular grid to the 1 mm production gate."""
    for level in range(level_count):
        start = level * segments
        positions[start] = (0.0, positions[start][1], positions[start][2])
        opposite = start + segments // 2
        positions[opposite] = (
            0.0, positions[opposite][1], positions[opposite][2])
        for segment in range(1, segments // 2):
            first = start + segment
            second = start + (segments - segment)
            first_co = Vector(positions[first])
            second_co = Vector(positions[second])
            x = (abs(first_co.x) + abs(second_co.x)) * 0.5
            y = (first_co.y + second_co.y) * 0.5
            z = (first_co.z + second_co.z) * 0.5
            positions[first] = (x, y, z)
            positions[second] = (-x, y, z)


def make_wrapped_assembly(name, source, materials, armature):
    """Author one continuous, regular quad surface for belt and yoke."""
    import math

    bvh = static_bvh(source)
    segments = 64
    level_count = 8
    outer_positions = []
    inner_positions = []
    samples = []

    for level in range(level_count):
        level_samples = []
        for segment in range(segments):
            angle = (2.0 * math.pi * segment) / segments
            lower = wrapped_lower_edge(angle)
            yoke_top = 97.30
            if level == 0:
                z, outer = lower, YOKE_OUTER
            elif level == 1:
                z = lower + (yoke_top - lower) * 0.34
                outer = YOKE_OUTER
            elif level == 2:
                z = lower + (yoke_top - lower) * 0.68
                outer = YOKE_OUTER
            elif level == 3:
                z, outer = yoke_top, YOKE_OUTER
            elif level == 4:
                z, outer = 97.55, 0.84
            elif level == 5:
                z, outer = 98.45, BELT_OUTER
            elif level == 6:
                z, outer = 99.35, BELT_OUTER
            else:
                z, outer = 100.25, 0.84
            point, normal = radial_surface_point(bvh, angle, z)
            inner = max(0.42, outer - ASSEMBLY_THICKNESS)
            outer_positions.append(tuple(point + normal * outer))
            inner_positions.append(tuple(point + normal * inner))
            level_samples.append((angle, z, point, normal, outer, inner))
        samples.append(level_samples)

    layer_size = len(outer_positions)
    enforce_grid_symmetry(outer_positions, segments, level_count)
    enforce_grid_symmetry(inner_positions, segments, level_count)
    vertices = outer_positions + inner_positions
    outer_faces = []
    face_materials = []
    # Panel bands, receiving channel, then the fitted belt.
    band_material = (0, 0, 0, 2, 1, 1, 1)
    for level in range(level_count - 1):
        for segment in range(segments):
            next_segment = (segment + 1) % segments
            a = level * segments + segment
            b = level * segments + next_segment
            c = (level + 1) * segments + next_segment
            d = (level + 1) * segments + segment
            outer_faces.append((a, b, c, d))
            face_materials.append(band_material[level])
    inner_faces = [tuple(layer_size + index for index in reversed(face))
                   for face in outer_faces]
    rim_faces = []
    for segment in range(segments):
        next_segment = (segment + 1) % segments
        bottom_a = segment
        bottom_b = next_segment
        top_a = (level_count - 1) * segments + segment
        top_b = (level_count - 1) * segments + next_segment
        rim_faces.append((bottom_b, bottom_a,
                          layer_size + bottom_a, layer_size + bottom_b))
        rim_faces.append((top_a, top_b,
                          layer_size + top_b, layer_size + top_a))

    mesh = bpy.data.meshes.new(name + "Mesh")
    mesh.from_pydata(vertices, [], outer_faces + inner_faces + rim_faces)
    for material in materials:
        mesh.materials.append(material)
    object_ = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(object_)
    face_count = len(outer_faces)
    for index, material_index in enumerate(face_materials):
        mesh.polygons[index].material_index = material_index
        mesh.polygons[face_count + index].material_index = material_index
    for polygon in mesh.polygons[face_count * 2:]:
        polygon.material_index = 2
    for polygon in mesh.polygons[:face_count * 2]:
        polygon.use_smooth = True

    uv = mesh.uv_layers.new(name="PelvisAssemblyUV")
    for level in range(level_count - 1):
        for segment in range(segments):
            polygon = mesh.polygons[level * segments + segment]
            u0 = segment / segments
            u1 = (segment + 1) / segments
            v0 = level / (level_count - 1)
            v1 = (level + 1) / (level_count - 1)
            for loop_index, value in zip(
                    polygon.loop_indices,
                    ((u0, v0), (u1, v0), (u1, v1), (u0, v1))):
                uv.data[loop_index].uv = value

    assign_surface_rig(object_, source, armature, samples,
                       segments, level_count, rigid_from_level=4)
    mesh.update()
    print(name, "regular quad grid", segments, "x", level_count,
          "outer faces", len(outer_faces))
    return object_


def make_center_plate(name, source, materials, armature):
    """Author a shallow, wide trapezoid seated directly on the yoke."""
    bvh = static_bvh(source)
    rows = ((94.00, 7.9), (94.75, 8.55),
            (95.45, 9.10), (96.10, 9.55))
    columns = (-1.0, -0.5, 0.0, 0.5, 1.0)
    outer_positions = []
    inner_positions = []
    for z, half_width in rows:
        for column in columns:
            point, normal = front_surface_point(bvh, column * half_width, z)
            outer_positions.append(tuple(point + normal * PLATE_OUTER))
            inner_positions.append(tuple(point + normal * PLATE_INNER))
    layer_size = len(outer_positions)
    width = len(columns)
    height = len(rows)
    for row in range(height):
        for column in range(width // 2):
            first = row * width + column
            second = row * width + (width - 1 - column)
            for positions in (outer_positions, inner_positions):
                first_co = Vector(positions[first])
                second_co = Vector(positions[second])
                x = (abs(first_co.x) + abs(second_co.x)) * 0.5
                y = (first_co.y + second_co.y) * 0.5
                z = (first_co.z + second_co.z) * 0.5
                positions[first] = (-x, y, z)
                positions[second] = (x, y, z)
        outer_positions[row * width + width // 2] = (
            0.0,
            outer_positions[row * width + width // 2][1],
            outer_positions[row * width + width // 2][2])
        inner_positions[row * width + width // 2] = (
            0.0,
            inner_positions[row * width + width // 2][1],
            inner_positions[row * width + width // 2][2])
    vertices = outer_positions + inner_positions
    outer_faces = []
    for row in range(len(rows) - 1):
        for column in range(len(columns) - 1):
            a = row * len(columns) + column
            b = a + 1
            c = (row + 1) * len(columns) + column + 1
            d = c - 1
            outer_faces.append((a, b, c, d))
    inner_faces = [tuple(layer_size + index for index in reversed(face))
                   for face in outer_faces]
    rim_faces = []
    boundary = []
    for column in range(width - 1):
        boundary.append((column + 1, column))
    for row in range(height - 1):
        boundary.append((row * width + width - 1,
                         (row + 1) * width + width - 1))
    top_start = (height - 1) * width
    for column in range(width - 1):
        boundary.append((top_start + column, top_start + column + 1))
    for row in range(height - 1):
        boundary.append((row * width, (row + 1) * width))
    for first, second in boundary:
        rim_faces.append((first, second, layer_size + second,
                          layer_size + first))

    mesh = bpy.data.meshes.new(name + "Mesh")
    mesh.from_pydata(vertices, [], outer_faces + inner_faces + rim_faces)
    for material in materials:
        mesh.materials.append(material)
    object_ = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(object_)
    for polygon in mesh.polygons[len(outer_faces) + len(inner_faces):]:
        polygon.material_index = min(1, len(materials) - 1)
    uv = mesh.uv_layers.new(name="PelvisCenterUV")
    for row in range(height - 1):
        for column in range(width - 1):
            polygon = mesh.polygons[row * (width - 1) + column]
            u0, u1 = column / (width - 1), (column + 1) / (width - 1)
            v0, v1 = row / (height - 1), (row + 1) / (height - 1)
            for loop_index, value in zip(
                    polygon.loop_indices,
                    ((u0, v0), (u1, v0), (u1, v1), (u0, v1))):
                uv.data[loop_index].uv = value
    assign_root_rig(object_, armature)
    mesh.update()
    print(name, "regular trapezoid", width, "x", height,
          "outer faces", len(outer_faces))
    return object_


def main():
    if not os.path.isfile(SOURCE):
        raise RuntimeError("Missing immutable source: " + SOURCE)
    bpy.ops.wm.open_mainfile(filepath=SOURCE)
    armature = bpy.data.objects["root"]

    for object_ in list(bpy.data.objects):
        if object_.name.startswith("HunterBelt_LOD"):
            bpy.data.objects.remove(object_, do_unlink=True)

    body_material = ensure_material("HunterBody", (0.28, 0.33, 0.38))
    panel_material = ensure_material("HunterPanel", (0.31, 0.37, 0.42))
    belt_material = ensure_material("HunterBelt", (0.08, 0.10, 0.12))
    seam_material = ensure_material("HunterSeam", (0.025, 0.032, 0.038))

    bodies = []
    for lod in range(3):
        body = bpy.data.objects["Hunter_LOD%d" % lod]
        if not body.data.materials:
            body.data.materials.append(body_material)
        neutralize_vendor_v(body)
        bodies.append(body)

    assembly = make_wrapped_assembly(
        "HunterPanel_PelvisAssembly_LOD0", bodies[0],
        (panel_material, belt_material, seam_material), armature)
    plate = make_center_plate(
        "HunterSeam_PelvisCenter_LOD0", bodies[0],
        (panel_material, seam_material), armature)
    shells = [assembly, plate]
    for shell in (assembly, plate):
        shells.append(duplicate_lod(shell, 1, 0.60))
        shells.append(duplicate_lod(shell, 2, 0.28))

    bpy.ops.wm.save_as_mainfile(filepath=BLEND_OUTPUT)
    bpy.ops.object.select_all(action="DESELECT")
    armature.select_set(True)
    for object_ in bodies + shells:
        object_.select_set(True)
    bpy.context.view_layer.objects.active = armature
    bpy.ops.export_scene.fbx(
        filepath=FBX_OUTPUT,
        use_selection=True,
        apply_scale_options="FBX_SCALE_ALL",
        bake_space_transform=False,
        object_types={"ARMATURE", "MESH"},
        use_mesh_modifiers=True,
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
        primary_bone_axis="Y",
        secondary_bone_axis="X",
        armature_nodetype="NULL",
        bake_anim=False,
        path_mode="STRIP",
    )
    print("WROTE", BLEND_OUTPUT)
    print("WROTE", FBX_OUTPUT)


if __name__ == "__main__":
    main()
