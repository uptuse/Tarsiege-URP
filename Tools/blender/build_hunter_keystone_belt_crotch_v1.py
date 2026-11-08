#!/usr/bin/env -S blender --background --python
"""Build a tight belt and broad, V-free pelvic panel for Light Keystone."""

import json
import math
from pathlib import Path

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_UpperBodyFinalistsV5.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneBeltCrotchV1.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-belt-crotch-v1"

BELT_BOTTOM = .984
BELT_TOP = 1.014
BELT_OFFSET = .0012
BELT_THICKNESS = .0028

PANEL_ROWS = [
    (.925, .065),
    (.945, .100),
    (.965, .125),
    (.985, .140),
]


def ensure_collection(name):
    collection = bpy.data.collections.get(name) or bpy.data.collections.new(name)
    if collection.name not in bpy.context.scene.collection.children:
        bpy.context.scene.collection.children.link(collection)
    collection.hide_render = False
    return collection


def combined_bvh(names):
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


def make_belt(collection, radial_segments=96, vertical_segments=4):
    bvh = combined_bvh(
        ["CMP_Light_LOD0_Pelvis", "CMP_Light_LOD0_Abdomen"])
    vertices = []
    for row in range(vertical_segments + 1):
        z = BELT_BOTTOM + (BELT_TOP - BELT_BOTTOM) * row / vertical_segments
        ring = []
        for column in range(radial_segments):
            angle = math.tau * column / radial_segments
            outward = Vector((math.sin(angle), -math.cos(angle), 0.0))
            origin = outward * .34 + Vector((0.0, 0.0, z))
            hit = bvh.ray_cast(origin, -outward, .32)
            ring.append(hit[0] + outward * BELT_OFFSET
                        if hit[0] is not None else None)
        # Component seams are only a few angular samples wide.  Bridge each
        # missing run from the nearest valid samples on either side; never cast
        # through the opening to the far side of the body.
        for column, point in enumerate(ring):
            if point is not None:
                continue
            before = 1
            while ring[(column - before) % radial_segments] is None:
                before += 1
            after = 1
            while ring[(column + after) % radial_segments] is None:
                after += 1
            left = ring[(column - before) % radial_segments]
            right = ring[(column + after) % radial_segments]
            ring[column] = left.lerp(right, before / (before + after))
        raw_radius = [math.hypot(point.x, point.y) for point in ring]
        smooth_radius = raw_radius[:]
        for _iteration in range(24):
            updated = smooth_radius[:]
            for column in range(radial_segments):
                average = (smooth_radius[(column - 1) % radial_segments] +
                           smooth_radius[column] * 2.0 +
                           smooth_radius[(column + 1) % radial_segments]) / 4.0
                # The belt may bridge a recess, but may never move into the
                # body.  Cap the local bridge at 8 mm to preserve tightness.
                updated[column] = min(
                    max(average, raw_radius[column]), raw_radius[column] + .008)
            smooth_radius = updated
        for column, radius in enumerate(smooth_radius):
            angle = math.tau * column / radial_segments
            outward = Vector((math.sin(angle), -math.cos(angle), 0.0))
            vertices.append(tuple(outward * radius + Vector((0.0, 0.0, z))))
    faces = []
    stride = radial_segments
    for row in range(vertical_segments):
        for column in range(radial_segments):
            a = row * stride + column
            b = row * stride + (column + 1) % radial_segments
            d = (row + 1) * stride + column
            c = (row + 1) * stride + (column + 1) % radial_segments
            faces.append((a, b, c, d))
    mesh = bpy.data.meshes.new("STYLE_01_KEYSTONE_Belt_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new("STYLE_01_KEYSTONE_Belt", mesh)
    collection.objects.link(obj)
    for polygon in mesh.polygons:
        polygon.use_smooth = True
    solidify = obj.modifiers.new("Tight belt thickness", "SOLIDIFY")
    solidify.thickness = BELT_THICKNESS
    solidify.offset = 1.0
    solidify.use_even_offset = True
    obj["construction"] = "360-degree radial sample of accepted Light waist"
    obj["host_offset_m"] = BELT_OFFSET
    obj["belt_height_m"] = BELT_TOP - BELT_BOTTOM
    return obj


def dense_panel_rows(subdivisions=6):
    dense = []
    for first, second in zip(PANEL_ROWS, PANEL_ROWS[1:]):
        for step in range(subdivisions):
            t = step / subdivisions
            t = t * t * (3.0 - 2.0 * t)
            dense.append((first[0] + (second[0] - first[0]) * t,
                          first[1] + (second[1] - first[1]) * t))
    dense.append(PANEL_ROWS[-1])
    return dense


def make_pelvic_panel(collection, segments=28):
    bvh = combined_bvh([
        "CMP_Light_LOD0_Pelvis",
        "CMP_Light_LOD0_Thigh_L",
        "CMP_Light_LOD0_Thigh_R",
    ])
    grid = []
    for z, width in dense_panel_rows():
        row = []
        for column in range(segments + 1):
            x = -width + 2.0 * width * column / segments
            hit = bvh.ray_cast(
                Vector((x, -.50, z)), Vector((0.0, 1.0, 0.0)), 1.0)
            if hit[0] is None:
                raise RuntimeError(
                    "Pelvic panel missed host at x=%.4f z=%.4f" % (x, z))
            row.append(hit[0])
        # Flatten the anatomical crown while remaining fully outside the host.
        outward_y = min(point.y for point in row)
        for point in row:
            point.y = point.y * .25 + outward_y * .75 - .0015
        grid.append(row)
    vertices = [tuple(point) for row in grid for point in row]
    faces = []
    stride = segments + 1
    for row in range(len(grid) - 1):
        for column in range(segments):
            a = row * stride + column
            b = a + 1
            d = (row + 1) * stride + column
            c = d + 1
            faces.append((a, b, c, d))
    mesh = bpy.data.meshes.new("STYLE_01_KEYSTONE_PelvicPanel_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new("STYLE_01_KEYSTONE_PelvicPanel", mesh)
    collection.objects.link(obj)
    for polygon in mesh.polygons:
        polygon.use_smooth = True
    solidify = obj.modifiers.new("Broad pelvic panel thickness", "SOLIDIFY")
    solidify.thickness = .0030
    solidify.offset = 1.0
    solidify.use_even_offset = True
    obj["construction"] = "Outward-only flattened shell sampled from Light pelvis"
    obj["bottom_height_m"] = PANEL_ROWS[0][0]
    obj["center_crotch_covered"] = False
    return obj


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    collection = ensure_collection("STYLE_01_KEYSTONE_BELT_CROTCH_V1")
    belt = make_belt(collection)
    panel = make_pelvic_panel(collection)
    bpy.context.scene["hunter_revision"] = "LightKeystoneBeltCrotchV1"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "objects": [belt.name, panel.name],
        "belt_height_m": BELT_TOP - BELT_BOTTOM,
        "belt_host_offset_m": BELT_OFFSET,
        "panel_bottom_m": PANEL_ROWS[0][0],
        "belt_continuous_360": True,
        "v_shape_used": False,
        "center_crotch_flex_zone_armored": False,
    }
    (ARTIFACT_DIR / "metrics.json").write_text(
        json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_KEYSTONE_BELT_CROTCH_V1", json.dumps(main(), sort_keys=True))
