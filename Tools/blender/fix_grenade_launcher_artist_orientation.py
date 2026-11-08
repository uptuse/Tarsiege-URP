"""Correct the artist Grenade Launcher orientation and rebuild its hand controls.

Run against FP_GrenadeLauncher_HandRig_WORKING.blend through Blender MCP. The
weapon's keyed motion stays untouched: the orientation correction uses delta rotation.
Hand placement is solved from the gameplay camera's left/right axes rather than the
weapon's axes, so reversing the weapon cannot swap the player's hands.
"""

import bpy
import math
from mathutils import Matrix, Vector


def bone_head_world(rig, name):
    return rig.matrix_world @ rig.pose.bones[name].head


def solve_shoulder(rig, side, desired_hand, reach):
    shoulder = rig.pose.bones[f"shoulder.{side}"]
    upper = rig.pose.bones[f"arm_stretch.{side}"]
    shoulder.location = (0.0, 0.0, 0.0)
    bpy.context.view_layer.update()

    def head():
        return rig.matrix_world @ upper.head

    authored = head()
    desired_shoulder = desired_hand + (authored - desired_hand).normalized() * reach
    for _ in range(12):
        base = shoulder.location.copy()
        base_head = head()
        error = desired_shoulder - base_head
        if error.length < 0.0004:
            break
        columns = []
        for axis in range(3):
            probe = base.copy()
            probe[axis] += 0.30
            shoulder.location = probe
            bpy.context.view_layer.update()
            columns.append((head() - base_head) / 0.30)
        shoulder.location = base
        bpy.context.view_layer.update()
        jacobian = Matrix((
            (columns[0].x, columns[1].x, columns[2].x),
            (columns[0].y, columns[1].y, columns[2].y),
            (columns[0].z, columns[1].z, columns[2].z),
        ))
        shoulder.location = base + jacobian.inverted_safe() @ error
        bpy.context.view_layer.update()
    shoulder["first_person_virtual_shoulder"] = True
    shoulder["virtual_shoulder_note"] = (
        "Camera-relative first-person reach origin; no visible arm scaling."
    )
    return (desired_shoulder - head()).length


def orient_palm(control, contact, desired_hand, normal, matches_local_z):
    local_y = (contact.matrix_world.translation - desired_hand).normalized()
    local_z = normal.normalized()
    if not matches_local_z:
        local_z.negate()
    local_z = (local_z - local_y * local_y.dot(local_z)).normalized()
    local_x = local_y.cross(local_z).normalized()
    rotation = Matrix((local_x, local_y, local_z)).transposed().to_4x4()
    rotation.translation = control.matrix_world.translation
    control.matrix_world = rotation


def solve_wrist(root, rig, side, wrist, desired_hand, camera_back, gun_up):
    def head():
        return bone_head_world(rig, f"hand.{side}")

    wrist.location = root.matrix_world.inverted() @ (
        desired_hand + camera_back * 0.08 + gun_up * 0.06
    )
    bpy.context.view_layer.update()
    history = []
    for _ in range(22):
        base = wrist.location.copy()
        base_head = head()
        error = desired_hand - base_head
        history.append(error.length)
        if error.length < 0.0004:
            break
        columns = []
        for axis in range(3):
            probe = base.copy()
            probe[axis] += 0.003
            wrist.location = probe
            bpy.context.view_layer.update()
            columns.append((head() - base_head) / 0.003)
        wrist.location = base
        bpy.context.view_layer.update()
        jacobian = Matrix((
            (columns[0].x, columns[1].x, columns[2].x),
            (columns[0].y, columns[1].y, columns[2].y),
            (columns[0].z, columns[1].z, columns[2].z),
        ))
        delta = jacobian.inverted_safe() @ error
        delta_world = root.matrix_world.to_3x3() @ delta
        if delta_world.length > 0.20:
            delta *= 0.20 / delta_world.length
        wrist.location = base + delta
        bpy.context.view_layer.update()
    return history


def apply():
    scene = bpy.context.scene
    scene.frame_set(1)
    root = bpy.data.objects["CTRL_Weapon_Motion"]
    rig = bpy.data.objects["RIG_Tactical_Hands"]
    camera = bpy.data.objects["CAM_Gameplay"]

    # Preserve the existing 1–72 keyed motion and correct only its base direction.
    root.delta_rotation_euler.z = math.pi
    bpy.context.view_layer.update()

    camera_axes = camera.matrix_world.to_3x3()
    player_right = (camera_axes @ Vector((1.0, 0.0, 0.0))).normalized()
    player_left = -player_right
    camera_back = (camera_axes @ Vector((0.0, 0.0, 1.0))).normalized()
    gun_up = (root.matrix_world.to_3x3() @ Vector((0.0, 0.0, 1.0))).normalized()

    for side in ("l", "r"):
        rig.pose.bones[f"arm_stretch.{side}"].ik_stretch = 0.0
        rig.pose.bones[f"forearm_stretch.{side}"].ik_stretch = 0.0
        rig.data.bones[f"hand.{side}"].inherit_scale = "NONE"

    right_contact = bpy.data.objects["CONTACT_Right_TriggerGrip"]
    left_contact = bpy.data.objects["CONTACT_Left_SupportGrip"]
    right_desired = (
        right_contact.matrix_world.translation
        + player_right * 0.060
        + camera_back * 0.020
        - gun_up * 0.072
    )
    left_desired = (
        left_contact.matrix_world.translation
        + player_left * 0.060
        + camera_back * 0.060
        + gun_up * 0.065
    )

    right_shoulder_error = solve_shoulder(rig, "r", right_desired, 0.42)
    left_shoulder_error = solve_shoulder(rig, "l", left_desired, 0.44)

    orient_palm(
        bpy.data.objects["CTRL_Palm_Right"], right_contact, right_desired,
        -player_right, True,
    )
    orient_palm(
        bpy.data.objects["CTRL_Palm_Left"], left_contact, left_desired,
        Vector((0.0, 0.0, 1.0)), False,
    )
    bpy.context.view_layer.update()

    right_history = solve_wrist(
        root, rig, "r", bpy.data.objects["CTRL_Wrist_Right"],
        right_desired, camera_back, gun_up,
    )
    left_history = solve_wrist(
        root, rig, "l", bpy.data.objects["CTRL_Wrist_Left"],
        left_desired, camera_back, gun_up,
    )

    index_end = rig.pose.bones["c_index3.r"]
    for constraint in list(index_end.constraints):
        if constraint.name == "Cleanup Trigger Finger IK":
            index_end.constraints.remove(constraint)
    finger_ik = index_end.constraints.new("IK")
    finger_ik.name = "Cleanup Trigger Finger IK"
    finger_ik.target = right_contact
    finger_ik.chain_count = 3
    finger_ik.use_rotation = False
    finger_ik.use_stretch = False
    bpy.context.view_layer.update()

    index_tip = rig.matrix_world @ index_end.tail
    metrics = {
        "right_hand_error_m": (bone_head_world(rig, "hand.r") - right_desired).length,
        "left_hand_error_m": (bone_head_world(rig, "hand.l") - left_desired).length,
        "index_error_m": (index_tip - right_contact.matrix_world.translation).length,
        "right_shoulder_error_m": right_shoulder_error,
        "left_shoulder_error_m": left_shoulder_error,
        "right_iterations": len(right_history),
        "left_iterations": len(left_history),
    }
    scene["grenade_orientation_corrected"] = True
    scene["grenade_hand_mapping"] = "GAMEPLAY_CAMERA_RELATIVE"
    scene["grenade_mapping_metrics"] = str(metrics)

    note = bpy.data.texts.get("START_HERE.txt")
    if note is not None:
        note.write(
            "\nORIENTATION FIX: weapon now points away from the player. "
            "Hands were remapped from gameplay-camera left/right axes.\n"
        )
    bpy.ops.wm.save_as_mainfile(filepath=bpy.data.filepath)
    metrics["file"] = bpy.data.filepath
    return metrics


result = apply()
