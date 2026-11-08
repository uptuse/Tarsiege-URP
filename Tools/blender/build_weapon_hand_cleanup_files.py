import bpy
import bmesh
import math
import os
from mathutils import Matrix, Vector


PROJECT = "/Users/koshy/Tarsiege-URP"
ARM_FBX = PROJECT + "/Assets/FaxLab3D/SciFiRobotCharactersPack/Models/SK_Tactical.fbx"
OUTPUT_ROOT = PROJECT + "/Tools/blender/generated/handgun"
RENDER_ROOT = PROJECT + "/Artifacts/HandRigBlenderProof/all_weapons"

WEAPONS = {
    "grenade_launcher": {
        "label": "GrenadeLauncher",
        "source": PROJECT + "/Assets/Content/Weapons/LockedModels/Replacements/milkor-mgl.fbx",
        "length": 0.90,
        "source_forward": "-Y",
        "right_fraction": 0.04,
        "left_fraction": 0.57,
        "right_vertical_bias": -0.18,
        "left_vertical_bias": -0.13,
    },
    "plasma_rifle": {
        "label": "PlasmaRifle",
        "source": PROJECT + "/Assets/Content/Weapons/LockedModels/plasma-gun.fbx",
        "length": 0.75,
        "source_forward": "+Y",
        "right_fraction": 0.10,
        "left_fraction": 0.60,
        "right_vertical_bias": -0.14,
        "left_vertical_bias": -0.10,
    },
    "laser_rifle": {
        "label": "LaserRifle",
        "source": PROJECT + "/Assets/Content/Weapons/LockedModels/Replacements/nemesis-sniper-rifle.fbx",
        "length": 1.05,
        "source_forward": "-Y",
        "right_fraction": 0.15,
        "left_fraction": 0.61,
        "right_vertical_bias": -0.13,
        "left_vertical_bias": -0.10,
    },
    "mortar": {
        "label": "Mortar",
        "source": PROJECT + "/Assets/Content/Weapons/LockedModels/Replacements/cybertron-cannon.fbx",
        "length": 1.00,
        "source_forward": "-X",
        "right_fraction": 0.08,
        "left_fraction": 0.58,
        "right_vertical_bias": -0.16,
        "left_vertical_bias": -0.12,
    },
    "chaingun": {
        "label": "Chaingun",
        "source": PROJECT + "/Assets/Content/Weapons/LockedModels/Replacements/heavy-assault-rifle.fbx",
        "length": 1.00,
        "source_forward": "-Y",
        "right_fraction": 0.06,
        "left_fraction": 0.53,
        "right_vertical_bias": -0.14,
        "left_vertical_bias": -0.10,
    },
    "blaster": {
        "label": "Blaster",
        "source": PROJECT + "/Assets/Content/Weapons/LockedModels/Swaps/PlasmaRifle/PlasmaRifle/plasma-rifle/source/gun.fbx",
        "length": 0.55,
        "source_forward": "-Y",
        "right_fraction": 0.18,
        "left_fraction": 0.70,
        "right_vertical_bias": -0.12,
        "left_vertical_bias": -0.08,
    },
}


def point_at(obj, point):
    obj.rotation_euler = (Vector(point) - obj.location).to_track_quat("-Z", "Y").to_euler()


def add_area(name, location, energy, size, color, target):
    data = bpy.data.lights.new(name, "AREA")
    data.energy = energy
    data.shape = "DISK"
    data.size = size
    data.color = color
    obj = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = location
    point_at(obj, target)
    return obj


def add_empty(name, parent=None, local_location=(0.0, 0.0, 0.0), display="SPHERE", size=0.035):
    obj = bpy.data.objects.new(name, None)
    bpy.context.scene.collection.objects.link(obj)
    obj.empty_display_type = display
    obj.empty_display_size = size
    if parent is not None:
        obj.parent = parent
    obj.location = local_location
    return obj


def source_alignment(source_forward):
    # Align every production source into one cleanup convention: muzzle = local -Y,
    # top = +Z. The gameplay yaw lives on the separate motion root.
    return {
        "-Y": 0.0,
        "+Y": 180.0,
        "-X": 90.0,
        "+X": -90.0,
    }[source_forward]


def longitudinal_extent(bounds_min, bounds_max, source_forward):
    axis = 0 if "X" in source_forward else 1
    return bounds_max[axis] - bounds_min[axis]


def make_arm_cut(lod0, armature):
    group_names = {group.index: group.name.lower() for group in lod0.vertex_groups}
    finger_prefixes = ("c_index", "c_middle", "c_ring", "c_pinky", "c_thumb")
    wrists = {
        side: armature.matrix_world @ armature.data.bones[f"hand.{side}"].head_local
        for side in ("l", "r")
    }
    lod0.data = lod0.data.copy()
    lod0.name = "FP_Tactical_Hands_CleanupMesh"
    bm = bmesh.new()
    bm.from_mesh(lod0.data)
    deform = bm.verts.layers.deform.active
    remove = []
    for vert in bm.verts:
        if deform is None:
            remove.append(vert)
            continue
        weights = vert[deform].items()
        finger = any(
            weight > 0.025 and group_names.get(group, "").startswith(finger_prefixes)
            for group, weight in weights
        )
        forearm = any(
            weight > 0.025 and (
                "forearm_" in group_names.get(group, "")
                or "hand." in group_names.get(group, "")
            )
            for group, weight in weights
        )
        # About a full forearm from the wrist. This pushes the mesh termination below
        # the gameplay camera without importing the normal character's shoulders/chest.
        within_hidden_sleeve = min(
            (lod0.matrix_world @ vert.co - wrist).length for wrist in wrists.values()
        ) < 0.32
        if not (finger or (forearm and within_hidden_sleeve)):
            remove.append(vert)
    bmesh.ops.delete(bm, geom=remove, context="VERTS")
    # Keep a complete extended forearm so the proximal end runs below the gameplay
    # camera instead of ending at a visible wrist cuff. Cap that hidden seam as a
    # safety net for extreme FOV/animation, never as the visible sleeve endpoint.
    boundary = [edge for edge in bm.edges if edge.is_boundary]
    if boundary:
        filled = bmesh.ops.holes_fill(bm, edges=boundary, sides=0).get("faces", [])
        if filled:
            bmesh.ops.recalc_face_normals(bm, faces=filled)
    bm.to_mesh(lod0.data)
    bm.free()
    lod0.data.update()
    return len(lod0.data.vertices)


def tactical_material():
    mat = bpy.data.materials.new("M_Tactical_Hands_Cleanup")
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    links = mat.node_tree.links
    nodes.clear()
    out = nodes.new("ShaderNodeOutputMaterial")
    bsdf = nodes.new("ShaderNodeBsdfPrincipled")
    links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    texture_root = PROJECT + "/Assets/FaxLab3D/SciFiRobotCharactersPack/Textures/"
    maps = {
        "Base Color": ("T_Tactical_BaseColor.png", "Base Color", False),
        "Roughness": ("T_Tactical_Rough.png", "Roughness", True),
        "Metallic": ("T_Tactical_Metallic.png", "Metallic", True),
    }
    for label, (filename, socket, noncolor) in maps.items():
        tex = nodes.new("ShaderNodeTexImage")
        tex.label = label
        tex.image = bpy.data.images.load(texture_root + filename, check_existing=True)
        if noncolor:
            tex.image.colorspace_settings.name = "Non-Color"
        links.new(tex.outputs["Color"], bsdf.inputs[socket])
    normal_tex = nodes.new("ShaderNodeTexImage")
    normal_tex.image = bpy.data.images.load(texture_root + "T_Tactical_NormalGL.png", check_existing=True)
    normal_tex.image.colorspace_settings.name = "Non-Color"
    normal = nodes.new("ShaderNodeNormalMap")
    normal.inputs["Strength"].default_value = 0.72
    links.new(normal_tex.outputs["Color"], normal.inputs["Color"])
    links.new(normal.outputs["Normal"], bsdf.inputs["Normal"])
    return mat


def build_weapon(slug):
    cfg = WEAPONS[slug]
    os.makedirs(OUTPUT_ROOT, exist_ok=True)
    os.makedirs(RENDER_ROOT, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene

    # Production weapon import.
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=cfg["source"], use_anim=False)
    imported_weapon = [obj for obj in bpy.data.objects if obj not in before]
    for obj in imported_weapon:
        if obj.animation_data:
            obj.animation_data_clear()
        if obj.type in {"CAMERA", "LIGHT"}:
            obj.hide_render = True
            obj.hide_viewport = True

    mesh_objects = [obj for obj in imported_weapon if obj.type == "MESH"]
    points = [obj.matrix_world @ Vector(corner) for obj in mesh_objects for corner in obj.bound_box]
    bounds_min = Vector(tuple(min(point[i] for point in points) for i in range(3)))
    bounds_max = Vector(tuple(max(point[i] for point in points) for i in range(3)))
    bounds_center = (bounds_min + bounds_max) * 0.5
    source_length = longitudinal_extent(bounds_min, bounds_max, cfg["source_forward"])
    source_scale = cfg["length"] / source_length

    gun_root = add_empty("CTRL_Weapon_Motion", display="CUBE", size=0.08)
    model_root = add_empty("MODEL_ProductionSource_Normalized", parent=gun_root, display="PLAIN_AXES", size=0.10)
    for obj in imported_weapon:
        if obj.parent is None and obj not in {gun_root, model_root}:
            world = obj.matrix_world.copy()
            obj.parent = model_root
            obj.matrix_world = world
    align = Matrix.Rotation(math.radians(source_alignment(cfg["source_forward"])), 4, "Z")
    normalize = align @ Matrix.Scale(source_scale, 4) @ Matrix.Translation(-bounds_center)
    model_root.matrix_basis = normalize

    # Shared first-person framing. All files use forward=-Y after normalization.
    gun_root.location = (-0.035, -0.47, 1.10)
    gun_root.rotation_mode = "XYZ"
    gun_root.rotation_euler = (math.radians(1.5), math.radians(-1.5), math.radians(20.0))
    bpy.context.view_layer.update()

    # Authored cleanup controls. Fractions come from the production Unity forge.
    length = cfg["length"]
    right_y = length * (0.5 - cfg["right_fraction"])
    left_y = length * (0.5 - cfg["left_fraction"])
    right_contact = add_empty(
        "CONTACT_Right_TriggerGrip", gun_root,
        (-0.045, right_y, cfg["right_vertical_bias"]), "SPHERE", 0.026,
    )
    left_contact = add_empty(
        "CONTACT_Left_SupportGrip", gun_root,
        (0.035, left_y, cfg["left_vertical_bias"]), "SPHERE", 0.026,
    )
    bpy.context.view_layer.update()

    # The wrist controls intentionally sit outside, behind, and above their marked
    # palm contacts. Use weapon-local axes so this relationship survives every source
    # model's authored rotation.
    gun_axes = gun_root.matrix_world.to_3x3()
    gun_right = (gun_axes @ Vector((1.0, 0.0, 0.0))).normalized()
    gun_back = (gun_axes @ Vector((0.0, 1.0, 0.0))).normalized()
    gun_up = (gun_axes @ Vector((0.0, 0.0, 1.0))).normalized()
    right_world = (
        right_contact.matrix_world.translation
        - gun_right * 0.075 + gun_back * 0.055 + gun_up * 0.065
    )
    left_world = (
        left_contact.matrix_world.translation
        + gun_right * 0.075 + gun_back * 0.080 + gun_up * 0.070
    )
    right_local = gun_root.matrix_world.inverted() @ right_world
    left_local = gun_root.matrix_world.inverted() @ left_world
    right_wrist = add_empty("CTRL_Wrist_Right", gun_root, tuple(right_local), "CUBE", 0.035)
    left_wrist = add_empty("CTRL_Wrist_Left", gun_root, tuple(left_local), "CUBE", 0.035)

    # Production Tactical skeleton and cleanup-weighted glove/cuff cut.
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=ARM_FBX, use_anim=False)
    imported_arms = [obj for obj in bpy.data.objects if obj not in before]
    armature = next(obj for obj in imported_arms if obj.type == "ARMATURE")
    armature.name = "RIG_Tactical_Hands"
    lod0 = next(obj for obj in imported_arms if obj.type == "MESH" and obj.name.startswith("Tactical_LOD0"))
    arm_vertices = make_arm_cut(lod0, armature)
    for obj in imported_arms:
        if obj.type == "MESH" and obj is not lod0:
            obj.hide_render = True
            obj.hide_viewport = True
    lod0.data.materials.clear()
    lod0.data.materials.append(tactical_material())

    left_pole = add_empty("CTRL_ElbowPole_Left", None, (0.52, -0.32, 1.22), "CUBE", 0.04)
    right_pole = add_empty("CTRL_ElbowPole_Right", None, (-0.52, -0.30, 1.20), "CUBE", 0.04)

    def ik(bone_name, target, pole, pole_angle):
        constraint = armature.pose.bones[bone_name].constraints.new("IK")
        constraint.name = "Cleanup Wrist IK"
        constraint.target = target
        constraint.pole_target = pole
        constraint.chain_count = 2
        constraint.use_rotation = False
        constraint.pole_angle = pole_angle

    ik("forearm_stretch.l", left_wrist, left_pole, math.radians(90.0))
    ik("forearm_stretch.r", right_wrist, right_pole, math.radians(-90.0))

    # Wrist IK owns position. Dedicated palm controls own hand rotation, avoiding the
    # imported bind-pose rotation that made every trigger hand hang away from the gun.
    bpy.context.view_layer.update()

    def palm_control(side, label, contact, desired_palm_normal, palm_matches_local_z):
        hand = armature.pose.bones[f"hand.{side}"]
        wrist_world = armature.matrix_world @ hand.head
        contact_world = contact.matrix_world.translation
        local_y = (contact_world - wrist_world).normalized()
        local_z = Vector(desired_palm_normal).normalized()
        if not palm_matches_local_z:
            local_z.negate()
        local_z = (local_z - local_y * local_y.dot(local_z)).normalized()
        local_x = local_y.cross(local_z).normalized()
        rotation = Matrix((local_x, local_y, local_z)).transposed().to_4x4()
        rotation.translation = wrist_world
        control = add_empty(f"CTRL_Palm_{label}", None, display="ARROWS", size=0.055)
        control.matrix_world = rotation
        world = control.matrix_world.copy()
        control.parent = gun_root
        control.matrix_world = world
        constraint = hand.constraints.new("COPY_ROTATION")
        constraint.name = "Cleanup Palm Rotation"
        constraint.target = control
        constraint.target_space = "WORLD"
        constraint.owner_space = "WORLD"
        constraint.mix_mode = "REPLACE"
        return control

    gun_inward = (gun_root.matrix_world.to_3x3() @ Vector((1.0, 0.0, 0.0))).normalized()
    palm_control("r", "Right", right_contact, gun_inward, True)
    # Left palm generally cradles upward; the left rig's palm normal is local -Z.
    palm_control("l", "Left", left_contact, Vector((0.0, 0.0, 1.0)), False)

    # Static, editable finger curl. The user can rotate these bones directly.
    for side, sign in (("l", 1.0), ("r", -1.0)):
        for finger in ("index", "middle", "ring", "pinky"):
            for segment, bend in ((1, 0.28), (2, 0.55), (3, 0.46)):
                bone = armature.pose.bones.get(f"c_{finger}{segment}.{side}")
                if bone:
                    bone.rotation_mode = "XYZ"
                    bone.rotation_euler.x = sign * bend
        for segment, bend in ((1, 0.28), (2, 0.42), (3, 0.28)):
            bone = armature.pose.bones.get(f"c_thumb{segment}.{side}")
            if bone:
                bone.rotation_mode = "XYZ"
                bone.rotation_euler.y = -sign * bend

    # Small keyed motion makes attachment easy to inspect in Blender's timeline.
    base_location = gun_root.location.copy()
    base_rotation = gun_root.rotation_euler.copy()
    for frame, offset, rotation in (
        (1, (0.0, 0.0, 0.0), (0.0, 0.0, 0.0)),
        (18, (-0.012, -0.012, 0.010), (1.0, -1.2, -1.1)),
        (36, (0.006, 0.020, -0.016), (-1.1, 0.8, 1.4)),
        (48, (0.0, 0.045, 0.018), (2.2, 0.0, 0.0)),
        (60, (0.012, -0.010, 0.006), (-0.7, 1.0, -1.0)),
        (72, (0.0, 0.0, 0.0), (0.0, 0.0, 0.0)),
    ):
        gun_root.location = base_location + Vector(offset)
        gun_root.rotation_euler = tuple(base_rotation[i] + math.radians(rotation[i]) for i in range(3))
        gun_root.keyframe_insert("location", frame=frame)
        gun_root.keyframe_insert("rotation_euler", frame=frame)

    camera_data = bpy.data.cameras.new("CAM_Gameplay")
    camera = bpy.data.objects.new("CAM_Gameplay", camera_data)
    bpy.context.scene.collection.objects.link(camera)
    camera.location = (0.0, 0.12, 1.75)
    camera_data.lens = 27.0
    camera_data.sensor_width = 36.0
    camera_data.clip_start = 0.035
    point_at(camera, (0.0, -1.10, 0.98))
    scene.camera = camera

    add_area("LIGHT_Key", (-1.25, -1.15, 2.60), 190.0, 2.4, (1.0, 0.86, 0.72), (-0.10, -0.60, 1.25))
    add_area("LIGHT_Fill", (1.30, -0.45, 1.85), 105.0, 1.9, (0.48, 0.68, 1.0), (-0.08, -0.65, 1.24))
    add_area("LIGHT_Rim", (0.35, 0.45, 2.15), 230.0, 1.5, (0.30, 0.62, 1.0), (-0.10, -0.45, 1.32))

    if scene.world is None:
        scene.world = bpy.data.worlds.new("World_HandRigCleanup")
    scene.world.color = (0.006, 0.009, 0.016)
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 960
    scene.render.resolution_y = 540
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.fps = 30
    scene.frame_start = 1
    scene.frame_end = 72
    scene.frame_set(1)

    readme = bpy.data.texts.new("README_HAND_RIG.txt")
    readme.write(
        f"{cfg['label']} hand cleanup file\n\n"
        "Forward convention: muzzle points along CTRL_Weapon_Motion local -Y.\n"
        "Move CONTACT_* empties to the exact palm surfaces.\n"
        "Move CTRL_Wrist_* to place wrists; CTRL_ElbowPole_* controls elbow direction.\n"
        "Rotate CTRL_Palm_* to orient the trigger and support palms.\n"
        "Finger bones remain directly editable on RIG_Tactical_Hands.\n"
        "Extended forearms terminate below the gameplay camera; their hidden seams are sealed.\n"
        "Frames 1-72 contain a small attachment-test motion.\n"
        f"Production source: {cfg['source']}\n"
    )

    output_blend = OUTPUT_ROOT + f"/FP_{cfg['label']}_HandRig_Cleanup.blend"
    render_path = RENDER_ROOT + f"/{slug}.png"
    scene.render.filepath = render_path
    bpy.ops.wm.save_as_mainfile(filepath=output_blend)
    bpy.ops.render.render(write_still=True)

    # Save a three-quarter QA still without changing the saved gameplay camera.
    gameplay_location = camera.location.copy()
    gameplay_rotation = camera.rotation_euler.copy()
    gameplay_lens = camera_data.lens
    camera.location = (-1.35, -1.55, 1.72)
    camera_data.lens = 48.0
    point_at(camera, (-0.04, -0.34, 1.24))
    diagnostic_path = RENDER_ROOT + f"/{slug}_diagnostic.png"
    scene.render.filepath = diagnostic_path
    bpy.ops.render.render(write_still=True)
    camera.location = gameplay_location
    camera.rotation_euler = gameplay_rotation
    camera_data.lens = gameplay_lens
    scene.render.filepath = render_path
    bpy.ops.wm.save_as_mainfile(filepath=output_blend)

    return {
        "slug": slug,
        "blend": output_blend,
        "render": render_path,
        "diagnostic": diagnostic_path,
        "source_length": source_length,
        "normalization_scale": source_scale,
        "arm_vertices": arm_vertices,
        "mesh_count": len(mesh_objects),
        "right_contact_world": list(right_contact.matrix_world.translation),
        "left_contact_world": list(left_contact.matrix_world.translation),
    }


if "WEAPON_SLUG" not in globals():
    raise RuntimeError("Set WEAPON_SLUG before executing this builder")

result = build_weapon(WEAPON_SLUG)
