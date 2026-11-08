import bpy
import math
import os
import shutil
import subprocess
from mathutils import Matrix, Vector


ROOT = "/Users/koshy/Tarsiege-URP"
OUT_DIR = os.path.join(ROOT, "Design", "JetpackShipReuse")
RENDER_DIR = os.path.join(OUT_DIR, "Renders")
BLEND_PATH = os.path.join(OUT_DIR, "JetpackShipReuse_Mockups.blend")

SOURCES = {
    "havoc": os.path.join(ROOT, "Assets", "Models", "Vehicles", "Havoc_AuthoredRig.fbx"),
    "shrike": os.path.join(ROOT, "Assets", "Models", "Vehicles", "Shrike_AuthoredRig.fbx"),
    "sparrow": os.path.join(ROOT, "Assets", "Models", "Vehicles", "Sparrow_Animated.fbx"),
    "r35": os.path.join(ROOT, "Assets", "R35", "Dropship_R35.FBX"),
}

DESIGNS = [
    ("JP01", "LIGHT — SPARROW FEATHER", "Light", "sparrow_feather"),
    ("JP02", "LIGHT — SHRIKE RAZOR", "Light", "shrike_razor"),
    ("JP03", "LIGHT — R35 SCOUT", "Light", "r35_scout"),
    ("JP04", "LIGHT — HAVOC KITE", "Light", "havoc_kite"),
    ("JP05", "MEDIUM — SPARROW CROWN", "Medium", "sparrow_crown"),
    ("JP06", "MEDIUM — SHRIKE ARROW", "Medium", "shrike_arrow"),
    ("JP07", "MEDIUM — R35 DROP-RAIL", "Medium", "r35_drop_rail"),
    ("JP08", "HEAVY — HAVOC BASTION", "Heavy", "havoc_bastion"),
    ("JP09", "HEAVY — R35 SIEGE RACK", "Heavy", "r35_siege"),
    ("JP10", "HEAVY — CHIMERA TWIN-BELL", "Heavy", "chimera"),
]


def reset_scene():
    bpy.ops.object.mode_set(mode="OBJECT") if bpy.context.object and bpy.context.object.mode != "OBJECT" else None
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    for datablocks in (bpy.data.collections, bpy.data.curves, bpy.data.cameras, bpy.data.lights, bpy.data.materials):
        for block in list(datablocks):
            if block.users == 0:
                datablocks.remove(block)


def material(name, color, metallic=0.0, roughness=0.45, emission=None, emission_strength=0.0, alpha=1.0):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*color, alpha)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if emission:
        emission_key = "Emission Color" if "Emission Color" in bsdf.inputs else "Emission"
        bsdf.inputs[emission_key].default_value = (*emission, 1.0)
        bsdf.inputs["Emission Strength"].default_value = emission_strength
    bsdf.inputs["Alpha"].default_value = alpha
    mat.diffuse_color = (*color, alpha)
    if alpha < 1.0:
        if hasattr(mat, "surface_render_method"):
            mat.surface_render_method = "DITHERED"
        elif hasattr(mat, "blend_method"):
            mat.blend_method = "BLEND"
        mat.use_transparency_overlap = False if hasattr(mat, "use_transparency_overlap") else True
    return mat


def add_bevel(obj, amount=0.08, segments=3):
    mod = obj.modifiers.new("Soft industrial edges", "BEVEL")
    mod.width = amount
    mod.segments = segments
    return obj


def apply_mat(obj, mat):
    if obj.type == "MESH":
        obj.data.materials.clear()
        obj.data.materials.append(mat)
    return obj


def add_box(name, loc, scale, mat, bevel=0.12, rot=(0, 0, 0), collection=None):
    bpy.ops.mesh.primitive_cube_add(location=loc, rotation=rot)
    obj = bpy.context.object
    obj.name = name
    obj.scale = (scale[0] / 2, scale[1] / 2, scale[2] / 2)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    add_bevel(obj, min(bevel, min(scale) * 0.25), 3)
    apply_mat(obj, mat)
    move_to_collection(obj, collection)
    return obj


def add_cylinder(name, loc, radius, depth, mat, rot=(0, 0, 0), vertices=24, collection=None):
    bpy.ops.mesh.primitive_cylinder_add(vertices=vertices, radius=radius, depth=depth, location=loc, rotation=rot)
    obj = bpy.context.object
    obj.name = name
    add_bevel(obj, min(radius * 0.12, 0.08), 2)
    apply_mat(obj, mat)
    move_to_collection(obj, collection)
    return obj


def add_cone(name, loc, r1, r2, depth, mat, rot=(0, 0, 0), vertices=32, collection=None):
    bpy.ops.mesh.primitive_cone_add(vertices=vertices, radius1=r1, radius2=r2, depth=depth, location=loc, rotation=rot)
    obj = bpy.context.object
    obj.name = name
    apply_mat(obj, mat)
    move_to_collection(obj, collection)
    return obj


def add_sphere(name, loc, scale, mat, collection=None):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=24, ring_count=12, location=loc)
    obj = bpy.context.object
    obj.name = name
    obj.scale = scale
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    apply_mat(obj, mat)
    move_to_collection(obj, collection)
    return obj


def add_torus(name, loc, major, minor, mat, rot=(0, 0, 0), collection=None):
    bpy.ops.mesh.primitive_torus_add(major_radius=major, minor_radius=minor, major_segments=32, minor_segments=10, location=loc, rotation=rot)
    obj = bpy.context.object
    obj.name = name
    apply_mat(obj, mat)
    move_to_collection(obj, collection)
    return obj


def move_to_collection(obj, collection):
    if collection is None:
        return
    for old in list(obj.users_collection):
        old.objects.unlink(obj)
    collection.objects.link(obj)


def donor_mesh_from_object(obj, name):
    depsgraph = bpy.context.evaluated_depsgraph_get()
    eval_obj = obj.evaluated_get(depsgraph)
    mesh = bpy.data.meshes.new_from_object(eval_obj, depsgraph=depsgraph)
    mesh.name = "DONOR_" + name
    mesh.materials.clear()
    mesh.transform(obj.matrix_world)
    if not mesh.vertices:
        return mesh
    lo = Vector((min(v.co.x for v in mesh.vertices), min(v.co.y for v in mesh.vertices), min(v.co.z for v in mesh.vertices)))
    hi = Vector((max(v.co.x for v in mesh.vertices), max(v.co.y for v in mesh.vertices), max(v.co.z for v in mesh.vertices)))
    center = (lo + hi) * 0.5
    max_dim = max((hi - lo))
    mesh.transform(Matrix.Translation(-center))
    mesh.transform(Matrix.Scale(2.0 / max_dim, 4))
    return mesh


def load_donors():
    wanted = {
        "havoc": {"Mech_HavocWingL": "HavocWing", "Havoc_AuthoredRig_Core": "HavocCore"},
        "shrike": {"Mech_ShrikeWingL": "ShrikeWing", "Shrike_AuthoredRig_Core": "ShrikeCore"},
        "sparrow": {
            "Wing_Lower_L": "SparrowLower",
            "Wing_UpperInner_L": "SparrowInner",
            "Wing_UpperOuter_L": "SparrowOuter",
            "Hull_Static": "SparrowHull",
        },
        "r35": {
            "Dropship_R35-Engine1": "R35Engine",
            "Dropship_R35-Landing-L": "R35Landing",
            "Dropship_Hatch": "R35Hatch",
            "Dropship_R35": "R35Hull",
        },
    }
    donors = {}
    for family, filepath in SOURCES.items():
        before = set(bpy.context.scene.objects)
        bpy.ops.import_scene.fbx(filepath=filepath)
        imported = [o for o in bpy.context.scene.objects if o not in before]
        for obj in imported:
            if obj.type == "MESH" and obj.name in wanted[family]:
                key = wanted[family][obj.name]
                donors[key] = donor_mesh_from_object(obj, key)
        bpy.ops.object.select_all(action="DESELECT")
        for obj in imported:
            obj.select_set(True)
        bpy.ops.object.delete(use_global=False)
    missing = sorted({v for m in wanted.values() for v in m.values()} - set(donors))
    if missing:
        raise RuntimeError("Missing donor meshes: " + ", ".join(missing))
    for mesh in list(bpy.data.meshes):
        if mesh.users == 0 and not mesh.name.startswith("DONOR_"):
            bpy.data.meshes.remove(mesh)
    for mat in list(bpy.data.materials):
        if mat.users == 0:
            bpy.data.materials.remove(mat)
    for image in list(bpy.data.images):
        if image.users == 0:
            bpy.data.images.remove(image)
    return donors


def donor_obj(donors, key, name, loc, scale, rot, mat, collection, mirror=False):
    obj = bpy.data.objects.new(name, donors[key].copy())
    collection.objects.link(obj)
    obj.location = loc
    obj.rotation_euler = rot
    obj.scale = ((-1 if mirror else 1) * scale[0], scale[1], scale[2])
    apply_mat(obj, mat)
    return obj


def add_strut(name, a, b, radius, mat, collection):
    a, b = Vector(a), Vector(b)
    delta = b - a
    obj = add_cylinder(name, (a + b) * 0.5, radius, delta.length, mat, collection=collection)
    obj.rotation_mode = "QUATERNION"
    obj.rotation_quaternion = Vector((0, 0, 1)).rotation_difference(delta.normalized())
    return obj


def add_ribbon(name, origin, length, width, mat, collection, bend=0.22, phase=0.0):
    curve = bpy.data.curves.new(name, "CURVE")
    curve.dimensions = "3D"
    curve.bevel_depth = width
    curve.bevel_resolution = 3
    spline = curve.splines.new("BEZIER")
    spline.bezier_points.add(3)
    for i, p in enumerate(spline.bezier_points):
        t = i / 3.0
        p.co = (origin[0] + math.sin(t * math.pi * 1.3 + phase) * bend * t, origin[1] - 0.10 * t, origin[2] - length * t)
        p.handle_left_type = "AUTO"
        p.handle_right_type = "AUTO"
        p.radius = max(0.05, 1.0 - t * 0.88)
    obj = bpy.data.objects.new(name, curve)
    collection.objects.link(obj)
    curve.materials.append(mat)
    return obj


def add_thruster(name, loc, size, collection, mats, ribbon_length=2.1, twin=False):
    x, y, z = loc
    # Shared Tarsiege hierarchy: socket -> bearing -> receiver -> stage -> cavity/glow.
    add_sphere(name + "_BallSocket", (x, y + 0.03, z + 0.38 * size), (0.32 * size,) * 3, mats["mechanical"], collection)
    add_torus(name + "_Bearing", (x, y - 0.03, z + 0.27 * size), 0.33 * size, 0.075 * size, mats["accent"], collection=collection)
    add_cylinder(name + "_Receiver", (x, y, z + 0.02 * size), 0.41 * size, 0.62 * size, mats["armor"], collection=collection)
    add_torus(name + "_TorqueCollar", (x, y, z - 0.23 * size), 0.39 * size, 0.075 * size, mats["dark"], collection=collection)
    offsets = (-0.17 * size, 0.17 * size) if twin else (0.0,)
    for j, ox in enumerate(offsets):
        px = x + ox
        bell_scale = 0.72 if twin else 1.0
        add_cone(name + f"_ExhaustPetals_{j}", (px, y, z - 0.52 * size), 0.34 * size * bell_scale, 0.23 * size * bell_scale, 0.58 * size, mats["mechanical"], collection=collection)
        add_torus(name + f"_NozzleCavity_{j}", (px, y, z - 0.82 * size), 0.25 * size * bell_scale, 0.055 * size, mats["dark"], collection=collection)
        add_cylinder(name + f"_NozzleGlow_{j}", (px, y, z - 0.84 * size), 0.21 * size * bell_scale, 0.045 * size, mats["glow"], collection=collection)
        plume_origin = (px, y, z - 0.89 * size)
        add_cone(name + f"_HeatCore_{j}", (px, y, z - 0.89 * size - ribbon_length * 0.30), 0.06 * size, 0.16 * size * bell_scale, ribbon_length * 0.60, mats["core"], collection=collection)
        add_ribbon(name + f"_RibbonTrail_{j}A", plume_origin, ribbon_length, 0.045 * size, mats["ribbon"], collection, bend=0.15 * size, phase=0.0)
        add_ribbon(name + f"_RibbonTrail_{j}B", plume_origin, ribbon_length * 0.92, 0.025 * size, mats["ribbon"], collection, bend=0.19 * size, phase=math.pi)
        add_sphere(name + f"_SmokeWisps_{j}", (px + 0.13 * size, y + 0.05, z - ribbon_length * 0.82), (0.16 * size, 0.10 * size, 0.34 * size), mats["smoke"], collection)


def add_backbone(code, cls, collection, mats):
    scale = {"Light": 0.86, "Medium": 1.0, "Heavy": 1.22}[cls]
    width = {"Light": 2.15, "Medium": 2.65, "Heavy": 3.45}[cls]
    height = {"Light": 2.75, "Medium": 3.15, "Heavy": 3.65}[cls]
    add_box(code + "_BackBridge", (0, 0.25, 0.75), (width, 0.34 * scale, height), mats["dark"], bevel=0.18, collection=collection)
    add_box(code + "_PowerSpine", (0, -0.08, 0.82), (0.34 * scale, 0.38, height * 1.08), mats["accent"], bevel=0.08, collection=collection)
    add_box(code + "_UpperFairing", (0, -0.05, 2.0), (width * 0.82, 0.48, 0.66 * scale), mats["armor"], bevel=0.16, collection=collection)
    for side in (-1, 1):
        sx = side * width * 0.42
        add_box(code + f"_ScapularFairing_{side:+d}", (sx, -0.08, 1.52), (0.62 * scale, 0.46, 1.65 * scale), mats["armor"], bevel=0.15, rot=(0, 0, -side * 0.16), collection=collection)
        for rib in range(3):
            z = 1.48 - rib * 0.62 * scale
            add_strut(code + f"_BackRib_{side:+d}_{rib}", (side * 0.18, 0.01, z), (side * width * 0.48, -0.03, z - 0.15), 0.055 * scale, mats["mechanical"], collection)
    return scale, width, height


def thruster_layout(cls):
    if cls == "Light":
        return [(-1.23, -0.34, 1.25), (1.23, -0.34, 1.25), (-1.34, -0.32, -0.38), (1.34, -0.32, -0.38)], 0.72, 2.45
    if cls == "Medium":
        return [(-1.48, -0.42, 1.10), (1.48, -0.42, 1.10), (-1.52, -0.40, -0.58), (1.52, -0.40, -0.58)], 0.90, 2.25
    return [(-1.72, -0.55, 0.45), (1.72, -0.55, 0.45)], 1.30, 2.05


def ship_details(style, code, cls, collection, mats, donors):
    if style == "sparrow_feather":
        for side in (-1, 1):
            donor_obj(donors, "SparrowOuter", code + f"_SparrowOuter_{side:+d}", (side * 1.35, 0.05, 1.55), (1.15, 0.62, 0.36), (0.05, side * 0.18, -side * 0.34), mats["armor"], collection, mirror=side > 0)
            donor_obj(donors, "SparrowLower", code + f"_SparrowLower_{side:+d}", (side * 1.45, 0.0, -0.15), (0.88, 0.42, 0.28), (0.1, side * 0.12, -side * 0.28), mats["accent"], collection, mirror=side > 0)
    elif style == "shrike_razor":
        for side in (-1, 1):
            donor_obj(donors, "ShrikeWing", code + f"_ShrikeRazor_{side:+d}", (side * 1.22, 0.02, 0.95), (0.82, 0.30, 1.72), (0.0, side * 0.12, -side * 0.42), mats["armor"], collection, mirror=side > 0)
    elif style == "r35_scout":
        donor_obj(donors, "R35Hatch", code + "_R35HatchSpine", (0, -0.12, 1.05), (0.86, 0.34, 1.22), (math.pi / 2, 0, 0), mats["accent"], collection)
        for side in (-1, 1):
            donor_obj(donors, "R35Engine", code + f"_R35EngineCowl_{side:+d}", (side * 1.30, 0.04, 0.55), (0.72, 0.42, 1.20), (0, side * 0.15, 0), mats["armor"], collection, mirror=side > 0)
    elif style == "havoc_kite":
        for side in (-1, 1):
            donor_obj(donors, "HavocWing", code + f"_HavocKite_{side:+d}", (side * 1.15, 0.08, 1.10), (0.72, 0.22, 1.86), (0.0, side * 0.11, -side * 0.25), mats["armor"], collection, mirror=side > 0)
    elif style == "sparrow_crown":
        keys = [("SparrowOuter", 1.68, 1.48, 1.15, 0.46), ("SparrowInner", 1.36, 0.78, 0.92, 0.28), ("SparrowLower", 1.52, -0.22, 0.88, 0.22)]
        for key, x, z, sy, angle in keys:
            for side in (-1, 1):
                donor_obj(donors, key, code + f"_{key}_{side:+d}_{z}", (side * x, 0.04, z), (1.08, sy, 0.36), (0, side * 0.12, -side * angle), mats["armor"] if z > 0 else mats["accent"], collection, mirror=side > 0)
    elif style == "shrike_arrow":
        donor_obj(donors, "ShrikeCore", code + "_ShrikeCoreShroud", (0, 0.05, 0.92), (1.62, 0.44, 2.45), (0, 0, 0), mats["armor"], collection)
        for side in (-1, 1):
            donor_obj(donors, "ShrikeWing", code + f"_ShrikeWing_{side:+d}", (side * 1.42, 0.04, 0.82), (1.12, 0.34, 1.75), (0.0, side * 0.12, -side * 0.33), mats["accent"], collection, mirror=side > 0)
    elif style == "r35_drop_rail":
        for side in (-1, 1):
            donor_obj(donors, "R35Engine", code + f"_R35Receiver_{side:+d}", (side * 1.50, 0.06, 0.45), (0.92, 0.54, 1.76), (0, side * 0.12, 0), mats["armor"], collection, mirror=side > 0)
            donor_obj(donors, "R35Landing", code + f"_R35Rail_{side:+d}", (side * 0.78, -0.05, 0.64), (0.40, 0.30, 1.90), (0, 0, -side * 0.16), mats["mechanical"], collection, mirror=side > 0)
    elif style == "havoc_bastion":
        for side in (-1, 1):
            donor_obj(donors, "HavocWing", code + f"_HavocShield_{side:+d}", (side * 1.72, 0.12, 0.92), (1.58, 0.54, 2.92), (0, side * 0.18, -side * 0.18), mats["armor"], collection, mirror=side > 0)
            add_box(code + f"_LoadRail_{side:+d}", (side * 1.10, -0.10, 0.75), (0.28, 0.38, 2.75), mats["accent"], bevel=0.08, rot=(0, 0, -side * 0.08), collection=collection)
    elif style == "r35_siege":
        donor_obj(donors, "R35Hatch", code + "_R35SiegeHatch", (0, -0.10, 1.64), (1.45, 0.60, 1.44), (math.pi / 2, 0, 0), mats["accent"], collection)
        for side in (-1, 1):
            donor_obj(donors, "R35Engine", code + f"_R35MacroEngine_{side:+d}", (side * 1.72, 0.10, 0.40), (1.35, 0.86, 2.56), (0, side * 0.08, 0), mats["armor"], collection, mirror=side > 0)
            donor_obj(donors, "R35Landing", code + f"_R35Brace_{side:+d}", (side * 0.92, -0.10, 0.42), (0.48, 0.34, 2.30), (0, 0, -side * 0.18), mats["mechanical"], collection, mirror=side > 0)
    elif style == "chimera":
        donor_obj(donors, "ShrikeCore", code + "_ShrikeCentralKeel", (0, 0.05, 1.00), (1.68, 0.52, 2.78), (0, 0, 0), mats["accent"], collection)
        for side in (-1, 1):
            donor_obj(donors, "HavocWing", code + f"_HavocShoulder_{side:+d}", (side * 1.56, 0.12, 1.22), (1.16, 0.42, 2.42), (0, side * 0.14, -side * 0.20), mats["armor"], collection, mirror=side > 0)
            donor_obj(donors, "SparrowOuter", code + f"_SparrowVane_{side:+d}", (side * 2.16, 0.01, 0.92), (0.94, 0.34, 1.62), (0, side * 0.18, -side * 0.40), mats["accent"], collection, mirror=side > 0)


def build_design(code, label, cls, style, donors, mats):
    collection = bpy.data.collections.new(code + "_" + cls.upper())
    bpy.context.scene.collection.children.link(collection)
    collection["design_code"] = code
    collection["armor_class"] = cls
    collection["donor_style"] = style
    collection["unity_particle_stack"] = "SmokeWisps;HeatCore;GroundWash;RibbonTrail;RibbonTrail_Vortex"
    add_backbone(code, cls, collection, mats)
    ship_details(style, code, cls, collection, mats, donors)
    positions, size, ribbon_length = thruster_layout(cls)
    for idx, pos in enumerate(positions):
        add_thruster(code + f"_JetPivot_{idx + 1:02d}", pos, size, collection, mats, ribbon_length, twin=(style == "chimera"))
        side = -1 if pos[0] < 0 else 1
        add_strut(code + f"_Actuator_{idx + 1:02d}", (side * 0.42, -0.05, pos[2] + 0.56), (pos[0], pos[1], pos[2] + 0.36), 0.055 * size, mats["mechanical"], collection)
    # Small signal lamps carry the existing cyan emissive vocabulary.
    for side in (-1, 1):
        add_sphere(code + f"_Signal_{side:+d}", (side * 0.34, -0.30, 2.08), (0.075, 0.04, 0.16), mats["glow"], collection)
    return collection


def look_at(obj, target):
    direction = Vector(target) - obj.location
    obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()


def setup_render(mats):
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.resolution_x = 900
    scene.render.resolution_y = 900
    scene.render.resolution_percentage = 100
    if scene.world is None:
        scene.world = bpy.data.worlds.new("JetpackConceptWorld")
    scene.world.color = (0.006, 0.009, 0.014)
    scene.view_settings.look = "AgX - Medium High Contrast"
    # Keep this file portable across the Blender versions used by the project's
    # Unity importer. Emissive materials provide the effect preview without a
    # version-specific compositor graph.
    scene.use_nodes = False

    bpy.ops.object.camera_add(location=(7.4, -15.5, 6.7))
    camera = bpy.context.object
    camera.name = "ConceptCamera"
    camera.data.lens = 58
    camera.data.sensor_width = 36
    look_at(camera, (0, 0, 0.20))
    scene.camera = camera

    bpy.ops.object.light_add(type="AREA", location=(-5.0, -7.5, 9.0))
    key = bpy.context.object
    key.name = "Key_Softbox"
    key.data.energy = 1050
    key.data.shape = "DISK"
    key.data.size = 6.0
    look_at(key, (0, 0, 0.7))
    bpy.ops.object.light_add(type="AREA", location=(6.5, -3.0, 3.5))
    rim = bpy.context.object
    rim.name = "Rim_Cyan"
    rim.data.energy = 800
    rim.data.color = (0.12, 0.65, 1.0)
    rim.data.size = 4.0
    look_at(rim, (0, 0, 0.6))
    bpy.ops.object.light_add(type="AREA", location=(0.0, 3.0, 1.5))
    fill = bpy.context.object
    fill.name = "Warm_Fill"
    fill.data.energy = 600
    fill.data.color = (1.0, 0.32, 0.08)
    fill.data.size = 3.5
    look_at(fill, (0, 0, 0.4))
    return camera, [key, rim, fill]


def add_label(text_value, cls, mats):
    bpy.ops.object.text_add(location=(-2.90, -0.95, -3.02), rotation=(math.pi / 2, 0, 0))
    text_obj = bpy.context.object
    text_obj.name = "RenderLabel"
    text_obj.data.body = text_value
    text_obj.data.align_x = "LEFT"
    text_obj.data.align_y = "CENTER"
    text_obj.data.size = 0.33
    text_obj.data.extrude = 0.008
    text_obj.data.bevel_depth = 0.004
    text_obj.data.materials.append(mats["text"])
    return text_obj


def render_individuals(collections, mats, camera, lights):
    scene = bpy.context.scene
    render_helpers = {camera, *lights}
    for obj in bpy.context.scene.objects:
        if obj in render_helpers:
            obj.hide_render = False
    paths = []
    for code, label, cls, _ in DESIGNS:
        for col in collections:
            col.hide_render = col.name.split("_")[0] != code
        label_obj = add_label(label, cls, mats)
        scene.render.filepath = os.path.join(RENDER_DIR, code + ".png")
        bpy.ops.render.render(write_still=True)
        paths.append(scene.render.filepath)
        bpy.data.objects.remove(label_obj, do_unlink=True)
    for col in collections:
        col.hide_render = False
    return paths


def make_image_material(name, image_path):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    em = nt.nodes.new("ShaderNodeEmission")
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = bpy.data.images.load(image_path, check_existing=True)
    nt.links.new(tex.outputs["Color"], em.inputs["Color"])
    nt.links.new(em.outputs["Emission"], out.inputs["Surface"])
    return mat


def render_contact_sheet(image_paths, collections, camera, lights):
    scene = bpy.context.scene
    for col in collections:
        col.hide_render = True
    for obj in [camera, *lights]:
        obj.hide_render = True
    sheet = bpy.data.collections.new("CONTACT_SHEET")
    scene.collection.children.link(sheet)
    cell_w, cell_h = 3.45, 3.45
    for i, path in enumerate(image_paths):
        col = i % 5
        row = i // 5
        x = (col - 2) * cell_w
        z = (0.5 - row) * cell_h
        bpy.ops.mesh.primitive_plane_add(size=2, location=(x, 0, z), rotation=(math.pi / 2, 0, 0))
        plane = bpy.context.object
        plane.name = "Contact_" + DESIGNS[i][0]
        plane.scale = (cell_w * 0.48, cell_h * 0.48, 1)
        apply_mat(plane, make_image_material("MAT_Contact_" + DESIGNS[i][0], path))
        move_to_collection(plane, sheet)
    bpy.ops.object.camera_add(location=(0, -10, 0))
    sheet_cam = bpy.context.object
    sheet_cam.name = "ContactSheetCamera"
    sheet_cam.data.type = "ORTHO"
    sheet_cam.data.ortho_scale = 7.35
    look_at(sheet_cam, (0, 0, 0))
    scene.camera = sheet_cam
    scene.render.resolution_x = 3840
    scene.render.resolution_y = 1536
    scene.render.resolution_percentage = 100
    scene.render.filepath = os.path.join(RENDER_DIR, "JetpackShipReuse_ContactSheet.png")
    scene.use_nodes = False
    bpy.ops.render.render(write_still=True)
    sheet.hide_render = True
    for col in collections:
        col.hide_render = False
    camera.hide_render = False
    for light in lights:
        light.hide_render = False
    scene.camera = camera


def compose_contact_sheet(image_paths):
    """Tile the Blender renders without resampling/camera ambiguity."""
    ffmpeg = shutil.which("ffmpeg")
    if not ffmpeg:
        return
    layout = "|".join(f"{(i % 5) * 900}_{(i // 5) * 900}" for i in range(10))
    output = os.path.join(RENDER_DIR, "JetpackShipReuse_ContactSheet.png")
    command = [ffmpeg, "-y"]
    for path in image_paths:
        command.extend(["-i", path])
    command.extend([
        "-filter_complex",
        f"{''.join(f'[{i}:v]' for i in range(10))}xstack=inputs=10:layout={layout},scale=3840:1536",
        "-frames:v", "1",
        "-update", "1",
        output,
    ])
    subprocess.run(command, check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)


def main():
    os.makedirs(RENDER_DIR, exist_ok=True)
    reset_scene()
    donors = load_donors()
    mats = {
        "armor": material("JP_Armor_Ceramic", (0.52, 0.57, 0.60), metallic=0.62, roughness=0.28),
        "dark": material("JP_Graphite", (0.025, 0.035, 0.045), metallic=0.88, roughness=0.22),
        "mechanical": material("JP_Mechanical", (0.12, 0.15, 0.17), metallic=0.95, roughness=0.20),
        "accent": material("JP_Accent_Ochre", (0.80, 0.22, 0.035), metallic=0.58, roughness=0.27),
        "glow": material("JP_NozzleGlow", (0.02, 0.28, 0.55), metallic=0.1, roughness=0.18, emission=(0.03, 0.92, 1.0), emission_strength=10.0),
        "core": material("JP_HeatCore", (0.55, 0.93, 1.0), metallic=0.0, roughness=0.1, emission=(0.55, 0.93, 1.0), emission_strength=13.0, alpha=0.86),
        "ribbon": material("JP_RibbonTrail", (0.02, 0.30, 0.90), metallic=0.0, roughness=0.12, emission=(0.02, 0.42, 1.0), emission_strength=7.0, alpha=0.74),
        "smoke": material("JP_SmokeWisps", (0.10, 0.14, 0.19), metallic=0.0, roughness=1.0, alpha=0.18),
        "text": material("JP_Label", (0.64, 0.82, 0.92), metallic=0.0, roughness=0.6, emission=(0.18, 0.42, 0.55), emission_strength=1.4),
    }
    collections = [build_design(code, label, cls, style, donors, mats) for code, label, cls, style in DESIGNS]
    camera, lights = setup_render(mats)
    image_paths = render_individuals(collections, mats, camera, lights)
    render_contact_sheet(image_paths, collections, camera, lights)
    compose_contact_sheet(image_paths)
    bpy.context.scene["unity_reuse_sources"] = ";".join(SOURCES.values())
    bpy.context.scene["unity_gimballed_nozzle_reference"] = "Assets/Meshes/vehicle_jet_nozzle.asset (1.09 x 1.09 x 0.585 m bounds)"
    bpy.context.scene["unity_particle_reference"] = "HeatCore 52/s; SmokeWisps 42/s; GroundWash; RibbonTrail 1.8s; Vortex/Distortion"
    bpy.context.scene.render.resolution_x = 900
    bpy.context.scene.render.resolution_y = 900
    bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)
    print("JETPACK_MOCKUPS_COMPLETE", BLEND_PATH)


if __name__ == "__main__":
    main()
