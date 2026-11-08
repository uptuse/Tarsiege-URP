#!/usr/bin/env -S blender --background --python
"""Clean, shrink-fitted Keystone shoulder caps and forearm bracers."""

import json
import math
from pathlib import Path

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneBeltCrotchV3.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneArmsV2.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-arms-v2"
SEAT_OFFSET = .0007


def ensure_collection(name):
    collection = bpy.data.collections.get(name) or bpy.data.collections.new(name)
    if collection.name not in bpy.context.scene.collection.children:
        bpy.context.scene.collection.children.link(collection)
    collection.hide_render = False
    return collection


def component_bvh(names):
    # The production Hunter mesh is stored in centimetres and reaches metre
    # scale through its rig.  The component library is already normalized to
    # metres, so use its exact surfaces for deterministic fitting.
    vertices = []
    faces = []
    for name in names:
        obj = bpy.data.objects[name]
        matrix = obj.matrix_world
        base = len(vertices)
        vertices.extend(matrix @ vertex.co for vertex in obj.data.vertices)
        faces.extend(tuple(base + index for index in polygon.vertices)
                     for polygon in obj.data.polygons)
    return BVHTree.FromPolygons(vertices, faces)


def fitted_point(bvh, center, direction, distance=.34):
    direction = direction.normalized()
    hit = bvh.ray_cast(center + direction * distance, -direction, distance * 1.35)
    if hit[0] is None:
        nearest = bvh.find_nearest(center + direction * .08)
        if nearest[0] is None:
            raise RuntimeError(
                "Could not seat arm shell sample center=%s direction=%s" %
                (tuple(round(v, 4) for v in center),
                 tuple(round(v, 4) for v in direction)))
        return nearest[0] + nearest[1] * SEAT_OFFSET
    return hit[0] + hit[1] * SEAT_OFFSET


def transfer_weights(obj, source):
    matrix = source.matrix_world
    tree = KDTree(len(source.data.vertices))
    for index, vertex in enumerate(source.data.vertices):
        tree.insert(matrix @ vertex.co, index)
    tree.balance()
    groups = {}
    for source_group in source.vertex_groups:
        groups[source_group.index] = obj.vertex_groups.new(name=source_group.name)
    for index, vertex in enumerate(obj.data.vertices):
        world = obj.matrix_world @ vertex.co
        _, source_index, _ = tree.find(world)
        for membership in source.data.vertices[source_index].groups:
            groups[membership.group].add(
                [index], membership.weight, "REPLACE")
    armature_source = next(
        (modifier for modifier in source.modifiers if modifier.type == "ARMATURE"),
        None)
    if armature_source:
        armature = obj.modifiers.new("Transferred armature", "ARMATURE")
        armature.object = armature_source.object
        armature.use_deform_preserve_volume = (
            armature_source.use_deform_preserve_volume)


def make_grid_object(name, collection, grid, weight_source,
                     thickness=.0020, bevel_width=.00065):
    rows = len(grid)
    columns = len(grid[0])
    vertices = [tuple(point) for row in grid for point in row]
    faces = []
    for row in range(rows - 1):
        for column in range(columns - 1):
            a = row * columns + column
            b = a + 1
            d = (row + 1) * columns + column
            c = d + 1
            faces.append((a, b, c, d))
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    for polygon in mesh.polygons:
        polygon.use_smooth = True
    transfer_weights(obj, weight_source)
    solidify = obj.modifiers.new("Conformal armor thickness", "SOLIDIFY")
    solidify.thickness = thickness
    solidify.offset = 1.0
    solidify.use_even_offset = True
    solidify.use_quality_normals = True
    bevel = obj.modifiers.new("Clean authored border", "BEVEL")
    bevel.width = bevel_width
    bevel.segments = 2
    obj["construction"] = "Clean authored grid projected to accepted Light body"
    obj["host_gap_m"] = SEAT_OFFSET
    obj["weights_transferred_from"] = weight_source.name
    return obj


def shoulder_grid(bvh, side, elevation_steps=9, sweep_steps=17):
    # The center is inside the deltoid.  Rays are confined to the outward
    # hemisphere, producing a clean cap with no collar or armpit intrusion.
    center = Vector((side * .185, .040, 1.405))
    grid = []
    for row in range(elevation_steps):
        t = row / (elevation_steps - 1)
        smooth = t * t * (3.0 - 2.0 * t)
        elevation = math.radians(12.0 + 66.0 * smooth)
        ring = []
        for column in range(sweep_steps):
            u = column / (sweep_steps - 1)
            sweep = math.radians(-72.0 + 144.0 * u)
            direction = Vector((
                side * math.cos(elevation) * math.cos(sweep),
                math.cos(elevation) * math.sin(sweep),
                math.sin(elevation),
            ))
            ring.append(fitted_point(bvh, center, direction))
        grid.append(ring)
    return grid


def limb_frame(a, b, side):
    axis = (b - a).normalized()
    outward = Vector((side, 0.0, 0.0))
    outward = (outward - axis * outward.dot(axis)).normalized()
    front = outward.cross(axis).normalized()
    if front.y > 0.0:
        front.negate()
    return axis, front, outward


def forearm_grid(bvh, side, axial_steps=13, sweep_steps=15):
    elbow = Vector((side * .415, .052, 1.275))
    wrist = Vector((side * .558, -.022, 1.075))
    axis, front, outward = limb_frame(elbow, wrist, side)
    grid = []
    for row in range(axial_steps):
        t = .07 + .86 * row / (axial_steps - 1)
        center = elbow.lerp(wrist, t)
        ring = []
        for column in range(sweep_steps):
            u = column / (sweep_steps - 1)
            angle = math.radians(-38.0 + 150.0 * u)
            direction = front * math.cos(angle) + outward * math.sin(angle)
            ring.append(fitted_point(bvh, center, direction, .25))
        grid.append(ring)
    return grid


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    collection = ensure_collection("STYLE_01_KEYSTONE_ARMS_V2")
    created = []
    for suffix, side in (("L", 1.0), ("R", -1.0)):
        shoulder_source = bpy.data.objects[
            "CMP_Light_LOD0_Shoulder_" + suffix]
        forearm_source = bpy.data.objects[
            "CMP_Light_LOD0_Forearm_" + suffix]
        shoulder_bvh = component_bvh([shoulder_source.name])
        forearm_bvh = component_bvh([forearm_source.name])
        created.append(make_grid_object(
            "STYLE_01_KEYSTONE_ShoulderCapV2_" + suffix,
            collection, shoulder_grid(shoulder_bvh, side),
            shoulder_source,
            .0022, .00075))
        created.append(make_grid_object(
            "STYLE_01_KEYSTONE_ForearmBracerV2_" + suffix,
            collection, forearm_grid(forearm_bvh, side),
            forearm_source,
            .0020, .00065))
    bpy.context.scene["hunter_revision"] = "LightKeystoneArmsV2"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "objects": [obj.name for obj in created],
        "host_gap_m": SEAT_OFFSET,
        "separate_removable_components": True,
        "weights_transferred": True,
        "upper_arm_flex_zone_exposed": True,
        "v3_body_untouched": True,
    }
    (ARTIFACT_DIR / "metrics.json").write_text(
        json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_KEYSTONE_ARMS_V2", json.dumps(main(), sort_keys=True))
