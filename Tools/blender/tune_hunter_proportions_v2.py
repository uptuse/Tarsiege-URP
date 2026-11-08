import bpy
import json
import os
from mathutils import Vector


ROOT = "/Users/koshy/Tarsiege-URP"
OUTPUT_BLEND = os.path.join(
    ROOT, "Tools/blender/generated/hunter/SK_Hunter_Light_GaleProportionTuneV2.blend")
REPORT_PATH = os.path.join(
    ROOT, "Artifacts/reviews/armor-proportions-v2/proportion_edit_report.json")
BODY_NAME = "Hunter_LOD0_BackWaistV1"
RIG_NAME = "root"
KEY_NAME = "FamilyProportions_V2"
UPPER_ARM_SCALE = 0.94
HAND_SCALE = 1.13
HIP_DROP_METERS = 0.035


def smoothstep(value):
    value = max(0.0, min(1.0, value))
    return value * value * (3.0 - 2.0 * value)


def project_t(point, start, end):
    axis = end - start
    length_squared = axis.length_squared
    if length_squared < 1e-12:
        return 0.0
    return (point - start).dot(axis) / length_squared


def group_indices(body, names):
    result = set()
    for name in names:
        group = body.vertex_groups.get(name)
        if group:
            result.add(group.index)
    return result


def vertex_weight(vertex, indices):
    if not indices:
        return 0.0
    return max((g.weight for g in vertex.groups if g.group in indices), default=0.0)


def descendants_including(rig, bone_name):
    root = rig.data.bones.get(bone_name)
    if root is None:
        return set()
    return {root.name, *(child.name for child in root.children_recursive)}


body = bpy.data.objects.get(BODY_NAME)
rig = bpy.data.objects.get(RIG_NAME)
if body is None or rig is None:
    raise RuntimeError("Current Hunter body or rig is missing")
if body.type != "MESH" or rig.type != "ARMATURE":
    raise RuntimeError("Unexpected Hunter object types")

if body.data.shape_keys is None:
    body.shape_key_add(name="Basis")
if KEY_NAME in body.data.shape_keys.key_blocks:
    raise RuntimeError(f"{KEY_NAME} already exists; start from the V1 source")

basis = body.data.shape_keys.key_blocks.get("Basis")
proportion_key = body.shape_key_add(name=KEY_NAME, from_mix=False)
proportion_key.value = 1.0
proportion_key.slider_min = 0.0
proportion_key.slider_max = 1.0

bone_to_body = body.matrix_world.inverted() @ rig.matrix_world
world_vector_to_body = body.matrix_world.inverted().to_3x3()

arm_data = {}
for side in ("l", "r"):
    shoulder_bone = rig.data.bones[f"arm_stretch.{side}"]
    elbow_bone = rig.data.bones[f"forearm_stretch.{side}"]
    hand_bone = rig.data.bones[f"hand.{side}"]
    shoulder = bone_to_body @ shoulder_bone.head_local
    elbow = bone_to_body @ elbow_bone.head_local
    wrist = bone_to_body @ hand_bone.head_local
    elbow_new = shoulder + (elbow - shoulder) * UPPER_ARM_SCALE
    delta = elbow_new - elbow

    hand_bones = descendants_including(rig, f"hand.{side}")
    upper_names = {
        f"arm_stretch.{side}", f"arm_twist.{side}", f"arm_twist_2.{side}"
    }
    forearm_names = {
        f"forearm_stretch.{side}", f"forearm_twist.{side}",
        f"forearm_twist_2.{side}"
    }
    arm_data[side] = {
        "shoulder": shoulder,
        "elbow": elbow,
        "elbow_new": elbow_new,
        "wrist": wrist,
        "wrist_new": wrist + delta,
        "delta": delta,
        "upper_indices": group_indices(body, upper_names),
        "downstream_indices": group_indices(body, forearm_names | hand_bones),
        "hand_indices": group_indices(body, hand_bones),
        "upper_bones": upper_names,
        "forearm_bones": forearm_names,
        "hand_bones": hand_bones,
    }

leg_data = {}
hip_drop_body = world_vector_to_body @ Vector((0.0, 0.0, -HIP_DROP_METERS))
for side in ("l", "r"):
    hip = bone_to_body @ rig.data.bones[f"thigh_stretch.{side}"].head_local
    knee = bone_to_body @ rig.data.bones[f"leg_stretch.{side}"].head_local
    thigh_names = {
        name for name in body.vertex_groups.keys()
        if name.endswith(f".{side}") and "thigh" in name.lower()
    }
    leg_data[side] = {
        "hip": hip,
        "knee": knee,
        "indices": group_indices(body, thigh_names),
        "bones": {
            bone.name for bone in rig.data.bones
            if bone.name.endswith(f".{side}") and "thigh" in bone.name.lower()
        },
    }

# Additive shape key: preserves CalfSlim_V1 and UpperArmorRelief_V1 as independent controls.
for vertex in body.data.vertices:
    original = basis.data[vertex.index].co.copy()
    displacement = Vector((0.0, 0.0, 0.0))

    for side, data in arm_data.items():
        upper_weight = vertex_weight(vertex, data["upper_indices"])
        downstream_weight = vertex_weight(vertex, data["downstream_indices"])
        if upper_weight > 0.0 or downstream_weight > 0.0:
            t = smoothstep(project_t(original, data["shoulder"], data["elbow"]))
            translation_weight = max(downstream_weight, upper_weight * t)
            displacement += data["delta"] * translation_weight

        hand_weight = vertex_weight(vertex, data["hand_indices"])
        if hand_weight > 0.0:
            current = original + displacement
            scaled = data["wrist_new"] + (current - data["wrist_new"]) * HAND_SCALE
            displacement += (scaled - current) * hand_weight

    for side, data in leg_data.items():
        thigh_weight = vertex_weight(vertex, data["indices"])
        if thigh_weight > 0.0:
            down_leg_t = project_t(original, data["hip"], data["knee"])
            hip_influence = 1.0 - smoothstep(down_leg_t)
            displacement += hip_drop_body * thigh_weight * hip_influence

    proportion_key.data[vertex.index].co = original + displacement


# Match the deformation landmarks in the rest rig. Only the weighted deformation chains
# are changed; unrelated controls, shins, feet, torso, and shoulders remain untouched.
armature_to_world = rig.matrix_world
world_to_armature = rig.matrix_world.inverted()

arm_local = {}
for side in ("l", "r"):
    shoulder = rig.data.bones[f"arm_stretch.{side}"].head_local.copy()
    elbow = rig.data.bones[f"forearm_stretch.{side}"].head_local.copy()
    wrist = rig.data.bones[f"hand.{side}"].head_local.copy()
    elbow_new = shoulder + (elbow - shoulder) * UPPER_ARM_SCALE
    arm_local[side] = {
        "shoulder": shoulder,
        "elbow": elbow,
        "wrist": wrist,
        "wrist_new": wrist + (elbow_new - elbow),
        "delta": elbow_new - elbow,
    }

hip_drop_armature = rig.matrix_world.inverted().to_3x3() @ Vector((0.0, 0.0, -HIP_DROP_METERS))
leg_local = {}
for side in ("l", "r"):
    leg_local[side] = {
        "hip": rig.data.bones[f"thigh_stretch.{side}"].head_local.copy(),
        "knee": rig.data.bones[f"leg_stretch.{side}"].head_local.copy(),
    }

bpy.context.view_layer.objects.active = rig
rig.select_set(True)
bpy.ops.object.mode_set(mode="EDIT")

for side, data in arm_data.items():
    local = arm_local[side]

    def map_upper(point):
        amount = smoothstep(project_t(point, local["shoulder"], local["elbow"]))
        return point + local["delta"] * amount

    def map_forearm(point):
        return point + local["delta"]

    def map_hand(point):
        return local["wrist_new"] + (point - local["wrist"]) * HAND_SCALE

    for bone_name in data["upper_bones"]:
        edit_bone = rig.data.edit_bones.get(bone_name)
        if edit_bone:
            edit_bone.head = map_upper(edit_bone.head.copy())
            edit_bone.tail = map_upper(edit_bone.tail.copy())
    for bone_name in data["forearm_bones"]:
        edit_bone = rig.data.edit_bones.get(bone_name)
        if edit_bone:
            edit_bone.head = map_forearm(edit_bone.head.copy())
            edit_bone.tail = map_forearm(edit_bone.tail.copy())
    for bone_name in data["hand_bones"]:
        edit_bone = rig.data.edit_bones.get(bone_name)
        if edit_bone:
            edit_bone.head = map_hand(edit_bone.head.copy())
            edit_bone.tail = map_hand(edit_bone.tail.copy())

for side, data in leg_data.items():
    local = leg_local[side]

    def map_thigh(point):
        down_leg_t = project_t(point, local["hip"], local["knee"])
        return point + hip_drop_armature * (1.0 - smoothstep(down_leg_t))

    for bone_name in data["bones"]:
        edit_bone = rig.data.edit_bones.get(bone_name)
        if edit_bone:
            edit_bone.head = map_thigh(edit_bone.head.copy())
            edit_bone.tail = map_thigh(edit_bone.tail.copy())

bpy.ops.object.mode_set(mode="OBJECT")
bpy.context.view_layer.update()

body["proportion_tune_version"] = "V2"
body["upper_arm_scale"] = UPPER_ARM_SCALE
body["hand_scale"] = HAND_SCALE
body["hip_drop_m"] = HIP_DROP_METERS
body["proportion_notes"] = (
    "Upper arms shortened 6%; hands enlarged 13%; hip/thigh origin lowered 3.5cm; "
    "shins, feet, shoulders, height, and CalfSlim_V1 preserved."
)

os.makedirs(os.path.dirname(REPORT_PATH), exist_ok=True)
report = {
    "source": bpy.data.filepath,
    "output": OUTPUT_BLEND,
    "body": BODY_NAME,
    "shape_key": KEY_NAME,
    "upper_arm_scale": UPPER_ARM_SCALE,
    "hand_scale": HAND_SCALE,
    "hip_drop_m": HIP_DROP_METERS,
    "preserved_shape_keys": {
        key.name: key.value for key in body.data.shape_keys.key_blocks if key.name != KEY_NAME
    },
}
with open(REPORT_PATH, "w", encoding="utf-8") as handle:
    json.dump(report, handle, indent=2)

bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)
result = report
