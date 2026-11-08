"""Build the V2 seven-state jet-hardware motion proof on approved armor.

Review-only Blender and PNG artifacts. Nothing is exported to Unity.
"""

import math
import os

import bpy
from mathutils import Vector


PROJECT = "/Users/koshy/Tarsiege-URP"
FIT_BUILDER = os.path.join(PROJECT, "Tools/blender/build_jet_hardware_armor_fit.py")
RENDER_DIR = os.path.join(PROJECT, "docs/images/jet_hardware_motion_v2")


# Load the fit builder's authoritative sources, helpers, and class measurements,
# but deliberately stop before its six-cell review board is constructed.
with open(FIT_BUILDER, "r", encoding="utf-8") as handle:
    builder_source = handle.read().split("\nclear_scene()\n", 1)[0]
exec(compile(builder_source, FIT_BUILDER, "exec"), globals())
# The imported definitions include the fit board's own output constant; restore
# this proof's independent destination after loading them.
BLEND_PATH = os.path.join(
    PROJECT, "Tools/blender/generated/jet-hardware/JetHardware_MotionProof_v2.blend"
)


def interpolate_pair(stowed_pair, fly_pair, amount):
    values = []
    for stowed_point, fly_point in zip(stowed_pair, fly_pair):
        values.append(tuple(a + (b - a) * amount for a, b in zip(stowed_point, fly_point)))
    return tuple(values)


def altered_pair(frame, index, base_pair, state):
    (root_x, root_z), (tip_x, tip_z) = base_pair
    side = -1.0 if root_x < 0.0 else 1.0
    if state == "TURN":
        # The outside bank spreads and loads; the inside bank tucks.
        bank = 1.16 if side < 0.0 else 0.72
        tip_x = root_x + (tip_x - root_x) * bank
        tip_z = root_z + (tip_z - root_z) * (1.08 if side < 0.0 else 0.76)
    elif state == "BRAKE":
        tip_x = root_x + (tip_x - root_x) * 1.28
        tip_z = root_z + (tip_z - root_z) * 0.42 + (0.045 if index <= 2 else -0.035)
    elif state == "DIVE":
        tip_x = root_x + (tip_x - root_x) * 0.30
        tip_z = root_z + (tip_z - root_z) * 1.12
    elif state == "LANDING":
        spread = 0.72 if index <= 2 else 1.18
        tip_x = root_x + (tip_x - root_x) * spread
        tip_z = root_z + (tip_z - root_z) * (0.50 if index <= 2 else 1.22)
    return ((root_x, root_z), (tip_x, tip_z))


STATES = (
    (1, "STOWED"),
    (12, "WAKE"),
    (24, "FLY"),
    (36, "TURN"),
    (48, "BRAKE"),
    (60, "DIVE"),
    (72, "LANDING"),
)


def state_pair(spec, index, state):
    stowed_pair = spec["stowed"][index]
    fly_pair = spec["half"][index]
    if state == "STOWED":
        return stowed_pair
    if state == "WAKE":
        return interpolate_pair(stowed_pair, fly_pair, 0.38)
    return altered_pair(None, index + 1, fly_pair, state)


def state_roll(spec, index, side, state):
    stowed = spec.get("stowed_rolls", (spec["stowed_roll"],) * len(spec["stowed"]))[index]
    targets = {
        "STOWED": stowed,
        "WAKE": stowed + (spec["half_roll"] - stowed) * 0.42,
        "FLY": spec["half_roll"],
        "TURN": spec["half_roll"] + (8.0 if side < 0.0 else 28.0),
        "BRAKE": 1.5,
        # Medium's broader delta plates need a shallower edge-on roll to clear
        # the approved shoulder shell throughout the interpolated dive sweep.
        "DIVE": 38.0 if abs(spec["shell_root"] - 0.090) < 0.001 else 61.0,
        "LANDING": 18.0 if index < 2 else 4.0,
    }
    return targets[state] * side


def animate_frame(frame_name, offset, collection):
    spec = CLASS_SPECS[frame_name]
    # Build one maximal mechanism per physical wing, then articulate its real pivot.
    for index, pair in enumerate(spec["half"]):
        build_wing(
            frame_name,
            "MOTION",
            index + 1,
            pair,
            offset,
            spec,
            hardware_mats[frame_name],
            collection,
        )
        pivot = bpy.data.objects[f"{frame_name}_MOTION_RollPivot_{index + 1:02d}"]
        pivot.rotation_mode = "QUATERNION"
        fly_length = (Vector((pair[1][0], 0.0, pair[1][1])) - Vector((pair[0][0], 0.0, pair[0][1]))).length
        for keyframe, state in STATES:
            state_geometry = state_pair(spec, index, state)
            (root_x, root_z), (tip_x, tip_z) = state_geometry
            root = Vector((offset[0] + root_x, spec["mount_y"] + 0.035, offset[2] + root_z))
            tip = Vector((offset[0] + tip_x, spec["mount_y"] + 0.035, offset[2] + tip_z))
            side = -1 if root_x < 0.0 else 1
            matrix = wing_basis(root, tip, state_roll(spec, index, side, state))
            location, rotation, _ = matrix.decompose()
            pivot.location = location
            pivot.rotation_quaternion = rotation
            pivot.scale = ((tip - root).length / fly_length, 1.0, 1.0)
            pivot.keyframe_insert("location", frame=keyframe)
            pivot.keyframe_insert("rotation_quaternion", frame=keyframe)
            pivot.keyframe_insert("scale", frame=keyframe)
        pivot["motion_states"] = ",".join(state for _, state in STATES)

    # Fit-board rods are frozen measurements; remove them from this articulation proof.
    for obj in list(collection.objects):
        if "_ActuatorA_" in obj.name or "_ActuatorB_" in obj.name:
            bpy.data.objects.remove(obj, do_unlink=True)


clear_scene()
os.makedirs(os.path.dirname(BLEND_PATH), exist_ok=True)
os.makedirs(RENDER_DIR, exist_ok=True)
scene = bpy.context.scene
scene.unit_settings.system = "METRIC"
scene.unit_settings.length_unit = "METERS"
world = bpy.data.worlds.new("MotionProofWorld")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.004, 0.006, 0.012, 1)
world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.18
scene.world = world

BODY_LIGHT = material("Body_Light", (0.055, 0.070, 0.085), 0.45, 0.33)
ARMOR_LIGHT = material("Armor_Light", (0.16, 0.20, 0.24), 0.72, 0.24)
BODY_MEDIUM = material("Body_Medium", (0.050, 0.055, 0.072), 0.46, 0.35)
ARMOR_MEDIUM = material("Armor_Medium", (0.13, 0.14, 0.19), 0.75, 0.25)
BODY_HEAVY = material("Body_Heavy", (0.040, 0.043, 0.050), 0.50, 0.37)
ARMOR_HEAVY = material("Armor_Heavy", (0.10, 0.095, 0.10), 0.78, 0.27)
MECHANICAL = material("Shared_Mechanical", (0.025, 0.030, 0.040), 0.86, 0.20)
ACTUATOR = material("Shared_Actuator", (0.28, 0.31, 0.34), 0.92, 0.16)
THERMAL = material("Shared_Thermal", (0.018, 0.020, 0.024), 0.34, 0.31)
THROAT = material("Shared_NozzleThroat", (0.002, 0.004, 0.006), 0.10, 0.24)
LIGHT_SHELL = material("Class_Light_BlueSteel", (0.045, 0.115, 0.155), 0.82, 0.25)
LIGHT_ACCENT = material("Class_Light_FrostKey", (0.23, 0.40, 0.45), 0.76, 0.24)
LIGHT_SIGNAL = material("Class_Light_Signal", (0.055, 0.31, 0.40), 0.36, 0.24, (0.10, 0.52, 0.66), 1.55)
MEDIUM_SHELL = material("Class_Medium_IndigoGraphite", (0.105, 0.060, 0.145), 0.80, 0.27)
MEDIUM_ACCENT = material("Class_Medium_OxideCopperKey", (0.28, 0.125, 0.052), 0.85, 0.25)
MEDIUM_SIGNAL = material("Class_Medium_Signal", (0.37, 0.14, 0.045), 0.40, 0.25, (0.68, 0.22, 0.055), 1.45)
HEAVY_SHELL = material("Class_Heavy_DarkOxblood", (0.145, 0.032, 0.029), 0.86, 0.29)
HEAVY_ACCENT = material("Class_Heavy_MutedBrassKey", (0.30, 0.18, 0.052), 0.90, 0.25)
HEAVY_SIGNAL = material("Class_Heavy_Signal", (0.40, 0.075, 0.025), 0.42, 0.26, (0.72, 0.10, 0.025), 1.35)

body_mats = {
    "LIGHT": {"body": BODY_LIGHT, "armor": ARMOR_LIGHT},
    "MEDIUM": {"body": BODY_MEDIUM, "armor": ARMOR_MEDIUM},
    "HEAVY": {"body": BODY_HEAVY, "armor": ARMOR_HEAVY},
}
hardware_mats = {
    "LIGHT": {"shell": LIGHT_SHELL, "armor": LIGHT_SHELL, "accent": LIGHT_ACCENT, "signal": LIGHT_SIGNAL, "mechanical": MECHANICAL, "actuator": ACTUATOR, "thermal": THERMAL, "throat": THROAT},
    "MEDIUM": {"shell": MEDIUM_SHELL, "armor": MEDIUM_SHELL, "accent": MEDIUM_ACCENT, "signal": MEDIUM_SIGNAL, "mechanical": MECHANICAL, "actuator": ACTUATOR, "thermal": THERMAL, "throat": THROAT},
    "HEAVY": {"shell": HEAVY_SHELL, "armor": HEAVY_SHELL, "accent": HEAVY_ACCENT, "signal": HEAVY_SIGNAL, "mechanical": MECHANICAL, "actuator": ACTUATOR, "thermal": THERMAL, "throat": THROAT},
}

root = bpy.data.collections.new("JET_HARDWARE_MOTION_PROOF_V2")
scene.collection.children.link(root)
columns = {"LIGHT": 2.25, "MEDIUM": 0.0, "HEAVY": -2.25}
for frame_name in ("LIGHT", "MEDIUM", "HEAVY"):
    collection = bpy.data.collections.new(frame_name + "_MOTION")
    root.children.link(collection)
    offset = (columns[frame_name], 0.0, 0.0)
    import_body(frame_name, "MOTION", offset, body_mats[frame_name]["body"], body_mats[frame_name]["armor"], collection)
    build_chassis(frame_name, "MOTION", offset, CLASS_SPECS[frame_name], hardware_mats[frame_name], collection)
    animate_frame(frame_name, offset, collection)
    collection["physical_wing_count"] = 2 if frame_name == "HEAVY" else 4

BACKDROP = material("MotionBackdrop", (0.008, 0.013, 0.024), 0.15, 0.60)
cube("MotionBackdrop", (0.0, -0.62, 1.25), (7.6, 0.05, 3.0), BACKDROP, root, edge=0.01)
for light_location, energy, color, size in (
    ((-3.8, 4.2, 5.8), 1050, (0.58, 0.75, 1.0), 4.0),
    ((4.5, 3.0, 3.5), 760, (1.0, 0.38, 0.16), 3.0),
    ((0.0, -2.8, 4.7), 1100, (0.16, 0.38, 0.78), 4.5),
):
    bpy.ops.object.light_add(type="AREA", location=light_location)
    light = bpy.context.object
    light.data.energy = energy
    light.data.color = color
    light.data.shape = "RECTANGLE"
    light.data.size = size
    look_at(light, (0.0, 0.0, 1.25))

bpy.ops.object.camera_add(location=(0.0, 10.0, 1.35))
camera = bpy.context.object
camera.name = "MotionProofCamera"
camera.data.type = "ORTHO"
camera.data.ortho_scale = 7.4
look_at(camera, (0.0, 0.0, 1.30))
scene.camera = camera
scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = 1600
scene.render.resolution_y = 900
scene.render.resolution_percentage = 100
scene.render.image_settings.file_format = "PNG"
scene.render.film_transparent = False
scene.frame_start = 1
scene.frame_end = 72
scene["motion_state_frames"] = "; ".join(f"{frame}:{state}" for frame, state in STATES)
scene["topology_contract"] = "Light 4 / Medium 4 / Heavy 2"
scene["proof_authority"] = "approved armor; articulated review geometry; no Unity export"

bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)
for keyframe, state in STATES:
    scene.frame_set(keyframe)
    scene.render.filepath = os.path.join(RENDER_DIR, f"{keyframe:03d}_{state.lower()}.png")
    bpy.ops.render.render(write_still=True)
scene.frame_set(24)
scene.render.filepath = os.path.join(RENDER_DIR, "024_fly.png")
bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)
