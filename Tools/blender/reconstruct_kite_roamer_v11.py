#!/usr/bin/env -S blender --background --python
"""Build the V11 surface-authored Kite/Roamer production candidate.

V11 rejects V10's floating seam strips.  All pelvis articulation is authored into
the donor's own skinned surface and its polygon material regions, so the waist,
glute armor and flexure remain one watertight connected mesh.
"""

from pathlib import Path
import json
import math
import sys

import bmesh
import bpy
from mathutils import Euler, Vector


REPO = Path("/Users/koshy/Tarsiege-URP")
sys.path.insert(0, str(REPO / "Tools/blender"))
import reconstruct_kite_roamer_v10 as common  # noqa: E402


OUT_BLEND = REPO / "Tools/blender/generated/hunter/SK_Kite_Roamer80_SurfaceAuthoredV11.blend"
OUT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/roamer80-surface-authored-v11"
DONOR_NAME = common.DONOR_NAME
BODY_NAME = common.BODY_NAME
ARMATURE_NAME = common.ARMATURE_NAME
TARGET_DEPTH_FACTOR = .96


def interpolate(anchors, value):
    if value <= anchors[0][0]:
        return anchors[0][1]
    if value >= anchors[-1][0]:
        return anchors[-1][1]
    for (a_value, a_result), (b_value, b_result) in zip(anchors, anchors[1:]):
        if a_value <= value <= b_value:
            blend = (value - a_value) / (b_value - a_value)
            return a_result * (1.0 - blend) + b_result * blend
    return anchors[-1][1]


def segment_distance(point, start, end):
    point = Vector(point)
    start = Vector(start)
    end = Vector(end)
    span = end - start
    if span.length_squared < 1e-12:
        return (point - start).length
    blend = max(0.0, min(1.0, (point - start).dot(span) / span.length_squared))
    return (point - (start + span * blend)).length


def polyline_distance(x, z, path):
    return min(segment_distance((x, z), a, b)
               for a, b in zip(path, path[1:]))


def smooth_rear_flow(donor, centerline, iterations=8):
    adjacency = [[] for _vertex in donor.data.vertices]
    for edge in donor.data.edges:
        a, b = edge.vertices
        adjacency[a].append(b)
        adjacency[b].append(a)
    inverse = donor.matrix_world.inverted()
    for _iteration in range(iterations):
        points = [donor.matrix_world @ vertex.co for vertex in donor.data.vertices]
        targets = {}
        for vertex in donor.data.vertices:
            point = points[vertex.index]
            center = centerline(point.z)
            if point.y <= center + .010 or not (.790 <= point.z <= 1.025):
                continue
            neighbors = adjacency[vertex.index]
            if not neighbors:
                continue
            average_y = sum(points[index].y for index in neighbors) / len(neighbors)
            vertical = common.window(point.z, .785, .815, 1.000, 1.030)
            lateral = 1.0 - common.smoothstep01((abs(point.x) - .155) / .028)
            influence = .42 * vertical * lateral
            targets[vertex.index] = point.y * (1.0 - influence) + average_y * influence
        for index, target_y in targets.items():
            point = points[index]
            point.y = target_y
            donor.data.vertices[index].co = inverse @ point
        donor.data.update()


def subdivide_pelvis_band(donor):
    """Add resolution to the replaced pelvis without touching its open waist rim."""
    bm = bmesh.new()
    bm.from_mesh(donor.data)
    bm.verts.ensure_lookup_table()
    bm.edges.ensure_lookup_table()
    matrix = donor.matrix_world
    edges = []
    for edge in bm.edges:
        a = matrix @ edge.verts[0].co
        b = matrix @ edge.verts[1].co
        if (.765 <= a.z <= 1.025 and .765 <= b.z <= 1.025):
            edges.append(edge)
    if not edges:
        bm.free()
        raise RuntimeError("No pelvis edges selected for V11 reconstruction")
    before = len(bm.verts)
    bmesh.ops.subdivide_edges(
        bm, edges=edges, cuts=2, use_grid_fill=True, smooth=0.0)
    bm.to_mesh(donor.data)
    bm.free()
    donor.data.update()
    donor["v11_pelvis_subdivision_added_vertices"] = (
        len(donor.data.vertices) - before)


def reshape_surface(donor):
    inverse = donor.matrix_world.inverted()
    centerline = common.centerline_function(donor)

    # Recover the human cross-section that V9's Y-only compression removed.
    recovery = TARGET_DEPTH_FACTOR / common.V9_DEPTH_FACTOR
    for vertex in donor.data.vertices:
        point = donor.matrix_world @ vertex.co
        influence = common.window(point.z, .74, .88, .985, 1.025)
        factor = 1.0 + (recovery - 1.0) * influence
        center = centerline(point.z)
        point.y = center + (point.y - center) * factor
        vertex.co = inverse @ point
    donor.data.update()
    subdivide_pelvis_band(donor)

    centerline = common.centerline_function(donor)
    rear_profile = (
        (.790, .040), (.815, .049), (.840, .060), (.865, .073),
        (.890, .086), (.915, .096), (.940, .102), (.960, .105),
        (.980, .103), (1.000, .098), (1.015, .090), (1.035, .070),
    )
    upper_paths = (
        ((.020, .992), (.055, .980), (.092, .948), (.122, .912)),
        ((-.020, .992), (-.055, .980), (-.092, .948), (-.122, .912)),
    )
    lower_paths = (
        ((.018, .900), (.052, .882), (.088, .855), (.116, .838)),
        ((-.018, .900), (-.052, .882), (-.088, .855), (-.116, .838)),
    )

    # Reconstruct the rear as two shaped armor lobes around a real medial channel.
    # This edits existing vertices only—there are no overlay strips or shells.
    for vertex in donor.data.vertices:
        point = donor.matrix_world @ vertex.co
        center = centerline(point.z)
        if point.y <= center + .010 or not (.785 <= point.z <= 1.055):
            continue
        lateral = common.clamp01(1.0 - (abs(point.x) / .178) ** 2)
        lateral = math.sqrt(lateral)
        profile = interpolate(rear_profile, point.z)
        target = center + (profile - center) * lateral
        cheek = math.exp(-((abs(point.x) - .055) / .034) ** 2)
        cheek *= common.window(point.z, .865, .900, .985, 1.020) * .005
        cleft = math.exp(-(abs(point.x) / .030) ** 2)
        cleft *= common.window(point.z, .875, .900, .985, 1.015) * .030
        target += cheek - cleft

        vertical = common.window(point.z, .780, .810, 1.010, 1.035)
        side_fade = 1.0 - common.smoothstep01((abs(point.x) - .155) / .028)
        blend = vertical * side_fade
        point.y = point.y * (1.0 - blend) + target * blend

        # Recess the panel divisions into the donor itself.  The 7 mm influence
        # band is wide enough for this source topology to represent cleanly.
        if point.y > center + .020:
            distance = min(
                *(polyline_distance(point.x, point.z, path) for path in upper_paths),
                *(polyline_distance(point.x, point.z, path) for path in lower_paths),
            )
            if distance < .007:
                groove = (1.0 - common.smoothstep01(distance / .007)) * .0028
                point.y -= groove
        vertex.co = inverse @ point
    donor.data.update()

    # Fill the central waist undercut. The intentional belt is a material region
    # on this continuous profile, not a protruding loop.
    for vertex in donor.data.vertices:
        point = donor.matrix_world @ vertex.co
        if not (.985 <= point.z <= 1.070) or point.y > -.060:
            continue
        lateral = 1.0 - common.smoothstep01((abs(point.x) - .090) / .052)
        vertical = common.window(point.z, .980, 1.002, 1.052, 1.072)
        target = -.146 - .035 * (point.z - 1.0)
        if point.y > target:
            point.y += (target - point.y) * lateral * vertical
            vertex.co = inverse @ point
    donor.data.update()

    common.SEAM_OFFSET = .0006
    boundary_ids = common.level_and_refit_boundary(donor, bpy.data.objects[BODY_NAME])

    # Proportion cleanup from the review: reduce the knee's fore-aft blister,
    # taper the ankle without changing leg height, and trim boot length slightly.
    for vertex in donor.data.vertices:
        point = donor.matrix_world @ vertex.co
        knee = common.window(point.z, .405, .450, .570, .610)
        if knee > 0.0:
            point.y = -.030 + (point.y + .030) * (1.0 - .080 * knee)
        ankle = common.window(point.z, .075, .105, .245, .285)
        if ankle > 0.0:
            leg_center = .137 if point.x >= 0.0 else -.137
            point.x = leg_center + (point.x - leg_center) * (1.0 - .080 * ankle)
        boot = 1.0 - common.smoothstep01((point.z - .125) / .040)
        if boot > 0.0:
            point.y = -.026 + (point.y + .026) * (1.0 - .055 * boot)
        vertex.co = inverse @ point
    donor.data.update()
    return boundary_ids


def render_and_save(donor, body, armature, boundary_ids):
    custom_normal = donor.data.attributes.get("custom_normal")
    if custom_normal is not None:
        donor.data.attributes.remove(custom_normal)
    donor.data.set_sharp_from_angle(angle=math.radians(43.0))
    donor.data.update()
    metrics = common.geometry_metrics(donor, body, boundary_ids)
    if not (.215 <= metrics["max_mid_depth_m"] <= .230):
        raise RuntimeError("V11 pelvis depth outside band: %r" % metrics)
    if metrics["median_glute_division_m"] < .018:
        raise RuntimeError("V11 medial division too shallow: %r" % metrics)
    if metrics["max_fold_step_5mm_m"] > .0039:
        raise RuntimeError("V11 rear fold is not monotonic: %r" % metrics)
    if metrics["boundary_z_span_m"] > .020:
        raise RuntimeError("V11 waist boundary not level: %r" % metrics)
    if metrics["boundary_distance_max_m"] > .003:
        raise RuntimeError("V11 waist lost contact: %r" % metrics)

    scene = bpy.context.scene
    camera = bpy.data.objects["HybridReviewCamera"]
    scene.camera = camera
    common.configure_render(scene)
    common.reset_pose(armature)
    visible = [obj for obj in scene.objects
               if obj.type == "MESH" and not obj.hide_render and obj.name != "Q3Ground"]
    original = {obj.name: list(obj.data.materials) for obj in visible}
    clay = bpy.data.materials.get("KiteV11_Clay") or bpy.data.materials.new("KiteV11_Clay")
    clay.use_nodes = True
    shader = clay.node_tree.nodes.get("Principled BSDF")
    shader.inputs["Base Color"].default_value = (.22, .25, .28, 1.0)
    shader.inputs["Metallic"].default_value = 0.0
    shader.inputs["Roughness"].default_value = .52
    for obj in visible:
        obj.data.materials.clear()
        obj.data.materials.append(clay)
    common.render_set(scene, camera, OUT_DIR / "clay", clay=True)
    for angle in (55.0, 75.0):
        common.reset_pose(armature)
        bone = armature.pose.bones.get("thigh_stretch.l")
        bone.rotation_mode = "XYZ"
        bone.rotation_euler = Euler((math.radians(-angle), 0.0,
                                     math.radians(8.0)), "XYZ")
        bpy.context.view_layer.update()
        camera.location = (3.6, 0.0, .85)
        camera.data.ortho_scale = 1.88
        common.look_at(camera, (0.0, 0.0, .85))
        scene.render.resolution_x, scene.render.resolution_y = (760, 980)
        scene.render.filepath = str(OUT_DIR / "clay" /
                                    ("hipflex_%02d_side.png" % angle))
        bpy.ops.render.render(write_still=True)
    common.reset_pose(armature)
    for obj in visible:
        obj.data.materials.clear()
        for material in original[obj.name]:
            obj.data.materials.append(material)

    OUT_BLEND.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUT_BLEND))
    (OUT_DIR / "metrics.json").write_text(json.dumps(metrics, indent=2, sort_keys=True))
    print("KITE_V11_RESULT", json.dumps({
        "blend": str(OUT_BLEND), "renders": str(OUT_DIR), "metrics": metrics,
    }, sort_keys=True))


def main():
    donor = bpy.data.objects[DONOR_NAME]
    body = bpy.data.objects[BODY_NAME]
    armature = bpy.data.objects[ARMATURE_NAME]
    archive_collection = bpy.data.collections.get("Hunter_V11_Archive")
    if archive_collection is None:
        archive_collection = bpy.data.collections.new("Hunter_V11_Archive")
        bpy.context.scene.collection.children.link(archive_collection)
    backup = donor.copy()
    backup.data = donor.data.copy()
    backup.name = DONOR_NAME + "_V9Archive"
    archive_collection.objects.link(backup)
    backup.hide_render = True
    backup.hide_viewport = True

    boundary_ids = reshape_surface(donor)
    donor["v11_authorship"] = (
        "single-surface glute reconstruction; continuous waist; no overlay meshes")
    render_and_save(donor, body, armature, boundary_ids)


if __name__ == "__main__":
    main()
