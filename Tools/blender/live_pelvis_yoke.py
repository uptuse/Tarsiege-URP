import bpy
import bmesh
from mathutils import Vector


BODY_NAME = "Hunter_LOD0_LiveWork"
YOKE_NAME = "HunterPelvisParity_FittedYoke"
MATERIAL_NAME = "HunterPanel_Mint"
BACKUP_MESH_NAME = "Hunter_LOD0_LiveWork_FullMeshBackup"


def barycentric(point, a, b, c):
    v0 = b - a
    v1 = c - a
    v2 = point - a
    d00 = v0.dot(v0)
    d01 = v0.dot(v1)
    d11 = v1.dot(v1)
    d20 = v2.dot(v0)
    d21 = v2.dot(v1)
    denom = d00 * d11 - d01 * d01
    if abs(denom) < 1.0e-10:
        return (1.0, 0.0, 0.0)
    v = (d11 * d20 - d01 * d21) / denom
    w = (d00 * d21 - d01 * d20) / denom
    return (1.0 - v - w, v, w)


def source_vertex_weights(body):
    result = []
    for vertex in body.data.vertices:
        result.append(
            {
                body.vertex_groups[item.group].name: item.weight
                for item in vertex.groups
                if item.weight > 1.0e-5
            }
        )
    return result


def interpolated_weights(body, evaluated_mesh, polygon_index, point, source_weights):
    polygon = evaluated_mesh.polygons[polygon_index]
    indices = list(polygon.vertices)
    if len(indices) < 3:
        return {"root.x": 1.0}
    indices = indices[:3]
    coords = [evaluated_mesh.vertices[index].co for index in indices]
    factors = barycentric(point, coords[0], coords[1], coords[2])
    combined = {}
    for factor, index in zip(factors, indices):
        for group_name, weight in source_weights[index].items():
            combined[group_name] = combined.get(group_name, 0.0) + max(0.0, factor) * weight
    total = sum(combined.values())
    if total <= 1.0e-6:
        return {"root.x": 1.0}
    return {name: weight / total for name, weight in combined.items() if weight / total > 1.0e-4}


def blend_toward_pelvis(weights, rigidity):
    rigidity = max(0.0, min(1.0, rigidity))
    result = {name: weight * (1.0 - rigidity) for name, weight in weights.items()}
    result["root.x"] = result.get("root.x", 0.0) + rigidity
    total = sum(result.values())
    return {name: weight / total for name, weight in result.items() if weight / total > 1.0e-4}


def ensure_material():
    material = bpy.data.materials.get(MATERIAL_NAME) or bpy.data.materials.new(MATERIAL_NAME)
    material.use_nodes = True
    bsdf = material.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (0.08, 0.58, 0.35, 1.0)
    bsdf.inputs["Metallic"].default_value = 0.38
    bsdf.inputs["Roughness"].default_value = 0.36
    return material


def ensure_detail_material(name, color):
    material = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    material.use_nodes = True
    bsdf = material.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Metallic"].default_value = 0.44
    bsdf.inputs["Roughness"].default_value = 0.28
    return material


def build_reference_belt(
    body,
    evaluated_body,
    evaluated_mesh,
    source_weights,
):
    """Build the reference's quiet belt as a fitted band, not a pouch rig."""
    belt_material = ensure_detail_material("HunterBelt_Graphite", (0.055, 0.075, 0.085))
    edge_material = ensure_detail_material("HunterBelt_Edge", (0.12, 0.20, 0.20))

    belt = build_wrap_band(
        body,
        evaluated_body,
        evaluated_mesh,
        source_weights,
        "HunterPelvisParity_Belt",
        belt_material,
        97.52,
        0.0,
        100.22,
        0.82,
        1.0,
        1.0,
        rows=5,
        half_width=12.6,
    )
    belt.modifiers["Flex layer thickness"].thickness = 0.20
    belt.modifiers["Flex layer edge softening"].width = 0.09

    build_detail_patch(
        body, evaluated_body, evaluated_mesh, source_weights,
        "HunterPelvisParity_Buckle", "FRONT",
        2.55, 2.55, 100.10, 97.60, 1.10, edge_material,
    )
    build_detail_patch(
        body, evaluated_body, evaluated_mesh, source_weights,
        "HunterPelvisParity_BuckleInset", "FRONT",
        2.04, 2.04, 99.76, 97.96, 1.21, belt_material,
    )
    return belt


def build_detail_patch(
    body,
    evaluated_body,
    evaluated_mesh,
    source_weights,
    name,
    side,
    top_half_width,
    bottom_half_width,
    top_z,
    bottom_z,
    clearance,
    material,
):
    old = bpy.data.objects.get(name)
    if old:
        old_mesh = old.data
        bpy.data.objects.remove(old, do_unlink=True)
        if old_mesh.users == 0:
            bpy.data.meshes.remove(old_mesh)

    columns = 16
    rows = 4
    vertices = []
    weights = []
    faces = []
    for row in range(rows + 1):
        vertical = row / rows
        z = bottom_z + (top_z - bottom_z) * vertical
        half_width = bottom_half_width + (top_half_width - bottom_half_width) * vertical
        for column in range(columns + 1):
            u = column / columns * 2.0 - 1.0
            x = u * half_width
            if side == "FRONT":
                origin = (x, -40.0, z)
                direction = (0.0, 1.0, 0.0)
            else:
                origin = (x, 40.0, z)
                direction = (0.0, -1.0, 0.0)
            hit, location, normal, polygon_index = evaluated_body.ray_cast(
                origin, direction, distance=80.0
            )
            if not hit:
                raise RuntimeError(f"Detail patch ray missed: {name}, x={x:.3f}, z={z:.3f}")
            detail_offset = Vector((0.0, -clearance if side == "FRONT" else clearance, 0.0))
            vertices.append(tuple(location + detail_offset))
            sampled_weights = interpolated_weights(
                body, evaluated_mesh, polygon_index, location, source_weights
            )
            height = max(0.0, min(1.0, (z - 94.35) / (97.35 - 94.35)))
            weights.append(blend_toward_pelvis(sampled_weights, 0.68 + 0.32 * (height ** 1.25)))

    stride = columns + 1
    for row in range(rows):
        for column in range(columns):
            a = row * stride + column
            b = a + 1
            c = a + stride + 1
            d = a + stride
            faces.append((a, b, c, d) if side == "FRONT" else (a, d, c, b))

    mesh = bpy.data.meshes.new(f"{name}_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    uv_layer = mesh.uv_layers.new(name="UVMap")
    for polygon in mesh.polygons:
        for loop_index in polygon.loop_indices:
            vertex_index = mesh.loops[loop_index].vertex_index
            row = vertex_index // (columns + 1)
            column = vertex_index % (columns + 1)
            uv_layer.data[loop_index].uv = (column / columns, row / rows)
    patch = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(patch)
    patch.parent = bpy.data.objects.get("root")
    patch.matrix_parent_inverse.identity()
    patch.data.materials.append(material)
    group_names = sorted({group_name for item in weights for group_name in item})
    groups = {group_name: patch.vertex_groups.new(name=group_name) for group_name in group_names}
    for vertex_index, item in enumerate(weights):
        for group_name, weight in item.items():
            groups[group_name].add([vertex_index], weight, "REPLACE")
    armature = patch.modifiers.new("root", "ARMATURE")
    armature.object = bpy.data.objects.get("root")
    solidify = patch.modifiers.new("Inset thickness", "SOLIDIFY")
    solidify.thickness = 0.10
    solidify.offset = 0.0
    bevel = patch.modifiers.new("Inset edge softening", "BEVEL")
    bevel.width = 0.06
    bevel.segments = 2
    for polygon in mesh.polygons:
        polygon.use_smooth = True
    return patch


def build_wrap_band(
    body,
    evaluated_body,
    evaluated_mesh,
    source_weights,
    name,
    material,
    bottom_center,
    bottom_rise,
    top_z,
    clearance,
    bottom_rigidity,
    top_rigidity,
    rows=6,
    staged_rigidity=False,
    half_width=14.4,
):
    old = bpy.data.objects.get(name)
    if old:
        old_mesh = old.data
        bpy.data.objects.remove(old, do_unlink=True)
        if old_mesh.users == 0:
            bpy.data.meshes.remove(old_mesh)

    front_columns = 32
    side_columns = 8
    vertices = []
    weights = []
    faces = []

    def cast(origin, direction, label):
        hit, location, normal, polygon_index = evaluated_body.ray_cast(
            origin, direction, distance=80.0
        )
        if not hit:
            raise RuntimeError(f"Wrap band ray missed: {name}, {label}")
        sampled = interpolated_weights(
            body, evaluated_mesh, polygon_index, location, source_weights
        )
        return location + normal.normalized() * clearance, sampled, location

    perimeter_count = 0
    for row in range(rows):
        vertical = row / (rows - 1)
        loop_points = []
        for column in range(front_columns + 1):
            u = column / front_columns * 2.0 - 1.0
            bottom_z = bottom_center + bottom_rise * (abs(u) ** 1.85)
            z = bottom_z + (top_z - bottom_z) * vertical
            x = u * half_width
            loop_points.append(cast((x, -40.0, z), (0.0, 1.0, 0.0), "front"))

        edge_bottom = bottom_center + bottom_rise
        edge_z = edge_bottom + (top_z - edge_bottom) * vertical
        right_front_y = loop_points[-1][2].y
        right_back = cast((half_width, 40.0, edge_z), (0.0, -1.0, 0.0), "right-back")
        for column in range(1, side_columns):
            amount = column / side_columns
            y = right_front_y + (right_back[2].y - right_front_y) * amount
            loop_points.append(cast((40.0, y, edge_z), (-1.0, 0.0, 0.0), "right"))

        back_points = []
        for column in range(front_columns + 1):
            u = 1.0 - column / front_columns * 2.0
            bottom_z = bottom_center + bottom_rise * (abs(u) ** 1.85)
            z = bottom_z + (top_z - bottom_z) * vertical
            x = u * half_width
            back_points.append(cast((x, 40.0, z), (0.0, -1.0, 0.0), "back"))
        loop_points.extend(back_points)

        left_back_y = back_points[-1][2].y
        left_front_y = loop_points[0][2].y
        for column in range(1, side_columns):
            amount = column / side_columns
            y = left_back_y + (left_front_y - left_back_y) * amount
            loop_points.append(cast((-40.0, y, edge_z), (1.0, 0.0, 0.0), "left"))

        if row == 0:
            perimeter_count = len(loop_points)
        if staged_rigidity:
            if vertical <= 0.45:
                rigidity = 0.02 * (vertical / 0.45)
            elif vertical <= 0.65:
                amount = (vertical - 0.45) / 0.20
                amount = amount * amount * (3.0 - 2.0 * amount)
                rigidity = 0.02 + 0.66 * amount
            else:
                amount = (vertical - 0.65) / 0.35
                rigidity = 0.68 + 0.32 * (amount ** 1.25)
        else:
            rigidity = bottom_rigidity + (top_rigidity - bottom_rigidity) * (vertical ** 1.25)
        for point, sampled, _surface in loop_points:
            vertices.append(tuple(point))
            weights.append(blend_toward_pelvis(sampled, rigidity))

    for row in range(rows - 1):
        for column in range(perimeter_count):
            next_column = (column + 1) % perimeter_count
            faces.append((
                row * perimeter_count + column,
                row * perimeter_count + next_column,
                (row + 1) * perimeter_count + next_column,
                (row + 1) * perimeter_count + column,
            ))

    mesh = bpy.data.meshes.new(f"{name}_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    uv_layer = mesh.uv_layers.new(name="UVMap")
    for polygon in mesh.polygons:
        closing_face = polygon.index % perimeter_count == perimeter_count - 1
        for loop_index in polygon.loop_indices:
            vertex_index = mesh.loops[loop_index].vertex_index
            row = vertex_index // perimeter_count
            column = vertex_index % perimeter_count
            u = column / perimeter_count
            if closing_face and column == 0:
                u = 1.0
            uv_layer.data[loop_index].uv = (u, row / (rows - 1))
    band = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(band)
    band.parent = bpy.data.objects.get("root")
    band.matrix_parent_inverse.identity()
    band.data.materials.append(material)
    group_names = sorted({group_name for item in weights for group_name in item})
    groups = {group_name: band.vertex_groups.new(name=group_name) for group_name in group_names}
    for vertex_index, item in enumerate(weights):
        for group_name, weight in item.items():
            groups[group_name].add([vertex_index], weight, "REPLACE")
    fairing = band.modifiers.new("Surface fairing", "LAPLACIANSMOOTH")
    fairing.iterations = 10
    fairing.lambda_factor = 0.35
    fairing.use_z = False
    fairing.use_volume_preserve = True
    armature = band.modifiers.new("root", "ARMATURE")
    armature.object = bpy.data.objects.get("root")
    solidify = band.modifiers.new("Flex layer thickness", "SOLIDIFY")
    solidify.thickness = 0.16
    solidify.offset = 0.0
    bevel = band.modifiers.new("Flex layer edge softening", "BEVEL")
    bevel.width = 0.08
    bevel.segments = 2
    for polygon in mesh.polygons:
        polygon.use_smooth = True
    return band


def author_flexible_yoke_mask(body):
    attribute = body.data.color_attributes.get("PelvisYokeMask")
    if not attribute:
        return
    for datum in attribute.data:
        datum.color = (0.0, 0.0, 0.0, 1.0)


def author_undersuit_crotch(body):
    """Paint the continuous flex layer that owns the anatomical crotch."""
    attribute = body.data.color_attributes.get("PelvisUndersuitMask")
    if not attribute:
        attribute = body.data.color_attributes.new(
            name="PelvisUndersuitMask", type="FLOAT_COLOR", domain="CORNER"
        )

    def smoothstep(value):
        value = max(0.0, min(1.0, value))
        return value * value * (3.0 - 2.0 * value)

    for loop in body.data.loops:
        point = body.data.vertices[loop.vertex_index].co
        absolute_x = abs(point.x)
        # A shallow inverted arch: broad at the hip creases, descending only
        # where the body already forms the crotch.  The suit remains the body;
        # this is a material tier, never a floating garment shell.
        lower = 84.45 + 0.48 * absolute_x
        above_lower = smoothstep((point.z - lower) / 0.85)
        below_hem = smoothstep((92.35 - point.z) / 0.35)
        inside_hips = smoothstep((15.25 - absolute_x) / 1.15)
        frontness = smoothstep((-point.y - 0.5) / 5.5)
        front_mask = above_lower * below_hem * inside_hips * frontness

        # A narrower rear flex reveal keeps the back construction intentional
        # without drawing an underwear silhouette around the glutes.
        rear_lower = 90.25 + 0.11 * absolute_x
        rear_mask = (
            smoothstep((point.z - rear_lower) / 0.60)
            * smoothstep((92.30 - point.z) / 0.30)
            * inside_hips
            * smoothstep((point.y - 0.5) / 5.5)
        )
        mask = max(front_mask, rear_mask)
        attribute.data[loop.index].color = (mask, mask, mask, 1.0)


def refine_belt_proportions():
    center_z = 98.90
    scale_z = 0.82
    for name in (
        "HunterPelvisParity_Belt",
        "HunterPelvisParity_Buckle",
        "HunterPelvisParity_BuckleInset",
    ):
        obj = bpy.data.objects.get(name)
        if not obj or obj.get("reference_belt_height_v1"):
            continue
        for vertex in obj.data.vertices:
            vertex.co.z = center_z + (vertex.co.z - center_z) * scale_z
        obj.data.update()
        obj["reference_belt_height_v1"] = True


def restore_full_body_mesh(body):
    backup = bpy.data.meshes.get(BACKUP_MESH_NAME)
    if backup is None:
        backup = body.data.copy()
        backup.name = BACKUP_MESH_NAME
    elif body.data.name != BACKUP_MESH_NAME:
        old_mesh = body.data
        body.data = backup.copy()
        if old_mesh.users == 0 and old_mesh.name != BACKUP_MESH_NAME:
            bpy.data.meshes.remove(old_mesh)


def remove_legacy_waist_geometry(body):
    """Remove the baked vendor waist assembly now owned by yoke + belt.

    This edit is deliberately made after all ray-derived parts are fitted, so
    the untouched body remains the construction datum.  Hands/forearms that
    cross the same Z band are excluded by the torso X envelope.
    """
    editable = bmesh.new()
    editable.from_mesh(body.data)
    owned = []
    for face in editable.faces:
        center = face.calc_center_median()
        if abs(center.x) <= 17.0 and 91.82 <= center.z <= 100.34:
            owned.append(face)
    bmesh.ops.delete(editable, geom=owned, context="FACES")
    editable.to_mesh(body.data)
    editable.free()
    body.data.update()
    return len(owned)


def remove_body_faces_owned_by_yoke(body):
    mesh = body.data
    editable = bmesh.new()
    editable.from_mesh(mesh)
    owned_faces = []
    for face in editable.faces:
        center = face.calc_center_median()
        absolute_x = abs(center.x)
        if absolute_x > 13.5 or center.y < -15.0 or center.y > 0.5:
            continue
        u = min(1.0, absolute_x / 14.4)
        bottom_z = 92.05 + 1.15 * (u ** 1.85)
        if bottom_z + 0.45 <= center.z <= 97.40:
            owned_faces.append(face)
    bmesh.ops.delete(editable, geom=owned_faces, context="FACES_ONLY")
    editable.to_mesh(mesh)
    editable.free()
    mesh.update()
    return len(owned_faces)


def build_fitted_yoke():
    body = bpy.data.objects[BODY_NAME]
    restore_full_body_mesh(body)
    dependency_graph = bpy.context.evaluated_depsgraph_get()
    evaluated_body = body.evaluated_get(dependency_graph)
    evaluated_mesh = evaluated_body.data
    source_weights = source_vertex_weights(body)

    old = bpy.data.objects.get(YOKE_NAME)
    if old:
        old_mesh = old.data
        bpy.data.objects.remove(old, do_unlink=True)
        if old_mesh.users == 0:
            bpy.data.meshes.remove(old_mesh)

    front_columns = 32
    side_columns = 8
    rows = 7
    half_width = 14.4
    top_z = 97.35
    vertices = []
    vertex_weights = []
    faces = []

    def cast(origin, direction, label):
        hit, location, normal, polygon_index = evaluated_body.ray_cast(
            origin, direction, distance=80.0
        )
        if not hit:
            raise RuntimeError(f"Fitted yoke ray missed: {label}")
        point = location + normal.normalized() * 0.72
        weights = interpolated_weights(
            body, evaluated_mesh, polygon_index, location, source_weights
        )
        return point, weights, location

    perimeter_count = 0
    for row in range(rows):
        vertical = row / (rows - 1)
        loop_points = []

        # Front: left hip to right hip.
        for column in range(front_columns + 1):
            horizontal = column / front_columns
            u = horizontal * 2.0 - 1.0
            bottom_z = 94.35 + 0.30 * (abs(u) ** 1.85)
            z = bottom_z + (top_z - bottom_z) * vertical
            x = u * half_width
            loop_points.append(
                cast((x, -40.0, z), (0.0, 1.0, 0.0), f"front x={x:.3f}, z={z:.3f}")
            )

        edge_bottom = 94.35 + 0.30
        edge_z = edge_bottom + (top_z - edge_bottom) * vertical
        right_front_y = loop_points[-1][2].y
        right_back = cast(
            (half_width, 40.0, edge_z),
            (0.0, -1.0, 0.0),
            f"right-back z={edge_z:.3f}",
        )

        # Right side: fitted bridge from front to back, endpoints supplied by
        # the front and back spans so the topology remains welded.
        for column in range(1, side_columns):
            amount = column / side_columns
            y = right_front_y + (right_back[2].y - right_front_y) * amount
            loop_points.append(
                cast((40.0, y, edge_z), (-1.0, 0.0, 0.0), f"right y={y:.3f}, z={edge_z:.3f}")
            )

        # Back: right hip to left hip.
        back_points = []
        for column in range(front_columns + 1):
            horizontal = column / front_columns
            u = 1.0 - horizontal * 2.0
            bottom_z = 94.35 + 0.30 * (abs(u) ** 1.85)
            z = bottom_z + (top_z - bottom_z) * vertical
            x = u * half_width
            back_points.append(
                cast((x, 40.0, z), (0.0, -1.0, 0.0), f"back x={x:.3f}, z={z:.3f}")
            )
        loop_points.extend(back_points)

        # Left side: fitted bridge back to front, again without duplicate
        # seam vertices.
        left_back_y = back_points[-1][2].y
        left_front_y = loop_points[0][2].y
        for column in range(1, side_columns):
            amount = column / side_columns
            y = left_back_y + (left_front_y - left_back_y) * amount
            loop_points.append(
                cast((-40.0, y, edge_z), (1.0, 0.0, 0.0), f"left y={y:.3f}, z={edge_z:.3f}")
            )

        if row == 0:
            perimeter_count = len(loop_points)
        elif len(loop_points) != perimeter_count:
            raise RuntimeError("Fitted yoke perimeter changed between rows")
        rigidity = 0.68 + 0.32 * (vertical ** 1.25)
        for point, weights, _surface_point in loop_points:
            vertices.append(tuple(point))
            vertex_weights.append(blend_toward_pelvis(weights, rigidity))

    for row in range(rows - 1):
        for column in range(perimeter_count):
            next_column = (column + 1) % perimeter_count
            a = row * perimeter_count + column
            b = row * perimeter_count + next_column
            c = (row + 1) * perimeter_count + next_column
            d = (row + 1) * perimeter_count + column
            faces.append((a, b, c, d))

    mesh = bpy.data.meshes.new(f"{YOKE_NAME}_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    yoke = bpy.data.objects.new(YOKE_NAME, mesh)
    bpy.context.collection.objects.link(yoke)
    yoke.parent = bpy.data.objects.get("root")
    yoke.matrix_parent_inverse.identity()
    yoke_material = ensure_material()
    yoke.data.materials.append(yoke_material)

    all_group_names = sorted({name for weights in vertex_weights for name in weights})
    groups = {name: yoke.vertex_groups.new(name=name) for name in all_group_names}
    for vertex_index, weights in enumerate(vertex_weights):
        for name, weight in weights.items():
            groups[name].add([vertex_index], weight, "REPLACE")

    fairing = yoke.modifiers.new("Surface fairing", "LAPLACIANSMOOTH")
    fairing.iterations = 6
    fairing.lambda_factor = 0.32
    fairing.use_z = False
    fairing.use_volume_preserve = True
    armature = yoke.modifiers.new("root", "ARMATURE")
    armature.object = bpy.data.objects.get("root")
    solidify = yoke.modifiers.new("Fitted shell thickness", "SOLIDIFY")
    solidify.thickness = 0.18
    solidify.offset = 0.0
    solidify.use_even_offset = True
    bevel = yoke.modifiers.new("Seam-softened edges", "BEVEL")
    bevel.width = 0.10
    bevel.segments = 2

    for polygon in mesh.polygons:
        polygon.use_smooth = True

    old_flex = bpy.data.objects.get("HunterPelvisParity_FlexYoke")
    if old_flex:
        old_flex_mesh = old_flex.data
        bpy.data.objects.remove(old_flex, do_unlink=True)
        if old_flex_mesh.users == 0:
            bpy.data.meshes.remove(old_flex_mesh)

    yoke = build_wrap_band(
        body,
        evaluated_body,
        evaluated_mesh,
        source_weights,
        YOKE_NAME,
        yoke_material,
        91.80,
        0.35,
        97.65,
        0.52,
        0.0,
        1.0,
        rows=11,
        staged_rigidity=True,
    )

    frame_material = ensure_detail_material("HunterPanel_InsetFrame", (0.55, 0.92, 0.76))
    core_material = ensure_detail_material("HunterSeam_InsetCore", (0.035, 0.31, 0.17))
    build_detail_patch(
        body, evaluated_body, evaluated_mesh, source_weights,
        "HunterPelvisParity_FrontInsetFrame", "FRONT",
        8.8, 7.2, 96.35, 94.62, 0.86, frame_material,
    )
    build_detail_patch(
        body, evaluated_body, evaluated_mesh, source_weights,
        "HunterPelvisParity_FrontInsetCore", "FRONT",
        8.32, 6.82, 96.08, 94.88, 0.96, core_material,
    )
    build_detail_patch(
        body, evaluated_body, evaluated_mesh, source_weights,
        "HunterPelvisParity_BackInsetFrame", "BACK",
        7.8, 6.5, 96.30, 94.72, 0.86, frame_material,
    )
    build_detail_patch(
        body, evaluated_body, evaluated_mesh, source_weights,
        "HunterPelvisParity_BackInsetCore", "BACK",
        7.36, 6.16, 96.03, 94.96, 0.96, core_material,
    )

    build_reference_belt(
        body,
        evaluated_body,
        evaluated_mesh,
        source_weights,
    )
    for legacy_belt in bpy.data.objects:
        if legacy_belt.name.startswith("HunterBelt_LOD"):
            legacy_belt.hide_viewport = True
            legacy_belt.hide_render = True
    yoke["removed_legacy_waist_faces"] = 0
    author_undersuit_crotch(body)
    author_flexible_yoke_mask(body)
    yoke["replaced_body_faces"] = 0

    # The inset was authored against the body surface. Seat it on the fitted
    # shell instead of allowing it to disappear behind the new armor tier.
    outline = bpy.data.objects.get("HunterPelvisParity_PanelOutline")
    if outline:
        outline.hide_viewport = True
    if outline and not outline.get("fitted_yoke_offset_applied"):
        for spline in outline.data.splines:
            for point in spline.points:
                point.co.y -= 0.68
        outline["fitted_yoke_offset_applied"] = True
    if outline and not outline.get("fitted_yoke_clearance_v2"):
        for spline in outline.data.splines:
            for point in spline.points:
                point.co.y -= 0.40
        outline["fitted_yoke_clearance_v2"] = True
    if outline and not outline.get("fitted_yoke_clearance_v3"):
        for spline in outline.data.splines:
            for point in spline.points:
                point.co.y -= 0.30
        outline["fitted_yoke_clearance_v3"] = True
    if outline and not outline.get("fitted_yoke_clearance_v4"):
        for spline in outline.data.splines:
            for point in spline.points:
                point.co.y -= 0.80
        outline["fitted_yoke_clearance_v4"] = True
    back_outline = bpy.data.objects.get("HunterPelvisParity_BackOutline")
    if back_outline:
        back_outline.hide_viewport = True
    if back_outline and not back_outline.get("fitted_yoke_offset_applied"):
        for spline in back_outline.data.splines:
            for point in spline.points:
                point.co.y += 0.68
        back_outline["fitted_yoke_offset_applied"] = True
    if back_outline and not back_outline.get("fitted_yoke_clearance_v2"):
        for spline in back_outline.data.splines:
            for point in spline.points:
                point.co.y += 0.40
        back_outline["fitted_yoke_clearance_v2"] = True
    if back_outline and not back_outline.get("fitted_yoke_clearance_v3"):
        for spline in back_outline.data.splines:
            for point in spline.points:
                point.co.y += 0.30
        back_outline["fitted_yoke_clearance_v3"] = True
    if back_outline and not back_outline.get("fitted_yoke_clearance_v4"):
        for spline in back_outline.data.splines:
            for point in spline.points:
                point.co.y += 0.80
        back_outline["fitted_yoke_clearance_v4"] = True
    return yoke


yoke = build_fitted_yoke()
bpy.context.view_layer.objects.active = yoke
yoke.select_set(True)
bpy.ops.wm.save_as_mainfile(filepath=bpy.data.filepath)
print({"built": yoke.name, "vertices": len(yoke.data.vertices), "faces": len(yoke.data.polygons)})
