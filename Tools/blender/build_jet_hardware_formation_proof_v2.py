"""Build the V2 32-Rider bowl teaser proof.

The background Riders instance the approved-armor animated V2 mechanisms. The
foreground player instances the approved Light stowed fit. Wake ribbons use one
shared material/geometry treatment and originate at the real wing emitters.
Review-only; nothing is exported to Unity.
"""

import math
import os
import random

import bpy
from mathutils import Euler, Matrix, Vector


PROJECT = "/Users/koshy/Tarsiege-URP"
MOTION_BLEND = os.path.join(
    PROJECT, "Tools/blender/generated/jet-hardware/JetHardware_MotionProof_v2.blend"
)
FIT_BLEND = os.path.join(
    PROJECT, "Tools/blender/generated/jet-hardware/JetHardware_ArmorFit_v2.blend"
)
OUTPUT_BLEND = os.path.join(
    PROJECT, "Tools/blender/generated/jet-hardware/JetHardware_FormationProof_v2.blend"
)
OUTPUT_RENDER = os.path.join(
    PROJECT, "docs/images/jet_hardware_formation_teaser_v2.png"
)


def look_at(obj, point):
    direction = Vector(point) - obj.location
    obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()


def material(name, color, metallic=0.0, roughness=0.42, emission=None, strength=1.0):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.diffuse_color = (*color, 1.0)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if emission is not None:
        bsdf.inputs["Emission Color"].default_value = (*emission, 1.0)
        bsdf.inputs["Emission Strength"].default_value = strength
    return mat


def make_bowl(collection, mat):
    size_x, size_y, steps = 34.0, 34.0, 48
    vertices = []
    faces = []
    for iy in range(steps + 1):
        y = -30.0 + (42.0 * iy / steps)
        for ix in range(steps + 1):
            x = -size_x + (2.0 * size_x * ix / steps)
            radius_term = x * x * 0.0105 + (y - 1.5) * (y - 1.5) * 0.0065
            # Broad playable bottom, rapidly rising hostile rim.
            z = -2.15 + radius_term + 0.10 * math.sin(x * 0.34) * math.sin(y * 0.23)
            vertices.append((x, y, z))
    stride = steps + 1
    for iy in range(steps):
        for ix in range(steps):
            a = iy * stride + ix
            faces.append((a, a + 1, a + stride + 1, a + stride))
    mesh = bpy.data.meshes.new("BowlTerrainMesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new("BowlTerrain", mesh)
    collection.objects.link(obj)
    obj.data.materials.append(mat)
    bevel = obj.modifiers.new("BowlMicroSoftening", "BEVEL")
    bevel.width = 0.04
    bevel.segments = 2
    return obj


def ribbon_curve(name, points, mat, collection, radius):
    curve = bpy.data.curves.new(name + "_Curve", "CURVE")
    curve.dimensions = "3D"
    curve.resolution_u = 2
    curve.bevel_depth = radius
    curve.bevel_resolution = 2
    spline = curve.splines.new("BEZIER")
    spline.bezier_points.add(len(points) - 1)
    for point, coordinate in zip(spline.bezier_points, points):
        point.co = coordinate
        point.handle_left_type = "AUTO"
        point.handle_right_type = "AUTO"
    obj = bpy.data.objects.new(name, curve)
    collection.objects.link(obj)
    obj.data.materials.append(mat)
    return obj


bpy.ops.wm.open_mainfile(filepath=MOTION_BLEND)
motion_scene = bpy.context.scene
motion_scene.frame_set(24)

# Append the exact approved Light stowed source from the fit board.
with bpy.data.libraries.load(FIT_BLEND, link=False) as (data_from, data_to):
    data_to.collections = ["LIGHT_STOWED"]
player_source = data_to.collections[0]

source_collections = {
    "LIGHT": bpy.data.collections["LIGHT_MOTION"],
    "MEDIUM": bpy.data.collections["MEDIUM_MOTION"],
    "HEAVY": bpy.data.collections["HEAVY_MOTION"],
}
source_offsets = {"LIGHT": 2.25, "MEDIUM": 0.0, "HEAVY": -2.25}
emitters = {
    frame: sorted(
        [obj for obj in collection.objects if "JetEmitter" in obj.name],
        key=lambda obj: obj.name,
    )
    for frame, collection in source_collections.items()
}

scene = motion_scene
scene.name = "JET_HARDWARE_FORMATION_PROOF_V2"
# Keep the source collections as datablocks for efficient instancing, while
# removing the motion-review stage from the active render scene.
for child in list(scene.collection.children):
    scene.collection.children.unlink(child)
for obj in list(scene.collection.objects):
    scene.collection.objects.unlink(obj)
world = bpy.data.worlds.new("FormationWorld")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.005, 0.009, 0.026, 1)
world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.11
scene.world = world
root = bpy.data.collections.new("FORMATION_PROOF")
scene.collection.children.link(root)
riders = bpy.data.collections.new("32_INCOMING_RIDERS")
root.children.link(riders)
wakes = bpy.data.collections.new("SHARED_PHYSICAL_WAKES")
root.children.link(wakes)
environment = bpy.data.collections.new("BOWL_ENVIRONMENT")
root.children.link(environment)

BOWL = material("Bowl_Basalt", (0.016, 0.021, 0.036), 0.28, 0.76)
RIM = material("Bowl_RimMineral", (0.028, 0.034, 0.050), 0.36, 0.70)
WAKE = material("Shared_Wake_Ribbon", (0.012, 0.075, 0.105), 0.20, 0.34, (0.025, 0.22, 0.31), 0.62)
PLAYER_RIM = material("Player_HeroRim", (0.10, 0.26, 0.36), 0.30, 0.28, (0.08, 0.38, 0.55), 1.25)
make_bowl(environment, BOWL)

# Foreground third-person player: exact approved Light, fully stowed.
player = bpy.data.objects.new("Foreground_Player_ThirdPerson", None)
player.instance_type = "COLLECTION"
player.instance_collection = player_source
player.matrix_world = (
    Matrix.Translation((0.0, 3.0, -2.12))
    @ Matrix.Scale(1.10, 4)
    @ Matrix.Translation((-2.35, 0.0, -2.32))
)
root.objects.link(player)

rng = random.Random(7242)
class_sequence = (["LIGHT"] * 16) + (["MEDIUM"] * 10) + (["HEAVY"] * 6)
rng.shuffle(class_sequence)
instances = []
for index, frame in enumerate(class_sequence):
    lane = index % 8
    depth = index // 8
    y = -9.5 - depth * 5.1 - rng.uniform(0.0, 2.4)
    spread = 5.4 + depth * 3.4
    x = ((lane - 3.5) / 3.5) * spread + rng.uniform(-1.2, 1.2)
    bowl_height = -2.15 + x * x * 0.0105 + (y - 1.5) * (y - 1.5) * 0.0065
    z = bowl_height + 4.0 + depth * 0.92 + rng.uniform(-1.0, 1.2)
    yaw = math.pi + rng.uniform(-0.34, 0.34)
    pitch = math.radians(rng.uniform(-22.0, -8.0))
    bank = math.radians(rng.uniform(-22.0, 22.0))
    scale = rng.uniform(0.88, 1.06)
    rotation = Euler((pitch, bank, yaw), "XYZ").to_matrix().to_4x4()
    transform = (
        Matrix.Translation((x, y, z))
        @ rotation
        @ Matrix.Scale(scale, 4)
        @ Matrix.Translation((-source_offsets[frame], 0.0, 0.0))
    )
    instance = bpy.data.objects.new(f"Incoming_{index + 1:02d}_{frame}", None)
    instance.instance_type = "COLLECTION"
    instance.instance_collection = source_collections[frame]
    instance.matrix_world = transform
    riders.objects.link(instance)
    instance["frame_class"] = frame
    instance["physical_wing_count"] = 2 if frame == "HEAVY" else 4
    instances.append(instance)

    # One shared ribbon treatment, one curve per real wing emitter. Phase and
    # length vary, but no class or team receives a different particle grammar.
    for emitter_index, emitter in enumerate(emitters[frame], 1):
        start = transform @ emitter.matrix_world.translation
        trail_length = 4.8 + depth * 1.25 + rng.uniform(-0.8, 1.6)
        end = start + Vector((rng.uniform(-0.65, 0.65), -trail_length, 2.0 + trail_length * 0.24))
        mid = start.lerp(end, 0.48) + Vector((rng.uniform(-0.40, 0.40), 0.0, rng.uniform(-0.25, 0.40)))
        ribbon_curve(
            f"Wake_{index + 1:02d}_{frame}_{emitter_index:02d}",
            (start, mid, end),
            WAKE,
            wakes,
            0.007 if frame != "HEAVY" else 0.010,
        )

# Rim monoliths and dust-catching side lights establish bowl scale without noise.
for side in (-1, 1):
    vertices = [(x, y, z) for x in (-1, 1) for y in (-1, 1) for z in (-1, 1)]
    faces = (
        (0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1),
        (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3),
    )
    mesh = bpy.data.meshes.new("BowlRimMonolithMesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    monolith = bpy.data.objects.new("BowlRimMonolith", mesh)
    monolith.name = "BowlRimMonolith"
    monolith.location = (side * 20.0, -19.0, 5.5)
    monolith.scale = (1.2, 5.8, 7.5)
    monolith.rotation_euler = (0.0, math.radians(side * 8.0), math.radians(side * 5.0))
    monolith.data.materials.append(RIM)
    environment.objects.link(monolith)

for location, energy, color, radius, target in (
    ((-15.0, -12.0, 13.0), 2100, (0.14, 0.32, 0.78), 8.0, (0.0, -14.0, 5.0)),
    ((16.0, -18.0, 10.0), 1850, (0.95, 0.19, 0.055), 7.0, (0.0, -16.0, 5.0)),
    ((0.0, 5.5, 2.8), 1150, (0.08, 0.42, 0.72), 4.0, (0.0, 2.5, -1.0)),
):
    light_data = bpy.data.lights.new("FormationArea", "AREA")
    light_data.energy = energy
    light_data.color = color
    light_data.shape = "DISK"
    light_data.size = radius
    light = bpy.data.objects.new("FormationArea", light_data)
    light.location = location
    root.objects.link(light)
    look_at(light, target)

camera_data = bpy.data.cameras.new("ThirdPerson_Teaser_Camera")
camera = bpy.data.objects.new("ThirdPerson_Teaser_Camera", camera_data)
camera.location = (0.0, 7.1, -0.15)
root.objects.link(camera)
camera.name = "ThirdPerson_Teaser_Camera"
camera.data.lens = 26.0
camera.data.sensor_width = 36.0
look_at(camera, (0.0, -14.5, 1.55))
scene.camera = camera

scene.frame_set(24)
scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = 1920
scene.render.resolution_y = 1080
scene.render.resolution_percentage = 100
scene.render.image_settings.file_format = "PNG"
scene.render.image_settings.color_mode = "RGBA"
scene.render.film_transparent = False
scene.render.filepath = OUTPUT_RENDER
scene.view_settings.look = "AgX - Medium High Contrast"
scene["rider_count"] = 32
scene["class_mix"] = "Light 16 / Medium 10 / Heavy 6"
scene["wake_contract"] = "one shared treatment; one physical source per wing; randomized phase only"
scene["foreground_player"] = "approved Light armor; stowed hardware; third-person bowl floor"
scene["review_authority"] = "teaser composition proof; not production Unity content"

os.makedirs(os.path.dirname(OUTPUT_BLEND), exist_ok=True)
os.makedirs(os.path.dirname(OUTPUT_RENDER), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)
bpy.ops.render.render(write_still=True)
bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)
