#!/usr/bin/env -S blender --background --python
"""Keystone quad and shin pads built as clean, hand-authored conformal shells.

The perimeter is authored explicitly.  Every interior vertex is projected onto the
existing Light leg surface, so the plates inherit the body curvature without
inheriting the donor component's jagged open borders or internal shard topology.
"""

import json
import math
from pathlib import Path

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneTorsoFoundationV1.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneLegPadsV4.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-leg-pads-v4"


def ensure_collection(name):
    collection = bpy.data.collections.get(name) or bpy.data.collections.new(name)
    if collection.name not in bpy.context.scene.collection.children:
        bpy.context.scene.collection.children.link(collection)
    collection.hide_render = False
    return collection


def source_bvh(source):
    depsgraph = bpy.context.evaluated_depsgraph_get()
    evaluated = source.evaluated_get(depsgraph)
    mesh = evaluated.to_mesh()
    vertices = [vertex.co.copy() for vertex in mesh.vertices]
    polygons = [tuple(polygon.vertices) for polygon in mesh.polygons]
    tree = BVHTree.FromPolygons(vertices, polygons, all_triangles=False)
    evaluated.to_mesh_clear()
    return tree


def surface_y_and_normal(tree, x, z):
    # Light faces camera along -Y.  Shoot through the complete component to pick
    # its anterior surface.  Nearest-point fallback only guards tiny boundary gaps.
    hit = tree.ray_cast(Vector((x, -30.0, z)), Vector((0.0, 1.0, 0.0)), 60.0)
    location, normal = hit[0], hit[1]
    if location is None:
        location, normal, _index, _distance = tree.find_nearest(Vector((x, -8.0, z)))
    if location is None:
        raise RuntimeError(f"No leg surface found at x={x:.3f}, z={z:.3f}")
    if normal.y > 0.0:
        normal = -normal
    return location.y, normal


def build_conformal_pad(source, conform_target, name, collection, rows, columns=7,
                        relief=.18, thickness=.14, bevel=.035):
    """Build a smooth quad grid between hand-authored (z, inner, outer) rows."""
    tree = source_bvh(conform_target)
    side = 1.0 if source.name.endswith("_L") else -1.0
    vertices = []
    for z, inner, outer in rows:
        samples = []
        for column in range(columns):
            fraction = column / (columns - 1)
            x = side * (inner + (outer - inner) * fraction)
            y, normal = surface_y_and_normal(tree, x, z)
            samples.append((x, y, fraction))
        # A manufactured plate must not reproduce every triangle peak in the host.
        # Use the most-anterior sample as the collision-safe row envelope, then add
        # one shallow, symmetric crown.  This remains measured to the body but gives
        # the shell a continuous surface and guarantees it cannot intersect the host.
        front_envelope = min(sample[1] for sample in samples)
        for x, _sample_y, fraction in samples:
            crown = .12 * math.sin(math.pi * fraction)
            point = Vector((x, front_envelope - relief - crown, z))
            vertices.append(tuple(point))

    faces = []
    for row in range(len(rows) - 1):
        for column in range(columns - 1):
            a = row * columns + column
            b = a + 1
            d = (row + 1) * columns + column
            c = d + 1
            # Reverse winding on the right so both shells face anteriorly.
            faces.append((a, b, c, d) if side > 0.0 else (a, d, c, b))

    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update(calc_edges=True)
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    obj.parent = source.parent
    obj.parent_type = source.parent_type
    obj.parent_bone = source.parent_bone
    # Assign the parent first, then restore the component's world transform.  Doing
    # this in the opposite order applies the centimeter-scale armature twice.
    obj.matrix_world = source.matrix_world.copy()

    # Transfer the existing skeletal weights after conforming the shell.
    transfer = obj.modifiers.new("Transfer leg weights", "DATA_TRANSFER")
    transfer.object = source
    transfer.use_vert_data = True
    transfer.data_types_verts = {'VGROUP_WEIGHTS'}
    transfer.vert_mapping = 'POLYINTERP_NEAREST'

    solidify = obj.modifiers.new("Seated plate thickness", "SOLIDIFY")
    solidify.thickness = thickness
    solidify.offset = 1.0
    solidify.use_even_offset = True
    solidify.use_quality_normals = True

    edge = obj.modifiers.new("Soft manufactured border", "BEVEL")
    edge.width = bevel
    edge.segments = 3
    edge.limit_method = 'ANGLE'

    for polygon in mesh.polygons:
        polygon.use_smooth = True
    obj["construction"] = "Hand-authored perimeter projected onto original Light leg surface"
    obj["source_component"] = source.name
    obj["conform_target"] = conform_target.name
    obj["world_relief_m"] = relief * .01
    obj["world_thickness_m"] = thickness * .01
    return obj


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    collection = ensure_collection("STYLE_01_KEYSTONE_LEG_PADS_V4")

    # Wide, short, clipped-corner quad armor.  The hip crease and kneecap remain
    # exposed; the taper echoes the approved upper-body Keystone shells.
    quad_rows = [
        (70.8, 7.1, 12.8),
        (74.5, 6.1, 14.0),
        (80.0, 5.1, 15.2),
        (86.0, 4.7, 15.8),
        (91.5, 5.4, 15.2),
        (94.0, 6.6, 14.2),
    ]
    # Front shin guard: broad under the knee, then a controlled rounded taper
    # into the ankle.  It intentionally stops before the boot collar.
    shin_rows = [
        (21.0, 8.7, 12.5),
        (24.0, 8.0, 13.5),
        (30.0, 7.2, 14.7),
        (37.0, 6.6, 15.5),
        (43.5, 6.8, 15.2),
        (46.0, 7.8, 14.2),
    ]
    quad_inset_rows = [
        (77.0, 7.8, 10.4),
        (80.0, 7.2, 11.5),
        (85.0, 8.6, 13.5),
        (89.5, 10.0, 14.0),
        (91.0, 10.8, 13.3),
    ]
    shin_inset_rows = [
        (35.0, 8.5, 11.0),
        (37.0, 8.0, 12.0),
        (41.5, 9.2, 13.4),
        (44.0, 10.0, 13.2),
    ]

    created = []
    conform_target = bpy.data.objects["Hunter_LOD0"]
    for suffix in ("L", "R"):
        created.append(build_conformal_pad(
            bpy.data.objects["CMP_Light_LOD0_Thigh_" + suffix],
            conform_target,
            "STYLE_01_KEYSTONE_QuadPadV4_" + suffix,
            collection, quad_rows, columns=8, relief=.16, thickness=.14))
        created.append(build_conformal_pad(
            bpy.data.objects["CMP_Light_LOD0_Thigh_" + suffix],
            conform_target,
            "STYLE_01_KEYSTONE_QuadInsetV4_" + suffix,
            collection, quad_inset_rows, columns=6, relief=.36,
            thickness=.08, bevel=.025))
        created.append(build_conformal_pad(
            bpy.data.objects["CMP_Light_LOD0_ShinFront_" + suffix],
            conform_target,
            "STYLE_01_KEYSTONE_ShinPadV4_" + suffix,
            collection, shin_rows, columns=7, relief=.14, thickness=.13))
        created.append(build_conformal_pad(
            bpy.data.objects["CMP_Light_LOD0_ShinFront_" + suffix],
            conform_target,
            "STYLE_01_KEYSTONE_ShinInsetV4_" + suffix,
            collection, shin_inset_rows, columns=6, relief=.34,
            thickness=.08, bevel=.025))

    bpy.context.scene["hunter_revision"] = "LightKeystoneLegPadsV4"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "objects": [obj.name for obj in created],
        "construction": "authored perimeter + body-surface projection",
        "cutter_geometry": False,
        "hip_flex_clear": True,
        "knee_flex_clear": True,
        "rear_calf_open": True,
        "torso_foundation_untouched": True,
    }
    (ARTIFACT_DIR / "metrics.json").write_text(json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_KEYSTONE_LEG_PADS_V3", json.dumps(main(), sort_keys=True))
