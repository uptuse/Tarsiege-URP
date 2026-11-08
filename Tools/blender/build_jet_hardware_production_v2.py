"""Author the production V2 jet-hardware mesh libraries.

Outputs one neutral FBX per class plus a Blender master. Geometry is split only
where runtime motion or material-property ownership requires it:

* Base: Armor / Rest / Signal
* Wing fixed receiver: Armor / Rest / Signal
* Wing telescoping stage: Armor / Rest / Signal

Each section carries LOD0/1/2. Team identity remains a Unity material/property
concern; these meshes contain no faction-specific geometry or particles.
"""

import math
import os

import bpy
from mathutils import Vector


PROJECT = "/Users/koshy/Tarsiege-URP"
OUTPUT_DIR = os.path.join(PROJECT, "Assets/Meshes/JetHardwareV2")
MASTER_BLEND = os.path.join(
    PROJECT, "Tools/blender/generated/jet-hardware/JetHardware_Production_v2.blend"
)


SPECS = {
    "Light": {
        "span": 0.108,
        "height": 0.300,
        "pivot_y": (0.135, 0.135, -0.025, -0.025),
        "pivot_x": (-0.108, 0.108, -0.086, 0.086),
        "length": 0.355,
        "root_half": 0.052,
        "tip_half": 0.026,
        "depth": 0.026,
        "nozzle": 0.031,
    },
    "Medium": {
        "span": 0.124,
        "height": 0.330,
        "pivot_y": (0.135, 0.135, -0.025, -0.025),
        "pivot_x": (-0.108, 0.108, -0.086, 0.086),
        "length": 0.325,
        "root_half": 0.082,
        "tip_half": 0.050,
        "depth": 0.040,
        "nozzle": 0.044,
    },
    "Heavy": {
        "span": 0.150,
        "height": 0.380,
        "pivot_y": (0.055, 0.055),
        "pivot_x": (-0.106, 0.106),
        "length": 0.342,
        "root_half": 0.142,
        "tip_half": 0.098,
        "depth": 0.062,
        "nozzle": 0.070,
    },
}


def clear_scene():
    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    for collection in list(bpy.data.collections):
        bpy.data.collections.remove(collection)
    for material in list(bpy.data.materials):
        bpy.data.materials.remove(material)


def make_material(name, color, metallic, roughness, emission=None):
    mat = bpy.data.materials.new(name)
    mat.diffuse_color = (*color, 1.0)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if emission is not None:
        bsdf.inputs["Emission Color"].default_value = (*emission, 1.0)
        bsdf.inputs["Emission Strength"].default_value = 1.2
    return mat


def move_to(obj, collection):
    for old in list(obj.users_collection):
        old.objects.unlink(obj)
    collection.objects.link(obj)
    return obj


def assign(obj, mat):
    obj.data.materials.clear()
    obj.data.materials.append(mat)
    return obj


def apply_bevel(obj, width, segments=1):
    mod = obj.modifiers.new("ProductionEdge", "BEVEL")
    mod.width = width
    mod.segments = segments
    mod.limit_method = "ANGLE"
    mod.angle_limit = math.radians(24.0)
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.modifier_apply(modifier=mod.name)
    obj.select_set(False)


def box(name, location, dimensions, mat, collection, rotation=(0.0, 0.0, 0.0), edge=0.003):
    bpy.ops.mesh.primitive_cube_add(location=location, rotation=rotation)
    obj = bpy.context.object
    obj.name = name
    obj.dimensions = dimensions
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    assign(obj, mat)
    apply_bevel(obj, min(edge, min(dimensions) * 0.16), 1)
    return move_to(obj, collection)


def cylinder(name, location, radius, depth, mat, collection, axis="Z", segments=12):
    rotation = (math.pi / 2.0, 0.0, 0.0) if axis == "Y" else (0.0, 0.0, 0.0)
    bpy.ops.mesh.primitive_cylinder_add(
        vertices=segments,
        radius=radius,
        depth=depth,
        location=location,
        rotation=rotation,
    )
    obj = bpy.context.object
    obj.name = name
    assign(obj, mat)
    apply_bevel(obj, min(radius * 0.08, depth * 0.10), 1)
    return move_to(obj, collection)


def extruded_panel(name, outline, depth, mat, collection):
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
    assign(obj, mat)
    apply_bevel(obj, min(depth * 0.13, 0.005), 1)
    return obj


def join_objects(objects, name, collection):
    objects = [obj for obj in objects if obj is not None]
    if not objects:
        return None
    bpy.ops.object.select_all(action="DESELECT")
    for obj in objects:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = objects[0]
    bpy.ops.object.join()
    joined = bpy.context.object
    joined.name = name
    move_to(joined, collection)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    for polygon in joined.data.polygons:
        polygon.use_smooth = False
    # Deterministic non-overlapping UVs suitable for the current tiled authored maps.
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(66.0), island_margin=0.025)
    bpy.ops.object.mode_set(mode="OBJECT")
    joined["production_authority"] = "JetHardwareV2"
    return joined


def make_lods(source, base_name, collection):
    # The beveled construction source is intentionally reduced before it becomes
    # production LOD0. Planar silhouette boundaries survive collapse while hidden
    # coplanar bevel loops do not consume the runtime budget.
    lod0_modifier = source.modifiers.new("ProductionLOD0Collapse", "DECIMATE")
    lod0_modifier.ratio = 0.46
    lod0_modifier.use_collapse_triangulate = True
    bpy.context.view_layer.objects.active = source
    source.select_set(True)
    bpy.ops.object.modifier_apply(modifier=lod0_modifier.name)
    source.select_set(False)
    result = [source]
    source.name = base_name + "_LOD0"
    for level, ratio in ((1, 0.62), (2, 0.34)):
        duplicate = source.copy()
        duplicate.data = source.data.copy()
        duplicate.name = base_name + f"_LOD{level}"
        collection.objects.link(duplicate)
        modifier = duplicate.modifiers.new("SilhouettePreservingDecimate", "DECIMATE")
        modifier.ratio = ratio
        modifier.use_collapse_triangulate = True
        bpy.context.view_layer.objects.active = duplicate
        duplicate.select_set(True)
        bpy.ops.object.modifier_apply(modifier=modifier.name)
        duplicate.select_set(False)
        duplicate["lod_level"] = level
        result.append(duplicate)
    source["lod_level"] = 0
    return result


def panel_profile(frame, spec, section):
    length = spec["length"]
    split = length * 0.46
    stage = length - split
    root = spec["root_half"]
    tip = spec["tip_half"]
    gap = max(0.008, root * (0.12 if frame != "Heavy" else 0.09))
    if section == "fixed":
        end_half = root * (0.70 if frame == "Light" else 0.82 if frame == "Medium" else 0.90)
        if frame == "Light":
            positive = [
                (gap, -length * 0.025), (root * 0.58, -length * 0.06),
                (root, -length * 0.18), (end_half * 0.80, -split),
                (gap * 0.72, -split * 0.94),
            ]
        elif frame == "Medium":
            positive = [
                (gap, -length * 0.02), (root * 0.72, -length * 0.05),
                (root, -length * 0.16), (end_half, -split * 0.82),
                (end_half * 0.72, -split), (gap * 0.72, -split * 0.94),
            ]
        else:
            positive = [
                (gap, -length * 0.015), (root * 0.82, -length * 0.04),
                (root, -length * 0.14), (root * 0.92, -split * 0.70),
                (end_half, -split), (gap * 0.75, -split * 0.94),
            ]
        return positive, [( -x, z) for x, z in positive]

    stage_root = root * (0.70 if frame == "Light" else 0.82 if frame == "Medium" else 0.90)
    if frame == "Light":
        positive = [
            (gap * 0.70, 0.0), (stage_root * 0.82, -stage * 0.04),
            (stage_root, -stage * 0.20), (tip * 0.90, -stage * 0.84),
            (tip * 0.45, -stage), (gap * 0.46, -stage * 0.94),
        ]
    elif frame == "Medium":
        positive = [
            (gap * 0.72, 0.0), (stage_root, -stage * 0.05),
            (stage_root * 0.96, -stage * 0.38), (tip, -stage * 0.84),
            (tip * 0.55, -stage), (gap * 0.48, -stage * 0.94),
        ]
    else:
        positive = [
            (gap * 0.74, 0.0), (stage_root, -stage * 0.03),
            (stage_root * 0.98, -stage * 0.48), (tip, -stage * 0.86),
            (tip * 0.66, -stage), (gap * 0.52, -stage * 0.95),
        ]
    return positive, [(-x, z) for x, z in positive]


def build_base(frame, spec, mats, collection):
    armor = []
    rest = []
    signal = []
    span = spec["span"]
    height = spec["height"]
    keel_width = 0.080 if frame == "Light" else 0.098 if frame == "Medium" else 0.145
    depth = 0.052 if frame != "Heavy" else 0.080
    for side in (-1, 1):
        armor.append(box(
            f"{frame}_ScapularKeel", (side * span * 0.62, 0.012, 0.0),
            (keel_width, depth, height), mats["armor"], collection,
            rotation=(0.0, side * math.radians(4.0), side * math.radians(3.0)),
            edge=0.010,
        ))
    for index, z_shift in enumerate((-0.24, 0.0, 0.24), 1):
        z = height * z_shift
        rest.append(box(
            f"{frame}_Vertebra_{index}", (0.0, 0.035, z),
            (0.052 if frame == "Light" else 0.070 if frame == "Medium" else 0.096,
             0.042 if frame != "Heavy" else 0.058, height * 0.13),
            mats["mechanical"], collection, edge=0.006,
        ))
        rest.append(box(
            f"{frame}_TransverseFork_{index}", (0.0, 0.018, z),
            (span * 1.52, 0.018, 0.014 if frame != "Heavy" else 0.020),
            mats["trim"], collection, edge=0.004,
        ))
    for index, (px, pz) in enumerate(zip(spec["pivot_x"], spec["pivot_y"]), 1):
        radius = spec["root_half"] * 0.34
        rest.append(cylinder(
            f"{frame}_SocketCap_{index}", (px, 0.052, pz), radius, 0.014,
            mats["trim"], collection, axis="Y", segments=12,
        ))
        rest.append(box(
            f"{frame}_TorqueKey_{index}", (px, 0.061, pz),
            (radius * 2.2, 0.010, radius * 0.42), mats["mechanical"], collection,
            edge=0.003,
        ))
    for index, z_shift in enumerate((-0.12, 0.12), 1):
        signal.append(box(
            f"{frame}_PowerKey_{index}", (0.0, 0.063, height * z_shift),
            (0.011, 0.006, height * 0.07), mats["signal"], collection,
            edge=0.002,
        ))
    return (
        make_lods(join_objects(armor, f"{frame}_BaseArmor", collection), f"{frame}_BaseArmor", collection),
        make_lods(join_objects(rest, f"{frame}_BaseRest", collection), f"{frame}_BaseRest", collection),
        make_lods(join_objects(signal, f"{frame}_BaseSignal", collection), f"{frame}_BaseSignal", collection),
    )


def build_wing_section(frame, spec, mats, collection, section):
    armor = []
    rest = []
    signal = []
    length = spec["length"]
    split = length * 0.46
    section_length = split if section == "fixed" else length - split
    depth = spec["depth"]
    root = spec["root_half"] if section == "fixed" else spec["root_half"] * 0.82
    positive, negative = panel_profile(frame, spec, section)
    armor.append(extruded_panel(f"{frame}_{section}_PlateA", positive, depth, mats["armor"], collection))
    armor.append(extruded_panel(f"{frame}_{section}_PlateB", negative, depth, mats["armor"], collection))
    rest.append(box(
        f"{frame}_{section}_Spar", (0.0, -depth * 0.22, -section_length * 0.50),
        (root * 0.24, depth * 0.44, section_length * 0.92),
        mats["mechanical"], collection, edge=0.004,
    ))

    if section == "fixed":
        rest.append(cylinder(
            f"{frame}_HingeCap", (0.0, 0.008, -length * 0.035),
            spec["root_half"] * 0.36, depth * 0.78, mats["trim"], collection,
            axis="Y", segments=12,
        ))
        rest.append(box(
            f"{frame}_HingeKey", (0.0, depth * 0.45, -length * 0.035),
            (spec["root_half"] * 0.98, 0.009, spec["root_half"] * 0.18),
            mats["mechanical"], collection, edge=0.002,
        ))
        signal.append(box(
            f"{frame}_SignalKey", (root * 0.44, depth * 0.56, -section_length * 0.34),
            (max(0.006, root * 0.075), 0.005, section_length * 0.20),
            mats["signal"], collection, edge=0.002,
        ))
    else:
        nozzle_z = -section_length
        rest.append(cylinder(
            f"{frame}_NozzleHousing", (0.0, 0.0, nozzle_z), spec["nozzle"],
            depth * 1.55, mats["trim"], collection, axis="Z", segments=14,
        ))
        rest.append(cylinder(
            f"{frame}_NozzleThroat", (0.0, 0.0, nozzle_z - depth * 0.36),
            spec["nozzle"] * 0.58, depth * 0.22, mats["dark"], collection,
            axis="Z", segments=12,
        ))
        signal.append(cylinder(
            f"{frame}_NozzleGlow", (0.0, 0.0, nozzle_z - depth * 0.49),
            spec["nozzle"] * 0.34, depth * 0.08, mats["signal"], collection,
            axis="Z", segments=10,
        ))
        signal.append(box(
            f"{frame}_StageSignalKey", (-root * 0.38, depth * 0.56, -section_length * 0.40),
            (max(0.006, root * 0.065), 0.005, section_length * 0.18),
            mats["signal"], collection, edge=0.002,
        ))

    prefix = "WingFixed" if section == "fixed" else "WingStage"
    return (
        make_lods(join_objects(armor, f"{frame}_{prefix}Armor", collection), f"{frame}_{prefix}Armor", collection),
        make_lods(join_objects(rest, f"{frame}_{prefix}Rest", collection), f"{frame}_{prefix}Rest", collection),
        make_lods(join_objects(signal, f"{frame}_{prefix}Signal", collection), f"{frame}_{prefix}Signal", collection),
    )


def build_class(frame, mats, root):
    collection = bpy.data.collections.new("JET_HARDWARE_V2_" + frame.upper())
    root.children.link(collection)
    spec = SPECS[frame]
    build_base(frame, spec, mats[frame], collection)
    build_wing_section(frame, spec, mats[frame], collection, "fixed")
    build_wing_section(frame, spec, mats[frame], collection, "stage")
    collection["physical_wing_count"] = 2 if frame == "Heavy" else 4
    collection["material_zones"] = "Armor / Rest(mechanical+trim+dark) / Signal"
    collection["team_geometry"] = "neutral"
    return collection


def export_collection(collection, path):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in collection.objects:
        if obj.type == "MESH":
            obj.select_set(True)
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        object_types={"MESH"},
        use_mesh_modifiers=True,
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
        bake_anim=False,
        axis_forward="-Z",
        axis_up="Y",
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_UNITS",
        path_mode="AUTO",
    )


clear_scene()
os.makedirs(OUTPUT_DIR, exist_ok=True)
os.makedirs(os.path.dirname(MASTER_BLEND), exist_ok=True)
scene = bpy.context.scene
scene.unit_settings.system = "METRIC"
scene.unit_settings.length_unit = "METERS"
scene.unit_settings.scale_length = 1.0

MECHANICAL = make_material("M_JetpackMechanical", (0.024, 0.030, 0.040), 0.88, 0.22)
TRIM = make_material("M_JetpackTrim", (0.24, 0.28, 0.31), 0.92, 0.18)
DARK = make_material("M_JetpackDark", (0.003, 0.005, 0.008), 0.18, 0.32)
LIGHT_ARMOR = make_material("M_JetpackLightArmor", (0.045, 0.115, 0.155), 0.82, 0.25)
MEDIUM_ARMOR = make_material("M_JetpackMediumArmor", (0.105, 0.060, 0.145), 0.80, 0.27)
HEAVY_ARMOR = make_material("M_JetpackHeavyArmor", (0.145, 0.032, 0.029), 0.86, 0.29)
LIGHT_SIGNAL = make_material("M_JetpackLightSignal", (0.05, 0.24, 0.31), 0.35, 0.25, (0.08, 0.42, 0.56))
MEDIUM_SIGNAL = make_material("M_JetpackMediumSignal", (0.30, 0.11, 0.035), 0.38, 0.25, (0.58, 0.18, 0.045))
HEAVY_SIGNAL = make_material("M_JetpackHeavySignal", (0.34, 0.055, 0.020), 0.40, 0.26, (0.64, 0.08, 0.020))

mats = {
    "Light": {"armor": LIGHT_ARMOR, "mechanical": MECHANICAL, "trim": TRIM, "dark": DARK, "signal": LIGHT_SIGNAL},
    "Medium": {"armor": MEDIUM_ARMOR, "mechanical": MECHANICAL, "trim": TRIM, "dark": DARK, "signal": MEDIUM_SIGNAL},
    "Heavy": {"armor": HEAVY_ARMOR, "mechanical": MECHANICAL, "trim": TRIM, "dark": DARK, "signal": HEAVY_SIGNAL},
}

root = bpy.data.collections.new("JET_HARDWARE_PRODUCTION_V2")
scene.collection.children.link(root)
collections = {frame: build_class(frame, mats, root) for frame in ("Light", "Medium", "Heavy")}

scene["design_lock"] = "JET_HARDWARE_ADVERSARIAL_REVIEW_V2.md"
scene["topology_contract"] = "Light 4 / Medium 4 / Heavy 2"
scene["ribbon_contract"] = "Unity-authored shared treatment; one emitter per physical wing"
scene["production_version"] = "JetHardwareV2"

bpy.ops.wm.save_as_mainfile(filepath=MASTER_BLEND)
for frame, collection in collections.items():
    export_collection(collection, os.path.join(OUTPUT_DIR, f"JetHardwareV2_{frame}.fbx"))
bpy.ops.wm.save_as_mainfile(filepath=MASTER_BLEND)
