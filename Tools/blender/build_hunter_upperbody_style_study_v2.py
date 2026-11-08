#!/usr/bin/env -S blender --background --python
"""Build ten conformal Medium-family upper-body styles for Light armor.

Medium's plate hierarchy supplies the footprint language.  Every candidate
surface is sampled directly from the accepted Light V12 body, offset 0.8 mm,
then given a restrained 2.4-3.2 mm shell.  Conformality is therefore guaranteed
by construction; no donor triangle can jump to an arm or float over the torso.
"""

import json
from pathlib import Path

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_ComponentLibraryV1.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_UpperBodyStyleStudyV2.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/upperbody-style-study-v2"
METRICS = ARTIFACT_DIR / "metrics.json"
HOST_OFFSET = 0.0008


STYLES = {
    "01_keystone": [
        ("central", "ChestKeystone", [(1.29, .095), (1.34, .165), (1.42, .185), (1.48, .135)], .0032),
        ("central", "AbdomenKey", [(1.08, .045), (1.15, .070), (1.23, .080), (1.27, .050)], .0026),
    ],
    "02_rib_sweep": [
        ("side", "UpperRibs", [(1.27, .070, .145), (1.35, .085, .195), (1.45, .105, .190)], .0028),
        ("side", "LowerRibs", [(1.06, .070, .120), (1.14, .075, .150), (1.22, .085, .160)], .0025),
    ],
    "03_compact_cuirass": [
        ("central", "CompactCuirass", [(1.34, .105), (1.38, .175), (1.45, .185), (1.49, .125)], .0032),
    ],
    "04_double_rib": [
        ("side", "UpperBand", [(1.36, .045, .165), (1.40, .055, .195), (1.44, .080, .180)], .0026),
        ("side", "LowerBand", [(1.25, .050, .145), (1.29, .060, .185), (1.33, .075, .170)], .0025),
    ],
    "05_shoulder_bridge": [
        ("central", "CollarBridge", [(1.40, .095), (1.45, .190), (1.49, .150)], .0028),
        ("side", "ClavicleTabs", [(1.35, .120, .175), (1.40, .115, .205), (1.45, .135, .195)], .0025),
    ],
    "06_abdominal_spine": [
        ("central", "SpineLow", [(1.03, .035), (1.09, .055), (1.14, .050)], .0025),
        ("central", "SpineMid", [(1.15, .040), (1.20, .065), (1.25, .055)], .0026),
        ("central", "SpineHigh", [(1.27, .045), (1.33, .080), (1.38, .060)], .0027),
        ("central", "ChestSeal", [(1.40, .070), (1.45, .125), (1.48, .090)], .0027),
    ],
    "07_high_mantle": [
        ("side", "MantleWings", [(1.36, .080, .165), (1.42, .070, .205), (1.48, .100, .190)], .0029),
        ("central", "MantleLock", [(1.41, .055), (1.46, .110), (1.49, .075)], .0027),
    ],
    "08_low_bastion": [
        ("central", "LowerCuirass", [(1.22, .070), (1.27, .150), (1.34, .180), (1.38, .120)], .0030),
        ("side", "WaistGuards", [(1.03, .065, .110), (1.10, .075, .145), (1.18, .085, .150)], .0026),
    ],
    "09_three_tier": [
        ("central", "TierHigh", [(1.41, .080), (1.45, .170), (1.49, .120)], .0027),
        ("central", "TierMid", [(1.31, .060), (1.35, .155), (1.39, .120)], .0026),
        ("central", "TierLow", [(1.21, .045), (1.25, .125), (1.29, .095)], .0025),
    ],
    "10_family_full": [
        ("central", "FamilyChest", [(1.30, .075), (1.35, .155), (1.43, .180), (1.49, .120)], .0030),
        ("side", "FamilyRibs", [(1.25, .085, .145), (1.33, .105, .190), (1.42, .125, .195)], .0026),
        ("central", "FamilyAbdomen", [(1.06, .035), (1.13, .065), (1.21, .075), (1.27, .050)], .0026),
        ("side", "FamilyWaist", [(1.04, .065, .105), (1.11, .075, .135), (1.19, .085, .145)], .0024),
    ],
}


def ensure_collection(name, parent=None):
    collection = bpy.data.collections.get(name)
    if collection is None:
        collection = bpy.data.collections.new(name)
    if parent is None:
        if collection.name not in bpy.context.scene.collection.children:
            bpy.context.scene.collection.children.link(collection)
    elif collection.name not in parent.children:
        parent.children.link(collection)
    return collection


def build_host_bvh():
    # Restrict projection to the torso.  Casting against the intact full body
    # can select a shoulder at broad upper-chest coordinates and creates the
    # classic long kitbash spike between two unrelated surface depths.
    sources = [
        bpy.data.objects["CMP_Light_LOD0_Chest"],
        bpy.data.objects["CMP_Light_LOD0_Abdomen"],
    ]
    vertices = []
    faces = []
    for source in sources:
        base = len(vertices)
        vertices.extend(vertex.co * 0.01 for vertex in source.data.vertices)
        faces.extend(tuple(base + index for index in polygon.vertices)
                     for polygon in source.data.polygons)
    return BVHTree.FromPolygons(vertices, faces)


def sample_front(bvh, x, z, host_offset=HOST_OFFSET):
    hit = bvh.ray_cast(Vector((x, -0.50, z)), Vector((0.0, 1.0, 0.0)), 1.0)
    if hit[0] is None:
        raise RuntimeError("No Light torso hit at x=%.4f z=%.4f" % (x, z))
    point = hit[0]
    return Vector((x, point.y - host_offset, z))


def front_halfwidth(bvh, z):
    """Find the contiguous front torso width at a given height."""
    last = 0.0
    for step in range(1, 126):
        x = step * 0.002
        hit = bvh.ray_cast(Vector((x, -0.50, z)), Vector((0.0, 1.0, 0.0)), 1.0)
        if hit[0] is None:
            break
        last = x
    return max(0.015, last - 0.0025)


def densify_rows(rows, subdivisions=8):
    dense = []
    for first, second in zip(rows, rows[1:]):
        for step in range(subdivisions):
            t = step / subdivisions
            t = t * t * (3.0 - 2.0 * t)
            dense.append(tuple(
                first[index] + (second[index] - first[index]) * t
                for index in range(3)))
    dense.append(rows[-1])
    return dense


def make_rows_object(name, rows, bvh, collection, thickness, segments=10,
                     host_offset=HOST_OFFSET):
    rows = densify_rows(rows)
    adjusted_rows = []
    for z, x_min, x_max in rows:
        limit = front_halfwidth(bvh, z)
        if x_min < 0.0 < x_max:
            x_min = max(x_min, -limit)
            x_max = min(x_max, limit)
        elif x_min >= 0.0:
            x_max = min(x_max, limit)
            x_min = min(x_min, x_max - 0.004)
            x_min = max(0.0, x_min)
        else:
            x_min = max(x_min, -limit)
            x_max = max(x_max, x_min + 0.004)
            x_max = min(0.0, x_max)
        adjusted_rows.append((z, x_min, x_max))

    # Start from exact front-surface samples, then build a smooth outward-only
    # envelope.  The Light torso contains intentional 1-2 cm armor steps; a
    # connected overlay must bridge those steps gradually or its side walls
    # become spikes.  The clamp guarantees the envelope never goes behind the
    # sampled host and limits any local bridge to 12 mm.
    grid = []
    for z, x_min, x_max in adjusted_rows:
        row = []
        for index in range(segments + 1):
            t = index / segments
            x = x_min + (x_max - x_min) * t
            row.append(sample_front(bvh, x, z, host_offset))
        grid.append(row)
    raw_y = [[point.y for point in row] for row in grid]
    smooth_y = [row[:] for row in raw_y]
    for _iteration in range(18):
        updated = [row[:] for row in smooth_y]
        for row in range(len(grid)):
            for column in range(segments + 1):
                values = [smooth_y[row][column], smooth_y[row][column]]
                if row > 0:
                    values.append(smooth_y[row - 1][column])
                if row + 1 < len(grid):
                    values.append(smooth_y[row + 1][column])
                if column > 0:
                    values.append(smooth_y[row][column - 1])
                if column < segments:
                    values.append(smooth_y[row][column + 1])
                candidate = sum(values) / len(values)
                candidate = min(candidate, raw_y[row][column])
                candidate = max(candidate, raw_y[row][column] - .012)
                updated[row][column] = candidate
        smooth_y = updated
    vertices = []
    for row_index, row in enumerate(grid):
        for column, point in enumerate(row):
            vertices.append((point.x, smooth_y[row_index][column], point.z))
    max_bridge = max(
        raw_y[row][column] - smooth_y[row][column]
        for row in range(len(grid))
        for column in range(segments + 1))
    faces = []
    stride = segments + 1
    for row in range(len(rows) - 1):
        for column in range(segments):
            a = row * stride + column
            b = a + 1
            d = (row + 1) * stride + column
            c = d + 1
            faces.append((a, b, c, d))
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    for polygon in mesh.polygons:
        polygon.use_smooth = True
    solidify = obj.modifiers.new("Conformal family thickness", "SOLIDIFY")
    solidify.thickness = thickness
    solidify.offset = 1.0
    solidify.use_even_offset = True
    obj["host_offset_m"] = host_offset
    obj["max_envelope_bridge_m"] = max_bridge
    obj["construction"] = "Light-host surface sample; Medium-family footprint"
    return obj


def central_plate(style, label, rows, bvh, collection, thickness,
                  host_offset=HOST_OFFSET):
    converted = [(z, -width, width) for z, width in rows]
    return [make_rows_object(
        "STYLE_%s_%s" % (style.upper(), label), converted,
        bvh, collection, thickness, segments=36, host_offset=host_offset)]


def side_plates(style, label, rows, bvh, collection, thickness,
                host_offset=HOST_OFFSET):
    positive = [(z, inner, outer) for z, inner, outer in rows]
    negative = [(z, -outer, -inner) for z, inner, outer in rows]
    return [
        make_rows_object("STYLE_%s_%s_L" % (style.upper(), label),
                         positive, bvh, collection, thickness, segments=18,
                         host_offset=host_offset),
        make_rows_object("STYLE_%s_%s_R" % (style.upper(), label),
                         negative, bvh, collection, thickness, segments=18,
                         host_offset=host_offset),
    ]


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    bvh = build_host_bvh()
    root = ensure_collection("LIGHT_UPPERBODY_STYLE_STUDY_V2")
    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "method": "Medium-family footprint sampled directly from Light V12 host",
        "host_offset_m": HOST_OFFSET,
        "styles": {},
    }
    for style, definitions in STYLES.items():
        collection = ensure_collection("STYLE_" + style.upper(), root)
        collection.hide_render = style != "01_keystone"
        objects = []
        for definition in definitions:
            kind, label, rows, thickness = definition[:4]
            host_offset = definition[4] if len(definition) > 4 else HOST_OFFSET
            if kind == "central":
                objects.extend(central_plate(
                    style, label, rows, bvh, collection, thickness, host_offset))
            else:
                objects.extend(side_plates(
                    style, label, rows, bvh, collection, thickness, host_offset))
        report["styles"][style] = {
            "objects": [obj.name for obj in objects],
            "plate_count": len(objects),
            "thickness_range_m": [
                min(definition[3] for definition in definitions),
                max(definition[3] for definition in definitions),
            ],
            "maximum_host_clearance_m": max(
                obj["host_offset_m"] + obj["max_envelope_bridge_m"]
                for obj in objects),
        }
    bpy.context.scene["hunter_revision"] = "LightUpperBodyStyleStudyV2"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    METRICS.write_text(json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_UPPERBODY_STYLE_STUDY_V2", json.dumps(main(), sort_keys=True))
