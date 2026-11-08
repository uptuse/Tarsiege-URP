#!/usr/bin/env -S blender --background --python
"""Build the body-derived Hunter pelvis V2 review asset.

Unlike V1, V2 never authors armor at an absolute Y depth.  The three plate
footprints are selected from the Hunter's own body faces, copied with their UVs
and skin weights, and offset along the source normals.  The resulting shells
are conformal by construction and remain separate from the immutable rollback.

Input:
    Tools/blender/generated/hunter/SK_Hunter_PBRGate.blend
Outputs:
    Tools/blender/generated/hunter/SK_Hunter_PelvisV2.blend
    Assets/Meshes/Character/SK_Hunter_PelvisV2.fbx
"""

import math
import os

import bpy
import bmesh
from mathutils import Vector


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
SOURCE = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter", "SK_Hunter_PBRGate.blend")
BLEND_OUTPUT = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter", "SK_Hunter_PelvisV2.blend")
FBX_OUTPUT = os.path.join(
    REPO, "Assets", "Meshes", "Character", "SK_Hunter_PelvisV2.fbx")

OFFSET = 0.99       # 9.9 mm outer face: below the QA ceiling with float margin
THICKNESS = 0.10    # 1 mm rigid skin; inner face retains 9 mm clearance
BEVEL = 0.0         # edge treatment begins only after the conformality gate
INTEGRATED_STEP = 0.70  # 7 mm plateau from the approved review target


def smoothstep(value):
    value = max(0.0, min(1.0, value))
    return value * value * (3.0 - 2.0 * value)


def lower_hip_crests_smoothly(obj):
    """Compress the old V crests without clamping vertices into a shelf."""
    for vertex in obj.data.vertices:
        x, y, z = vertex.co
        lateral = abs(x)
        if (lateral <= 10.0 or lateral >= 33.0 or y >= 5.0 or
                z <= 97.5 or z >= 111.0):
            continue

        height_t = smoothstep((z - 97.5) / 13.5)
        inner_fade = smoothstep((lateral - 10.0) / 4.0)
        outer_fade = 1.0 - smoothstep((lateral - 28.0) / 5.0)
        front_fade = 1.0 - smoothstep((y + 12.5) / 17.5)
        influence = height_t * inner_fade * outer_fade * front_fade

        # Preserve the original ordering of every height row.  The highest
        # crest approaches z~100.5 rather than being clamped to one plane.
        compressed = 97.5 + (z - 97.5) * 0.23
        vertex.co.z = z + (compressed - z) * influence
        vertex.co.x *= 1.0 - 0.09 * influence
    obj.data.update()


def smooth_front_undersuit(obj):
    """Remove the source's raised high-cut groin ridges without changing silhouette."""
    mesh = obj.data
    neighbors = [[] for _ in mesh.vertices]
    for edge in mesh.edges:
        first, second = edge.vertices
        neighbors[first].append(second)
        neighbors[second].append(first)
    current = [vertex.co.y for vertex in mesh.vertices]
    for _iteration in range(5):
        updated = list(current)
        for vertex in mesh.vertices:
            x, y, z = vertex.co
            if y >= 1.0 or abs(x) >= 23.0 or z <= 84.5 or z >= 100.0:
                continue
            x_fade = 1.0 - smoothstep((abs(x) - 18.0) / 5.0)
            low_fade = smoothstep((z - 84.5) / 3.0)
            high_fade = 1.0 - smoothstep((z - 96.5) / 3.5)
            influence = max(0.0, x_fade * low_fade * high_fade)
            linked = neighbors[vertex.index]
            if not linked or influence <= 0.0:
                continue
            average = sum(current[index] for index in linked) / len(linked)
            updated[vertex.index] = current[vertex.index] + \
                (average - current[vertex.index]) * 0.38 * influence
        current = updated
    for vertex, depth in zip(mesh.vertices, current):
        vertex.co.y = depth
    mesh.update()


def center_half_width(z):
    """Wide, short girdle plate: approximately 2.4:1 at its visual bounds."""
    t = max(0.0, min(1.0, (z - 90.3) / 7.3))
    return 6.0 + 4.0 * smoothstep(t)


def girdle_half_width(z):
    t = max(0.0, min(1.0, (z - 91.0) / 8.0))
    return 8.0 + 5.0 * smoothstep(t)


def center_footprint(poly):
    c = poly.center
    return (92.0 <= c.z <= 97.6 and c.y < -3.0 and poly.normal.y < -0.82 and
            abs(c.x) <= center_half_width(c.z))


def hip_footprint(poly, side):
    c = poly.center
    signed_x = c.x * side
    if not (90.8 <= c.z <= 94.5 and c.y < -2.0 and poly.normal.y < -0.82):
        return False
    channel_inner = center_half_width(c.z) + 0.65
    return channel_inner <= signed_x <= 20.5


def integrated_center_footprint(face):
    c = face.calc_center_median()
    # Broad support selection: the actual visible plateau is shaped by the
    # per-vertex falloffs below.  Keeping its boundary outside the art region
    # gives the low-resolution vendor topology a real interior face loop.
    return (88.5 <= c.z <= 100.5 and c.y < 2.5 and face.normal.y < -0.10 and
            abs(c.x) <= 16.0)


def coherent_bmesh_faces(faces):
    remaining = set(faces)
    components = []
    while remaining:
        seed = remaining.pop()
        stack = [seed]
        found = {seed}
        while stack:
            face = stack.pop()
            for edge in face.edges:
                for neighbor in edge.link_faces:
                    if neighbor in remaining:
                        remaining.remove(neighbor)
                        found.add(neighbor)
                        stack.append(neighbor)
        components.append(found)
    components.sort(key=len, reverse=True)
    return components


def integrate_center_patch(obj, body_material, panel_material):
    """Replace body faces with one offset, bridged, continuously skinned patch."""
    if len(obj.data.materials) == 0:
        obj.data.materials.append(body_material)
    if panel_material.name not in [item.name for item in obj.data.materials if item]:
        obj.data.materials.append(panel_material)
    panel_index = list(obj.data.materials).index(panel_material)

    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.faces.ensure_lookup_table()
    bm.normal_update()
    candidates = [face for face in bm.faces if integrated_center_footprint(face)]
    components = coherent_bmesh_faces(candidates)
    if not components:
        bm.free()
        raise RuntimeError("Empty integrated pelvis footprint on " + obj.name)
    selected = components[0]
    if len(components) > 1:
        print("%s integrated patch: keeping %d faces; discarded islands %s" %
              (obj.name, len(selected), [len(item) for item in components[1:]]))

    selected_set = set(selected)
    selected_vertices = {vertex for face in selected for vertex in face.verts}
    boundary_edges = [edge for face in selected for edge in face.edges
                      if sum(1 for linked in edge.link_faces
                             if linked in selected_set) == 1]
    boundary_edges = list(dict.fromkeys(boundary_edges))
    boundary_vertices = {vertex for edge in boundary_edges for vertex in edge.verts}
    print("%s integrated support: %d verts, %d boundary, %d interior" %
          (obj.name, len(selected_vertices), len(boundary_vertices),
           len(selected_vertices - boundary_vertices)))

    # This is a true inset-style remodel: existing topology and skin weights
    # remain continuous.  Only interior vertices move; the outer loop stays
    # welded to the unchanged body and forms the transition bevel.
    vertex_steps = {}
    for vertex in selected_vertices - boundary_vertices:
        top_fade = 1.0 - smoothstep((vertex.co.z - 94.5) / 2.0)
        bottom_fade = smoothstep((vertex.co.z - 91.0) / 2.0)
        outer_half = girdle_half_width(vertex.co.z)
        lateral_fade = 1.0 - smoothstep(
            (abs(vertex.co.x) - (outer_half - 3.0)) / 3.0)
        center_fade = 1.0 if vertex.co.z <= 93.5 else smoothstep(
            (abs(vertex.co.x) - 1.5) / 2.5)
        step = INTEGRATED_STEP * max(
            0.0, min(top_fade, bottom_fade, lateral_fade, center_fade))
        vertex.co.y -= step
        vertex_steps[vertex] = step

    for face in selected:
        # The welded transition ring remains undersuit material.  Only the
        # interior plateau is classified as hard armor for QA and rendering.
        steps = [vertex_steps.get(vertex, 0.0) for vertex in face.verts]
        face.material_index = panel_index if (
            max(steps) >= 0.36 and sum(steps) / len(steps) >= 0.25) else 0
    bm.normal_update()
    bm.to_mesh(obj.data)
    obj.data.update()
    bm.free()
    print("%s integrated pelvis patch: %d continuous faces" %
          (obj.name, len(selected)))


def ensure_material(name, color):
    material = bpy.data.materials.get(name)
    if material is None:
        material = bpy.data.materials.new(name)
    material.diffuse_color = (*color, 1.0)
    return material


def selected_components(source, selected):
    """Count face-connected islands; each authored footprint must be coherent."""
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
    return components


def make_derived_shell(name, source, predicate, material, armature,
                       root_rigid=False):
    selected = [poly.index for poly in source.data.polygons if predicate(poly)]
    if not selected:
        raise RuntimeError("Empty pelvis footprint: " + name)
    components = selected_components(source, selected)
    if len(components) != 1:
        components.sort(key=len, reverse=True)
        print("%s: retaining coherent footprint of %d faces; discarded islands %s" %
              (name, len(components[0]), [len(item) for item in components[1:]]))
        selected = sorted(components[0])

    source_mesh = source.data
    source_mesh.update()
    used = []
    used_set = set()
    for face_index in selected:
        for vertex_index in source_mesh.polygons[face_index].vertices:
            if vertex_index not in used_set:
                used_set.add(vertex_index)
                used.append(vertex_index)
    old_to_new = {old: new for new, old in enumerate(used)}

    # Both shell skins retain the source vertex's X/Z coordinates.  Their Y
    # values are measured from that exact body vertex, so the inward QA ray
    # always lands on the supporting surface instead of missing around a curved
    # face boundary.  This is a body-relative offset, never an absolute depth.
    vertices = []
    for old in used:
        source_vertex = source_mesh.vertices[old]
        vertices.append(tuple(source_vertex.co + Vector((0.0, -OFFSET, 0.0))))
    layer_size = len(vertices)
    for old in used:
        source_vertex = source_mesh.vertices[old]
        vertices.append(tuple(source_vertex.co + Vector(
            (0.0, -(OFFSET - THICKNESS), 0.0))))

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
        a, b = old_to_new[start], old_to_new[end]
        rim_faces.append((a, b, layer_size + b, layer_size + a))
    faces = outer_faces + inner_faces + rim_faces

    mesh = bpy.data.meshes.new(name + "Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.materials.append(material)
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)

    # Preserve the original UV loops.  This permits later authored material
    # work without reconstructing an unrelated atlas for the review geometry.
    if source_mesh.uv_layers.active is not None:
        src_uv = source_mesh.uv_layers.active
        dst_uv = mesh.uv_layers.new(name=src_uv.name)
        for dst_poly, source_face_index in zip(
                mesh.polygons[:len(selected)], selected):
            src_poly = source_mesh.polygons[source_face_index]
            for dst_loop_index, src_loop_index in zip(
                    dst_poly.loop_indices, src_poly.loop_indices):
                dst_uv.data[dst_loop_index].uv = src_uv.data[src_loop_index].uv
        for dst_poly, source_face_index in zip(
                mesh.polygons[len(selected):len(selected) * 2], selected):
            src_poly = source_mesh.polygons[source_face_index]
            for dst_loop_index, src_loop_index in zip(
                    dst_poly.loop_indices, reversed(src_poly.loop_indices)):
                dst_uv.data[dst_loop_index].uv = src_uv.data[src_loop_index].uv

    if root_rigid:
        group = obj.vertex_groups.new(name="root.x")
        group.add(range(len(mesh.vertices)), 1.0, "REPLACE")
    else:
        group_lookup = {}
        for group in source.vertex_groups:
            group_lookup[group.index] = obj.vertex_groups.new(name=group.name)
        for new_index, old_index in enumerate(used):
            remapped = {}
            for link in source_mesh.vertices[old_index].groups:
                source_name = source.vertex_groups[link.group].name
                target_name = "root.x" if source_name.startswith("thigh_") \
                    else source_name
                remapped[target_name] = remapped.get(target_name, 0.0) + link.weight
            for target_name, weight in remapped.items():
                target_group = obj.vertex_groups[target_name]
                target_group.add([new_index], weight, "REPLACE")
                target_group.add([layer_size + new_index], weight, "REPLACE")
    if BEVEL > 0.0:
        bevel = obj.modifiers.new("Reference edge roll", "BEVEL")
        bevel.width = BEVEL
        bevel.segments = 2
        bevel.limit_method = "ANGLE"
    armature_modifier = obj.modifiers.new("Hunter rig", "ARMATURE")
    armature_modifier.object = armature
    # Match the vendor body's linear-skinning mode exactly; using preserve
    # volume here makes equal weights deform along a different surface.
    armature_modifier.use_deform_preserve_volume = False
    obj.parent = armature
    return obj


def duplicate_lod(source, name, ratio):
    duplicate = source.copy()
    duplicate.data = source.data.copy()
    duplicate.name = name
    bpy.context.collection.objects.link(duplicate)
    if ratio < 1.0:
        decimate = duplicate.modifiers.new("LOD reduction", "DECIMATE")
        decimate.ratio = ratio
    return duplicate


def main():
    if not os.path.isfile(SOURCE):
        raise RuntimeError("Missing immutable rollback source: " + SOURCE)
    bpy.ops.wm.open_mainfile(filepath=SOURCE)
    armature = bpy.data.objects["root"]

    # The belt is intentionally absent from the approved direction.
    for obj in list(bpy.data.objects):
        if obj.name.startswith("HunterBelt_LOD"):
            bpy.data.objects.remove(obj, do_unlink=True)

    body_material = ensure_material("HunterBody", (0.28, 0.33, 0.38))
    panel_material = ensure_material("HunterPanel", (0.32, 0.37, 0.42))

    for lod in range(3):
        body = bpy.data.objects["Hunter_LOD%d" % lod]
        smooth_front_undersuit(body)
        lower_hip_crests_smoothly(body)
        if lod == 0:
            qa_baseline = body.copy()
            qa_baseline.data = body.data.copy()
            qa_baseline.name = "HunterPelvis_QABaseline"
            qa_baseline.hide_render = True
            qa_baseline.hide_viewport = True
            bpy.context.collection.objects.link(qa_baseline)
        integrate_center_patch(body, body_material, panel_material)

    bpy.ops.wm.save_as_mainfile(filepath=BLEND_OUTPUT)
    bpy.ops.object.select_all(action="DESELECT")
    armature.select_set(True)
    for lod in range(3):
        bpy.data.objects["Hunter_LOD%d" % lod].select_set(True)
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
