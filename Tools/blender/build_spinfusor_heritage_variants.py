"""Build ten editable, Unity-ready Spinfusor heritage variants in Blender.

The script is intentionally deterministic and part-authored: every silhouette change
is attached to a named physical component. There are no random offsets, generated
paint masks, or noise-driven forms.

Usage:
  blender -b Tools/blender/spinfusor-ingame-rigged.blend \
    -P Tools/blender/build_spinfusor_heritage_variants.py -- 0
"""

import bpy
import math
import sys
from pathlib import Path
from mathutils import Vector


ROOT = Path(__file__).resolve().parents[2]
SOURCE_DIR = ROOT / "Tools" / "blender" / "generated" / "spinfusor_heritage"
MODEL_DIR = ROOT / "Assets" / "Resources" / "Weapons" / "SpinfusorCustomization" / "Models"
PREVIEW_DIR = ROOT / "Artifacts" / "concepts" / "spinfusor-models"


VARIANTS = (
    ("T1Classic", "TRIBES 1 CLASSIC"),
    ("T2Classic", "TRIBES 2 CLASSIC"),
    ("T3Rivals", "TRIBES 3 RIVALS"),
    ("AscendPathfinder", "ASCEND PATHFINDER"),
    ("AscendBrute", "ASCEND BRUTE"),
    ("LegionsRaider", "LEGIONS RAIDER"),
    ("LegionsSentinel", "LEGIONS SENTINEL"),
    ("AerialAssault", "AERIAL ASSAULT"),
    ("VengeanceImperial", "VENGEANCE IMPERIAL"),
    ("VengeancePhoenix", "VENGEANCE PHOENIX"),
)


COLORS = {
    "SF_Body": (0.18, 0.28, 0.42, 1.0),
    "SF_Secondary": (0.48, 0.52, 0.56, 1.0),
    "SF_Accent": (0.76, 0.34, 0.08, 1.0),
    "SF_Metal": (0.25, 0.29, 0.33, 1.0),
    "SF_Polymer": (0.018, 0.025, 0.035, 1.0),
    "SF_Disc": (0.95, 0.30, 0.035, 1.0),
    "SF_Glow": (0.02, 0.72, 1.0, 1.0),
}


def args():
    if "--" not in sys.argv:
        raise RuntimeError("Expected a variant index after --")
    values = sys.argv[sys.argv.index("--") + 1:]
    if len(values) != 1:
        raise RuntimeError("Expected exactly one variant index")
    value = int(values[0])
    if value < 0 or value >= len(VARIANTS):
        raise RuntimeError("Variant index out of range: %s" % value)
    return value


def material(name):
    existing = bpy.data.materials.get(name)
    if existing:
        return existing
    mat = bpy.data.materials.new(name)
    mat.diffuse_color = COLORS[name]
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    if bsdf:
        if "Base Color" in bsdf.inputs:
            bsdf.inputs["Base Color"].default_value = COLORS[name]
        if "Metallic IOR Level" in bsdf.inputs:
            bsdf.inputs["Metallic IOR Level"].default_value = (
                1.0 if name in {"SF_Metal", "SF_Accent"} else 0.08
            )
        elif "Metallic" in bsdf.inputs:
            bsdf.inputs["Metallic"].default_value = (
                1.0 if name in {"SF_Metal", "SF_Accent"} else 0.08
            )
        if "Roughness" in bsdf.inputs:
            bsdf.inputs["Roughness"].default_value = (
                0.26 if name == "SF_Metal" else 0.38 if name == "SF_Accent" else 0.46
            )
        if name == "SF_Glow":
            if "Emission Color" in bsdf.inputs:
                bsdf.inputs["Emission Color"].default_value = COLORS[name]
            if "Emission Strength" in bsdf.inputs:
                bsdf.inputs["Emission Strength"].default_value = 5.0
    return mat


MATERIALS = {}


def assign(obj, category, slot_categories=None):
    if obj.type != "MESH":
        return obj
    slots = slot_categories or [category]
    # Clearing Blender material slots resets every polygon to slot zero. Preserve the
    # source artist's face-to-part map before substituting our semantic PBR roles; this
    # is what keeps the disc rings, hub, metal and glow authored rather than painted by
    # a generated mask.
    authored_indices = [polygon.material_index for polygon in obj.data.polygons]
    obj.data.materials.clear()
    for slot in slots:
        obj.data.materials.append(MATERIALS[slot])
    if len(slots) == 1:
        for polygon in obj.data.polygons:
            polygon.material_index = 0
    else:
        for polygon, authored_index in zip(obj.data.polygons, authored_indices):
            polygon.material_index = min(authored_index, len(slots) - 1)
    return obj


def classify_base():
    for obj in bpy.context.scene.objects:
        if obj.type != "MESH":
            continue
        key = obj.name.lower()
        if obj.name == "DiscProjectile":
            assign(obj, "SF_Disc", [
                "SF_Polymer", "SF_Disc", "SF_Disc", "SF_Accent", "SF_Metal",
                "SF_Disc", "SF_Glow", "SF_Polymer", "SF_Disc", "SF_Polymer",
            ])
        elif any(token in key for token in ("player_guide", "screen", "экран", "roundcube")):
            assign(obj, "SF_Glow")
        elif any(token in key for token in ("rail_trim", "reactorcore", "hex_vents", "phps_hex")):
            assign(obj, "SF_Metal")
        elif any(token in key for token in ("bezier", "wire", "scopebase", "long_gater", "split_flat", "plane.001")):
            assign(obj, "SF_Polymer")
        elif obj.name in {"Cylinder.001", "Cylinder.002", "Cube", "Cube.018", "Spinfusor_TopHousing_UpperPlate"}:
            assign(obj, "SF_Body")
        elif obj.name in {"Cylinder.003", "Cylinder.004", "Cylinder.005", "Cylinder.008", "Cube.010", "Spinfusor_TopHousing_OuterFrame"}:
            assign(obj, "SF_Secondary")
        elif obj.name in {"Cylinder.006", "Cylinder.009", "Cylinder.012", "Cylinder.014", "Cylinder.022", "Button", "basic_ringholes.001"}:
            assign(obj, "SF_Accent")
        elif any(token in key for token in ("black", "черный", "plane", "cube.008", "cube.011")):
            assign(obj, "SF_Polymer")
        else:
            assign(obj, "SF_Body")


def active(obj):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj


def bevel(obj, width=0.055, segments=3):
    mod = obj.modifiers.new("Authored edge", "BEVEL")
    mod.width = width
    mod.segments = segments
    return obj


def parent_preserve(obj, parent):
    world = obj.matrix_world.copy()
    obj.parent = parent
    obj.matrix_world = world


def box(name, location, dimensions, category, rotation=(0.0, 0.0, 0.0), parent=None, edge=0.055):
    bpy.ops.mesh.primitive_cube_add(location=location, rotation=rotation)
    obj = bpy.context.object
    obj.name = name
    obj.dimensions = dimensions
    active(obj)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    bevel(obj, min(edge, min(dimensions) * 0.32), 3)
    assign(obj, category)
    if parent:
        parent_preserve(obj, parent)
    return obj


def cylinder(name, location, radius, depth, category, rotation=(0.0, math.pi / 2.0, 0.0), vertices=24, parent=None):
    bpy.ops.mesh.primitive_cylinder_add(vertices=vertices, radius=radius, depth=depth,
                                       location=location, rotation=rotation)
    obj = bpy.context.object
    obj.name = name
    bevel(obj, min(radius * 0.12, 0.06), 2)
    assign(obj, category)
    if parent:
        parent_preserve(obj, parent)
    return obj


def torus(name, location, major, minor, category, rotation=(math.pi / 2.0, 0.0, 0.0), parent=None):
    bpy.ops.mesh.primitive_torus_add(major_radius=major, minor_radius=minor,
                                    major_segments=40, minor_segments=10,
                                    location=location, rotation=rotation)
    obj = bpy.context.object
    obj.name = name
    assign(obj, category)
    if parent:
        parent_preserve(obj, parent)
    return obj


def prism(name, profile, half_depth, category, parent=None, edge=0.045):
    count = len(profile)
    vertices = [(x, -half_depth, z) for x, z in profile]
    vertices += [(x, half_depth, z) for x, z in profile]
    faces = [tuple(range(count)), tuple(range(count, count * 2))[::-1]]
    for index in range(count):
        following = (index + 1) % count
        faces.append((index, following, following + count, index + count))
    mesh = bpy.data.meshes.new(name + "_MESH")
    mesh.from_pydata(vertices, [], faces)
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    bevel(obj, edge, 3)
    assign(obj, category)
    if parent:
        parent_preserve(obj, parent)
    return obj


def scale_named(names, scale):
    for name in names:
        obj = bpy.data.objects.get(name)
        if obj:
            obj.scale = Vector((obj.scale.x * scale[0], obj.scale.y * scale[1], obj.scale.z * scale[2]))


def append_donor(relative, source_name, new_name, location, dimensions, category, rotation=(0.0, 0.0, 0.0), parent=None):
    path = ROOT / relative
    loaded = []
    with bpy.data.libraries.load(str(path), link=False) as (source, target):
        target.objects = [source_name] if source_name in source.objects else []
        loaded = target.objects
    if not loaded or loaded[0] is None:
        raise RuntimeError("Missing donor %s in %s" % (source_name, path))
    obj = loaded[0]
    bpy.context.scene.collection.objects.link(obj)
    obj.name = new_name
    obj.rotation_euler = rotation
    bpy.context.view_layer.update()
    current = obj.dimensions.copy()
    obj.scale.x *= dimensions[0] / max(current.x, 0.0001)
    obj.scale.y *= dimensions[1] / max(current.y, 0.0001)
    obj.scale.z *= dimensions[2] / max(current.z, 0.0001)
    obj.location = location
    assign(obj, category)
    bevel(obj, min(dimensions) * 0.06, 2)
    if parent:
        parent_preserve(obj, parent)
    obj["kitbash_source"] = relative + "::" + source_name
    return obj


def top_root():
    return bpy.data.objects.get("DiscTopRailRecoil")


def build_variant(index):
    slug, label = VARIANTS[index]
    rail = top_root()

    if index == 0:  # T1: simple low, long rails and a readable open disc.
        scale_named(("Cylinder.001", "Cylinder.002"), (0.93, 1.0, 0.78))
        scale_named(("Cylinder.003", "Cylinder.004"), (0.90, 1.0, 0.72))
        box("HERITAGE_T1_TOP_RAIL", (-0.4, 0.0, 2.40), (5.6, 0.34, 0.18), "SF_Metal", parent=rail)
        for side in (-1, 1):
            box("HERITAGE_T1_SIDE_%s" % ("L" if side < 0 else "R"),
                (0.9, side * 0.66, 1.40), (4.8, 0.12, 0.22), "SF_Secondary")

    elif index == 1:  # T2: round industrial shroud and paired field coils.
        scale_named(("Cylinder.001", "Cylinder.002"), (1.02, 1.07, 0.94))
        torus("HERITAGE_T2_DISC_GUARD", (1.74, 0.0, 1.40), 1.72, 0.11, "SF_Metal")
        for side in (-1, 1):
            cylinder("HERITAGE_T2_COIL_%s" % side, (-1.2, side * 0.72, 1.02),
                     0.24, 3.7, "SF_Accent")
        box("HERITAGE_T2_SPINE", (-1.4, 0.0, 2.55), (4.4, 0.42, 0.25), "SF_Body", parent=rail)

    elif index == 2:  # T3: strong contemporary wedges and cyan channel spine.
        scale_named(("Cylinder.001", "Cylinder.002"), (0.96, 0.95, 0.84))
        prism("HERITAGE_T3_UPPER_WEDGE", [(-3.8, 2.18), (-2.8, 2.82), (2.6, 2.55),
              (4.7, 1.98), (2.4, 2.12)], 0.28, "SF_Secondary", parent=rail)
        prism("HERITAGE_T3_LOWER_WEDGE", [(-3.4, 0.82), (-2.4, 0.48), (3.8, 0.72),
              (5.0, 1.03), (1.2, 0.95)], 0.24, "SF_Polymer")
        box("HERITAGE_T3_ENERGY_CHANNEL", (0.25, 0.0, 2.63), (5.0, 0.08, 0.07), "SF_Glow", parent=rail, edge=0.015)

    elif index == 3:  # Ascend light: split prongs and reduced body mass.
        scale_named(("Cylinder.001", "Cylinder.002"), (0.90, 0.86, 0.73))
        scale_named(("Cylinder.005", "Cylinder.008"), (1.04, 0.82, 0.76))
        for side in (-1, 1):
            prism("HERITAGE_ASCEND_LIGHT_PRONG_%s" % side,
                  [(-2.9, 2.00), (-2.4, 2.35), (4.9, 2.22), (5.5, 2.02)],
                  0.10, "SF_Body", parent=rail)
            bpy.context.object.location.y = side * 0.34
        box("HERITAGE_ASCEND_LIGHT_GLOW", (1.2, 0.0, 2.31), (5.0, 0.12, 0.08), "SF_Glow", parent=rail, edge=0.018)

    elif index == 4:  # Ascend heavy: chaingun bearings become a muscular disc cradle.
        scale_named(("Cylinder.001", "Cylinder.002"), (1.10, 1.12, 1.02))
        append_donor("Tools/blender/chaingun-locked.blend", "ChaingunStationaryBearing",
                     "HERITAGE_ASCEND_BRUTE_CAGE", (-0.55, 0.0, 1.42),
                     (0.42, 1.52, 1.52), "SF_Metal", rotation=(0.0, math.pi / 2.0, 0.0))
        append_donor("Tools/blender/chaingun-locked.blend", "AnimationRing",
                     "HERITAGE_ASCEND_BRUTE_BEARING", (-1.15, 0.0, 1.42),
                     (0.36, 1.30, 1.30), "SF_Accent", rotation=(0.0, math.pi / 2.0, 0.0))
        prism("HERITAGE_ASCEND_BRUTE_BACK", [(-5.4, 0.62), (-4.8, 2.15),
              (-2.8, 2.48), (-2.15, 1.82), (-3.25, 0.68)], 0.52, "SF_Body")
        box("HERITAGE_ASCEND_BRUTE_TOP", (-1.35, 0.0, 2.48),
            (4.0, 0.72, 0.25), "SF_Secondary", parent=rail)

    elif index == 5:  # Legions raider: compact swept forks and exposed energy core.
        scale_named(("Cylinder.001", "Cylinder.002"), (0.84, 0.90, 0.72))
        for side in (-1, 1):
            prism("HERITAGE_LEGIONS_RAIDER_FORK_%s" % side,
                  [(-4.0, 1.78), (-3.3, 2.45), (3.8, 2.15), (5.6, 1.83), (2.0, 1.94)],
                  0.11, "SF_Secondary", parent=rail)
            bpy.context.object.location.y = side * 0.38
        cylinder("HERITAGE_LEGIONS_RAIDER_CORE", (-0.4, 0.0, 1.42), 0.34, 4.2,
                 "SF_Glow", vertices=20)
        torus("HERITAGE_LEGIONS_RAIDER_RING", (1.74, 0.0, 1.40), 1.46, 0.075, "SF_Accent")

    elif index == 6:  # Legions sentinel: broad shield and mortar-derived reactor collar.
        scale_named(("Cylinder.001", "Cylinder.002"), (1.06, 1.05, 0.92))
        append_donor("Tools/blender/mortar-locked.blend", "MortarDonorMechanism.015",
                     "HERITAGE_LEGIONS_SENTINEL_REACTOR", (-1.0, 0.0, 1.43),
                     (0.34, 1.06, 1.06), "SF_Metal", rotation=(0.0, math.pi / 2.0, 0.0))
        prism("HERITAGE_LEGIONS_SENTINEL_SHIELD", [(-4.7, 1.90), (-3.9, 2.58),
              (1.5, 2.58), (4.5, 2.10), (3.35, 1.92)], 0.34, "SF_Body", parent=rail)
        box("HERITAGE_LEGIONS_SENTINEL_VENT", (-1.0, 0.0, 2.79), (3.8, 0.18, 0.10), "SF_Glow", parent=rail, edge=0.02)

    elif index == 7:  # Aerial Assault: paired tubes and bold console-era collars.
        scale_named(("Cylinder.001", "Cylinder.002"), (0.98, 1.0, 0.86))
        for side in (-1, 1):
            cylinder("HERITAGE_AERIAL_TUBE_%s" % side, (-0.3, side * 0.70, 1.02),
                     0.25, 6.5, "SF_Secondary")
            for x in (-2.6, -0.3, 2.0):
                torus("HERITAGE_AERIAL_COLLAR_%s_%s" % (side, x), (x, side * 0.70, 1.02),
                      0.30, 0.055, "SF_Accent", rotation=(0.0, math.pi / 2.0, 0.0))
        box("HERITAGE_AERIAL_BRIDGE", (-0.4, 0.0, 2.36), (5.8, 0.52, 0.25), "SF_Body", parent=rail)

    elif index == 8:  # Vengeance Imperial: long precise barrel spine and ceremonial halo.
        scale_named(("Cylinder.001", "Cylinder.002"), (0.96, 0.93, 0.82))
        append_donor("Tools/blender/renegade-laser-rifle-locked.blend", "LaserBarrel",
                     "HERITAGE_VENGEANCE_IMPERIAL_SPINE", (0.2, 0.0, 2.48),
                     (7.4, 0.11, 0.11), "SF_Metal", rotation=(0.0, 0.0, math.pi / 2.0), parent=rail)
        torus("HERITAGE_VENGEANCE_IMPERIAL_HALO", (1.74, 0.0, 1.40), 1.62, 0.095, "SF_Glow")
        prism("HERITAGE_VENGEANCE_IMPERIAL_CREST", [(-4.5, 2.05), (-3.5, 2.78),
              (1.7, 2.66), (4.8, 2.12), (2.4, 2.22)], 0.25, "SF_Secondary", parent=rail)

    else:  # Vengeance Phoenix: forked warm plates and grenade-derived power collars.
        scale_named(("Cylinder.001", "Cylinder.002"), (1.00, 1.02, 0.88))
        append_donor("Tools/blender/viperfang-grenade-launcher.blend", "GrenadeBarrel",
                     "HERITAGE_VENGEANCE_PHOENIX_COLLAR", (-1.5, 0.0, 1.43),
                     (1.15, 1.15, 0.48), "SF_Accent", rotation=(math.pi / 2.0, 0.0, 0.0))
        for side in (-1, 1):
            prism("HERITAGE_VENGEANCE_PHOENIX_WING_%s" % side,
                  [(-4.4, 1.82), (-3.7, 2.55), (0.5, 2.48), (5.0, 1.92), (1.8, 2.08)],
                  0.13, "SF_Body", parent=rail)
            bpy.context.object.location.y = side * 0.36
        torus("HERITAGE_VENGEANCE_PHOENIX_RING", (1.74, 0.0, 1.40), 1.58, 0.09, "SF_Glow")
        box("HERITAGE_VENGEANCE_PHOENIX_HEAT", (-2.1, 0.0, 2.56), (3.0, 0.10, 0.09), "SF_Accent", parent=rail, edge=0.018)

    for obj in bpy.context.scene.objects:
        obj["spinfusor_variant"] = slug
        obj["spinfusor_inspiration"] = label
    return slug, label


def clean_animation():
    bpy.context.scene.frame_set(0)
    for obj in bpy.context.scene.objects:
        if obj.animation_data:
            obj.animation_data_clear()
    for action in tuple(bpy.data.actions):
        bpy.data.actions.remove(action)


def export_fbx(path):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in bpy.context.scene.objects:
        if obj.type in {"MESH", "EMPTY"} and not obj.hide_render:
            obj.hide_set(False)
            obj.select_set(True)
    bpy.ops.export_scene.fbx(
        filepath=str(path),
        use_selection=True,
        object_types={"EMPTY", "MESH"},
        use_mesh_modifiers=True,
        use_triangles=True,
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
        bake_anim=False,
        axis_forward="-Z",
        axis_up="Y",
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_UNITS",
        path_mode="AUTO",
    )


def render_preview(path):
    bpy.ops.object.camera_add(location=(-10.8, -14.5, 7.5))
    camera = bpy.context.object
    camera.name = "HERITAGE_PREVIEW_CAMERA"
    camera.data.lens = 58
    target = Vector((0.4, 0.0, 1.35))
    camera.rotation_euler = (target - camera.location).to_track_quat("-Z", "Y").to_euler()
    bpy.context.scene.camera = camera

    bpy.ops.object.light_add(type="AREA", location=(-2.5, -5.5, 8.5))
    key = bpy.context.object
    key.data.energy = 1450
    key.data.shape = "DISK"
    key.data.size = 6.5
    key.rotation_euler = (target - key.location).to_track_quat("-Z", "Y").to_euler()
    bpy.ops.object.light_add(type="AREA", location=(4.0, 4.5, 5.5))
    rim = bpy.context.object
    rim.data.energy = 1050
    rim.data.color = (0.18, 0.48, 1.0)
    rim.data.size = 5.0
    rim.rotation_euler = (target - rim.location).to_track_quat("-Z", "Y").to_euler()

    scene = bpy.context.scene
    try:
        scene.render.engine = "BLENDER_EEVEE_NEXT"
    except Exception:
        scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1200
    scene.render.resolution_y = 675
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.filepath = str(path)
    scene.world.color = (0.006, 0.010, 0.018)
    bpy.ops.render.render(write_still=True)


def main():
    index = args()
    SOURCE_DIR.mkdir(parents=True, exist_ok=True)
    MODEL_DIR.mkdir(parents=True, exist_ok=True)
    PREVIEW_DIR.mkdir(parents=True, exist_ok=True)
    global MATERIALS
    MATERIALS = {name: material(name) for name in COLORS}
    clean_animation()
    classify_base()
    slug, label = build_variant(index)

    blend_path = SOURCE_DIR / ("SpinfusorModel_%s.blend" % slug)
    fbx_path = MODEL_DIR / ("SpinfusorModel_%s.fbx" % slug)
    preview_path = PREVIEW_DIR / ("%02d_%s.png" % (index + 1, slug))
    bpy.context.scene["spinfusor_variant"] = slug
    bpy.context.scene["spinfusor_inspiration"] = label
    bpy.context.scene.frame_set(0)
    bpy.ops.wm.save_as_mainfile(filepath=str(blend_path))
    export_fbx(fbx_path)
    render_preview(preview_path)
    print("BUILT", slug, blend_path, fbx_path, preview_path)


if __name__ == "__main__":
    main()
