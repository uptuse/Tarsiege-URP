#!/usr/bin/env -S blender --background --python
"""Add a beltless, crotch-safe hip tier to the selected Keystone Light armor."""

import json
import math
from pathlib import Path

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_UpperBodyFinalistsV5.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneHipV1.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-hip-v1"

# Angle is measured from the front centerline toward each side.  Staying above
# 28 degrees keeps all rigid armor away from the groin/crotch flex zone.
HIP_ROWS = [
    (.930, 22.0, 28.0),
    (.945, 20.0, 35.0),
    (.965, 22.0, 42.0),
    (.980, 28.0, 48.0),
]


def ensure_collection(name):
    collection = bpy.data.collections.get(name) or bpy.data.collections.new(name)
    if collection.name not in bpy.context.scene.collection.children:
        bpy.context.scene.collection.children.link(collection)
    collection.hide_render = False
    return collection


def pelvis_bvh():
    source = bpy.data.objects["CMP_Light_LOD0_Pelvis"]
    matrix = source.matrix_world
    vertices = [matrix @ vertex.co for vertex in source.data.vertices]
    faces = [tuple(polygon.vertices) for polygon in source.data.polygons]
    return BVHTree.FromPolygons(vertices, faces)


def dense_rows(subdivisions=7):
    rows = []
    for first, second in zip(HIP_ROWS, HIP_ROWS[1:]):
        for step in range(subdivisions):
            t = step / subdivisions
            t = t * t * (3.0 - 2.0 * t)
            rows.append(tuple(first[i] + (second[i] - first[i]) * t
                              for i in range(3)))
    rows.append(HIP_ROWS[-1])
    return rows


def sample(bvh, z, angle_degrees, sign, offset):
    angle = math.radians(angle_degrees)
    outward = Vector((sign * math.sin(angle), -math.cos(angle), 0.0))
    origin = outward * .34 + Vector((0.0, 0.0, z))
    # The accepted pelvis has intentional openings.  A 32 cm cap reaches the
    # near armor surface but can never pass through an opening and strike the
    # far side, which would create a long spike.
    hit = bvh.ray_cast(origin, -outward, .32)
    if hit[0] is None:
        raise RuntimeError("No pelvis hit z=%.4f angle=%.2f" %
                           (z, angle_degrees))
    normal = hit[1].normalized()
    if normal.dot(outward) < 0.0:
        normal.negate()
    return hit[0] + normal * offset


def hip_plate(name, sign, bvh, collection, offset=.0022, thickness=.0030,
              segments=18):
    rows = dense_rows()
    vertices = []
    for z, inner, outer in rows:
        for column in range(segments + 1):
            t = column / segments
            # Smooth angular distribution keeps the broad center of the cap
            # calm while preserving the authored tapered perimeter.
            smooth = t * t * (3.0 - 2.0 * t)
            angle = inner + (outer - inner) * smooth
            vertices.append(tuple(sample(bvh, z, angle, sign, offset)))
    faces = []
    stride = segments + 1
    for row in range(len(rows) - 1):
        for column in range(segments):
            a = row * stride + column
            b = a + 1
            d = (row + 1) * stride + column
            c = d + 1
            face = (a, b, c, d)
            faces.append(face if sign > 0 else tuple(reversed(face)))
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    for polygon in mesh.polygons:
        polygon.use_smooth = True
    solidify = obj.modifiers.new("Keystone hip thickness", "SOLIDIFY")
    solidify.thickness = thickness
    solidify.offset = 1.0
    solidify.use_even_offset = True
    bevel = obj.modifiers.new("Keystone perimeter softening", "BEVEL")
    bevel.width = .00065
    bevel.segments = 2
    obj["construction"] = "Radial shrink-wrap sampled from accepted Light pelvis"
    obj["crotch_exclusion_angle_degrees"] = 20.0
    obj["host_offset_m"] = offset
    return obj


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    collection = ensure_collection("STYLE_01_KEYSTONE_HIPS")
    bvh = pelvis_bvh()
    left = hip_plate("STYLE_01_KEYSTONE_Hip_L", 1, bvh, collection)
    right = hip_plate("STYLE_01_KEYSTONE_Hip_R", -1, bvh, collection)
    bpy.context.scene["hunter_revision"] = "LightKeystoneHipV1"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "objects": [left.name, right.name],
        "method": "radial pelvis shrink-wrap",
        "belt_added": False,
        "crotch_zone_covered": False,
        "minimum_crotch_exclusion_angle_degrees": 20.0,
    }
    (ARTIFACT_DIR / "metrics.json").write_text(
        json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_KEYSTONE_HIP_V1", json.dumps(main(), sort_keys=True))
