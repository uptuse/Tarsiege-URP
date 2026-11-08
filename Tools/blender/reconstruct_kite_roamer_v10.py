#!/usr/bin/env -S blender --background --python
"""Reconstruct the Kite/Roamer pelvis from V9 into a reviewable V10.

The edits are deliberately semantic rather than random or noise-driven:
- restore a human pelvis depth band from the over-compressed V9 baseline;
- author a medial glute division;
- replace the shorts-like rear hem with one smooth concave fold;
- fill the front waist undercut and level the direct-fit rim;
- add five conformal, skinned construction seams to articulate the rear shell.

The input blend is never saved. V10 is written as a new derivative.
"""

from pathlib import Path
import collections
import heapq
import json
import math
import statistics

import bpy
from mathutils import Euler, Vector
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree


REPO = Path("/Users/koshy/Tarsiege-URP")
OUT_BLEND = REPO / "Tools/blender/generated/hunter/SK_Kite_Roamer80_ReconstructedV10.blend"
OUT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/roamer80-reconstructed-v10"

DONOR_NAME = "Kite_Roamer_Donor_PelvisAndLegs"
BODY_NAME = "HunterOriginalHead_Body"
ARMATURE_NAME = "root"
V9_DEPTH_FACTOR = 0.76
TARGET_DEPTH_FACTOR = 0.96
DEPTH_RECOVERY = TARGET_DEPTH_FACTOR / V9_DEPTH_FACTOR
TAPER_START_Z = 0.74
FULL_START_Z = 0.88
DEPTH_END_Z = 1.025
SEAM_BLEND_RADIUS = 0.085
SEAM_OFFSET = 0.0015


def clamp01(value):
    return max(0.0, min(1.0, value))


def smoothstep01(value):
    value = clamp01(value)
    return value * value * (3.0 - 2.0 * value)


def window(value, start, full_start, full_end, end):
    if value <= start or value >= end:
        return 0.0
    rise = smoothstep01((value - start) / max(full_start - start, 1e-8))
    fall = 1.0 - smoothstep01((value - full_end) / max(end - full_end, 1e-8))
    return min(rise, fall)


def percentile(values, fraction):
    ordered = sorted(values)
    position = (len(ordered) - 1) * fraction
    low = int(position)
    high = min(low + 1, len(ordered) - 1)
    blend = position - low
    return ordered[low] * (1.0 - blend) + ordered[high] * blend


def world_points(obj):
    return [obj.matrix_world @ vertex.co for vertex in obj.data.vertices]


def centerline_function(obj):
    points = world_points(obj)
    anchors = []
    for index in range(40):
        z = TAPER_START_Z + index * .01
        ys = [point.y for point in points if abs(point.z - z) <= .014]
        if len(ys) >= 6:
            anchors.append((z, (percentile(ys, .02) + percentile(ys, .98)) * .5))

    def centerline(z):
        if z <= anchors[0][0]:
            return anchors[0][1]
        if z >= anchors[-1][0]:
            return anchors[-1][1]
        for (za, ya), (zb, yb) in zip(anchors, anchors[1:]):
            if za <= z <= zb:
                t = (z - za) / max(zb - za, 1e-8)
                return ya * (1.0 - t) + yb * t
        return anchors[-1][1]

    return centerline


def boundary_data(obj):
    edge_faces = collections.Counter()
    adjacency = collections.defaultdict(list)
    for edge in obj.data.edges:
        a, b = edge.vertices
        pa = obj.matrix_world @ obj.data.vertices[a].co
        pb = obj.matrix_world @ obj.data.vertices[b].co
        length = (pa - pb).length
        adjacency[a].append((b, length))
        adjacency[b].append((a, length))
    for polygon in obj.data.polygons:
        for edge in polygon.edge_keys:
            edge_faces[tuple(sorted(edge))] += 1
    edges = [edge for edge, count in edge_faces.items() if count == 1]
    ids = sorted({index for edge in edges for index in edge})
    return ids, adjacency


def evaluated_bvh(obj):
    depsgraph = bpy.context.evaluated_depsgraph_get()
    evaluated = obj.evaluated_get(depsgraph)
    mesh = evaluated.to_mesh()
    vertices = [obj.matrix_world @ vertex.co for vertex in mesh.vertices]
    faces = [tuple(polygon.vertices) for polygon in mesh.polygons]
    return evaluated, BVHTree.FromPolygons(vertices, faces, all_triangles=False)


def static_bvh(obj):
    vertices = [obj.matrix_world @ vertex.co for vertex in obj.data.vertices]
    faces = [tuple(polygon.vertices) for polygon in obj.data.polygons]
    return BVHTree.FromPolygons(vertices, faces, all_triangles=False)


def level_and_refit_boundary(donor, body):
    ids, adjacency = boundary_data(donor)
    if len(ids) != 46:
        raise RuntimeError("Expected 46 donor boundary vertices, got %d" % len(ids))

    distances = [math.inf] * len(donor.data.vertices)
    queue = []
    for index in ids:
        distances[index] = 0.0
        heapq.heappush(queue, (0.0, index))
    while queue:
        distance, index = heapq.heappop(queue)
        if distance != distances[index] or distance > SEAM_BLEND_RADIUS:
            continue
        for neighbor, length in adjacency[index]:
            candidate = distance + length
            if candidate < distances[neighbor]:
                distances[neighbor] = candidate
                heapq.heappush(queue, (candidate, neighbor))

    evaluated, body_bvh = evaluated_bvh(body)
    old_world = {}
    displacements = {}
    for index in ids:
        point = donor.matrix_world @ donor.data.vertices[index].co
        old_world[index] = point.copy()
        frontness = clamp01((-point.y - .005) / .145)
        point.z = 1.052 + .012 * frontness
        nearest = body_bvh.find_nearest(point)
        if nearest is None:
            raise RuntimeError("No torso surface for boundary vertex %d" % index)
        target, normal, _face, _distance = nearest
        radial = Vector((target.x, target.y, 0.0))
        if radial.length_squared > 1e-10 and normal.dot(radial) < 0.0:
            normal = -normal
        target += normal.normalized() * SEAM_OFFSET
        displacements[index] = target - old_world[index]

    inverse = donor.matrix_world.inverted()
    for vertex in donor.data.vertices:
        graph_distance = distances[vertex.index]
        if graph_distance > SEAM_BLEND_RADIUS:
            continue
        point = donor.matrix_world @ vertex.co
        ranked = sorted(
            ids, key=lambda index: (point - old_world[index]).length_squared)[:4]
        weighted = Vector((0.0, 0.0, 0.0))
        total = 0.0
        for index in ranked:
            distance_sq = (point - old_world[index]).length_squared
            weight = 1.0 / max(distance_sq, 1e-8)
            weighted += displacements[index] * weight
            total += weight
        influence = 1.0 - smoothstep01(graph_distance / SEAM_BLEND_RADIUS)
        point += weighted / total * influence
        vertex.co = inverse @ point

    for index in ids:
        donor.data.vertices[index].co = inverse @ (
            old_world[index] + displacements[index])
    donor.data.update()
    evaluated.to_mesh_clear()
    return ids


def nearest_weights(source, point, tree):
    _co, index, _distance = tree.find(point)
    source_vertex = source.data.vertices[index]
    weights = []
    for assignment in source_vertex.groups:
        weights.append((source.vertex_groups[assignment.group].name, assignment.weight))
    return weights


def create_conformal_strip(name, path, donor, armature, material, rear_bvh):
    half_width = .0017
    vertices = []
    for index, (x, z) in enumerate(path):
        before = Vector(path[max(0, index - 1)])
        after = Vector(path[min(len(path) - 1, index + 1)])
        tangent = (after - before).normalized()
        perpendicular = Vector((-tangent.y, tangent.x))
        for side in (-1.0, 1.0):
            sx = x + perpendicular.x * half_width * side
            sz = z + perpendicular.y * half_width * side
            hit = rear_bvh.ray_cast(Vector((sx, .35, sz)), Vector((0.0, -1.0, 0.0)), .7)
            if hit[0] is None:
                raise RuntimeError("Could not conform %s at %.3f %.3f" % (name, sx, sz))
            point = hit[0].copy()
            point.y -= .00035
            vertices.append(point)
    faces = []
    for index in range(len(path) - 1):
        first = index * 2
        faces.append((first, first + 1, first + 3, first + 2))

    mesh = bpy.data.meshes.new(name + "Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.materials.append(material)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.parent = armature
    obj.matrix_parent_inverse = armature.matrix_world.inverted()
    obj.matrix_world = donor.matrix_world.copy()

    # Mesh vertices were authored in world space. Convert to the object's local space.
    inverse = obj.matrix_world.inverted()
    for vertex in mesh.vertices:
        vertex.co = inverse @ vertex.co

    for group in donor.vertex_groups:
        obj.vertex_groups.new(name=group.name)
    tree = KDTree(len(donor.data.vertices))
    for vertex in donor.data.vertices:
        tree.insert(donor.matrix_world @ vertex.co, vertex.index)
    tree.balance()
    for vertex in obj.data.vertices:
        point = obj.matrix_world @ vertex.co
        for group_name, weight in nearest_weights(donor, point, tree):
            obj.vertex_groups[group_name].add([vertex.index], weight, "REPLACE")
    modifier = obj.modifiers.new("Kite V10 rig", "ARMATURE")
    modifier.object = armature
    return obj


def rear_y(bvh, x, z):
    hit = bvh.ray_cast(Vector((x, .35, z)), Vector((0.0, -1.0, 0.0)), .7)
    return hit[0].y if hit[0] is not None else None


def front_y(bvh, x, z):
    hit = bvh.ray_cast(Vector((x, -.35, z)), Vector((0.0, 1.0, 0.0)), .7)
    return hit[0].y if hit[0] is not None else None


def geometry_metrics(donor, body, boundary_ids):
    donor_bvh = static_bvh(donor)
    depths = []
    division = []
    fold = []
    for index in range(33):
        z = .84 + index * .005
        front = front_y(donor_bvh, 0.0, z)
        back = rear_y(donor_bvh, 0.0, z)
        if front is not None and back is not None:
            depths.append(back - front)
    for index in range(15):
        z = .90 + index * .005
        mid = rear_y(donor_bvh, 0.0, z)
        side = rear_y(donor_bvh, .055, z)
        if mid is not None and side is not None:
            division.append(side - mid)
    for index in range(17):
        z = .82 + index * .005
        value = rear_y(donor_bvh, .055, z)
        if value is not None:
            fold.append((z, value))
    fold_steps = [abs(second[1] - first[1])
                  for first, second in zip(fold, fold[1:])]

    evaluated, body_bvh = evaluated_bvh(body)
    boundary_points = [donor.matrix_world @ donor.data.vertices[index].co
                       for index in boundary_ids]
    distances = [body_bvh.find_nearest(point)[3] for point in boundary_points]
    evaluated.to_mesh_clear()
    return {
        "max_mid_depth_m": max(depths) if depths else None,
        "median_glute_division_m": statistics.median(division) if division else None,
        "max_glute_division_m": max(division) if division else None,
        "max_fold_step_5mm_m": max(fold_steps) if fold_steps else None,
        "boundary_count": len(boundary_ids),
        "boundary_z_span_m": max(p.z for p in boundary_points) - min(p.z for p in boundary_points),
        "boundary_distance_median_m": statistics.median(distances),
        "boundary_distance_max_m": max(distances),
    }


def configure_render(scene):
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.image_settings.file_format = "PNG"
    scene.render.resolution_percentage = 100
    scene.view_settings.look = "AgX - Medium High Contrast"
    scene.view_settings.exposure = -.8
    active_lights = {
        "HybridReviewKey": 500.0,
        "HybridReviewFill": 150.0,
        "HybridReviewRim": 350.0,
    }
    for light in (obj for obj in scene.objects if obj.type == "LIGHT"):
        light.hide_render = light.name not in active_lights
        if light.name in active_lights:
            light.data.energy = active_lights[light.name]


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


def reset_pose(armature):
    armature.data.pose_position = "POSE"
    for bone in armature.pose.bones:
        bone.rotation_mode = "XYZ"
        bone.rotation_euler = Euler((0.0, 0.0, 0.0), "XYZ")
        bone.location = (0.0, 0.0, 0.0)
        bone.scale = (1.0, 1.0, 1.0)
    bpy.context.view_layer.update()


def render_set(scene, camera, output, clay=False):
    views = {
        "front": ((0.0, -3.4, .84), (0.0, 0.0, .84), 1.86, (760, 980)),
        "threequarter": ((2.1, -3.0, .85), (0.0, 0.0, .85), 1.88, (760, 980)),
        "side": ((3.6, 0.0, .85), (0.0, 0.0, .85), 1.88, (760, 980)),
        "back": ((0.0, 3.4, .84), (0.0, 0.0, .84), 1.86, (760, 980)),
        "pelvis_side": ((3.0, 0.0, .94), (0.0, 0.0, .94), .62, (900, 900)),
        "pelvis_back": ((0.0, 2.8, .94), (0.0, 0.0, .94), .65, (900, 900)),
        "pelvis_back_threequarter": ((1.8, 2.5, .95), (0.0, 0.0, .95), .68, (900, 900)),
    }
    output.mkdir(parents=True, exist_ok=True)
    for name, (location, target, scale, resolution) in views.items():
        camera.location = location
        camera.data.type = "ORTHO"
        camera.data.ortho_scale = scale
        look_at(camera, target)
        scene.render.resolution_x, scene.render.resolution_y = resolution
        scene.render.filepath = str(output / (name + ".png"))
        bpy.ops.render.render(write_still=True)


def main():
    donor = bpy.data.objects[DONOR_NAME]
    body = bpy.data.objects[BODY_NAME]
    armature = bpy.data.objects[ARMATURE_NAME]

    archive_collection = bpy.data.collections.get("Hunter_V10_Archive")
    if archive_collection is None:
        archive_collection = bpy.data.collections.new("Hunter_V10_Archive")
        bpy.context.scene.collection.children.link(archive_collection)
    backup = donor.copy()
    backup.data = donor.data.copy()
    backup.name = DONOR_NAME + "_V9Archive"
    archive_collection.objects.link(backup)
    backup.hide_render = True
    backup.hide_viewport = True

    inverse = donor.matrix_world.inverted()
    centerline = centerline_function(donor)

    # Restore human depth, fading before the direct-fit rim.
    for vertex in donor.data.vertices:
        point = donor.matrix_world @ vertex.co
        depth_influence = window(
            point.z, TAPER_START_Z, FULL_START_Z, .985, DEPTH_END_Z)
        factor = 1.0 + (DEPTH_RECOVERY - 1.0) * depth_influence
        center = centerline(point.z)
        point.y = center + (point.y - center) * factor
        vertex.co = inverse @ point
    donor.data.update()

    centerline = centerline_function(donor)
    # Re-author the rear profile. The target line is intentionally smooth and
    # monotonic through the former two-hem region.
    for vertex in donor.data.vertices:
        point = donor.matrix_world @ vertex.co
        center = centerline(point.z)
        if point.y <= center + .015:
            continue

        fold_weight = window(point.z, .805, .83, .895, .92)
        lateral_weight = 1.0 - smoothstep01((abs(point.x) - .115) / .035)
        if fold_weight > 0.0 and lateral_weight > 0.0:
            target = .037 + .45 * (point.z - .80)
            blend = .82 * fold_weight * lateral_weight
            point.y = point.y * (1.0 - blend) + target * blend

        cleft_z = window(point.z, .875, .905, .975, 1.01)
        abs_x = abs(point.x)
        cleft_x = 0.0
        if abs_x < .070:
            cleft_x = math.cos((abs_x / .070) * math.pi * .5) ** 2
        point.y -= .030 * cleft_z * cleft_x
        vertex.co = inverse @ point
    donor.data.update()

    # Fill the central front undercut so the torso-to-pelvis profile is continuous,
    # while fading before the hip sides to preserve the donor's wrap panels.
    for vertex in donor.data.vertices:
        point = donor.matrix_world @ vertex.co
        if not (.99 <= point.z <= 1.065) or point.y > -.065:
            continue
        lateral = 1.0 - smoothstep01((abs(point.x) - .085) / .055)
        vertical = window(point.z, .985, 1.005, 1.05, 1.07)
        target = -.145 - .050 * (point.z - 1.0)
        if point.y > target:
            point.y += (target - point.y) * lateral * vertical
            vertex.co = inverse @ point
    donor.data.update()

    ids = level_and_refit_boundary(donor, body)

    # Deliberate construction seams: centre division plus upper/lower panel breaks.
    seam_material = bpy.data.materials.get("KiteV10_HunterSeam")
    if seam_material is None:
        seam_material = bpy.data.materials.new("KiteV10_HunterSeam")
        seam_material.use_nodes = True
        shader = seam_material.node_tree.nodes.get("Principled BSDF")
        shader.inputs["Base Color"].default_value = (.012, .018, .022, 1.0)
        shader.inputs["Metallic"].default_value = .18
        shader.inputs["Roughness"].default_value = .34
    rear_bvh = static_bvh(donor)
    paths = {
        "KiteV10_Seam_GluteCenter": [(0.0, .895), (0.0, .925), (0.0, .958), (0.0, .990)],
        "KiteV10_Seam_GluteUpper_L": [(.018, .988), (.055, .978), (.092, .948), (.118, .915)],
        "KiteV10_Seam_GluteUpper_R": [(-.018, .988), (-.055, .978), (-.092, .948), (-.118, .915)],
        "KiteV10_Seam_GluteLower_L": [(.018, .900), (.055, .878), (.090, .852), (.112, .838)],
        "KiteV10_Seam_GluteLower_R": [(-.018, .900), (-.055, .878), (-.090, .852), (-.112, .838)],
    }
    for name, path in paths.items():
        create_conformal_strip(name, path, donor, armature, seam_material, rear_bvh)

    donor["pelvis_depth_target_factor"] = TARGET_DEPTH_FACTOR
    donor["v10_authorship"] = (
        "human depth recovery; medial glute division; monotonic fold; "
        "filled front undercut; level direct-fit rim")

    metrics = geometry_metrics(donor, body, ids)
    if not (.210 <= metrics["max_mid_depth_m"] <= .235):
        raise RuntimeError("V10 pelvis depth outside review band: %r" % metrics)
    if metrics["boundary_z_span_m"] > .0205:
        raise RuntimeError("V10 boundary not level: %r" % metrics)
    if metrics["boundary_distance_max_m"] > .0031:
        raise RuntimeError("V10 boundary lost contact: %r" % metrics)

    scene = bpy.context.scene
    camera = bpy.data.objects["HybridReviewCamera"]
    scene.camera = camera
    configure_render(scene)
    reset_pose(armature)
    render_set(scene, camera, OUT_DIR / "pbr")

    visible_meshes = [obj for obj in scene.objects
                      if obj.type == "MESH" and not obj.hide_render and
                      obj.name != "Q3Ground"]
    original_materials = {obj.name: list(obj.data.materials) for obj in visible_meshes}
    clay = bpy.data.materials.get("KiteV10_Clay") or bpy.data.materials.new("KiteV10_Clay")
    clay.use_nodes = True
    clay_shader = clay.node_tree.nodes.get("Principled BSDF")
    clay_shader.inputs["Base Color"].default_value = (.22, .25, .28, 1.0)
    clay_shader.inputs["Metallic"].default_value = 0.0
    clay_shader.inputs["Roughness"].default_value = .52
    for obj in visible_meshes:
        obj.data.materials.clear()
        obj.data.materials.append(clay)
    scene.view_settings.exposure = -.8
    render_set(scene, camera, OUT_DIR / "clay", clay=True)

    # Same-camera pose evidence requested by the adversarial review.
    scene.view_settings.exposure = -.8
    for angle in (55.0, 75.0):
        reset_pose(armature)
        bone = armature.pose.bones.get("thigh_stretch.l")
        bone.rotation_mode = "XYZ"
        bone.rotation_euler = Euler((math.radians(-angle), 0.0, math.radians(8.0)), "XYZ")
        bpy.context.view_layer.update()
        camera.location = (3.6, 0.0, .85)
        camera.data.ortho_scale = 1.88
        look_at(camera, (0.0, 0.0, .85))
        scene.render.resolution_x, scene.render.resolution_y = (760, 980)
        scene.render.filepath = str(OUT_DIR / "clay" / ("hipflex_%02d_side.png" % angle))
        bpy.ops.render.render(write_still=True)
    reset_pose(armature)
    for obj in visible_meshes:
        obj.data.materials.clear()
        for material in original_materials[obj.name]:
            obj.data.materials.append(material)

    OUT_BLEND.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUT_BLEND))
    (OUT_DIR / "metrics.json").write_text(json.dumps(metrics, indent=2, sort_keys=True))
    print("KITE_V10_RESULT", json.dumps({
        "blend": str(OUT_BLEND),
        "renders": str(OUT_DIR),
        "metrics": metrics,
        "seams": sorted(paths),
    }, sort_keys=True))


if __name__ == "__main__":
    main()
