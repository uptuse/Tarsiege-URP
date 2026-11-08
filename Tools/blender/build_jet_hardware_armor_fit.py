"""Build the real-armor stow/half-open jet-hardware fit study.

The character geometry is imported from the exact FBX sources referenced by the
canonical Player prefab.  This produces review-only Blender and PNG artifacts;
it does not write any Unity asset or production prefab.
"""

import math
import os

import bpy
from mathutils import Matrix, Vector


PROJECT = "/Users/koshy/Tarsiege-URP"
BLEND_PATH = os.path.join(
    PROJECT, "Tools/blender/generated/jet-hardware/JetHardware_ArmorFit_v2.blend"
)
REAR_RENDER = os.path.join(
    PROJECT, "docs/images/jet_hardware_armor_fit_stow_half_v2.png"
)
THREE_QUARTER_RENDER = os.path.join(
    PROJECT, "docs/images/jet_hardware_armor_fit_stow_half_three_quarter_v2.png"
)


SOURCE_SPECS = {
    "LIGHT": {
        "path": os.path.join(
            PROJECT,
            "Assets/Meshes/Character/Approved/Light/SK_Kite_Light_Gale_v1.fbx",
        ),
        "visible": {
            "LFM_V3_DonorHead_LOD0",
            "LFM_V3_Meshy_Cheek_L_LOD0",
            "LFM_V3_Meshy_Cheek_R_LOD0",
            "LFM_V3_Meshy_Chin_LOD0",
            "LFM_V3_Meshy_Faceplate_LOD0",
            "LFM_V3_Meshy_ShellNeck_LOD0",
            "LFM_V3_Meshy_TempleInner_L_LOD0",
            "LFM_V3_Meshy_TempleInner_R_LOD0",
            "LFM_V3_Meshy_TempleOuter_L_LOD0",
            "LFM_V3_Meshy_TempleOuter_R_LOD0",
            "LFM_V3_Meshy_Visor_LOD0",
        },
        "armor_tokens": ("Meshy_",),
    },
    "MEDIUM": {
        "path": os.path.join(
            PROJECT, "Assets/Meshes/Character/Approved/Medium/SK_Roamer_Medium_v1.fbx"
        ),
        "visible": {
            "MEDIUM_BaseBody",
            "MEDIUM_01_ChestPlate",
            "MEDIUM_01_HipShell_L",
            "MEDIUM_02_HipShell_R",
            "MEDIUM_02_SideShell_L",
            "MEDIUM_03_SideShell_R",
            "MEDIUM_03_ThighShell_L",
            "MEDIUM_04_SideShell_L",
            "MEDIUM_04_ThighShell_R",
            "MEDIUM_05_SideShell_R",
            "MEDIUM_06_ShoulderShell_L",
            "MEDIUM_07_KneeGuard_L",
            "MEDIUM_07_ShoulderShell_R",
            "MEDIUM_08_AbdomenShell_L",
            "MEDIUM_08_KneeGuard_R",
            "MEDIUM_09_AbdomenShell_R",
            "MEDIUM_09_ShinFront_L",
            "MEDIUM_10_ShinFront_R",
            "MEDIUM_MediumFang_CentralKeel",
            "MEDIUM_MediumFang_Intake_L",
            "MEDIUM_MediumFang_Intake_R",
        },
        "armor_tokens": ("MEDIUM_0", "MEDIUM_MediumFang"),
    },
    "HEAVY": {
        "path": os.path.join(
            PROJECT,
            "Assets/Meshes/Character/Approved/Heavy/SK_Breaker_Heavy_v1.fbx",
        ),
        "visible": {"Exterminator_LOD0"},
        "armor_tokens": ("Exterminator",),
    },
}


CLASS_SPECS = {
    "LIGHT": {
        "mount_y": 0.198,
        "chassis_span": 0.125,
        "chassis_z": 1.345,
        "chassis_height": 0.36,
        "shell_root": 0.055,
        "shell_tip": 0.032,
        "shell_depth": 0.026,
        "nozzle_radius": 0.031,
        "stowed_roll": 76.0,
        "half_roll": 12.0,
        "stowed": [
            ((-0.125, 1.445), (-0.105, 1.215)),
            ((0.125, 1.445), (0.105, 1.215)),
            ((-0.145, 1.325), (-0.175, 1.105)),
            ((0.145, 1.325), (0.175, 1.105)),
        ],
        "half": [
            ((-0.125, 1.445), (-0.385, 1.625)),
            ((0.125, 1.445), (0.385, 1.625)),
            ((-0.135, 1.305), (-0.270, 1.075)),
            ((0.135, 1.305), (0.270, 1.075)),
        ],
    },
    "MEDIUM": {
        "mount_y": 0.260,
        "chassis_span": 0.155,
        "chassis_z": 1.335,
        "chassis_height": 0.43,
        "shell_root": 0.090,
        "shell_tip": 0.058,
        "shell_depth": 0.040,
        "nozzle_radius": 0.045,
        "stowed_roll": 68.0,
        "stowed_rolls": (18.0, 18.0, 68.0, 68.0),
        "half_roll": 9.0,
        "stowed": [
            ((-0.150, 1.455), (-0.155, 1.205)),
            ((0.150, 1.455), (0.155, 1.205)),
            ((-0.145, 1.315), (-0.180, 1.065)),
            ((0.145, 1.315), (0.180, 1.065)),
        ],
        "half": [
            ((-0.150, 1.455), (-0.335, 1.555)),
            ((0.150, 1.455), (0.335, 1.555)),
            ((-0.145, 1.295), (-0.330, 1.075)),
            ((0.145, 1.295), (0.330, 1.075)),
        ],
    },
    "HEAVY": {
        "mount_y": 0.325,
        "chassis_span": 0.205,
        "chassis_z": 1.330,
        "chassis_height": 0.49,
        "shell_root": 0.145,
        "shell_tip": 0.105,
        "shell_depth": 0.062,
        "nozzle_radius": 0.072,
        "stowed_roll": 48.0,
        "half_roll": 7.0,
        "stowed": [
            ((-0.205, 1.505), (-0.255, 1.080)),
            ((0.205, 1.505), (0.255, 1.080)),
        ],
        "half": [
            ((-0.205, 1.505), (-0.520, 1.125)),
            ((0.205, 1.505), (0.520, 1.125)),
        ],
    },
}


def clear_scene():
    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    for collection in list(bpy.data.collections):
        bpy.data.collections.remove(collection)
    for material in list(bpy.data.materials):
        bpy.data.materials.remove(material)
    for world in list(bpy.data.worlds):
        bpy.data.worlds.remove(world)


def material(name, color, metallic=0.0, roughness=0.42, emission=None, emission_strength=1.8):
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
            bsdf.inputs["Emission Strength"].default_value = emission_strength
        else:
            bsdf.inputs["Emission"].default_value = (*emission, 1.0)
            bsdf.inputs["Emission Strength"].default_value = emission_strength
    return mat


def move_to_collection(obj, collection):
    for old in list(obj.users_collection):
        old.objects.unlink(obj)
    collection.objects.link(obj)
    return obj


def assign(obj, mat):
    if hasattr(obj.data, "materials"):
        obj.data.materials.clear()
        obj.data.materials.append(mat)
    return obj


def bevel(obj, width, segments=2):
    modifier = obj.modifiers.new("FitStudyEdge", "BEVEL")
    modifier.width = width
    modifier.segments = segments
    modifier.limit_method = "ANGLE"
    modifier.angle_limit = math.radians(26.0)
    return obj


def cube(name, location, dimensions, mat, collection, rotation=(0.0, 0.0, 0.0), edge=0.008):
    bpy.ops.mesh.primitive_cube_add(location=location, rotation=rotation)
    obj = bpy.context.object
    obj.name = name
    obj.dimensions = dimensions
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    assign(obj, mat)
    bevel(obj, min(edge, min(dimensions) * 0.18), 2)
    return move_to_collection(obj, collection)


def cylinder(
    name,
    location,
    radius,
    depth,
    mat,
    collection,
    rotation=(math.pi / 2.0, 0.0, 0.0),
    vertices=24,
):
    bpy.ops.mesh.primitive_cylinder_add(
        vertices=vertices,
        radius=radius,
        depth=depth,
        location=location,
        rotation=rotation,
    )
    obj = bpy.context.object
    obj.name = name
    assign(obj, mat)
    bevel(obj, min(radius * 0.12, depth * 0.16), 2)
    return move_to_collection(obj, collection)


def torus(name, location, major_radius, minor_radius, mat, collection):
    bpy.ops.mesh.primitive_torus_add(
        major_radius=major_radius,
        minor_radius=minor_radius,
        major_segments=28,
        minor_segments=8,
        location=location,
        rotation=(math.pi / 2.0, 0.0, 0.0),
    )
    obj = bpy.context.object
    obj.name = name
    assign(obj, mat)
    return move_to_collection(obj, collection)


def rod_between(name, start, end, radius, mat, collection, vertices=12):
    start = Vector(start)
    end = Vector(end)
    delta = end - start
    bpy.ops.mesh.primitive_cylinder_add(
        vertices=vertices,
        radius=radius,
        depth=delta.length,
        location=(start + end) * 0.5,
    )
    obj = bpy.context.object
    obj.name = name
    obj.rotation_mode = "QUATERNION"
    obj.rotation_quaternion = Vector((0.0, 0.0, 1.0)).rotation_difference(delta.normalized())
    assign(obj, mat)
    bevel(obj, radius * 0.12, 1)
    return move_to_collection(obj, collection)


def create_local_cube(name, parent, location, dimensions, mat, collection, rotation=(0, 0, 0)):
    bpy.ops.mesh.primitive_cube_add()
    obj = bpy.context.object
    obj.name = name
    obj.dimensions = dimensions
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    obj.parent = parent
    obj.location = location
    obj.rotation_euler = rotation
    assign(obj, mat)
    bevel(obj, min(dimensions) * 0.12, 2)
    return move_to_collection(obj, collection)


def create_local_cylinder(
    name, parent, location, radius, depth, mat, collection, rotation=(math.pi / 2, 0, 0)
):
    bpy.ops.mesh.primitive_cylinder_add(vertices=24, radius=radius, depth=depth)
    obj = bpy.context.object
    obj.name = name
    obj.parent = parent
    obj.location = location
    obj.rotation_euler = rotation
    assign(obj, mat)
    bevel(obj, min(radius * 0.11, depth * 0.14), 2)
    return move_to_collection(obj, collection)


def wing_shell(name, parent, length, root_half, tip_half, depth, mat, collection):
    outline = [
        (0.00, root_half * 0.52),
        (length * 0.16, root_half),
        (length * 0.68, tip_half),
        (length, tip_half * 0.56),
        (length, -tip_half * 0.56),
        (length * 0.68, -tip_half),
        (length * 0.16, -root_half),
        (0.00, -root_half * 0.52),
    ]
    vertices = []
    for y in (-depth * 0.5, depth * 0.5):
        vertices.extend((x, y, z) for x, z in outline)
    count = len(outline)
    faces = [tuple(range(count))[::-1], tuple(range(count, count * 2))]
    for i in range(count):
        j = (i + 1) % count
        faces.append((i, j, j + count, i + count))
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    obj.parent = parent
    assign(obj, mat)
    bevel(obj, min(depth * 0.17, 0.010), 3)
    return obj


def extruded_panel(name, parent, outline, depth, mat, collection):
    """Create one thin thermal plate from an X/Z outline in wing-local space."""
    vertices = []
    for y in (-depth * 0.5, depth * 0.5):
        vertices.extend((x, y, z) for x, z in outline)
    count = len(outline)
    faces = [tuple(range(count))[::-1], tuple(range(count, count * 2))]
    for i in range(count):
        j = (i + 1) % count
        faces.append((i, j, j + count, i + count))
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    obj.parent = parent
    assign(obj, mat)
    bevel(obj, min(depth * 0.14, 0.007), 2)
    return obj


def build_class_shell(frame, state, index, pivot, length, root_half, tip_half, depth, mats, collection):
    """V2 class grammar: split switchblade, split delta, or plated elytron."""
    prefix = f"{frame}_{state}_Wing_{index:02d}"
    if frame == "LIGHT":
        # Long, narrow switchblades with an exposed load-bearing spar between them.
        upper = [
            (length * 0.05, root_half * 0.18),
            (length * 0.18, root_half * 0.72),
            (length * 0.78, tip_half * 0.72),
            (length, tip_half * 0.18),
            (length * 0.72, tip_half * 0.02),
            (length * 0.18, root_half * 0.05),
        ]
        lower = [(x, -z) for x, z in upper]
    elif frame == "MEDIUM":
        # Broad inner mass and clipped tips make a contained, nested diamond.
        upper = [
            (length * 0.03, root_half * 0.20),
            (length * 0.15, root_half * 0.92),
            (length * 0.58, tip_half * 0.92),
            (length * 0.92, tip_half * 0.48),
            (length, tip_half * 0.16),
            (length * 0.54, tip_half * 0.08),
            (length * 0.15, root_half * 0.08),
        ]
        lower = [(x, -z) for x, z in upper]
    else:
        # Heavy reads as a quiet armored elytron: broad root, stepped plates, blunt mass.
        upper = [
            (length * 0.02, root_half * 0.12),
            (length * 0.10, root_half * 0.94),
            (length * 0.48, root_half * 0.86),
            (length * 0.82, tip_half * 0.82),
            (length, tip_half * 0.34),
            (length * 0.70, tip_half * 0.10),
            (length * 0.12, root_half * 0.04),
        ]
        lower = [(x, -z) for x, z in upper]
    extruded_panel(prefix + "_UpperPlate", pivot, upper, depth, mats["shell"], collection)
    extruded_panel(prefix + "_LowerPlate", pivot, lower, depth, mats["shell"], collection)

    # One short inlaid marker per physical wing; never a full-length neon outline.
    create_local_cube(
        f"{frame}_{state}_SignalKey_{index:02d}",
        pivot,
        (length * 0.30, depth * 0.57, root_half * 0.28),
        (length * 0.18, 0.005, max(0.006, root_half * 0.055)),
        mats["signal"],
        collection,
    )


def text_label(text, location, size, mat, collection, name=None):
    bpy.ops.object.text_add(
        location=location,
        rotation=(math.pi / 2.0, 0.0, math.pi),
    )
    obj = bpy.context.object
    obj.name = name or "LABEL_" + text
    obj.data.body = text
    obj.data.align_x = "CENTER"
    obj.data.align_y = "CENTER"
    obj.data.size = size
    obj.data.extrude = 0.003
    obj.data.bevel_depth = 0.0015
    assign(obj, mat)
    return move_to_collection(obj, collection)


def import_body(frame, state, offset, body_mat, armor_mat, collection):
    source = SOURCE_SPECS[frame]
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=source["path"])
    imported = list(set(bpy.data.objects) - before)
    prefix = frame + "_" + state + "__"
    visible_meshes = []
    for obj in imported:
        source_name = obj.name
        obj["unity_source_name"] = source_name
        obj["unity_source_fbx"] = source["path"]
        obj.name = prefix + source_name
        move_to_collection(obj, collection)
        if obj.type == "MESH":
            visible = source_name in source["visible"]
            obj.hide_render = not visible
            obj.hide_set(not visible)
            if visible:
                obj.data = obj.data.copy()
                is_armor = any(token in source_name for token in source["armor_tokens"])
                assign(obj, armor_mat if is_armor else body_mat)
                visible_meshes.append(obj)
    for obj in imported:
        if obj.parent is None:
            obj.location.x += offset[0]
            obj.location.y += offset[1]
            obj.location.z += offset[2]
    return visible_meshes


def wing_basis(root, tip, roll_degrees):
    direction = (tip - root).normalized()
    rear = Vector((0.0, 1.0, 0.0))
    perpendicular = direction.cross(rear).normalized()
    basis = Matrix(
        (
            (direction.x, rear.x, perpendicular.x, 0.0),
            (direction.y, rear.y, perpendicular.y, 0.0),
            (direction.z, rear.z, perpendicular.z, 0.0),
            (0.0, 0.0, 0.0, 1.0),
        )
    )
    return Matrix.Translation(root) @ basis @ Matrix.Rotation(
        math.radians(roll_degrees), 4, "X"
    )


def build_chassis(frame, state, offset, spec, mats, collection):
    x0, _, z0 = offset
    y = spec["mount_y"]
    span = spec["chassis_span"]
    height = spec["chassis_height"]
    for side in (-1, 1):
        cube(
            f"{frame}_{state}_ScapularKeel_{'L' if side < 0 else 'R'}",
            (x0 + side * span, y, z0 + spec["chassis_z"]),
            (0.105 if frame != "HEAVY" else 0.145, 0.058 if frame != "HEAVY" else 0.085, height),
            mats["armor"],
            collection,
            rotation=(0.0, side * math.radians(5.0), side * math.radians(3.5)),
            edge=0.012,
        )
    # Three separated vertebrae reveal transverse load transfer without reading
    # as a generic battery backpack or an uninterrupted black spine.
    vertebra_width = 0.060 if frame == "LIGHT" else (0.078 if frame == "MEDIUM" else 0.105)
    for vertebra, z_shift in enumerate((-0.25, 0.0, 0.25), 1):
        z = z0 + spec["chassis_z"] + height * z_shift
        cube(
            f"{frame}_{state}_LoadVertebra_{vertebra:02d}",
            (x0, y - 0.008, z),
            (vertebra_width, 0.044 if frame != "HEAVY" else 0.060, height * 0.13),
            mats["mechanical"],
            collection,
            edge=0.007,
        )
        rod_between(
            f"{frame}_{state}_TransverseLoadFork_{vertebra:02d}",
            (x0 - span * 0.82, y + 0.006, z),
            (x0 + span * 0.82, y + 0.006, z),
            0.007 if frame != "HEAVY" else 0.010,
            mats["actuator"],
            collection,
        )
    # Sparse pulse keys establish continuity without turning the chassis into neon trim.
    for marker, z_shift in enumerate((-0.13, 0.13), 1):
        cube(
            f"{frame}_{state}_PowerKey_{marker:02d}",
            (x0, y + 0.026, z0 + spec["chassis_z"] + height * z_shift),
            (0.012, 0.008, height * 0.065),
            mats["signal"],
            collection,
            edge=0.002,
        )


def build_wing(frame, state, index, pair, offset, spec, mats, collection):
    x0, _, z0 = offset
    (root_x, root_z), (tip_x, tip_z) = pair
    root = Vector((x0 + root_x, spec["mount_y"] + 0.035, z0 + root_z))
    tip = Vector((x0 + tip_x, spec["mount_y"] + 0.035, z0 + tip_z))
    side = -1 if root_x < 0.0 else 1
    if state == "STOWED":
        roll = spec.get("stowed_rolls", (spec["stowed_roll"],) * len(spec["stowed"]))[
            index - 1
        ]
    else:
        roll = spec["half_roll"]
    roll *= side
    length = (tip - root).length

    socket_name = f"{frame}_{state}_Socket_{index:02d}"
    cylinder(
        socket_name,
        root,
        spec["shell_root"] * 0.35,
        0.065 if frame != "HEAVY" else 0.090,
        mats["mechanical"],
        collection,
    )
    cap_y = 0.040 if frame != "HEAVY" else 0.055
    cylinder(
        f"{frame}_{state}_SocketCap_{index:02d}",
        root + Vector((0.0, cap_y, 0.0)),
        spec["shell_root"] * 0.36,
        0.013,
        mats["accent"],
        collection,
    )
    # A keyed bridge and two ears read as a loaded hinge, never an open exhaust.
    cube(
        f"{frame}_{state}_TorqueKey_{index:02d}",
        root + Vector((0.0, cap_y + 0.008, 0.0)),
        (spec["shell_root"] * 0.95, 0.011, spec["shell_root"] * 0.18),
        mats["actuator"],
        collection,
        edge=0.003,
    )
    for ear_side in (-1, 1):
        cube(
            f"{frame}_{state}_TorqueEar_{index:02d}_{'L' if ear_side < 0 else 'R'}",
            root + Vector((ear_side * spec["shell_root"] * 0.43, cap_y + 0.004, 0.0)),
            (spec["shell_root"] * 0.15, 0.018, spec["shell_root"] * 0.50),
            mats["mechanical"],
            collection,
            edge=0.003,
        )

    pivot = bpy.data.objects.new(f"{frame}_{state}_RollPivot_{index:02d}", None)
    collection.objects.link(pivot)
    pivot.empty_display_type = "ARROWS"
    pivot.empty_display_size = 0.045
    pivot.matrix_world = wing_basis(root, tip, roll)
    pivot["sweep_state"] = state
    pivot["roll_degrees"] = roll
    pivot["retraction_ratio"] = 0.73 if state == "STOWED" else 0.88

    create_local_cube(
        f"{frame}_{state}_Spar_{index:02d}",
        pivot,
        (length * 0.49, -spec["shell_depth"] * 0.42, 0.0),
        (length * 0.88, spec["shell_depth"] * 0.44, spec["shell_root"] * 0.28),
        mats["mechanical"],
        collection,
    )
    build_class_shell(
        frame,
        state,
        index,
        pivot,
        length,
        spec["shell_root"],
        spec["shell_tip"],
        spec["shell_depth"],
        mats,
        collection,
    )
    create_local_cylinder(
        f"{frame}_{state}_NozzleHousing_{index:02d}",
        pivot,
        (length, 0.0, 0.0),
        spec["nozzle_radius"],
        spec["shell_depth"] * 1.90,
        mats["thermal"],
        collection,
    )
    create_local_cylinder(
        f"{frame}_{state}_NozzleThroat_{index:02d}",
        pivot,
        (length, spec["shell_depth"] * 0.99, 0.0),
        spec["nozzle_radius"] * 0.57,
        spec["shell_depth"] * 0.16,
        mats["throat"],
        collection,
    )

    emitter = bpy.data.objects.new(f"{frame}_{state}_JetEmitter_{index:02d}", None)
    collection.objects.link(emitter)
    emitter.parent = pivot
    emitter.location = (length, spec["shell_depth"] * 1.12, 0.0)
    emitter.empty_display_type = "CONE"
    emitter.empty_display_size = spec["nozzle_radius"] * 0.58
    emitter["physical_emitter"] = True
    emitter["ribbon_source"] = True

    attach = pivot.matrix_world @ Vector((length * 0.20, 0.0, 0.0))
    actuator_inset = 0.045 if frame == "LIGHT" else (0.058 if frame == "MEDIUM" else 0.078)
    base_a = Vector(
        (
            x0 + side * (spec["chassis_span"] - actuator_inset),
            spec["mount_y"] + 0.070,
            root.z + 0.050,
        )
    )
    base_b = Vector(
        (
            x0 + side * (spec["chassis_span"] + actuator_inset),
            spec["mount_y"] + 0.070,
            root.z - 0.050,
        )
    )
    rod_between(
        f"{frame}_{state}_ActuatorA_{index:02d}",
        base_a,
        attach + Vector((0.0, 0.018, 0.018)),
        0.009 if frame == "LIGHT" else (0.012 if frame == "MEDIUM" else 0.017),
        mats["actuator"],
        collection,
    )
    rod_between(
        f"{frame}_{state}_ActuatorB_{index:02d}",
        base_b,
        attach + Vector((0.0, 0.018, -0.018)),
        0.008 if frame == "LIGHT" else (0.011 if frame == "MEDIUM" else 0.016),
        mats["actuator"],
        collection,
    )


def build_cell(frame, state, offset, body_mats, hardware_mats, root_collection):
    collection = bpy.data.collections.new(frame + "_" + state)
    root_collection.children.link(collection)
    import_body(
        frame,
        state,
        offset,
        body_mats["body"],
        body_mats["armor"],
        collection,
    )
    spec = CLASS_SPECS[frame]
    build_chassis(frame, state, offset, spec, hardware_mats, collection)
    pairs = spec["stowed"] if state == "STOWED" else spec["half"]
    for index, pair in enumerate(pairs, 1):
        build_wing(frame, state, index, pair, offset, spec, hardware_mats, collection)
    collection["physical_wing_count"] = len(pairs)
    collection["review_state"] = state
    collection["production_authority"] = False
    return collection


def look_at(obj, point):
    direction = Vector(point) - obj.location
    obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()


clear_scene()
os.makedirs(os.path.dirname(BLEND_PATH), exist_ok=True)
os.makedirs(os.path.dirname(REAR_RENDER), exist_ok=True)

scene = bpy.context.scene
scene.unit_settings.system = "METRIC"
scene.unit_settings.length_unit = "METERS"

world = bpy.data.worlds.new("FitStudyWorld")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.004, 0.006, 0.011, 1.0)
world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.16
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

LABEL = material("Technical_Label", (0.52, 0.68, 0.76), 0.16, 0.36, (0.18, 0.35, 0.42))
LABEL_WARM = material("Technical_Label_Warm", (0.80, 0.46, 0.21), 0.25, 0.32, (0.55, 0.18, 0.035))
BACKDROP = material("Backdrop", (0.010, 0.015, 0.026), 0.18, 0.56)
DIVIDER = material("Divider", (0.055, 0.090, 0.115), 0.40, 0.34)

body_mats = {
    "LIGHT": {"body": BODY_LIGHT, "armor": ARMOR_LIGHT},
    "MEDIUM": {"body": BODY_MEDIUM, "armor": ARMOR_MEDIUM},
    "HEAVY": {"body": BODY_HEAVY, "armor": ARMOR_HEAVY},
}
hardware_mats = {
    "LIGHT": {
        "shell": LIGHT_SHELL,
        "armor": LIGHT_SHELL,
        "accent": LIGHT_ACCENT,
        "signal": LIGHT_SIGNAL,
        "mechanical": MECHANICAL,
        "actuator": ACTUATOR,
        "thermal": THERMAL,
        "throat": THROAT,
    },
    "MEDIUM": {
        "shell": MEDIUM_SHELL,
        "armor": MEDIUM_SHELL,
        "accent": MEDIUM_ACCENT,
        "signal": MEDIUM_SIGNAL,
        "mechanical": MECHANICAL,
        "actuator": ACTUATOR,
        "thermal": THERMAL,
        "throat": THROAT,
    },
    "HEAVY": {
        "shell": HEAVY_SHELL,
        "armor": HEAVY_SHELL,
        "accent": HEAVY_ACCENT,
        "signal": HEAVY_SIGNAL,
        "mechanical": MECHANICAL,
        "actuator": ACTUATOR,
        "thermal": THERMAL,
        "throat": THROAT,
    },
}

review = bpy.data.collections.new("JET_HARDWARE_ARMOR_FIT_V2")
scene.collection.children.link(review)
graphics = bpy.data.collections.new("REVIEW_GRAPHICS")
scene.collection.children.link(graphics)

columns = {"LIGHT": 2.35, "MEDIUM": 0.0, "HEAVY": -2.35}
rows = {"STOWED": 2.32, "HALF_OPEN": 0.0}
for frame in ("LIGHT", "MEDIUM", "HEAVY"):
    for state in ("STOWED", "HALF_OPEN"):
        build_cell(
            frame,
            state,
            (columns[frame], 0.0, rows[state]),
            body_mats[frame],
            hardware_mats[frame],
            review,
        )

cube("ReviewBackdrop", (0.0, -0.58, 2.08), (8.25, 0.055, 4.65), BACKDROP, graphics, edge=0.015)
for x in (-1.18, 1.18):
    cube("ColumnDivider", (x, -0.51, 2.08), (0.012, 0.014, 4.15), DIVIDER, graphics, edge=0.002)
cube("RowDivider", (0.0, -0.51, 2.17), (7.40, 0.014, 0.012), DIVIDER, graphics, edge=0.002)

for frame in ("LIGHT", "MEDIUM", "HEAVY"):
    count = 2 if frame == "HEAVY" else 4
    label_mat = {"LIGHT": LIGHT_SIGNAL, "MEDIUM": MEDIUM_SIGNAL, "HEAVY": HEAVY_SIGNAL}[frame]
    text_label(f"{frame}  //  {count} PHYSICAL WINGS", (columns[frame], -0.48, 4.34), 0.115, label_mat, graphics)
text_label("STOWED  //  RETRACT + ROLL + SWEEP", (0.0, -0.48, 4.59), 0.070, LABEL, graphics, name="ROW_STOWED")
text_label("HALF-OPEN  //  LOAD PATH REVEALED", (0.0, -0.48, 2.04), 0.070, LABEL_WARM, graphics, name="ROW_HALF_OPEN")
text_label(
    "EXACT APPROVED ARMOR SOURCES  //  FIT STUDY ONLY  //  NOT PRODUCTION GEOMETRY",
    (0.0, -0.48, -0.18),
    0.075,
    LABEL,
    graphics,
    name="FIT_STUDY_DISCLAIMER",
)

bpy.ops.object.light_add(type="AREA", location=(-3.8, 4.4, 6.0))
key = bpy.context.object
key.name = "Rear_Key"
key.data.energy = 1100.0
key.data.shape = "RECTANGLE"
key.data.size = 4.2
key.data.color = (0.60, 0.76, 1.0)
look_at(key, (0.0, 0.0, 2.1))

bpy.ops.object.light_add(type="AREA", location=(4.8, 3.0, 3.4))
fill = bpy.context.object
fill.name = "Warm_Fill"
fill.data.energy = 850.0
fill.data.size = 3.2
fill.data.color = (1.0, 0.42, 0.20)
look_at(fill, (1.2, 0.0, 1.9))

bpy.ops.object.light_add(type="AREA", location=(0.0, -3.0, 5.2))
rim = bpy.context.object
rim.name = "Front_Rim"
rim.data.energy = 1250.0
rim.data.size = 5.0
rim.data.color = (0.18, 0.42, 0.82)
look_at(rim, (0.0, 0.0, 2.0))

bpy.ops.object.camera_add(location=(0.0, 10.0, 2.18))
camera = bpy.context.object
camera.name = "ArmorFit_ReviewCamera"
camera.data.type = "ORTHO"
camera.data.ortho_scale = 8.80
look_at(camera, (0.0, 0.0, 2.18))
scene.camera = camera

scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = 2000
scene.render.resolution_y = 1125
scene.render.resolution_percentage = 100
scene.render.image_settings.file_format = "PNG"
scene.render.film_transparent = False
scene.render.image_settings.color_mode = "RGBA"
scene.render.filepath = REAR_RENDER
scene.render.use_file_extension = True

scene["review_authority"] = "fit-study-only"
scene["player_prefab_audit"] = "Assets/Resources/Prefabs/Player/Player.prefab"
scene["armor_source_authority"] = "Assets/Meshes/Character/Approved/{Light,Medium,Heavy}"
scene["kinematic_sentence"] = "retract -> roll edge-on -> sweep to spine"
scene["topology_contract"] = "Light 4 / Medium 4 / Heavy 2"
scene["ribbon_contract"] = "one physical emitter per wing; no arbitrary ribbons"
scene["v2_design_changes"] = "segmented vertebrae; capped roots; split class shells; restrained signals"

bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)
bpy.ops.render.render(write_still=True)

camera.data.type = "PERSP"
camera.data.lens = 72.0
camera.location = (-7.4, 11.2, 4.8)
look_at(camera, (0.0, 0.0, 2.05))
scene.render.filepath = THREE_QUARTER_RENDER
bpy.ops.render.render(write_still=True)

camera.data.type = "ORTHO"
camera.data.ortho_scale = 8.80
camera.location = (0.0, 10.0, 2.18)
look_at(camera, (0.0, 0.0, 2.18))
scene.render.filepath = REAR_RENDER
bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)
