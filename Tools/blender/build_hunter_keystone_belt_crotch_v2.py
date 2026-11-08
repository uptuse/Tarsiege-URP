#!/usr/bin/env -S blender --background --python
"""Build the Light Keystone belt and a body-derived, V-free front girdle.

V2 keeps the accepted body untouched.  Both additions are sampled from the
accepted pelvis/abdomen surface, so their visible skin sits 0.8--1.0 mm above
the host instead of being flattened into a floating card.
"""

import json
import math
from pathlib import Path

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_UpperBodyFinalistsV5.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneBeltCrotchV2.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-belt-crotch-v2"

# A restrained 25 mm belt, close enough to read as part of the suit.
BELT_BOTTOM = .989
BELT_TOP = 1.014
BELT_OFFSET = .0008
BELT_THICKNESS = .0020

# Wide and shallow: it ends almost 9 cm above the anatomical crotch.  The
# undersuit remains responsible for the actual flex zone.
PANEL_ROWS = [
    (.932, .085),
    (.948, .108),
    (.968, .134),
    (.989, .145),
]
PANEL_OFFSET = .0010
PANEL_THICKNESS = .0022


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


def fill_circular_gaps(points):
    count = len(points)
    for index, point in enumerate(points):
        if point is not None:
            continue
        before = 1
        while before < count and points[(index - before) % count] is None:
            before += 1
        after = 1
        while after < count and points[(index + after) % count] is None:
            after += 1
        if before == count or after == count:
            raise RuntimeError("No valid waist samples in radial ring")
        left = points[(index - before) % count]
        right = points[(index + after) % count]
        points[index] = left.lerp(right, before / (before + after))


def make_belt(collection, radial_segments=128, vertical_segments=5):
    bvh = combined_bvh(["CMP_Light_LOD0_Pelvis", "CMP_Light_LOD0_Abdomen"])
    vertices = []
    maximum_bridge = 0.0
    for row in range(vertical_segments + 1):
        z = BELT_BOTTOM + (BELT_TOP - BELT_BOTTOM) * row / vertical_segments
        ring = []
        for column in range(radial_segments):
            angle = math.tau * column / radial_segments
            outward = Vector((math.sin(angle), -math.cos(angle), 0.0))
            origin = outward * .34 + Vector((0.0, 0.0, z))
            hit = bvh.ray_cast(origin, -outward, .32)
            ring.append(hit[0] + outward * BELT_OFFSET if hit[0] else None)
        fill_circular_gaps(ring)

        raw_radius = [math.hypot(point.x, point.y) for point in ring]
        smooth_radius = raw_radius[:]
        # Only relax small triangulation ripples.  The 3 mm outward cap makes
        # a floating belt impossible even across component seams.
        for _ in range(12):
            updated = smooth_radius[:]
            for column in range(radial_segments):
                average = (smooth_radius[(column - 1) % radial_segments] +
                           smooth_radius[column] * 2.0 +
                           smooth_radius[(column + 1) % radial_segments]) / 4.0
                updated[column] = min(
                    max(average, raw_radius[column]), raw_radius[column] + .003)
            smooth_radius = updated
        for column, radius in enumerate(smooth_radius):
            maximum_bridge = max(maximum_bridge, radius - raw_radius[column])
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
    mesh = bpy.data.meshes.new("STYLE_01_KEYSTONE_BeltV2_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new("STYLE_01_KEYSTONE_BeltV2", mesh)
    collection.objects.link(obj)
    for polygon in mesh.polygons:
        polygon.use_smooth = True
    solidify = obj.modifiers.new("Close fitted belt thickness", "SOLIDIFY")
    solidify.thickness = BELT_THICKNESS
    solidify.offset = 1.0
    solidify.use_even_offset = True
    bevel = obj.modifiers.new("Soft belt edges", "BEVEL")
    bevel.width = .0007
    bevel.segments = 2
    obj["construction"] = "Close radial sample of accepted Light waist"
    obj["maximum_bridge_m"] = maximum_bridge
    return obj


def dense_panel_rows(subdivisions=7):
    dense = []
    for first, second in zip(PANEL_ROWS, PANEL_ROWS[1:]):
        for step in range(subdivisions):
            t = step / subdivisions
            t = t * t * (3.0 - 2.0 * t)
            dense.append((first[0] + (second[0] - first[0]) * t,
                          first[1] + (second[1] - first[1]) * t))
    dense.append(PANEL_ROWS[-1])
    return dense


def make_pelvic_panel(collection, segments=36):
    bvh = combined_bvh([
        "CMP_Light_LOD0_Abdomen",
        "CMP_Light_LOD0_Pelvis",
        "CMP_Light_LOD0_Thigh_L",
        "CMP_Light_LOD0_Thigh_R",
    ])
    grid = []
    maximum_gap = 0.0
    for z, width in dense_panel_rows():
        raw = []
        for column in range(segments + 1):
            x = -width + 2.0 * width * column / segments
            hit = bvh.ray_cast(Vector((x, -.50, z)), Vector((0.0, 1.0, 0.0)), 1.0)
            if hit[0] is None:
                raise RuntimeError("Pelvic panel missed host at x=%.4f z=%.4f" % (x, z))
            raw.append(hit[0])

        # Preserve the actual host curvature.  A tiny three-tap relaxation may
        # move outward by at most 2.4 mm, never inward into the body.
        row = []
        for column, point in enumerate(raw):
            left = raw[max(0, column - 1)].y
            right = raw[min(segments, column + 1)].y
            candidate = (left + point.y * 2.0 + right) / 4.0 - PANEL_OFFSET
            y = max(min(candidate, point.y - PANEL_OFFSET), point.y - .0024)
            maximum_gap = max(maximum_gap, point.y - y)
            row.append(Vector((point.x, y, point.z)))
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
    mesh = bpy.data.meshes.new("STYLE_01_KEYSTONE_PelvicPanelV2_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new("STYLE_01_KEYSTONE_PelvicPanelV2", mesh)
    collection.objects.link(obj)
    for polygon in mesh.polygons:
        polygon.use_smooth = True
    solidify = obj.modifiers.new("Body-derived girdle thickness", "SOLIDIFY")
    solidify.thickness = PANEL_THICKNESS
    solidify.offset = 1.0
    solidify.use_even_offset = True
    bevel = obj.modifiers.new("Soft girdle edges", "BEVEL")
    bevel.width = .0006
    bevel.segments = 2
    obj["construction"] = "Body-derived shallow front girdle; no profile flattening"
    obj["maximum_host_gap_m"] = maximum_gap
    obj["bottom_height_m"] = PANEL_ROWS[0][0]
    obj["center_crotch_covered"] = False
    return obj


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    collection = ensure_collection("STYLE_01_KEYSTONE_BELT_CROTCH_V2")
    belt = make_belt(collection)
    panel = make_pelvic_panel(collection)
    bpy.context.scene["hunter_revision"] = "LightKeystoneBeltCrotchV2"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "objects": [belt.name, panel.name],
        "belt_height_m": BELT_TOP - BELT_BOTTOM,
        "belt_host_offset_m": BELT_OFFSET,
        "belt_maximum_bridge_m": belt["maximum_bridge_m"],
        "panel_bottom_m": PANEL_ROWS[0][0],
        "panel_maximum_host_gap_m": panel["maximum_host_gap_m"],
        "belt_continuous_360": True,
        "v_shape_used": False,
        "center_crotch_flex_zone_armored": False,
    }
    (ARTIFACT_DIR / "metrics.json").write_text(json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_KEYSTONE_BELT_CROTCH_V2", json.dumps(main(), sort_keys=True))
