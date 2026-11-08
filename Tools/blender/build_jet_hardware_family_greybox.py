"""Build the isolated V1 jet-hardware family silhouette greybox.

Run inside Blender. This file creates no Unity assets and never reads donor geometry.
"""

import math
import os

import bpy
from mathutils import Vector


PROJECT = "/Users/koshy/Tarsiege-URP"
BLEND_PATH = os.path.join(
    PROJECT, "Tools/blender/generated/jet-hardware/JetHardware_Family_Greybox_v1.blend"
)
RENDER_PATH = os.path.join(
    PROJECT, "docs/images/jet_hardware_family_greybox_v1.png"
)


def material(name, color, metallic=0.0, roughness=0.45, emission=None):
    mat = bpy.data.materials.new(name)
    mat.diffuse_color = (*color, 1.0)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if emission is not None:
        if "Emission Color" in bsdf.inputs:
            bsdf.inputs["Emission Color"].default_value = (*emission, 1.0)
            bsdf.inputs["Emission Strength"].default_value = 5.0
        else:
            bsdf.inputs["Emission"].default_value = (*emission, 1.0)
            bsdf.inputs["Emission Strength"].default_value = 5.0
    return mat


def assign(obj, mat):
    obj.data.materials.append(mat)
    return obj


def bevel(obj, amount=0.04, segments=2):
    modifier = obj.modifiers.new("ProductionEdge", "BEVEL")
    modifier.width = amount
    modifier.segments = segments
    modifier.limit_method = "ANGLE"
    modifier.angle_limit = math.radians(28.0)
    return obj


def cube(name, location, dimensions, mat, rotation=(0.0, 0.0, 0.0), edge=0.04):
    bpy.ops.mesh.primitive_cube_add(location=location, rotation=rotation)
    obj = bpy.context.object
    obj.name = name
    obj.dimensions = dimensions
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    assign(obj, mat)
    bevel(obj, min(edge, min(dimensions) * 0.22), 2)
    return obj


def cylinder(name, location, radius, depth, mat, rotation=(math.pi / 2.0, 0.0, 0.0)):
    bpy.ops.mesh.primitive_cylinder_add(
        vertices=20, radius=radius, depth=depth, location=location, rotation=rotation
    )
    obj = bpy.context.object
    obj.name = name
    assign(obj, mat)
    bevel(obj, min(radius * 0.14, depth * 0.18), 2)
    return obj


def rod_between(name, start, end, radius, mat):
    start = Vector(start)
    end = Vector(end)
    delta = end - start
    midpoint = (start + end) * 0.5
    bpy.ops.mesh.primitive_cylinder_add(
        vertices=12, radius=radius, depth=delta.length, location=midpoint
    )
    obj = bpy.context.object
    obj.name = name
    obj.rotation_mode = "QUATERNION"
    obj.rotation_quaternion = Vector((0.0, 0.0, 1.0)).rotation_difference(delta.normalized())
    assign(obj, mat)
    bevel(obj, radius * 0.16, 1)
    return obj


def wing_prism(name, root, tip, root_half, tip_half, depth, mat, heat_mat):
    root = Vector(root)
    tip = Vector(tip)
    direction = (tip - root).normalized()
    perp = Vector((-direction.z, 0.0, direction.x))
    shoulder = root + (tip - root) * 0.18
    outline = [
        root + perp * root_half * 0.72,
        shoulder + perp * root_half,
        tip + perp * tip_half,
        tip - perp * tip_half,
        shoulder - perp * root_half,
        root - perp * root_half * 0.72,
    ]
    vertices = []
    for y in (-depth * 0.5, depth * 0.5):
        vertices.extend((point.x, y, point.z) for point in outline)
    count = len(outline)
    faces = [tuple(range(count)), tuple(range(count, count * 2))[::-1]]
    for i in range(count):
        j = (i + 1) % count
        faces.append((i, j, j + count, i + count))
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    assign(obj, mat)
    bevel(obj, min(depth * 0.18, 0.045), 3)

    inner_root = root + (tip - root) * 0.22
    inner_tip = root + (tip - root) * 0.78
    rod_between(
        name + "_ThermalSpar",
        (inner_root.x, -depth * 0.58, inner_root.z),
        (inner_tip.x, -depth * 0.58, inner_tip.z),
        max(0.025, depth * 0.12),
        heat_mat,
    )
    return obj


def mannequin(prefix, x, scale, body_mat, armor_mat, mech_mat):
    cube(prefix + "_Torso", (x, 0.0, 2.35), (0.76 * scale, 0.38, 1.02 * scale), body_mat, edge=0.09)
    cube(prefix + "_ChestPlate", (x, -0.23, 2.50), (0.84 * scale, 0.12, 0.58 * scale), armor_mat, edge=0.07)
    cube(prefix + "_Pelvis", (x, 0.0, 1.67), (0.62 * scale, 0.34, 0.42 * scale), body_mat, edge=0.07)
    bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=2, radius=0.28 * scale, location=(x, 0.0, 3.22))
    head = bpy.context.object
    head.name = prefix + "_Helmet"
    head.scale = (0.82, 0.92, 1.10)
    assign(head, armor_mat)
    bevel(head, 0.025, 2)
    for side in (-1, 1):
        shoulder_x = x + side * 0.49 * scale
        cube(prefix + "_Shoulder", (shoulder_x, 0.0, 2.62), (0.34 * scale, 0.40, 0.30 * scale), armor_mat, rotation=(0.0, side * 0.10, side * 0.10), edge=0.06)
        cube(prefix + "_UpperArm", (x + side * 0.52 * scale, 0.0, 2.15), (0.24 * scale, 0.26, 0.62 * scale), body_mat, rotation=(0.0, side * 0.05, side * 0.06), edge=0.06)
        cube(prefix + "_Forearm", (x + side * 0.57 * scale, 0.0, 1.67), (0.25 * scale, 0.28, 0.50 * scale), armor_mat, rotation=(0.0, side * -0.08, side * 0.04), edge=0.05)
        cube(prefix + "_Thigh", (x + side * 0.23 * scale, 0.0, 1.16), (0.34 * scale, 0.38, 0.72 * scale), body_mat, edge=0.07)
        cube(prefix + "_Shin", (x + side * 0.24 * scale, 0.0, 0.52), (0.31 * scale, 0.42, 0.62 * scale), armor_mat, edge=0.06)
        cube(prefix + "_Foot", (x + side * 0.24 * scale, -0.09, 0.13), (0.34 * scale, 0.55, 0.22 * scale), mech_mat, edge=0.05)


def chassis(prefix, x, span, height, armor_mat, mech_mat, signal_mat):
    for side in (-1, 1):
        cube(prefix + "_Scapular_" + str(side), (x + side * span, -0.31, 2.45), (0.22, 0.18, height), armor_mat, rotation=(0.0, side * 0.08, side * -0.05), edge=0.045)
    cube(prefix + "_Keel", (x, -0.32, 2.39), (0.15, 0.15, height * 0.78), mech_mat, edge=0.035)
    cube(prefix + "_Energy", (x, -0.405, 2.43), (0.035, 0.025, height * 0.48), signal_mat, edge=0.01)


def wing_unit(prefix, index, root, tip, root_half, tip_half, depth, nozzle_radius,
              armor_mat, mech_mat, heat_mat, signal_mat):
    wing_prism(prefix + "_Wing_" + str(index), root, tip, root_half, tip_half, depth, armor_mat, heat_mat)
    root_v = Vector(root)
    tip_v = Vector(tip)
    cylinder(prefix + "_Socket_" + str(index), (root_v.x, -0.43, root_v.z), root_half * 0.42, 0.13, mech_mat)
    actuator_base_a = (root_v.x - 0.07, -0.50, root_v.z + 0.10)
    actuator_base_b = (root_v.x + 0.07, -0.50, root_v.z - 0.08)
    attach = root_v + (tip_v - root_v) * 0.22
    rod_between(prefix + "_ActuatorA_" + str(index), actuator_base_a, (attach.x, -0.52, attach.z + 0.05), 0.025, mech_mat)
    rod_between(prefix + "_ActuatorB_" + str(index), actuator_base_b, (attach.x, -0.52, attach.z - 0.05), 0.022, mech_mat)
    cylinder(prefix + "_Nozzle_" + str(index), (tip_v.x, -0.43, tip_v.z), nozzle_radius, depth * 0.72, heat_mat)
    cylinder(prefix + "_NozzleCore_" + str(index), (tip_v.x, -0.50, tip_v.z), nozzle_radius * 0.56, depth * 0.10, signal_mat)


def label(text, location):
    bpy.ops.object.text_add(location=location, rotation=(math.pi / 2.0, 0.0, 0.0))
    obj = bpy.context.object
    obj.name = "LABEL_" + text
    obj.data.body = text
    obj.data.align_x = "CENTER"
    obj.data.size = 0.25
    obj.data.extrude = 0.006
    obj.data.bevel_depth = 0.004
    assign(obj, LABEL)


def look_at(obj, point):
    direction = Vector(point) - obj.location
    obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()


for existing in list(bpy.data.objects):
    bpy.data.objects.remove(existing, do_unlink=True)

BODY = material("BodyGraphite", (0.035, 0.045, 0.060), 0.25, 0.42)
ARMOR = material("ArmorGunmetal", (0.16, 0.18, 0.21), 0.70, 0.26)
LIGHT_ARMOR = material("LightWing", (0.22, 0.25, 0.28), 0.74, 0.23)
MEDIUM_ARMOR = material("MediumWing", (0.18, 0.21, 0.25), 0.76, 0.25)
HEAVY_ARMOR = material("HeavyWing", (0.13, 0.15, 0.18), 0.80, 0.28)
MECH = material("Mechanical", (0.055, 0.065, 0.080), 0.82, 0.20)
HEAT = material("ThermalCeramic", (0.012, 0.016, 0.022), 0.18, 0.32)
SIGNAL = material("MineralSignal", (0.12, 0.36, 0.46), 0.35, 0.18, (0.35, 1.0, 1.0))
LABEL = material("Label", (0.52, 0.72, 0.78), 0.10, 0.34, (0.18, 0.45, 0.55))


def build_light(x):
    mannequin("LIGHT", x, 0.92, BODY, ARMOR, MECH)
    chassis("LIGHT", x, 0.15, 0.58, ARMOR, MECH, SIGNAL)
    units = [
        ((x - 0.18, -0.45, 2.72), (x - 0.97, -0.45, 3.10)),
        ((x + 0.18, -0.45, 2.72), (x + 0.97, -0.45, 3.10)),
        ((x - 0.16, -0.45, 2.30), (x - 0.82, -0.45, 1.82)),
        ((x + 0.16, -0.45, 2.30), (x + 0.82, -0.45, 1.82)),
    ]
    for i, (root, tip) in enumerate(units):
        wing_unit("LIGHT", i, root, tip, 0.15, 0.10, 0.16, 0.105, LIGHT_ARMOR, MECH, HEAT, SIGNAL)
    label("LIGHT // 4 BLADE TURBINES", (x, -0.08, 3.75))


def build_medium(x):
    mannequin("MEDIUM", x, 1.02, BODY, ARMOR, MECH)
    chassis("MEDIUM", x, 0.17, 0.65, ARMOR, MECH, SIGNAL)
    units = [
        ((x - 0.20, -0.45, 2.70), (x - 1.02, -0.45, 3.12)),
        ((x + 0.20, -0.45, 2.70), (x + 1.02, -0.45, 3.12)),
        ((x - 0.18, -0.45, 2.27), (x - 0.92, -0.45, 1.77)),
        ((x + 0.18, -0.45, 2.27), (x + 0.92, -0.45, 1.77)),
    ]
    for i, (root, tip) in enumerate(units):
        wing_unit("MEDIUM", i, root, tip, 0.21, 0.14, 0.20, 0.135, MEDIUM_ARMOR, MECH, HEAT, SIGNAL)
    label("MEDIUM // 4 DELTA FOILS", (x, -0.08, 3.86))


def build_heavy(x):
    mannequin("HEAVY", x, 1.18, BODY, ARMOR, MECH)
    chassis("HEAVY", x, 0.22, 0.72, ARMOR, MECH, SIGNAL)
    units = [
        ((x - 0.24, -0.46, 2.67), (x - 1.16, -0.46, 2.05)),
        ((x + 0.24, -0.46, 2.67), (x + 1.16, -0.46, 2.05)),
    ]
    for i, (root, tip) in enumerate(units):
        wing_unit("HEAVY", i, root, tip, 0.34, 0.27, 0.30, 0.225, HEAVY_ARMOR, MECH, HEAT, SIGNAL)
    label("HEAVY // 2 MACRO WINGS", (x, -0.08, 4.02))


build_light(-3.1)
build_medium(0.0)
build_heavy(3.25)

cube("Floor", (0.0, 0.4, -0.06), (10.5, 5.0, 0.10), material("FloorMat", (0.012, 0.016, 0.022), 0.12, 0.55), edge=0.01)

bpy.ops.object.light_add(type="AREA", location=(-4.5, -5.5, 6.5))
key = bpy.context.object
key.name = "CoolKey"
key.data.energy = 1450.0
key.data.shape = "RECTANGLE"
key.data.size = 5.0
key.data.color = (0.64, 0.82, 1.0)
look_at(key, (0.0, 0.0, 2.0))

bpy.ops.object.light_add(type="AREA", location=(4.8, -2.2, 4.8))
rim = bpy.context.object
rim.name = "WarmRim"
rim.data.energy = 950.0
rim.data.size = 4.0
rim.data.color = (1.0, 0.58, 0.30)
look_at(rim, (1.5, 0.0, 2.2))

bpy.ops.object.light_add(type="AREA", location=(0.0, 2.5, 5.8))
fill = bpy.context.object
fill.name = "BackFill"
fill.data.energy = 1100.0
fill.data.size = 5.5
fill.data.color = (0.40, 0.54, 0.72)
look_at(fill, (0.0, 0.0, 2.2))

bpy.ops.object.camera_add(location=(0.0, -18.0, 3.0))
camera = bpy.context.object
camera.name = "FamilyReviewCamera"
camera.data.lens = 52.0
look_at(camera, (0.0, 0.0, 2.05))
bpy.context.scene.camera = camera

scene = bpy.context.scene
scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = 1920
scene.render.resolution_y = 900
scene.render.resolution_percentage = 100
scene.render.image_settings.file_format = "PNG"
scene.render.film_transparent = False
scene.render.filepath = RENDER_PATH
if scene.world is None:
    scene.world = bpy.data.worlds.new("JetHardwareWorld")
scene.world.color = (0.006, 0.009, 0.014)
scene.view_settings.look = "AgX - Medium High Contrast"

for obj in bpy.context.scene.objects:
    obj.select_set(False)

os.makedirs(os.path.dirname(BLEND_PATH), exist_ok=True)
os.makedirs(os.path.dirname(RENDER_PATH), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)
bpy.ops.render.render(write_still=True)
bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)

print(
    "JET_HARDWARE_GREYBOX_READY",
    BLEND_PATH,
    RENDER_PATH,
    "objects=", len(bpy.context.scene.objects),
)
