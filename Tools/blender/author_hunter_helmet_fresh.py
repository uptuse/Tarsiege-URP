"""Author a fresh sleeker Hunter helmet branch from medium/heavy proportions.

The approved v45 helmet is preserved in its own blend.  This script creates a
new body view with the old integrated head removed, then builds a clean closed
helmet shell and two keyed visor lenses.  No v45 helmet geometry is reused.
"""

import bmesh
import bpy
import math
import os
from mathutils import Matrix, Vector


REPO = "/Users/koshy/Tarsiege-URP"
OUTPUT_BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter",
    "SK_Hunter_FullBodyParityReview_FreshHelmet.blend")
BASE_BODY = "HunterParity_Undersuit"
FRESH_BODY = "HunterFresh_Body"
PREFIX = "HunterFresh_Helmet_"
RINGS = (
    # z, half-width, half-depth, fore/aft centre.  The silhouette is taller
    # than v45, medium-width, and shallower than the heavy donor.
    (152.8, 6.6, 4.85, 0.30),
    (154.7, 8.0, 6.00, 0.40),
    (158.2, 9.25, 7.25, 0.55),
    (162.8, 10.15, 8.15, 0.65),
    (167.0, 10.35, 8.35, 0.75),
    (170.8, 9.65, 8.00, 0.65),
    (173.7, 7.75, 6.80, 0.50),
    (175.5, 5.15, 4.85, 0.45),
    (176.25, 2.45, 2.35, 0.48),
)
SUPERELLIPSE_N = 3.15


def material(name, color, metallic, roughness):
    value = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    value.diffuse_color = (*color, 1.0)
    value.metallic = metallic
    value.roughness = roughness
    value.use_nodes = True
    node = value.node_tree.nodes.get("Principled BSDF")
    node.inputs["Base Color"].default_value = (*color, 1.0)
    node.inputs["Metallic"].default_value = metallic
    node.inputs["Roughness"].default_value = roughness
    return value


def clear_fresh():
    for obj in list(bpy.data.objects):
        if obj.name == FRESH_BODY or obj.name.startswith(PREFIX):
            bpy.data.objects.remove(obj, do_unlink=True)


def polygon_group_weight(obj, polygon, group_index):
    total = 0.0
    for vertex_index in polygon.vertices:
        for link in obj.data.vertices[vertex_index].groups:
            if link.group == group_index:
                total += link.weight
                break
    return total / len(polygon.vertices)


def body_without_old_head(base):
    body = base.copy()
    body.data = base.data.copy()
    body.name = FRESH_BODY
    body.data.name = FRESH_BODY + "_Mesh"
    bpy.context.scene.collection.objects.link(body)
    body.hide_viewport = False
    body.hide_render = False
    head_group = body.vertex_groups.get("head.x")
    remove = {
        polygon.index for polygon in body.data.polygons
        if polygon.center.z >= 148.0 and head_group is not None and
        polygon_group_weight(body, polygon, head_group.index) > .34
    }
    mesh = bmesh.new()
    mesh.from_mesh(body.data)
    mesh.faces.ensure_lookup_table()
    bmesh.ops.delete(mesh,
                     geom=[mesh.faces[index] for index in remove],
                     context="FACES")
    loose = [vertex for vertex in mesh.verts if not vertex.link_faces]
    if loose:
        bmesh.ops.delete(mesh, geom=loose, context="VERTS")
    mesh.to_mesh(body.data)
    mesh.free()
    body.data.update()
    return body


def add_head_rig(obj, armature):
    group = obj.vertex_groups.new(name="head.x")
    group.add(list(range(len(obj.data.vertices))), 1.0, "REPLACE")
    obj.parent = armature
    obj.matrix_parent_inverse = Matrix.Identity(4)
    obj.location = (0.0, 0.0, 0.0)
    obj.rotation_euler = (0.0, 0.0, 0.0)
    obj.scale = (1.0, 1.0, 1.0)
    modifier = obj.modifiers.new("Fresh helmet rig", "ARMATURE")
    modifier.object = armature


def shell_point(rx, ry, cy, angle):
    cosine = math.cos(angle)
    sine = math.sin(angle)
    power = 2.0 / SUPERELLIPSE_N
    x = rx * math.copysign(abs(cosine) ** power, cosine)
    y = cy + ry * math.copysign(abs(sine) ** power, sine)
    return x, y


def build_shell(armature, armor, face):
    segments = 48
    vertices = []
    for z, rx, ry, cy in RINGS:
        for index in range(segments):
            angle = math.tau * index / segments
            x, y = shell_point(rx, ry, cy, angle)
            vertices.append((x, y, z))
    faces = []
    for ring in range(len(RINGS) - 1):
        current = ring * segments
        following = (ring + 1) * segments
        for index in range(segments):
            nxt = (index + 1) % segments
            faces.append((current + index, current + nxt,
                          following + nxt, following + index))
    bottom_center = len(vertices)
    vertices.append((0.0, RINGS[0][3], RINGS[0][0]))
    top_center = len(vertices)
    vertices.append((0.0, RINGS[-1][3], 176.62))
    for index in range(segments):
        nxt = (index + 1) % segments
        faces.append((bottom_center, nxt, index))
        last = (len(RINGS) - 1) * segments
        faces.append((top_center, last + index, last + nxt))
    mesh = bpy.data.meshes.new(PREFIX + "Shell_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(PREFIX + "Shell", mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.data.materials.append(armor)
    obj.data.materials.append(face)
    # The lower frontal quadrant is a subtly distinct integrated faceplate, not
    # another floating mesh.
    for polygon in obj.data.polygons:
        polygon.use_smooth = True
        if polygon.center.y < -4.0 and polygon.center.z < 167.2:
            polygon.material_index = 1
    add_head_rig(obj, armature)
    uv = obj.data.uv_layers.new(name="UVMap")
    for loop in obj.data.loops:
        vertex = obj.data.vertices[loop.vertex_index].co
        angle = math.atan2(vertex.y, vertex.x)
        uv.data[loop.index].uv = ((angle / math.tau) % 1.0,
                                  (vertex.z - 152.8) / 23.82)
    return obj


def sampled_outline(points, samples=6):
    result = []
    for index, start in enumerate(points):
        end = points[(index + 1) % len(points)]
        for sample in range(samples):
            factor = sample / samples
            result.append((start[0] * (1.0 - factor) + end[0] * factor,
                           start[1] * (1.0 - factor) + end[1] * factor))
    return result


def ring_at_z(z):
    for index in range(len(RINGS) - 1):
        lower, upper = RINGS[index], RINGS[index + 1]
        if lower[0] <= z <= upper[0]:
            factor = (z - lower[0]) / (upper[0] - lower[0])
            return tuple(lower[value] * (1.0 - factor) + upper[value] * factor
                         for value in range(1, 4))
    return RINGS[-1][1:]


def front_depth(x, z):
    rx, ry, cy = ring_at_z(z)
    normalized = min(.9999, abs(x) / rx)
    y_fraction = max(0.0, 1.0 - normalized ** SUPERELLIPSE_N)
    return cy - ry * y_fraction ** (1.0 / SUPERELLIPSE_N)


def build_faceplate(armature, armor, name="Faceplate", outline=None,
                    proud=.24, burial=.78):
    if outline is None:
        outline = [
            (-7.35, 163.85), (7.35, 163.85), (7.20, 160.10),
            (5.85, 156.75), (3.25, 155.05), (-3.25, 155.05),
            (-5.85, 156.75), (-7.20, 160.10),
        ]
    perimeter = sampled_outline(outline, 6)
    center = Vector((sum(point[0] for point in perimeter) / len(perimeter),
                     sum(point[1] for point in perimeter) / len(perimeter)))
    scales = (1.0, .86, .72, .58, .44, .30, .16)
    rings = [
        [(center.x + (x - center.x) * scale,
          center.y + (z - center.y) * scale) for x, z in perimeter]
        for scale in scales
    ]
    outer = []
    inner = []
    for ring in rings:
        for x, z in ring:
            surface = front_depth(x, z)
            outer.append((x, surface - proud, z))
            inner.append((x, surface + burial, z))
    outer.append((center.x, front_depth(center.x, center.y) - proud,
                  center.y))
    inner.append((center.x, front_depth(center.x, center.y) + burial,
                  center.y))
    vertices = outer + inner
    offset = len(outer)
    count = len(perimeter)
    center_index = len(scales) * count
    faces = []
    for ring in range(len(scales) - 1):
        current = ring * count
        following = (ring + 1) * count
        for index in range(count):
            nxt = (index + 1) % count
            faces.append((current + index, current + nxt,
                          following + nxt, following + index))
            faces.append((offset + following + index,
                          offset + following + nxt,
                          offset + current + nxt,
                          offset + current + index))
    last = (len(scales) - 1) * count
    for index in range(count):
        nxt = (index + 1) % count
        faces.append((last + index, last + nxt, center_index))
        faces.append((offset + center_index, offset + last + nxt,
                      offset + last + index))
        faces.append((index, offset + index, offset + nxt, nxt))
    mesh = bpy.data.meshes.new(PREFIX + name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(PREFIX + name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj["fresh_inner_offset"] = offset
    obj.data.materials.append(armor)
    for polygon in obj.data.polygons:
        polygon.use_smooth = True
    add_head_rig(obj, armature)
    uv = obj.data.uv_layers.new(name="UVMap")
    for loop in obj.data.loops:
        vertex = obj.data.vertices[loop.vertex_index].co
        uv.data[loop.index].uv = ((vertex.x + 7.5) / 15.0,
                                  (vertex.z - 153.8) / 10.2)
    return obj


def build_lens(name, x_start, x_end, armature, glass):
    samples = 18
    outer = []
    inner = []
    for row in (0, 1):
        for index in range(samples):
            factor = index / (samples - 1)
            x = x_start * (1.0 - factor) + x_end * factor
            lens_factor = max(0.0, min(1.0, (abs(x) - .42) / 7.58))
            arch = math.sin(math.pi * lens_factor)
            if row == 0:
                z = 164.0 - .35 * arch + .14 * (1.0 - lens_factor)
            else:
                z = 166.45 + .45 * arch
            surface_y = front_depth(x, z)
            outer.append((x, surface_y - .29, z))
            inner.append((x, surface_y + .74, z))
    vertices = outer + inner
    offset = len(outer)
    faces = []
    # Outer and inner lens surfaces.
    for row in (0,):
        for index in range(samples - 1):
            a = row * samples + index
            b = a + 1
            c = samples + index + 1
            d = samples + index
            faces.append((a, b, c, d))
            faces.append((offset + d, offset + c, offset + b, offset + a))
    perimeter = list(range(samples)) + list(
        range(2 * samples - 1, samples - 1, -1))
    for index, current in enumerate(perimeter):
        nxt = perimeter[(index + 1) % len(perimeter)]
        faces.append((current, offset + current, offset + nxt, nxt))
    mesh = bpy.data.meshes.new(PREFIX + name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(PREFIX + name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj["fresh_inner_offset"] = offset
    obj.data.materials.append(glass)
    for polygon in obj.data.polygons:
        polygon.use_smooth = True
    add_head_rig(obj, armature)
    uv = obj.data.uv_layers.new(name="UVMap")
    for loop in obj.data.loops:
        vertex = obj.data.vertices[loop.vertex_index].co
        uv.data[loop.index].uv = ((vertex.x - x_start) / (x_end - x_start),
                                  (vertex.z - 163.7) / 3.4)
    bevel = obj.modifiers.new("Lens edge softening", "BEVEL")
    bevel.width = .08
    bevel.segments = 2
    return obj


def main():
    base = bpy.data.objects.get(BASE_BODY)
    armature = bpy.data.objects.get("root")
    if base is None or armature is None:
        raise RuntimeError("v45 review body and root armature must be loaded")
    clear_fresh()
    fresh_body = body_without_old_head(base)
    armor = material("FreshHelmet_Armor", (.24, .32, .33), .18, .46)
    face = material("FreshHelmet_Face", (.17, .24, .255), .16, .52)
    glass = material("FreshHelmet_Visor", (.006, .045, .060), .55, .14)
    shell = build_shell(armature, armor, face)
    faceplate = build_faceplate(armature, armor)
    brow = build_faceplate(
        armature, armor, name="Brow",
        outline=[
            (-8.25, 168.15), (8.25, 168.15), (8.05, 166.75),
            (3.25, 166.82), (0.0, 167.20), (-3.25, 166.82),
            (-8.05, 166.75),
        ],
        proud=.37, burial=.70)
    left = build_lens("Visor_L", -8.0, -.42, armature, glass)
    right = build_lens("Visor_R", .42, 8.0, armature, glass)

    base.hide_viewport = True
    base.hide_render = True
    for obj in bpy.data.objects:
        if obj.name.startswith("HunterParity_Plate_Helmet_"):
            obj.hide_viewport = True
            obj.hide_render = True
        if obj.name.startswith("FreshDonor_"):
            obj.hide_viewport = True
            obj.hide_render = True
    bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)
    return {
        "blend": OUTPUT_BLEND,
        "body": fresh_body.name,
        "helmet": [shell.name, faceplate.name, brow.name,
                   left.name, right.name],
        "dimensions_cm": [20.7, 17.7, 23.82],
    }


if __name__ == "__main__":
    print(main())
