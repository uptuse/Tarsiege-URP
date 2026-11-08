import bpy
import bmesh
import json
import math
import os
from mathutils import Vector
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree


ROOT = "/Users/koshy/Tarsiege-URP"
OUTPUT_BLEND = os.path.join(
    ROOT, "Tools/blender/generated/hunter/SK_Hunter_Light_FamilyFinalV5.blend")
REPORT_PATH = os.path.join(
    ROOT, "Artifacts/reviews/light-family-final-v5/build_report.json")
BODY_NAME = "Hunter_LOD0_BackWaistV1"
RIG_NAME = "root"
COLLECTION_NAME = "FAMILY_FINAL_V5"

# Centimeter-local thickness. The armature/object scale converts these to meters.
SHELL_SPECS = {
    "Shoulder_L": ("CMP_Light_LOD0_Shoulder_L", 0.90),
    "Shoulder_R": ("CMP_Light_LOD0_Shoulder_R", 0.90),
    "Pelvis": ("CMP_Light_LOD0_Pelvis", 0.62),
    "Thigh_L": ("CMP_Light_LOD0_Thigh_L", 0.76),
    "Thigh_R": ("CMP_Light_LOD0_Thigh_R", 0.76),
    "Knee_L": ("CMP_Light_LOD0_Knee_L", 0.68),
    "Knee_R": ("CMP_Light_LOD0_Knee_R", 0.68),
    "Shin_L": ("CMP_Light_LOD0_ShinFront_L", 0.65),
    "Shin_R": ("CMP_Light_LOD0_ShinFront_R", 0.65),
    "UpperArm_L": ("CMP_Light_LOD0_UpperArm_L", 0.55),
    "UpperArm_R": ("CMP_Light_LOD0_UpperArm_R", 0.55),
    "Forearm_L": ("CMP_Light_LOD0_Forearm_L", 0.55),
    "Forearm_R": ("CMP_Light_LOD0_Forearm_R", 0.55),
}


def smoothstep(value):
    value = max(0.0, min(1.0, value))
    return value * value * (3.0 - 2.0 * value)


def current_mix_coordinates(obj):
    keys = obj.data.shape_keys
    if keys is None:
        return [vertex.co.copy() for vertex in obj.data.vertices]
    basis = keys.key_blocks["Basis"]
    coordinates = [point.co.copy() for point in basis.data]
    for key in keys.key_blocks:
        if key == basis or abs(key.value) < 1e-8:
            continue
        for index, point in enumerate(key.data):
            coordinates[index] += (point.co - basis.data[index].co) * key.value
    return coordinates


def group_weight(obj, group_name, vertex_index):
    group = obj.vertex_groups.get(group_name)
    if group is None:
        return 0.0
    try:
        return group.weight(vertex_index)
    except RuntimeError:
        return 0.0


def bone_radial_scaled(coordinate, bone, factor):
    head = bone.head_local
    tail = bone.tail_local
    axis = tail - head
    length_squared = axis.length_squared
    if length_squared < 1e-8:
        return coordinate.copy()
    amount = max(0.0, min(1.0, (coordinate - head).dot(axis) / length_squared))
    center = head + axis * amount
    return center + (coordinate - center) * factor


def add_humanize_shape(body, rig):
    # V4 fixed the collapse but was slightly too straight. Preserve 75% of it.
    lumbar = body.data.shape_keys.key_blocks.get("LowerBackStraighten_V4")
    if lumbar is not None:
        lumbar.value = 0.75

    before = current_mix_coordinates(body)
    basis = body.data.shape_keys.key_blocks["Basis"]
    key = body.data.shape_keys.key_blocks.get("FamilyHumanize_V5")
    if key is None:
        key = body.shape_key_add(name="FamilyHumanize_V5", from_mix=False)

    bones = rig.data.bones
    changed = 0
    for index, source in enumerate(before):
        target = source.copy()

        # Athletic rather than wasp-like: +6% at the obliques, feathered into ribs/pelvis.
        if 98.0 <= source.z <= 128.0:
            if source.z <= 112.0:
                waist_mask = smoothstep((source.z - 98.0) / 14.0)
            else:
                waist_mask = smoothstep((128.0 - source.z) / 16.0)
            target.x += source.x * 0.06 * waist_mask

        # Broaden the neck base into the trapezius without moving the approved helmet.
        neck_influence = max(
            group_weight(body, "c_subneck_1.x", index),
            group_weight(body, "neck.x", index))
        if neck_influence > 0.0 and 142.0 <= source.z <= 154.5:
            low_mask = smoothstep((154.5 - source.z) / 12.5)
            mask = neck_influence * low_mask
            target.x += source.x * 0.11 * mask
            center_y = -2.5
            target.y += (source.y - center_y) * 0.06 * mask

        # Reduce thigh ballooning without changing bone length or hip placement.
        for side in ("l", "r"):
            weight = group_weight(body, f"thigh_stretch.{side}", index)
            if weight > 0.0:
                scaled = bone_radial_scaled(source, bones[f"thigh_stretch.{side}"], 0.91)
                target += (scaled - source) * weight

        # Recover a credible load path through the lower legs and ankle.
        for side in ("l", "r"):
            weight = max(
                group_weight(body, f"leg_stretch.{side}", index),
                group_weight(body, f"leg_twist.{side}", index))
            if weight > 0.0:
                scaled = bone_radial_scaled(source, bones[f"leg_stretch.{side}"], 1.065)
                target += (scaled - source) * weight

        # Integrate the deltoid into the arm and reduce the ball-joint read.
        for side in ("l", "r"):
            weight = group_weight(body, f"arm_stretch.{side}", index)
            if weight > 0.0:
                scaled = bone_radial_scaled(source, bones[f"arm_stretch.{side}"], 1.06)
                target += (scaled - source) * weight

        # Hands were visually dominant. Scale around the hand bone head, preserving fingers.
        for side in ("l", "r"):
            weight = group_weight(body, f"hand.{side}", index)
            if weight > 0.0:
                center = bones[f"hand.{side}"].head_local
                scaled = center + (source - center) * 0.94
                target += (scaled - source) * weight

        # Seat shoulder roots slightly inward/down; shell geometry follows final body coords.
        left = group_weight(body, "shoulder.l", index)
        right = group_weight(body, "shoulder.r", index)
        if left > 0.0:
            target.x -= 0.55 * left
            target.z -= 0.32 * left
        if right > 0.0:
            target.x += 0.55 * right
            target.z -= 0.32 * right

        key.data[index].co = basis.data[index].co + (target - source)
        if (target - source).length > 1e-6:
            changed += 1
    key.value = 1.0
    return changed


def ensure_review_material(name, color, roughness=0.42, metallic=0.08):
    material = bpy.data.materials.get(name)
    if material is None:
        material = bpy.data.materials.new(name)
        material.use_nodes = True
    bsdf = material.node_tree.nodes.get("Principled BSDF")
    for link in list(bsdf.inputs["Base Color"].links):
        material.node_tree.links.remove(link)
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Roughness"].default_value = roughness
    bsdf.inputs["Metallic"].default_value = metallic
    return material


def copy_pruned_weights(source, target):
    for group in list(target.vertex_groups):
        target.vertex_groups.remove(group)
    groups = {group.index: target.vertex_groups.new(name=group.name) for group in source.vertex_groups}
    for vertex in source.data.vertices:
        influences = sorted(
            ((membership.group, membership.weight) for membership in vertex.groups
             if membership.weight > 1e-5), key=lambda item: item[1], reverse=True)[:4]
        total = sum(weight for _, weight in influences)
        if total <= 1e-8:
            continue
        for group_index, weight in influences:
            groups[group_index].add([vertex.index], weight / total, "REPLACE")


def retain_largest_face_component(mesh):
    bm = bmesh.new()
    bm.from_mesh(mesh)
    # Component extraction preserves UV-seam duplicates. They are harmless for skinning,
    # but Solidify treats them as separate boundaries and builds long internal wedges.
    # Weld only exact coincident positions; loop UVs remain face-corner data.
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    remaining = set(bm.faces)
    components = []
    while remaining:
        seed = remaining.pop()
        stack = [seed]
        component = {seed}
        while stack:
            face = stack.pop()
            for edge in face.edges:
                for neighbor in edge.link_faces:
                    if neighbor in remaining:
                        remaining.remove(neighbor)
                        component.add(neighbor)
                        stack.append(neighbor)
        components.append(component)
    if len(components) > 1:
        keep = max(components, key=len)
        bmesh.ops.delete(bm, geom=[face for component in components if component != keep for face in component], context="FACES")
        bmesh.ops.delete(bm, geom=[vertex for vertex in bm.verts if not vertex.link_faces], context="VERTS")
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(mesh)
    bm.free()
    mesh.update()


def shape_shell(label, obj):
    for vertex in obj.data.vertices:
        co = vertex.co
        if label == "Chest":
            # Flatten the paired pectoral swell and restrain the beetle-like back projection.
            if co.y < -9.5 and co.z > 122.0:
                target_y = -13.65 + 0.018 * abs(co.x) + 0.010 * (co.z - 135.0)
                co.y = co.y * 0.45 + target_y * 0.55
            elif co.y > 0.0 and co.z > 124.0:
                co.y *= 0.90
                if abs(co.x) > 7.5:
                    co.x *= 0.94
        elif label == "Pelvis" and co.z > 95.0:
            # Suppress the steep garment-like V while retaining a beltless integrated yoke.
            co.z = 97.4 + (co.z - 97.4) * 0.56


def add_shell_modifiers(obj, thickness, rig, edge_material):
    obj.data.materials.append(edge_material)
    for polygon in obj.data.polygons:
        polygon.material_index = 0
        polygon.use_smooth = True
    solidify = obj.modifiers.new("Family shell wall", "SOLIDIFY")
    solidify.thickness = thickness
    solidify.offset = 1.0
    solidify.use_even_offset = True
    if hasattr(solidify, "use_quality_normals"):
        solidify.use_quality_normals = True
    if hasattr(solidify, "use_merge_vertices"):
        solidify.use_merge_vertices = True
    solidify.material_offset_rim = 1
    bevel = obj.modifiers.new("Family edge softening", "BEVEL")
    bevel.width = 0.14
    bevel.segments = 2
    bevel.limit_method = "ANGLE"
    bevel.angle_limit = math.radians(32.0)
    bevel.harden_normals = True
    armature = obj.modifiers.new("Hunter_Rig", "ARMATURE")
    armature.object = rig
    armature.use_deform_preserve_volume = True


def build_component_shell(label, source_name, thickness, body, rig, basis_tree,
                          final_coords, collection, armor_material, edge_material):
    source = bpy.data.objects[source_name]
    mesh = source.data.copy()
    shell = bpy.data.objects.new("FAMILYFINAL_" + label, mesh)
    collection.objects.link(shell)
    shell.matrix_world = body.matrix_world.copy()
    copy_pruned_weights(source, shell)
    for vertex in mesh.vertices:
        _, body_index, distance = basis_tree.find(vertex.co)
        if distance > 1.5:
            raise RuntimeError(f"Correspondence failure {label}: {distance:.3f} cm")
        vertex.co = final_coords[body_index]
    retain_largest_face_component(mesh)
    shape_shell(label, shell)
    mesh.materials.clear()
    mesh.materials.append(armor_material)
    add_shell_modifiers(shell, thickness, rig, edge_material)
    shell["family_region"] = label
    shell["construction"] = "Body-correspondent footprint; cleaned normals; outward wall"
    return shell


def make_weighted_band(name, rings, segments, body, rig, collection, material,
                       edge_material, thickness, material_edge=True):
    vertices = []
    for z, center_y, radius_x, radius_y in rings:
        for column in range(segments):
            angle = 2.0 * math.pi * column / segments
            vertices.append(Vector((
                radius_x * math.cos(angle),
                center_y + radius_y * math.sin(angle),
                z,
            )))
    faces = []
    for row in range(len(rings) - 1):
        for column in range(segments):
            next_column = (column + 1) % segments
            a = row * segments + column
            b = row * segments + next_column
            c = (row + 1) * segments + next_column
            d = (row + 1) * segments + column
            faces.append((a, b, c, d))
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    obj.matrix_world = body.matrix_world.copy()
    mesh.materials.append(material)

    # Explicit two-bone weighting makes the seal deterministic and free of opposite-side noise.
    lower = obj.vertex_groups.new(name="spine_05.x")
    upper = obj.vertex_groups.new(name="c_subneck_1.x")
    for row in range(len(rings)):
        t = row / (len(rings) - 1)
        indices = list(range(row * segments, (row + 1) * segments))
        lower.add(indices, 1.0 - t, "REPLACE")
        upper.add(indices, t, "REPLACE")

    for polygon in mesh.polygons:
        polygon.use_smooth = True
    solidify = obj.modifiers.new("Fitted inward wall", "SOLIDIFY")
    solidify.thickness = thickness
    solidify.offset = -1.0
    solidify.use_even_offset = True
    if material_edge:
        mesh.materials.append(edge_material)
        solidify.material_offset_rim = 1
    bevel = obj.modifiers.new("Controlled collar edge", "BEVEL")
    bevel.width = 0.10
    bevel.segments = 2
    armature = obj.modifiers.new("Hunter_Rig", "ARMATURE")
    armature.object = rig
    armature.use_deform_preserve_volume = True
    return obj


def make_front_arc_band(name, rings, segments, arc_degrees, body, rig, collection,
                        material, edge_material, thickness):
    vertices = []
    arc = math.radians(arc_degrees)
    for z, center_y, radius_x, radius_y in rings:
        for column in range(segments + 1):
            angle = -arc + 2.0 * arc * column / segments
            vertices.append(Vector((
                radius_x * math.sin(angle),
                center_y - radius_y * math.cos(angle),
                z,
            )))
    columns = segments + 1
    faces = []
    for row in range(len(rings) - 1):
        for column in range(segments):
            a = row * columns + column
            faces.append((a, a + 1, a + 1 + columns, a + columns))
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    obj.matrix_world = body.matrix_world.copy()
    mesh.materials.append(material)
    lower = obj.vertex_groups.new(name="spine_05.x")
    upper = obj.vertex_groups.new(name="c_subneck_1.x")
    for row in range(len(rings)):
        t = row / (len(rings) - 1)
        indices = list(range(row * columns, (row + 1) * columns))
        lower.add(indices, 1.0 - t, "REPLACE")
        upper.add(indices, t, "REPLACE")
    for polygon in mesh.polygons:
        polygon.use_smooth = True
    solidify = obj.modifiers.new("Gorget inward wall", "SOLIDIFY")
    solidify.thickness = thickness
    solidify.offset = -1.0
    solidify.use_even_offset = True
    mesh.materials.append(edge_material)
    solidify.material_offset_rim = 1
    bevel = obj.modifiers.new("Gorget edge softening", "BEVEL")
    bevel.width = 0.10
    bevel.segments = 2
    armature = obj.modifiers.new("Hunter_Rig", "ARMATURE")
    armature.object = rig
    armature.use_deform_preserve_volume = True
    return obj


def make_front_panel(name, rows, body, rig, collection, material, edge_material, thickness,
                     body_tree, body_faces, final_coords):
    # rows: [(z, half_width), ...], bottom to top. Sample five columns per row.
    columns = 5
    vertices = []
    source_indices = []
    for z, half_width in rows:
        for column in range(columns):
            x = -half_width + 2.0 * half_width * column / (columns - 1)
            origin = Vector((x, -30.0, z))
            hit, normal, face_index, distance = body_tree.ray_cast(origin, Vector((0, 1, 0)), 50.0)
            if hit is None:
                raise RuntimeError(f"Front panel ray miss at {name}: {x}, {z}")
            vertices.append(hit + normal * 0.18)
            source_indices.append(min(body_faces[face_index], key=lambda index: (final_coords[index] - hit).length))
    faces = []
    for row in range(len(rows) - 1):
        for column in range(columns - 1):
            a = row * columns + column
            faces.append((a, a + 1, a + 1 + columns, a + columns))
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    obj.matrix_world = body.matrix_world.copy()
    mesh.materials.append(material)
    for group in body.vertex_groups:
        obj.vertex_groups.new(name=group.name)
    for target_index, source_index in enumerate(source_indices):
        influences = sorted(
            ((membership.group, membership.weight) for membership in body.data.vertices[source_index].groups),
            key=lambda item: item[1], reverse=True)[:4]
        total = sum(weight for _, weight in influences)
        for group_index, weight in influences:
            obj.vertex_groups[body.vertex_groups[group_index].name].add(
                [target_index], weight / total, "REPLACE")
    add_shell_modifiers(obj, thickness, rig, edge_material)
    return obj


def make_projected_panel(name, rows, body, rig, collection, material, edge_material,
                         thickness, body_tree, body_faces, final_coords, front=True,
                         columns=4):
    # rows are (z, x_min, x_max). Panels are explicitly sided and never cross centerline.
    vertices = []
    source_indices = []
    ray_origin_y = -30.0 if front else 30.0
    direction = Vector((0, 1, 0)) if front else Vector((0, -1, 0))
    for z, x_min, x_max in rows:
        for column in range(columns):
            x = x_min + (x_max - x_min) * column / (columns - 1)
            origin = Vector((x, ray_origin_y, z))
            hit, normal, face_index, distance = body_tree.ray_cast(origin, direction, 50.0)
            if hit is None:
                raise RuntimeError(f"Projected panel ray miss at {name}: {x}, {z}")
            vertices.append(hit + normal * 0.18)
            source_indices.append(min(
                body_faces[face_index], key=lambda index: (final_coords[index] - hit).length))
    faces = []
    for row in range(len(rows) - 1):
        for column in range(columns - 1):
            a = row * columns + column
            face = (a, a + 1, a + 1 + columns, a + columns)
            faces.append(face if front else tuple(reversed(face)))
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    obj.matrix_world = body.matrix_world.copy()
    mesh.materials.append(material)
    for group in body.vertex_groups:
        obj.vertex_groups.new(name=group.name)
    for target_index, source_index in enumerate(source_indices):
        influences = sorted(
            ((membership.group, membership.weight)
             for membership in body.data.vertices[source_index].groups),
            key=lambda item: item[1], reverse=True)[:4]
        total = sum(weight for _, weight in influences)
        for group_index, weight in influences:
            obj.vertex_groups[body.vertex_groups[group_index].name].add(
                [target_index], weight / total, "REPLACE")
    add_shell_modifiers(obj, thickness, rig, edge_material)
    return obj


body = bpy.data.objects[BODY_NAME]
rig = bpy.data.objects[RIG_NAME]

changed_vertices = add_humanize_shape(body, rig)
final_coords = current_mix_coordinates(body)
reference_body = bpy.data.objects.get("Hunter_LOD0")
if reference_body is None or len(reference_body.data.vertices) != len(final_coords):
    raise RuntimeError("Exact intact Hunter_LOD0 correspondence source is missing")
basis_tree = KDTree(len(reference_body.data.vertices))
for index, point in enumerate(reference_body.data.vertices):
    basis_tree.insert(point.co, index)
basis_tree.balance()

# Preserve all earlier experiments but remove them from the visual/evaluated final set.
for obj in bpy.context.scene.objects:
    if obj.type == "MESH" and obj != body:
        obj.hide_render = True
        obj.hide_set(True)
body.hide_render = False
body.hide_set(False)

old_collection = bpy.data.collections.get(COLLECTION_NAME)
if old_collection is not None:
    bpy.data.collections.remove(old_collection)
collection = bpy.data.collections.new(COLLECTION_NAME)
bpy.context.scene.collection.children.link(collection)

native_material = bpy.data.materials.get("FAMILY_Hunter_Gale_NativePBR")
if native_material is None:
    raise RuntimeError("Native Hunter PBR material missing")
edge_material = ensure_review_material("FAMILY_Hunter_LayerEdge", (0.025, 0.035, 0.038), 0.34, 0.22)
armor_material = native_material
flex_material = ensure_review_material("FAMILY_Hunter_FlexGasket", (0.045, 0.065, 0.070), 0.60, 0.02)
gorget_material = ensure_review_material("FAMILY_Hunter_GorgetArmor", (0.41, 0.58, 0.51), 0.36, 0.10)

shells = []
for label, (source_name, thickness) in SHELL_SPECS.items():
    shells.append(build_component_shell(
        label, source_name, thickness, body, rig, basis_tree, final_coords,
        collection, armor_material, edge_material))

# Clean neck system: a continuous dark gasket covered by a shorter armored lower gorget.
gasket = make_weighted_band(
    "FAMILYFINAL_NeckGasket",
    ((143.4, -3.6, 7.4, 5.4), (147.5, -2.8, 8.4, 5.0),
     (151.0, -1.1, 7.7, 5.5), (154.1, 0.4, 6.5, 5.8)),
    32, body, rig, collection, flex_material, edge_material, 0.28, False)
gorget = make_weighted_band(
    "FAMILYFINAL_Gorget_ARCHIVE_DISABLED",
    ((142.8, -3.7, 8.5, 5.9), (145.0, -3.3, 8.9, 5.6)),
    32, body, rig, collection, gorget_material, edge_material, 0.48, True)
gorget.hide_render = True
gorget.hide_set(True)
gorget = make_front_arc_band(
    "FAMILYFINAL_Gorget",
    ((142.9, -3.7, 8.0, 5.7), (145.0, -3.25, 8.3, 5.35),
     (147.0, -2.65, 7.6, 4.9)),
    20, 105.0, body, rig, collection, gorget_material, edge_material, 0.46)
shells.extend((gasket, gorget))

# Replace the pathological torso components with deliberate conformal plate assemblies.
body_faces = [list(polygon.vertices) for polygon in body.data.polygons]
body_tree = BVHTree.FromPolygons(final_coords, body_faces)

# Paired pectoral plates: planar family grammar, Light-class coverage, 6 mm center channel.
chest_l = make_projected_panel(
    "FAMILYFINAL_Chest_L",
    ((124.2, 0.35, 7.8), (135.4, 0.45, 10.8), (145.2, 1.1, 10.0)),
    body, rig, collection, gorget_material, edge_material, 0.92,
    body_tree, body_faces, final_coords, True, 5)
chest_r = make_projected_panel(
    "FAMILYFINAL_Chest_R",
    ((124.2, -7.8, -0.35), (135.4, -10.8, -0.45), (145.2, -10.0, -1.1)),
    body, rig, collection, gorget_material, edge_material, 0.92,
    body_tree, body_faces, final_coords, True, 5)

# Back assembly removes the single beetle shell: two restrained scapular plates and two
# shorter lumbar plates, all separated by a central flex channel.
back_l = make_projected_panel(
    "FAMILYFINAL_BackScapula_L",
    ((126.0, 0.6, 7.3), (138.0, 0.8, 10.2), (148.0, 1.5, 9.4)),
    body, rig, collection, gorget_material, edge_material, 0.82,
    body_tree, body_faces, final_coords, False, 5)
back_r = make_projected_panel(
    "FAMILYFINAL_BackScapula_R",
    ((126.0, -7.3, -0.6), (138.0, -10.2, -0.8), (148.0, -9.4, -1.5)),
    body, rig, collection, gorget_material, edge_material, 0.82,
    body_tree, body_faces, final_coords, False, 5)
lumbar_l = make_projected_panel(
    "FAMILYFINAL_BackLumbar_L",
    ((103.5, 0.55, 4.4), (113.2, 0.55, 5.8), (122.5, 0.65, 6.4)),
    body, rig, collection, gorget_material, edge_material, 0.56,
    body_tree, body_faces, final_coords, False, 4)
lumbar_r = make_projected_panel(
    "FAMILYFINAL_BackLumbar_R",
    ((103.5, -4.4, -0.55), (113.2, -5.8, -0.55), (122.5, -6.4, -0.65)),
    body, rig, collection, gorget_material, edge_material, 0.56,
    body_tree, body_faces, final_coords, False, 4)

upper_ab = make_front_panel(
    "FAMILYFINAL_AbdomenUpper", ((118.6, 5.1), (123.5, 6.0), (127.6, 6.5)),
    body, rig, collection, gorget_material, edge_material, 0.58,
    body_tree, body_faces, final_coords)
middle_ab = make_front_panel(
    "FAMILYFINAL_AbdomenMiddle", ((110.7, 4.0), (114.3, 4.6), (117.6, 5.0)),
    body, rig, collection, gorget_material, edge_material, 0.54,
    body_tree, body_faces, final_coords)
lower_ab = make_front_panel(
    "FAMILYFINAL_AbdomenLower", ((102.8, 3.2), (106.2, 3.7), (109.4, 4.0)),
    body, rig, collection, gorget_material, edge_material, 0.50,
    body_tree, body_faces, final_coords)
shells.extend((chest_l, chest_r, back_l, back_r, lumbar_l, lumbar_r,
               upper_ab, middle_ab, lower_ab))

for obj in shells:
    obj.hide_render = False
    obj.hide_set(False)

body["family_final_version"] = "V5"
body["family_mix"] = "75 percent Medium/Heavy construction, 25 percent Light silhouette"
body["family_final_shells"] = [obj.name for obj in shells]

os.makedirs(os.path.dirname(REPORT_PATH), exist_ok=True)
report = {
    "source": bpy.data.filepath,
    "output": OUTPUT_BLEND,
    "body_vertices_humanized": changed_vertices,
    "shells": [obj.name for obj in shells],
    "material_slots": {
        "armor": armor_material.name,
        "edge": edge_material.name,
        "flex": flex_material.name,
    },
}
with open(REPORT_PATH, "w", encoding="utf-8") as handle:
    json.dump(report, handle, indent=2)

bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)
result = report
