"""Fix Mortar orientation and author the Blaster's one-hand/reload-slap layout.

Run through Blender MCP against either artist working file. The active filepath
selects the appropriate operation, and the result is saved back to that working copy.
"""

import bpy
import math
from mathutils import Matrix, Vector


def bone_head_world(rig, name):
    return rig.matrix_world @ rig.pose.bones[name].head


def camera_axes(camera):
    axes = camera.matrix_world.to_3x3()
    player_right = (axes @ Vector((1.0, 0.0, 0.0))).normalized()
    player_left = -player_right
    camera_back = (axes @ Vector((0.0, 0.0, 1.0))).normalized()
    camera_forward = -camera_back
    return player_right, player_left, camera_back, camera_forward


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
        "Camera-relative first-person reach origin; visible arm remains unscaled."
    )
    return (desired_shoulder - head()).length


def orient_palm(control, contact_world, desired_hand, palm_normal, matches_local_z):
    local_y = (contact_world - desired_hand).normalized()
    local_z = palm_normal.normalized()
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


def ensure_index_trigger_ik(rig, target):
    index_end = rig.pose.bones["c_index3.r"]
    for constraint in list(index_end.constraints):
        if constraint.name == "Cleanup Trigger Finger IK":
            index_end.constraints.remove(constraint)
    constraint = index_end.constraints.new("IK")
    constraint.name = "Cleanup Trigger Finger IK"
    constraint.target = target
    constraint.chain_count = 3
    constraint.use_rotation = False
    constraint.use_stretch = False
    bpy.context.view_layer.update()
    return (rig.matrix_world @ index_end.tail - target.matrix_world.translation).length


def prepare_rig(rig):
    for side in ("l", "r"):
        rig.pose.bones[f"arm_stretch.{side}"].ik_stretch = 0.0
        rig.pose.bones[f"forearm_stretch.{side}"].ik_stretch = 0.0
        rig.data.bones[f"hand.{side}"].inherit_scale = "NONE"


def solve_right_hand(root, rig, camera, contact):
    player_right, _, camera_back, _ = camera_axes(camera)
    gun_up = (root.matrix_world.to_3x3() @ Vector((0.0, 0.0, 1.0))).normalized()
    desired = (
        contact.matrix_world.translation
        + player_right * 0.060
        + camera_back * 0.020
        - gun_up * 0.072
    )
    shoulder_error = solve_shoulder(rig, "r", desired, 0.42)
    orient_palm(
        bpy.data.objects["CTRL_Palm_Right"], contact.matrix_world.translation,
        desired, -player_right, True,
    )
    bpy.context.view_layer.update()
    history = solve_wrist(
        root, rig, "r", bpy.data.objects["CTRL_Wrist_Right"],
        desired, camera_back, gun_up,
    )
    return {
        "desired": desired,
        "hand_error_m": (bone_head_world(rig, "hand.r") - desired).length,
        "shoulder_error_m": shoulder_error,
        "iterations": len(history),
    }


def apply_mortar(scene, root, rig, camera):
    scene.frame_set(1)
    root.delta_rotation_euler.z = math.pi
    bpy.context.view_layer.update()
    prepare_rig(rig)

    right_contact = bpy.data.objects["CONTACT_Right_TriggerGrip"]
    left_contact = bpy.data.objects["CONTACT_Left_SupportGrip"]
    right = solve_right_hand(root, rig, camera, right_contact)

    _, player_left, camera_back, camera_forward = camera_axes(camera)
    gun_up = (root.matrix_world.to_3x3() @ Vector((0.0, 0.0, 1.0))).normalized()
    left_desired = (
        left_contact.matrix_world.translation
        + player_left * 0.060
        + camera_back * 0.045
        + gun_up * 0.025
    )
    left_shoulder_error = solve_shoulder(rig, "l", left_desired, 0.44)
    # The Mortar support palm faces downrange/away from the player while gripping
    # the body, matching the requested silhouette rather than an upward cradle.
    orient_palm(
        bpy.data.objects["CTRL_Palm_Left"], left_contact.matrix_world.translation,
        left_desired, camera_forward, False,
    )
    bpy.context.view_layer.update()
    left_history = solve_wrist(
        root, rig, "l", bpy.data.objects["CTRL_Wrist_Left"],
        left_desired, camera_back, gun_up,
    )
    index_error = ensure_index_trigger_ik(rig, right_contact)

    scene["mortar_orientation_corrected"] = True
    scene["mortar_hand_mapping"] = "GAMEPLAY_CAMERA_RELATIVE"
    return {
        "mode": "mortar",
        "right_hand_error_m": right["hand_error_m"],
        "left_hand_error_m": (bone_head_world(rig, "hand.l") - left_desired).length,
        "index_error_m": index_error,
        "right_shoulder_error_m": right["shoulder_error_m"],
        "left_shoulder_error_m": left_shoulder_error,
        "left_iterations": len(left_history),
    }


def set_left_fingers(rig, open_amount, frame):
    for finger in ("index", "middle", "ring", "pinky"):
        for segment, curve in ((1, 0.10), (2, 0.16), (3, 0.12)):
            bone = rig.pose.bones.get(f"c_{finger}{segment}.l")
            if bone is not None:
                bone.rotation_mode = "XYZ"
                bone.rotation_euler.x = curve * open_amount
                bone.keyframe_insert("rotation_euler", frame=frame)
    for segment, curve in ((1, -0.10), (2, -0.12), (3, -0.08)):
        bone = rig.pose.bones.get(f"c_thumb{segment}.l")
        if bone is not None:
            bone.rotation_mode = "XYZ"
            bone.rotation_euler.y = curve * open_amount
            bone.keyframe_insert("rotation_euler", frame=frame)


def key_left_pose(root, rig, camera, contact, frame, desired, palm_normal, reach):
    scene = bpy.context.scene
    scene.frame_set(frame)
    bpy.context.view_layer.update()
    _, _, camera_back, _ = camera_axes(camera)
    gun_up = (root.matrix_world.to_3x3() @ Vector((0.0, 0.0, 1.0))).normalized()
    shoulder_error = solve_shoulder(rig, "l", desired, reach)
    palm = bpy.data.objects["CTRL_Palm_Left"]
    wrist = bpy.data.objects["CTRL_Wrist_Left"]
    orient_palm(palm, contact, desired, palm_normal, False)
    bpy.context.view_layer.update()
    history = solve_wrist(root, rig, "l", wrist, desired, camera_back, gun_up)
    shoulder = rig.pose.bones["shoulder.l"]
    shoulder.keyframe_insert("location", frame=frame)
    wrist.keyframe_insert("location", frame=frame)
    palm.keyframe_insert("location", frame=frame)
    if palm.rotation_mode == "QUATERNION":
        palm.keyframe_insert("rotation_quaternion", frame=frame)
    else:
        palm.keyframe_insert("rotation_euler", frame=frame)
    set_left_fingers(rig, 1.0, frame)
    return {
        "frame": frame,
        "hand_error_m": (bone_head_world(rig, "hand.l") - desired).length,
        "shoulder_error_m": shoulder_error,
        "iterations": len(history),
    }


def apply_blaster(scene, root, rig, camera):
    scene.frame_set(1)
    root.delta_rotation_euler.z = 0.0
    bpy.context.view_layer.update()
    prepare_rig(rig)
    right_contact = bpy.data.objects["CONTACT_Right_TriggerGrip"]
    right = solve_right_hand(root, rig, camera, right_contact)
    index_error = ensure_index_trigger_ik(rig, right_contact)

    slap = bpy.data.objects.get("CONTACT_Left_ReloadSlap")
    old_contact = bpy.data.objects.get("CONTACT_Left_SupportGrip")
    if slap is None and old_contact is not None:
        old_contact.name = "CONTACT_Left_ReloadSlap"
        slap = old_contact
    if slap is None:
        raise RuntimeError("Blaster left-hand contact control is missing")
    slap.location = (0.041, 0.020, 0.030)
    slap.empty_display_type = "CUBE"
    slap.empty_display_size = 0.024
    slap["contact_role"] = "RELOAD_SLAP_ONLY"
    slap["contact_note"] = "Left hand appears only for the reload slap; no idle support hand."

    # Remove any previous reload keys before rebuilding a clean, editable beat.
    for datablock in (
        bpy.data.objects["CTRL_Wrist_Left"],
        bpy.data.objects["CTRL_Palm_Left"],
        rig,
    ):
        if datablock.animation_data is not None:
            datablock.animation_data_clear()

    player_right, player_left, camera_back, _ = camera_axes(camera)
    player_right = player_right  # Named explicitly for readability beside player_left.
    metrics = []
    for frame, phase in ((1, "idle"), (36, "idle"), (42, "windup"),
                         (48, "approach"), (52, "contact"), (55, "follow"),
                         (60, "retract"), (66, "idle"), (72, "idle")):
        scene.frame_set(frame)
        bpy.context.view_layer.update()
        _, player_left, camera_back, _ = camera_axes(camera)
        contact_world = slap.matrix_world.translation
        if phase == "idle":
            desired = camera.matrix_world.translation + camera_back * 0.34 + player_left * 0.24
            palm_normal = -player_left
            reach = 0.28
        elif phase == "windup":
            desired = contact_world + player_left * 0.28 + camera_back * 0.12 + Vector((0, 0, 0.10))
            palm_normal = -player_left
            reach = 0.40
        elif phase == "approach":
            desired = contact_world + player_left * 0.15 + camera_back * 0.045 + Vector((0, 0, 0.035))
            palm_normal = -player_left
            reach = 0.42
        elif phase == "contact":
            desired = contact_world + player_left * 0.075 + camera_back * 0.012
            palm_normal = -player_left
            reach = 0.42
        elif phase == "follow":
            desired = contact_world + player_left * 0.060 - camera_back * 0.015 - Vector((0, 0, 0.012))
            palm_normal = -player_left
            reach = 0.42
        else:
            desired = contact_world + player_left * 0.22 + camera_back * 0.10 + Vector((0, 0, 0.06))
            palm_normal = -player_left
            reach = 0.40
        entry = key_left_pose(
            root, rig, camera, contact_world, frame, desired, palm_normal, reach,
        )
        entry["phase"] = phase
        metrics.append(entry)

    # Fast approach/contact, softer wind-up and retraction.
    for datablock in (bpy.data.objects["CTRL_Wrist_Left"], bpy.data.objects["CTRL_Palm_Left"], rig):
        action = datablock.animation_data.action if datablock.animation_data else None
        if action is None:
            continue
        try:
            curves = action.fcurves
        except AttributeError:
            curves = []
        for curve in curves:
            for point in curve.keyframe_points:
                point.interpolation = "BEZIER"

    scene.frame_start = 1
    scene.frame_end = 72
    scene["blaster_hand_mode"] = "RIGHT_HAND_IDLE_LEFT_RELOAD_SLAP"
    scene["blaster_reload_contact"] = slap.name
    scene.frame_set(1)
    return {
        "mode": "blaster",
        "right_hand_error_m": right["hand_error_m"],
        "index_error_m": index_error,
        "slap_contact": slap.name,
        "reload_keys": metrics,
    }


def apply():
    scene = bpy.context.scene
    root = bpy.data.objects["CTRL_Weapon_Motion"]
    rig = bpy.data.objects["RIG_Tactical_Hands"]
    camera = bpy.data.objects["CAM_Gameplay"]
    filename = bpy.path.basename(bpy.data.filepath).lower()
    if "mortar" in filename:
        metrics = apply_mortar(scene, root, rig, camera)
    elif "blaster" in filename:
        metrics = apply_blaster(scene, root, rig, camera)
    else:
        raise RuntimeError("This helper is only for Mortar or Blaster artist working files")
    scene["artist_hand_setup_metrics"] = str(metrics)
    bpy.ops.wm.save_as_mainfile(filepath=bpy.data.filepath)
    metrics["file"] = bpy.data.filepath
    return metrics


result = apply()
