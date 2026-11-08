#!/usr/bin/env -S blender --background --python
"""Author the first manual Hunter pelvis checkpoint.

The approved reference replaces the source Hunter's long converging V ridges
with a compact, blunt codpiece and independent hip transitions.  This script
does not generate decorative patterns.  Every silhouette row below is an
explicitly authored measurement in the source mesh's centimetre space.

Input remains immutable:
    Tools/blender/generated/hunter/SK_Hunter_PBRGate.blend

Outputs are review-only derivatives until explicitly approved:
    Tools/blender/generated/hunter/SK_Hunter_PelvisV1.blend
    Assets/Meshes/Character/SK_Hunter_PelvisV1.fbx
"""

import math
import os

import bpy


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
SOURCE = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter", "SK_Hunter_PBRGate.blend")
BLEND_OUTPUT = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter", "SK_Hunter_PelvisV1.blend")
FBX_OUTPUT = os.path.join(
    REPO, "Assets", "Meshes", "Character", "SK_Hunter_PelvisV1.fbx")


def ensure_material(name, color):
    material = bpy.data.materials.get(name)
    if material is None:
        material = bpy.data.materials.new(name)
    material.diffuse_color = (*color, 1.0)
    return material


def recess_old_v(obj):
    """Sink only the front groin surface to become a true recessed substrate."""
    for vertex in obj.data.vertices:
        x, y, z = vertex.co
        if y >= -5.0 or z <= 81.0 or z >= 100.0 or abs(x) >= 22.0:
            continue

        vertical = math.sin(math.pi * (z - 81.0) / 19.0)
        lateral = max(0.0, 1.0 - abs(x) / 22.0)
        # 8-13 mm clearance under the replacement shells, fading to zero at
        # the untouched perimeter.  Positive Y is inward on this source.
        vertex.co.y += (0.80 + 0.55 * lateral) * vertical * lateral

    obj.data.update()


def lower_hip_crests(obj):
    """Remove the two tall source crests that frame the pelvis as a large V."""
    for vertex in obj.data.vertices:
        x, y, z = vertex.co
        lateral = abs(x)
        if (lateral <= 11.5 or lateral >= 31.0 or y >= 4.0 or
                z <= 98.0 or z >= 111.0):
            continue

        # The prototype's upper thigh/pelvis break stays close to the belt's
        # lower edge.  Retain a subtle 6 mm inner rise, not a pair of fins.
        inner = max(0.0, min(1.0, (20.0 - lateral) / 8.5))
        ceiling = 99.25 + 0.60 * inner
        if z > ceiling:
            vertex.co.z = ceiling + (z - ceiling) * 0.06
            vertex.co.x *= 0.992
    obj.data.update()


def add_armature_binding(obj, armature, weights):
    for group_name, weight in weights.items():
        group = obj.vertex_groups.new(name=group_name)
        group.add(range(len(obj.data.vertices)), weight, "REPLACE")
    modifier = obj.modifiers.new("Hunter rig", "ARMATURE")
    modifier.object = armature
    modifier.use_deform_preserve_volume = True
    obj.parent = armature


def build_center_mesh(name, material, armature):
    # z, half-width, front depth.  The last two rows deliberately retain a
    # broad blunt base: this is the core visual correction from the reference.
    rows = [
        (97.2, 5.8, -15.55),
        (94.3, 6.4, -15.48),
        (91.6, 5.9, -15.32),
        (88.9, 4.9, -15.10),
        (86.5, 3.9, -14.90),
        (84.9, 3.2, -14.76),
        (84.4, 2.8, -14.70),
    ]
    columns = (-1.0, -0.5, 0.0, 0.5, 1.0)
    thickness = 0.38
    vertices = []
    for back in (False, True):
        for z, half_width, depth in rows:
            for column in columns:
                x = half_width * column
                crown = 0.42 * (1.0 - column * column)
                y = depth - crown + (thickness if back else 0.0)
                vertices.append((x, y, z))

    row_width = len(columns)
    layer_size = len(rows) * row_width
    faces = []
    for layer, reverse in ((0, False), (layer_size, True)):
        for row in range(len(rows) - 1):
            for column in range(row_width - 1):
                a = layer + row * row_width + column
                quad = (a, a + 1, a + 1 + row_width, a + row_width)
                faces.append(tuple(reversed(quad)) if reverse else quad)

    # Close top, bottom, and both sides as a true watertight armor shell.
    for column in range(row_width - 1):
        faces.append((column, layer_size + column,
                      layer_size + column + 1, column + 1))
        bottom = (len(rows) - 1) * row_width + column
        faces.append((bottom + 1, layer_size + bottom + 1,
                      layer_size + bottom, bottom))
    for row in range(len(rows) - 1):
        left = row * row_width
        right = left + row_width - 1
        faces.append((left + row_width, layer_size + left + row_width,
                      layer_size + left, left))
        faces.append((right, layer_size + right,
                      layer_size + right + row_width, right + row_width))

    mesh = bpy.data.meshes.new(name + "Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.materials.append(material)
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    add_armature_binding(obj, armature, {"root.x": 0.82, "spine_01.x": 0.18})
    bevel = obj.modifiers.new("Reference edge roll", "BEVEL")
    bevel.width = 0.24
    bevel.segments = 3
    return obj


def build_side_mesh(name, side, material, armature):
    # z, inner x, outer x, front depth.  Nearly level lower rows prevent the
    # side guards from recreating the rejected V silhouette.
    rows = [
        (97.0, 6.9, 11.4, -14.82),
        (94.3, 7.2, 12.4, -14.72),
        (92.0, 7.0, 12.3, -14.56),
        (90.2, 6.6, 11.7, -14.42),
        (89.0, 6.1, 10.6, -14.32),
        (88.6, 5.8, 9.6, -14.28),
    ]
    across = (0.0, 0.5, 1.0)
    thickness = 0.34
    vertices = []
    for back in (False, True):
        for z, inner, outer, depth in rows:
            for t in across:
                x = (inner + (outer - inner) * t) * side
                crown = 0.24 * math.sin(math.pi * t)
                y = depth - crown + (thickness if back else 0.0)
                vertices.append((x, y, z))

    row_width = len(across)
    layer_size = len(rows) * row_width
    faces = []
    for layer, reverse in ((0, side < 0), (layer_size, side > 0)):
        for row in range(len(rows) - 1):
            for column in range(row_width - 1):
                a = layer + row * row_width + column
                quad = (a, a + 1, a + 1 + row_width, a + row_width)
                faces.append(tuple(reversed(quad)) if reverse else quad)
    for column in range(row_width - 1):
        faces.append((column, layer_size + column,
                      layer_size + column + 1, column + 1))
        bottom = (len(rows) - 1) * row_width + column
        faces.append((bottom + 1, layer_size + bottom + 1,
                      layer_size + bottom, bottom))
    for row in range(len(rows) - 1):
        inner = row * row_width
        outer = inner + row_width - 1
        faces.append((inner + row_width, layer_size + inner + row_width,
                      layer_size + inner, inner))
        faces.append((outer, layer_size + outer,
                      layer_size + outer + row_width, outer + row_width))

    mesh = bpy.data.meshes.new(name + "Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.materials.append(material)
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    thigh = "thigh_stretch.l" if side > 0 else "thigh_stretch.r"
    add_armature_binding(obj, armature, {"root.x": 0.72, thigh: 0.28})
    bevel = obj.modifiers.new("Reference edge roll", "BEVEL")
    bevel.width = 0.22
    bevel.segments = 3
    return obj


def build_gasket(name, side, material, armature):
    # A recessed flexible channel, explicitly separated from both hard plates.
    rows = [
        (96.6, 6.05, 6.55, -14.48),
        (93.8, 6.52, 6.86, -14.39),
        (91.2, 6.10, 6.58, -14.23),
        (88.7, 5.12, 5.88, -14.05),
        (85.3, 3.55, 4.48, -13.82),
    ]
    vertices = []
    for z, inner, outer, y in rows:
        vertices.extend(((inner * side, y, z), (outer * side, y, z)))
    faces = []
    for row in range(len(rows) - 1):
        quad = (row * 2, row * 2 + 1, row * 2 + 3, row * 2 + 2)
        faces.append(tuple(reversed(quad)) if side < 0 else quad)
    mesh = bpy.data.meshes.new(name + "Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.materials.append(material)
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    thigh = "thigh_stretch.l" if side > 0 else "thigh_stretch.r"
    add_armature_binding(obj, armature, {"root.x": 0.78, thigh: 0.22})
    solidify = obj.modifiers.new("Gasket thickness", "SOLIDIFY")
    solidify.thickness = 0.18
    bevel = obj.modifiers.new("Gasket edge roll", "BEVEL")
    bevel.width = 0.13
    bevel.segments = 2
    return obj


def duplicate_lod(source, name, ratio):
    duplicate = source.copy()
    duplicate.data = source.data.copy()
    duplicate.name = name
    bpy.context.collection.objects.link(duplicate)
    if ratio < 1.0:
        decimate = duplicate.modifiers.new("LOD reduction", "DECIMATE")
        decimate.ratio = ratio
    return duplicate


def main():
    if not os.path.isfile(SOURCE):
        raise RuntimeError("Missing immutable rollback source: " + SOURCE)
    bpy.ops.wm.open_mainfile(filepath=SOURCE)
    armature = bpy.data.objects["root"]

    # The approved pelvis direction has no utility belt.  Remove every belt
    # LOD from this review derivative while preserving the immutable source.
    for obj in list(bpy.data.objects):
        if obj.name.startswith("HunterBelt_LOD"):
            bpy.data.objects.remove(obj, do_unlink=True)

    for lod in range(3):
        body = bpy.data.objects["Hunter_LOD%d" % lod]
        lower_hip_crests(body)
        recess_old_v(body)

    panel_material = ensure_material("HunterPanel", (0.32, 0.37, 0.42))
    seam_material = ensure_material("HunterSeam", (0.025, 0.032, 0.038))

    authored = [
        build_center_mesh("HunterPanel_PelvisCenter_LOD0", panel_material, armature),
        build_side_mesh("HunterPanel_PelvisLeft_LOD0", 1.0, panel_material, armature),
        build_side_mesh("HunterPanel_PelvisRight_LOD0", -1.0, panel_material, armature),
        build_gasket("HunterSeam_PelvisLeft_LOD0", 1.0, seam_material, armature),
        build_gasket("HunterSeam_PelvisRight_LOD0", -1.0, seam_material, armature),
    ]
    for source in authored:
        stem = source.name[:-1]
        duplicate_lod(source, stem + "1", 0.68)
        duplicate_lod(source, stem + "2", 0.42)

    bpy.ops.wm.save_as_mainfile(filepath=BLEND_OUTPUT)
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.export_scene.fbx(
        filepath=FBX_OUTPUT,
        use_selection=True,
        apply_scale_options="FBX_SCALE_ALL",
        bake_space_transform=False,
        object_types={"ARMATURE", "MESH"},
        use_mesh_modifiers=True,
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
        primary_bone_axis="Y",
        secondary_bone_axis="X",
        armature_nodetype="NULL",
        bake_anim=False,
        path_mode="STRIP",
    )
    print("WROTE", BLEND_OUTPUT)
    print("WROTE", FBX_OUTPUT)


if __name__ == "__main__":
    main()
