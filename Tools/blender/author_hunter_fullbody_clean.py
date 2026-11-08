"""Build the clean-outline Hunter full-body construction pass.

Visible armor boundaries are explicitly drawn and mirrored, then projected onto
the approved skinned body.  This replaces topology-driven saw teeth and keeps all
plate interiors conformal.  Torso pieces refill the already-recessed panel bed;
limb pieces retain the existing outer silhouette and recess their covered body.
"""

import bpy
import math
import numpy as np
import os
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree
from mathutils.interpolate import poly_3d_calc
from mathutils.kdtree import KDTree


REPO = "/Users/koshy/Tarsiege-URP"
REVIEW_BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter",
    "SK_Hunter_FullBodyParityReview.blend")
SOURCE_NAME = "Hunter_LOD0_LiveWork"
BODY_NAME = "HunterParity_Undersuit"
PREFIX = "HunterParity_Plate_"
PELVIS_LOCK = (91.5, 100.5)


def smoothstep(lo, hi, value):
    t = max(0.0, min(1.0, (value - lo) / max(hi - lo, 1e-6)))
    return t * t * (3.0 - 2.0 * t)


def make_material(name, color, metallic, roughness):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.diffuse_color = (*color, 1.0)
    mat.metallic = metallic
    mat.roughness = roughness
    mat.use_nodes = True
    node = mat.node_tree.nodes.get("Principled BSDF")
    node.inputs["Base Color"].default_value = (*color, 1.0)
    node.inputs["Metallic"].default_value = metallic
    node.inputs["Roughness"].default_value = roughness
    return mat


def group_weight(obj, vertex, prefixes):
    return min(1.0, sum(
        link.weight for link in vertex.groups
        if obj.vertex_groups[link.group].name.startswith(prefixes)))


def face_weight(obj, polygon, prefixes):
    return sum(group_weight(obj, obj.data.vertices[index], prefixes)
               for index in polygon.vertices) / len(polygon.vertices)


def clear_review_geometry():
    for obj in list(bpy.data.objects):
        if (obj.name == BODY_NAME or obj.name.startswith(PREFIX) or
                obj.name.startswith("HelmetDonorAudit_")):
            bpy.data.objects.remove(obj, do_unlink=True)


def review_body(source, armature, flex, integrated):
    body = source.copy()
    body.data = source.data.copy()
    body.name = BODY_NAME
    body.data.name = BODY_NAME + "_Mesh"
    bpy.context.scene.collection.objects.link(body)
    body.parent = armature
    body.matrix_parent_inverse = Matrix.Identity(4)
    body.location = (0.0, 0.0, 0.0)
    body.rotation_euler = (0.0, 0.0, 0.0)
    body.scale = (1.0, 1.0, 1.0)
    body.hide_viewport = False
    body.hide_render = False
    for modifier in list(body.modifiers):
        if modifier.type == "ARMATURE":
            body.modifiers.remove(modifier)
    modifier = body.modifiers.new("Hunter parity rig", "ARMATURE")
    modifier.object = armature

    # Material separation is a review aid, not a texture decision.  Helmet,
    # shoulder caps, gloves, and boots remain visibly armored; exposed receiving
    # beds and flex channels read dark.
    body.data.materials.clear()
    body.data.materials.append(flex)
    body.data.materials.append(integrated)
    for polygon in body.data.polygons:
        center_z = polygon.center.z
        arm_weight = face_weight(body, polygon, ("arm_stretch", "arm_twist"))
        forearm_weight = face_weight(body, polygon, ("forearm_",))
        thigh_weight = face_weight(body, polygon, ("thigh_",))
        leg_weight = face_weight(body, polygon, ("leg_",))
        limb_armor = 0.0
        if arm_weight > .42 and not 128.0 <= center_z <= 131.0:
            limb_armor = arm_weight
        if forearm_weight > .42 and not 106.0 <= center_z <= 109.5:
            limb_armor = max(limb_armor, forearm_weight)
        if thigh_weight > .42 and center_z >= 61.0:
            limb_armor = max(limb_armor, thigh_weight)
        if (thigh_weight + leg_weight) > .44 and 48.5 <= center_z <= 59.0:
            limb_armor = max(limb_armor, thigh_weight + leg_weight)
        if leg_weight > .42 and 20.0 <= center_z <= 47.0:
            limb_armor = max(limb_armor, leg_weight)
        armored = max(
            face_weight(body, polygon, ("head",)),
            face_weight(body, polygon, ("shoulder",)),
            face_weight(body, polygon, ("hand", "c_index", "c_middle",
                                        "c_pinky", "c_ring", "c_thumb")),
            face_weight(body, polygon, ("foot", "toes_")),
            limb_armor,
        )
        polygon.material_index = 1 if armored > .42 else 0
        polygon.use_smooth = True
    return body


def humanize(body):
    for vertex in body.data.vertices:
        original = vertex.co.copy()
        z = original.z
        torso = group_weight(body, vertex,
                             ("root", "spine_", "c_subneck", "neck"))
        waist = min(smoothstep(100.5, 107.0, z),
                    1.0 - smoothstep(119.0, 124.0, z)) * torso
        vertex.co.x *= 1.0 + .075 * waist
        vertex.co.y *= 1.0 + .045 * waist

        head = group_weight(body, vertex, ("head",))
        if head > .55 and z >= 148.4:
            # Reshape the vendor's long, pointed alien helmet into the compact
            # human cranium shown in the parity target.  This is a regional
            # silhouette sculpt: shorten the facial wedge, round the crown,
            # add restrained occipital volume, and lift the overlong chin.
            center = Vector((0.0, -3.32, 160.33))
            delta = vertex.co - center
            upper = smoothstep(157.0, 166.0, z)
            lower = 1.0 - smoothstep(149.0, 158.0, z)
            # Match the medium/heavy family ratio: a broad cranial shell and
            # supported jaw, not the light source's tall narrow teardrop.
            delta.x *= 1.155 + .035 * upper - .015 * lower
            if delta.y < 0.0:
                # The source face projects far ahead of the neck.  The target
                # visor/mask is a short shell around a believable skull.
                delta.y *= .54 + .12 * upper
            else:
                delta.y *= 1.055 + .025 * upper
            delta.z *= 1.018
            reshaped = center + delta
            reshaped.z += 4.95 * lower
            # Convert the flat octagonal roof into a shallow cranial dome while
            # retaining the original hard-surface topology and center seam.
            if z >= 164.0:
                lateral = min(1.0, abs(reshaped.x) / 9.2)
                dome = (1.0 - lateral ** 1.7) * smoothstep(164.0, 170.0, z)
                reshaped.z += .48 * dome
                # Fill the small longitudinal crown valley between the front
                # dome and rear shell without raising the helmet's top point.
                crown_valley = (
                    min(smoothstep(-2.0, 0.0, reshaped.y),
                        1.0 - smoothstep(4.5, 6.5, reshaped.y)) *
                    (1.0 - smoothstep(0.0, 7.2, abs(reshaped.x))) *
                    min(smoothstep(168.0, 171.0, z),
                        1.0 - smoothstep(173.0, 174.5, z))
                )
                reshaped.z += 1.05 * crown_valley

            vertex.co[:] = reshaped

        leg = group_weight(body, vertex, ("leg_", "foot"))
        ankle = min(smoothstep(12.0, 17.5, z),
                    1.0 - smoothstep(23.0, 29.0, z)) * leg
        if ankle > 0.0 and abs(vertex.co.x) > 5.0:
            side = 1.0 if vertex.co.x > 0.0 else -1.0
            center_x = side * 14.5
            vertex.co.x = center_x + (vertex.co.x - center_x) * (
                1.0 + .12 * ankle)
            vertex.co.y *= 1.0 + .08 * ankle

        # The vendor foot is a 20.8 cm-wide splayed robot hoof.  The reference is
        # a broad but human boot: narrower about its own centre, aligned beneath
        # the shin, and only slightly shorter in profile.
        foot = group_weight(body, vertex, ("foot", "toes_"))
        if foot > .55 and z <= 15.6:
            side = 1.0 if vertex.co.x > 0.0 else -1.0
            source_center_x = side * 16.5
            target_center_x = side * 14.6
            vertex.co.x = target_center_x + (
                vertex.co.x - source_center_x) * .70
            vertex.co.y = -3.0 + (vertex.co.y + 3.0) * .92
            vertex.co.z *= .92

        # Collapse the vendor's blade-like ankle flange into a compact boot
        # collar.  The mixed leg/foot transition owns the disc and long lateral
        # spikes seen in profile; a smooth regional radial contraction keeps
        # the existing topology and skinning but removes that alien silhouette.
        transition = min(1.0, leg + foot)
        collar = min(smoothstep(11.8, 14.0, z),
                     1.0 - smoothstep(16.25, 19.2, z)) * transition
        if collar > 0.0 and abs(vertex.co.x) > 5.0:
            side = 1.0 if vertex.co.x > 0.0 else -1.0
            center_x = side * 14.6
            vertex.co.x = center_x + (vertex.co.x - center_x) * (
                1.0 - .68 * collar)
            vertex.co.y = 2.0 + (vertex.co.y - 2.0) * (
                1.0 - .32 * collar)

        if PELVIS_LOCK[0] <= original.z <= PELVIS_LOCK[1]:
            vertex.co[:] = original
    body.data.update()


def smooth_legacy_helmet_chevron(body):
    """Remove the vendor's former low visor groove from the lower face mask.

    X/Z and the outer silhouette stay fixed.  Only local depth is relaxed, so
    the region becomes one clean faceplate beneath the new high visor instead
    of reading as a second pair of eyes or a mechanical mouth.
    """
    adjacency = {vertex.index: [] for vertex in body.data.vertices}
    for edge in body.data.edges:
        a, b = edge.vertices
        adjacency[a].append(b)
        adjacency[b].append(a)
    strengths = {}
    for vertex in body.data.vertices:
        if group_weight(body, vertex, ("head",)) <= .55:
            continue
        x, y, z = vertex.co
        vertical = min(smoothstep(153.4, 156.0, z),
                       1.0 - smoothstep(164.0, 166.0, z))
        front = smoothstep(7.0, 9.0, -y)
        strength = vertical * front
        if strength > 1e-4:
            strengths[vertex.index] = strength
    for _iteration in range(18):
        previous = [vertex.co.y for vertex in body.data.vertices]
        for index, strength in strengths.items():
            neighbours = adjacency[index]
            if not neighbours:
                continue
            average = sum(previous[other] for other in neighbours) / len(neighbours)
            body.data.vertices[index].co.y = (
                previous[index] * (1.0 - .48 * strength) +
                average * (.48 * strength))
    body.data.update()


def smooth_helmet_crown(body):
    """Relax the source crown crease while preserving width and peak height."""
    adjacency = {vertex.index: [] for vertex in body.data.vertices}
    for edge in body.data.edges:
        a, b = edge.vertices
        adjacency[a].append(b)
        adjacency[b].append(a)
    strengths = {}
    for vertex in body.data.vertices:
        if group_weight(body, vertex, ("head",)) <= .55:
            continue
        strength = smoothstep(167.5, 171.0, vertex.co.z)
        if strength > 1e-4:
            strengths[vertex.index] = strength
    original_peak = max(body.data.vertices[index].co.z for index in strengths)
    crown_set = set(strengths)
    for _iteration in range(10):
        previous = [vertex.co.copy() for vertex in body.data.vertices]
        for index, strength in strengths.items():
            neighbours = [other for other in adjacency[index]
                          if other in crown_set]
            if not neighbours:
                continue
            average_y = sum(previous[other].y for other in neighbours) / len(neighbours)
            average_z = sum(previous[other].z for other in neighbours) / len(neighbours)
            factor = .22 * strength
            vertex = body.data.vertices[index]
            vertex.co.y = previous[index].y * (1.0 - factor) + average_y * factor
            vertex.co.z = previous[index].z * (1.0 - factor) + average_z * factor
    new_peak = max(body.data.vertices[index].co.z for index in strengths)
    peak_restore = original_peak - new_peak
    for index, strength in strengths.items():
        body.data.vertices[index].co.z += peak_restore * strength
    body.data.update()


def sampled_outline(points, samples=5):
    perimeter = []
    for index, start in enumerate(points):
        end = points[(index + 1) % len(points)]
        for sample in range(samples):
            t = sample / samples
            perimeter.append((start[0] * (1.0 - t) + end[0] * t,
                              start[1] * (1.0 - t) + end[1] * t))
    return perimeter


def build_torso_projector(source):
    surface_groups = ("root", "spine_", "c_subneck", "neck", "shoulder",
                      "arm_stretch", "arm_twist", "head")
    vertices = [vertex.co.copy() for vertex in source.data.vertices]
    faces = [tuple(polygon.vertices) for polygon in source.data.polygons
             if face_weight(source, polygon,
                            surface_groups) > .30]
    bvh = BVHTree.FromPolygons(vertices, faces, all_triangles=False)
    trees = {}
    for front in (True, False):
        candidates = [vertex for vertex in source.data.vertices
                      if (vertex.co.y <= 0.0) == front and
                      group_weight(source, vertex,
                                   surface_groups) > .20]
        tree = KDTree(len(candidates))
        for vertex in candidates:
            tree.insert((vertex.co.x, vertex.co.z, 0.0), vertex.index)
        tree.balance()
        trees[front] = tree
    return {"bvh": bvh, "trees": trees, "source": source}


def surface_point(projector, x, z, front):
    bvh = projector["bvh"]
    origin = Vector((x, -100.0 if front else 100.0, z))
    direction = Vector((0.0, 1.0 if front else -1.0, 0.0))
    hit, normal, _face, _distance = bvh.ray_cast(origin, direction, 240.0)
    if hit is not None:
        point = hit
    else:
        # Do not invent a constant-Y card over open air.  If the authored
        # footprint reaches around an oblique torso edge, pull that sample onto
        # the closest real torso surface in full XYZ space.
        _co, vertex_index, _distance = projector["trees"][front].find(
            (x, z, 0.0))
        nearest_vertex = projector["source"].data.vertices[vertex_index]
        point, normal, _face, _distance = bvh.find_nearest(
            Vector((x, nearest_vertex.co.y, z)))
        if point is None:
            raise RuntimeError("Unable to project panel sample onto torso")
    outward = Vector((0.0, -1.0 if front else 1.0, 0.0))
    normal = normal.normalized()
    if normal.dot(outward) < 0.0:
        normal.negate()
    return point, normal


def transfer_weights(source, destination):
    source.data.calc_loop_triangles()
    triangles = [tuple(triangle.vertices)
                 for triangle in source.data.loop_triangles]
    bvh = BVHTree.FromPolygons(
        [vertex.co.copy() for vertex in source.data.vertices], triangles,
        all_triangles=True)
    groups = {group.index: destination.vertex_groups.new(name=group.name)
              for group in source.vertex_groups}
    for vertex in destination.data.vertices:
        point, _normal, triangle_index, _distance = bvh.find_nearest(vertex.co)
        triangle = triangles[triangle_index]
        barycentric = poly_3d_calc(
            [source.data.vertices[index].co for index in triangle], point)
        blended = {}
        for source_index, factor in zip(triangle, barycentric):
            for link in source.data.vertices[source_index].groups:
                blended[link.group] = blended.get(link.group, 0.0) + (
                    link.weight * factor)
        total = sum(blended.values())
        if total <= 1e-8:
            continue
        for group_index, weight in blended.items():
            groups[group_index].add([vertex.index], weight / total, "REPLACE")


def seated_panel(name, outline, projector, body, front, thickness,
                 refill_torso_bed=False):
    # A very small contraction opens a manufactured 1-2 mm channel while keeping
    # adjacent pieces visually interlocked.  It is intentionally not the old 6%
    # shrink that produced hovering cards and dagger-shaped voids.
    raw = sampled_outline(outline, 8)
    center = Vector((sum(point[0] for point in raw) / len(raw),
                     sum(point[1] for point in raw) / len(raw)))
    perimeter = [(center.x + (x - center.x) * .988,
                  center.y + (z - center.y) * .988) for x, z in raw]
    # Five concentric rings sample the curved body throughout the panel, not just
    # at its perimeter and centre.  The earlier two-ring fan could bridge over a
    # calf or thigh convexity and let the body poke through its large quads.
    ring_scales = (1.0, .90, .80, .70, .60, .50, .40, .30, .20, .10)
    rings = [
        [(center.x + (x - center.x) * scale,
          center.y + (z - center.y) * scale) for x, z in perimeter]
        for scale in ring_scales
    ]
    rings.append([(center.x, center.y)])
    outer = []
    outer_limits = []
    inner = []
    parameters = []
    for ring in rings:
        samples = [surface_point(projector, x, z, front)
                   for x, z in ring]
        depths = [sample[0].y for sample in samples]
        if len(depths) > 4:
            smoothed = [sum(depths[(index + offset) % len(depths)]
                            for offset in (-2, -1, 0, 1, 2)) / 5.0
                        for index in range(len(depths))]
        else:
            smoothed = list(depths)
        for (x, z), (surface, normal), smooth_depth in zip(
                ring, samples, smoothed):
            # The hidden skin is deliberately buried 15 mm into the torso.
            # Coplanar contact can reveal a hairline under grazing views or
            # animation; this keyed overlap guarantees there is real material
            # behind every rim with no visible daylight.
            # The helmet mask's receiving bed is recessed after projection, so
            # its hidden flange reaches deeper than the standard torso plates.
            # This preserves positive overlap even around the oblique temples.
            if name == "Helmet_Mask":
                # Keep the hidden key at the same authored X/Z coordinate.
                # Temple normals lean sideways; following them moved the flange
                # out from under its own rim.  A front-axis key intersects the
                # ray-projected helmet surface by construction.
                inner_point = Vector((x, surface.y + 2.80, z))
            else:
                inner_point = surface - normal * 1.50
            if front:
                outer_y = min(smooth_depth - thickness, surface.y - .28)
                limit = surface.y - .28
            else:
                outer_y = max(smooth_depth + thickness, surface.y + .28)
                limit = surface.y + .28
            # The approved visible outline stays in its authored X/Z plane.
            # Only the hidden backing flange follows the full XYZ projection.
            outer.append((x, outer_y, z))
            outer_limits.append(limit)
            inner.append(tuple(inner_point))
            parameters.append((x, z))

    count = len(perimeter)
    circular_rings = len(ring_scales)
    center_index = circular_rings * count
    if name.startswith("Rib_") or name == "Helmet_Mask":
        # Rib shells cover a highly undulating source surface.  A radial fan
        # carries those local bumps into its centre as star-shaped pinches, even
        # with smooth normals.  Fit one continuous quadratic curvature to the
        # sampled outer shell instead.  Only Y changes: the drawn border and the
        # exact fitted inner face are invariant.
        fit_rows = np.array([
            [1.0, x, z, x * x, x * z, z * z]
            for x, z in parameters
        ], dtype=float)
        fit_values = np.array([point[1] for point in outer], dtype=float)
        coefficients, _residuals, _rank, _singular = np.linalg.lstsq(
            fit_rows, fit_values, rcond=None)
        depth_field = list(fit_rows @ coefficients)
        # One uniform envelope shift preserves the continuous face and clears
        # the torso everywhere without pointwise dents.
        if name == "Helmet_Mask":
            # This mask receives a deliberately recessed bed after construction.
            # Keep the fitted surface at the local average, but clamp any one
            # sample that would fall behind the receiving shell.  Unlike a
            # global envelope shift, this does not inflate the whole faceplate.
            depth_field = [
                min(value, limit - .02) if index < 2 * count else value
                for index, (value, limit) in enumerate(
                    zip(depth_field, outer_limits))
            ]
        elif front:
            clearance = max(value - limit for value, limit in
                            zip(depth_field, outer_limits))
            if clearance > 0.0:
                depth_field = [value - clearance - .02
                               for value in depth_field]
        else:
            clearance = max(limit - value for value, limit in
                            zip(depth_field, outer_limits))
            if clearance > 0.0:
                depth_field = [value + clearance + .02
                               for value in depth_field]
        outer = [(x, depth_field[index], z)
                 for index, (x, z) in enumerate(parameters)]
    vertices = outer + inner
    inner_offset = len(outer)
    faces = []
    rim_faces = []
    for ring in range(circular_rings - 1):
        current = ring * count
        following = (ring + 1) * count
        for index in range(count):
            nxt = (index + 1) % count
            faces.append((current + index, current + nxt,
                          following + nxt, following + index))
            faces.append((inner_offset + following + index,
                          inner_offset + following + nxt,
                          inner_offset + current + nxt,
                          inner_offset + current + index))
    final_ring = (circular_rings - 1) * count
    for index in range(count):
        nxt = (index + 1) % count
        faces.append((final_ring + index, final_ring + nxt, center_index))
        faces.append((inner_offset + center_index,
                      inner_offset + final_ring + nxt,
                      inner_offset + final_ring + index))
    for index in range(count):
        nxt = (index + 1) % count
        rim_faces.append(len(faces))
        faces.append((index, inner_offset + index,
                      inner_offset + nxt, nxt))

    mesh = bpy.data.meshes.new(PREFIX + name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(PREFIX + name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.parent = body.parent
    obj.matrix_parent_inverse = Matrix.Identity(4)
    obj.location = (0.0, 0.0, 0.0)
    obj["parity_perimeter_count"] = count
    obj["parity_inner_offset"] = inner_offset
    obj.data.materials.append(bpy.data.materials["ParityClay_Armor"])
    obj.data.materials.append(bpy.data.materials["ParityClay_Seam"])
    for polygon in obj.data.polygons:
        polygon.use_smooth = True
    # The backing flange is armor, not a black strip.  Dark material here reads
    # as daylight under the plate from three-quarter views; the exposed body
    # channel between neighboring plates already provides the intended seam.
    for index in rim_faces:
        obj.data.polygons[index].material_index = 0
    transfer_weights(body, obj)
    uv = obj.data.uv_layers.new(name="UVMap")
    for loop in obj.data.loops:
        vertex = obj.data.vertices[loop.vertex_index].co
        uv.data[loop.index].uv = ((vertex.x + 66.0) / 132.0,
                                  vertex.z / 174.0)
    # The sampled outer skin is intentionally smooth.  Angle-based beveling is
    # forbidden here: it treats the conformal triangulation as panel seams and
    # creates the exact random crystalline facets this pass is meant to remove.
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    rig = obj.modifiers.new("Hunter parity rig", "ARMATURE")
    rig.object = body.parent
    obj.select_set(False)
    return obj


def ankle_collar(name, side, body, segments=48):
    """Author one closed elliptical cuff across the boot/shin interface."""
    center_x = side * 14.9
    center_y = 3.15
    bottom, top = 13.25, 16.55
    vertices = []
    # The bottom keys over the wider boot throat; the top contracts into the
    # narrow shin.  That taper closes the transition instead of reading as a
    # floating cylinder placed around it.
    for z, radius_x, radius_y in (
            (bottom, 2.75, 5.50), (top, 2.25, 4.95),
            (bottom, .40, .80), (top, .40, .80)):
        for index in range(segments):
            angle = math.tau * index / segments
            vertices.append((center_x + radius_x * math.cos(angle),
                             center_y + radius_y * math.sin(angle), z))
    faces = []
    seam_faces = []
    for index in range(segments):
        nxt = (index + 1) % segments
        faces.append((index, nxt, segments + nxt, segments + index))
        seam_faces.append(len(faces))
        faces.append((2 * segments + index, 3 * segments + index,
                      3 * segments + nxt, 2 * segments + nxt))
        seam_faces.append(len(faces))
        faces.append((index, 2 * segments + index,
                      2 * segments + nxt, nxt))
        seam_faces.append(len(faces))
        faces.append((segments + index, segments + nxt,
                      3 * segments + nxt, 3 * segments + index))
    mesh = bpy.data.meshes.new(PREFIX + name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(PREFIX + name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.parent = body.parent
    obj.matrix_parent_inverse = Matrix.Identity(4)
    obj["parity_collar_segments"] = segments
    obj.data.materials.append(bpy.data.materials["ParityClay_Armor"])
    obj.data.materials.append(bpy.data.materials["ParityClay_Seam"])
    for polygon in obj.data.polygons:
        polygon.use_smooth = True
    for index in seam_faces:
        obj.data.polygons[index].material_index = 1
    transfer_weights(body, obj)
    uv = obj.data.uv_layers.new(name="UVMap")
    for loop in obj.data.loops:
        vertex = obj.data.vertices[loop.vertex_index].co
        angle = math.atan2(vertex.y - center_y,
                           (vertex.x - center_x) * side)
        uv.data[loop.index].uv = ((angle / math.tau) % 1.0,
                                  (vertex.z - bottom) / (top - bottom))
    rig = obj.modifiers.new("Hunter parity rig", "ARMATURE")
    rig.object = body.parent
    return obj


def point_inside(point, polygon):
    x, z = point
    inside = False
    previous = polygon[-1]
    for current in polygon:
        x1, z1 = previous
        x2, z2 = current
        if ((z1 > z) != (z2 > z)):
            crossing = (x2 - x1) * (z - z1) / (z2 - z1) + x1
            if x < crossing:
                inside = not inside
        previous = current
    return inside


def recess_limb_beds(body, specifications):
    selected = set()
    for _name, outline, front, thickness, refill in specifications:
        if refill:
            continue
        for vertex in body.data.vertices:
            if PELVIS_LOCK[0] <= vertex.co.z <= PELVIS_LOCK[1]:
                continue
            if (vertex.co.y <= 0.0) != front:
                continue
            if point_inside((vertex.co.x, vertex.co.z), outline):
                selected.add((vertex.index, thickness))
    # A vertex may lie beneath two articulated plates. Use the deeper requested
    # recess once; never accumulate offsets at an overlap.
    depths = {}
    for index, depth in selected:
        depths[index] = max(depths.get(index, 0.0), depth)
    normals = {index: body.data.vertices[index].normal.copy().normalized()
               for index in depths}
    for index, depth in depths.items():
        body.data.vertices[index].co -= normals[index] * depth
    body.data.update()
    return len(depths)


def distance_to_outline(point, outline):
    point = Vector(point)
    minimum = float("inf")
    for index, start in enumerate(outline):
        end = outline[(index + 1) % len(outline)]
        a, b = Vector(start), Vector(end)
        edge = b - a
        factor = max(0.0, min(1.0, (point - a).dot(edge) /
                              max(edge.length_squared, 1e-8)))
        minimum = min(minimum, (point - (a + edge * factor)).length)
    return minimum


def recess_helmet_mask_bed(body, outline, depth=.90):
    """Bury the old face geometry under the keyed lower helmet mask."""
    selected = {}
    for vertex in body.data.vertices:
        if group_weight(body, vertex, ("head",)) <= .55 or vertex.co.y > 0.0:
            continue
        if point_inside((vertex.co.x, vertex.co.z), outline):
            inset = distance_to_outline((vertex.co.x, vertex.co.z), outline)
            selected[vertex.index] = smoothstep(0.0, 1.50, inset)
    normals = {index: body.data.vertices[index].normal.copy().normalized()
               for index in selected}
    for index, factor in selected.items():
        body.data.vertices[index].co -= normals[index] * depth * factor
    body.data.update()
    return len(selected)


def mirror(points):
    return [(-x, z) for x, z in reversed(points)]


def specifications():
    specs = []
    def pair(name, points, front, depth, refill=False):
        specs.append((name + "_L", points, front, depth, refill))
        specs.append((name + "_R", mirror(points), front, depth, refill))

    # A thin conformal mask closes the vendor's former low visor groove.  The
    # high glass band then establishes the true eye line.  Both shells key into
    # the helmet with buried backs; their visible offsets are only millimetres.
    specs.append(("Helmet_Mask", [
        (-6.7, 164.10), (6.7, 164.10), (6.85, 159.0), (6.5, 157.2),
        (5.4, 155.7), (3.6, 154.9), (1.6, 154.55), (0.0, 154.45),
        (-1.6, 154.55), (-3.6, 154.9), (-5.4, 155.7), (-6.5, 157.2),
        (-6.85, 159.0),
    ], True, .30, True))
    pair("Helmet_Visor_Lens", [
        (.28, 166.20), (4.8, 166.62), (8.15, 166.35), (8.25, 165.65),
        (7.85, 163.92), (5.10, 163.65), (3.0, 163.86), (.38, 164.10),
    ], True, .42, True)
    specs.append(("Collar", [(-11, 147), (11, 147), (13, 143),
                              (8, 140), (-8, 140), (-13, 143)],
                  True, .54, True))
    pair("Chest", [(3, 141), (9, 146), (22, 144), (25, 137),
                   (20, 132), (8, 133), (3, 137)], True, .74, True)
    specs.append(("Chest_Core", [(-5, 138), (0, 142.5), (5, 138),
                                  (5.5, 129), (0, 125), (-5.5, 129)],
                  True, .68, True))
    pair("Rib", [(6, 130), (15, 130), (14.2, 126), (10.5, 121.5),
                 (7, 122.5), (4, 125)], True, .50, True)
    specs.append(("Abdomen_Upper", [(-6.5, 121), (6.5, 121), (7, 116.5),
                                     (0, 113.5), (-7, 116.5)],
                  True, .58, True))
    specs.append(("Abdomen_Lower", [(-5.3, 112.5), (5.3, 112.5),
                                     (5, 107.2), (0, 105), (-5, 107.2)],
                  True, .54, True))
    pair("Scapula", [(5, 145), (14, 147), (20, 142), (19.5, 136),
                     (14, 131), (6, 134)], False, .70, True)
    for index, (bottom, top, half) in enumerate([
            (137.5, 145, 4.5), (129.5, 137, 4.2), (121.5, 129, 3.9),
            (113.5, 121, 3.6), (105.5, 113, 3.3)]):
        specs.append(("Spine_%02d" % index,
                      [(-half, top), (half, top), (half + .4, bottom + 1),
                       (0, bottom), (-half - .4, bottom + 1)],
                      False, .72, True))

    return specs


def main():
    source = bpy.data.objects.get(SOURCE_NAME)
    armature = bpy.data.objects.get("root")
    if source is None or armature is None:
        raise RuntimeError("Approved Hunter pelvis review is not loaded")
    clear_review_geometry()
    flex = make_material("ParityClay_Undersuit", (.055, .07, .085), .05, .74)
    armor = make_material("ParityClay_Armor", (.23, .31, .32), .14, .52)
    make_material("ParityClay_Seam", (.018, .025, .032), .03, .82)
    visor = make_material("ParityClay_Visor", (.008, .035, .045), .48, .16)
    body = review_body(source, armature, flex, armor)
    humanize(body)
    smooth_helmet_crown(body)
    smooth_legacy_helmet_chevron(body)
    specs = specifications()
    projector = build_torso_projector(body)
    panels = [seated_panel(name, outline, projector, body, front, depth, refill)
              for name, outline, front, depth, refill in specs]
    for panel in panels:
        if panel.name.startswith(PREFIX + "Helmet_Visor"):
            panel.data.materials.clear()
            panel.data.materials.append(visor)
    helmet_mask_outline = next(outline for name, outline, _front, _depth, _refill
                               in specs if name == "Helmet_Mask")
    helmet_recessed = recess_helmet_mask_bed(body, helmet_mask_outline)
    recessed = 0

    source.hide_viewport = True
    source.hide_render = True
    for name in ("HunterParity_TorsoPanels", "HunterParity_ShoulderPanels"):
        donor = bpy.data.objects.get(name)
        if donor is not None:
            donor.hide_viewport = True
            donor.hide_render = True
    bpy.ops.wm.save_as_mainfile(filepath=REVIEW_BLEND)
    return {"review_blend": REVIEW_BLEND,
            "panels": [panel.name for panel in panels],
            "recessed_vertices": recessed,
            "helmet_recessed_vertices": helmet_recessed,
            "pelvis_lock": PELVIS_LOCK}


if __name__ == "__main__":
    print(main())
