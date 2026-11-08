"""Place the right index fingertip on the audited trigger/control contact.

Caller supplies TRIGGER_SLUG before execution through Blender MCP. The script updates
and saves the currently open cleanup .blend.
"""

import bpy
from mathutils import Matrix, Vector


TRIGGERS = {
    "spinfusor": {
        "local": (-0.0450001, -0.900425, -0.626627),
        "modeled": False,
        "note": "No conventional trigger is modeled; virtual actuation point on the rear control/grip plate.",
    },
    "grenade_launcher": {
        "local": (-0.045, -0.068333, -0.046529),
        "modeled": True,
        "note": "Curved trigger inside the rear pistol-grip trigger guard.",
    },
    "plasma_rifle": {
        "local": (-0.045, 0.144163, -0.040008),
        "modeled": False,
        "note": "No trigger is modeled inside the open rear grip; virtual actuation point on the grip's upper inside edge.",
    },
    "laser_rifle": {
        "local": (-0.045, 0.169500, -0.039586),
        "modeled": True,
        "note": "Trigger inside the rear thumbhole/pistol-grip guard.",
    },
    "mortar": {
        "local": (-0.045, -0.245953, -0.048981),
        "modeled": False,
        "note": "No trigger or remaining handle is modeled; virtual actuation point on the rear black control recess.",
    },
    "chaingun": {
        "local": (-0.045, 0.123956, -0.007618),
        "modeled": True,
        "note": "Small trigger tab under the receiver at the forward edge of the rear grip opening.",
    },
    "blaster": {
        "local": (-0.045, 0.083185, -0.033862),
        "modeled": True,
        "note": "Trigger inside the rear grip loop; the forward vertical handle is not the firing grip.",
    },
}


def index_tip_world(rig):
    return rig.matrix_world @ rig.pose.bones["c_index3.r"].tail


def hand_head_world(rig):
    return rig.matrix_world @ rig.pose.bones["hand.r"].head


def orient_palm(gun, palm, contact, desired_hand_head):
    target = contact.matrix_world.translation
    local_y = (target - desired_hand_head).normalized()
    # Right hand approaches from the player's right side and its palm faces inward
    # toward the receiver. On this Tactical rig that is the opposite of the gun's
    # local +X normal; using +X makes the wrist solve cross the weapon centerline.
    inward = -(gun.matrix_world.to_3x3() @ Vector((1.0, 0.0, 0.0))).normalized()
    local_z = (inward - local_y * local_y.dot(inward)).normalized()
    local_x = local_y.cross(local_z).normalized()
    rotation = Matrix((local_x, local_y, local_z)).transposed().to_4x4()
    rotation.translation = palm.matrix_world.translation
    palm.matrix_world = rotation


def apply():
    cfg = TRIGGERS[TRIGGER_SLUG]
    gun = bpy.data.objects["CTRL_Weapon_Motion"]
    rig = bpy.data.objects["RIG_Tactical_Hands"]
    wrist = bpy.data.objects["CTRL_Wrist_Right"]
    palm = bpy.data.objects["CTRL_Palm_Right"]
    contact = bpy.data.objects["CONTACT_Right_TriggerGrip"]

    contact.location = cfg["local"]
    contact.empty_display_size = 0.018
    contact["trigger_modeled"] = cfg["modeled"]
    contact["trigger_status"] = "MODELED_TRIGGER" if cfg["modeled"] else "VIRTUAL_ACTUATION_POINT"
    contact["trigger_note"] = cfg["note"]

    # Give the trigger finger a relaxed starting bend. Its three-bone IK below owns
    # the final contact while the remaining fingers retain their authored grip curl.
    for segment, bend in ((1, -0.08), (2, -0.18), (3, -0.12)):
        bone = rig.pose.bones.get("c_index%d.r" % segment)
        if bone is not None:
            bone.rotation_mode = "XYZ"
            bone.rotation_euler.x = bend

    for bone_name in ("arm_stretch.r", "forearm_stretch.r"):
        rig.pose.bones[bone_name].ik_stretch = 0.0
    # The detached 1P shoulder may move, but glove/fingers never inherit scale.
    rig.data.bones["hand.r"].inherit_scale = "NONE"

    # The hand grips the handle rather than putting its palm on the trigger. Position
    # the wrist outside/right, slightly behind, and below the trigger; the independent
    # finger chain will reach back up to the actuator.
    axes = gun.matrix_world.to_3x3()
    gun_right = (axes @ Vector((1.0, 0.0, 0.0))).normalized()
    gun_back = (axes @ Vector((0.0, 1.0, 0.0))).normalized()
    gun_up = (axes @ Vector((0.0, 0.0, 1.0))).normalized()
    desired_hand_head = (
        contact.matrix_world.translation
        - gun_right * 0.055
        + gun_back * 0.025
        - gun_up * 0.075
    )

    # A normal-scale Tactical arm cannot reach these deliberately low/forward
    # viewmodels from the character's literal shoulder. Studios solve this with a
    # detached first-person shoulder origin. Move that hidden origin along the natural
    # shoulder-to-grip line, leaving 0.42 m of normal-scale arm between it and the hand.
    shoulder = rig.pose.bones["shoulder.r"]
    shoulder.location = (0.0, 0.0, 0.0)
    bpy.context.view_layer.update()
    upper_arm = rig.pose.bones["arm_stretch.r"]

    def upper_head_world():
        return rig.matrix_world @ upper_arm.head

    authored_shoulder = upper_head_world()
    shoulder_direction = (authored_shoulder - desired_hand_head).normalized()
    desired_shoulder = desired_hand_head + shoulder_direction * 0.42

    rig_axes = rig.matrix_world.to_3x3()
    rig_axis_scales = [
        max(1e-5, (rig_axes @ Vector((1.0 if axis == 0 else 0.0,
                                     1.0 if axis == 1 else 0.0,
                                     1.0 if axis == 2 else 0.0))).length)
        for axis in range(3)
    ]
    for _ in range(10):
        base_location = shoulder.location.copy()
        base_head = upper_head_world()
        error = desired_shoulder - base_head
        if error.length < 0.0005:
            break
        columns = []
        for axis in range(3):
            epsilon = 0.003 / rig_axis_scales[axis]
            probe = base_location.copy()
            probe[axis] += epsilon
            shoulder.location = probe
            bpy.context.view_layer.update()
            columns.append((upper_head_world() - base_head) / epsilon)
        shoulder.location = base_location
        bpy.context.view_layer.update()
        jacobian = Matrix((
            (columns[0].x, columns[1].x, columns[2].x),
            (columns[0].y, columns[1].y, columns[2].y),
            (columns[0].z, columns[1].z, columns[2].z),
        ))
        shoulder.location = base_location + jacobian.inverted_safe() @ error
        bpy.context.view_layer.update()

    shoulder["first_person_virtual_shoulder"] = True
    shoulder["virtual_shoulder_note"] = (
        "Hidden first-person reach origin; translated to avoid scaling the visible arm."
    )
    # A nearby initial control guess; the nonlinear solve below maps control space to
    # the actual hand-bone head.
    start_world = desired_hand_head + gun_back * 0.10 + gun_up * 0.08
    wrist.location = gun.matrix_world.inverted() @ start_world
    bpy.context.view_layer.update()

    # Establish one grip orientation, then freeze it while solving wrist position.
    orient_palm(gun, palm, contact, desired_hand_head)
    bpy.context.view_layer.update()

    # The Blender arm IK chain is nonlinear and may stretch, so the wrist control does
    # not map 1:1 to hand position. Solve its three local coordinates against the
    # actual hand-bone head with a small finite-difference Jacobian.
    local_axis_world_scale = [
        max(1e-5, (axes @ Vector((1.0 if axis == 0 else 0.0,
                                 1.0 if axis == 1 else 0.0,
                                 1.0 if axis == 2 else 0.0))).length)
        for axis in range(3)
    ]
    history = []
    for _ in range(18):
        base_location = wrist.location.copy()
        base_head = hand_head_world(rig)
        error = desired_hand_head - base_head
        history.append(error.length)
        if error.length < 0.0005:
            break

        columns = []
        for axis in range(3):
            epsilon = 0.003 / local_axis_world_scale[axis]
            probe = base_location.copy()
            probe[axis] += epsilon
            wrist.location = probe
            bpy.context.view_layer.update()
            columns.append((hand_head_world(rig) - base_head) / epsilon)

        wrist.location = base_location
        bpy.context.view_layer.update()
        jacobian = Matrix((
            (columns[0].x, columns[1].x, columns[2].x),
            (columns[0].y, columns[1].y, columns[2].y),
            (columns[0].z, columns[1].z, columns[2].z),
        ))
        delta_local = jacobian.inverted_safe() @ error
        delta_world = axes @ delta_local
        if delta_world.length > 0.25:
            delta_local *= 0.25 / delta_world.length
        wrist.location = base_location + delta_local
        bpy.context.view_layer.update()

    # Now solve only the trigger finger. This leaves the palm wrapped around the grip
    # and prevents the whole hand from being dragged into the trigger guard.
    index_end = rig.pose.bones["c_index3.r"]
    for constraint in list(index_end.constraints):
        if constraint.name == "Cleanup Trigger Finger IK":
            index_end.constraints.remove(constraint)
    finger_ik = index_end.constraints.new("IK")
    finger_ik.name = "Cleanup Trigger Finger IK"
    finger_ik.target = contact
    finger_ik.chain_count = 3
    finger_ik.use_rotation = False
    finger_ik.use_stretch = False
    bpy.context.view_layer.update()

    final_error = (contact.matrix_world.translation - index_tip_world(rig)).length
    hand_error = (desired_hand_head - hand_head_world(rig)).length
    shoulder_error = (desired_shoulder - upper_head_world()).length
    contact["index_fingertip_error_m"] = final_error
    contact["hand_head_error_m"] = hand_error

    text = bpy.data.texts.get("TRIGGER_IDENTIFICATION.txt")
    if text is None:
        text = bpy.data.texts.new("TRIGGER_IDENTIFICATION.txt")
    text.clear()
    text.write(
        "%s\n\nModeled trigger: %s\n%s\n\n"
        "CONTACT_Right_TriggerGrip marks the audited trigger/control point.\n"
        "The right index fingertip was solved to this point.\n"
        "Final fingertip error: %.6f m\n"
        % (TRIGGER_SLUG, cfg["modeled"], cfg["note"], final_error)
    )

    readme = bpy.data.texts.get("README_HAND_RIG.txt")
    if readme is not None:
        current = readme.as_string()
        marker = "\nTrigger audit: see TRIGGER_IDENTIFICATION.txt.\n"
        if marker not in current:
            readme.write(marker)

    bpy.ops.wm.save_as_mainfile(filepath=bpy.data.filepath)
    return {
        "file": bpy.data.filepath,
        "slug": TRIGGER_SLUG,
        "modeled_trigger": cfg["modeled"],
        "note": cfg["note"],
        "contact_local": list(contact.location),
        "contact_world": list(contact.matrix_world.translation),
        "index_tip_world": list(index_tip_world(rig)),
        "fingertip_error_m": final_error,
        "hand_head_error_m": hand_error,
        "virtual_shoulder_error_m": shoulder_error,
        "hand_solve_error_history_m": history,
    }


result = apply()
