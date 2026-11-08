"""Build clean traced Obsidian Citadel retopology candidates in Blender.

The Meshy source is retained as a hidden reference only.  Every visible hard
surface in the generated candidates is rebuilt from planar prisms, ramps and
bevelled structural members; no source vertices are decimated into the result.
Outputs stay under Tools/blender/generated and do not touch Unity Assets.
"""

from __future__ import annotations

import json
import math
from pathlib import Path

import bpy
from mathutils import Vector


ROOT = Path("/Users/koshy/Tarsiege-URP")
OUT = ROOT / "Tools/blender/generated/obsidian-citadel/clean_retopo"
PREVIEWS = OUT / "Previews"
FBX_DIR = OUT / "Candidates"
SOURCE_NAME = "ObsidianCitadel_HIGH_POLY_INSPECTION"

PROFILES = [
    {"label": "Performance", "bevel": 1, "trim": 0, "rocks": 14},
    {"label": "Balanced", "bevel": 2, "trim": 1, "rocks": 24},
    {"label": "Hero", "bevel": 3, "trim": 2, "rocks": 38},
]


def ensure_dirs():
    for path in (OUT, PREVIEWS, FBX_DIR):
        path.mkdir(parents=True, exist_ok=True)


def material(name, color, metallic=0.0, roughness=0.7, emission=None):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if emission:
        bsdf.inputs["Emission Color"].default_value = (*emission[0], 1.0)
        bsdf.inputs["Emission Strength"].default_value = emission[1]
    return mat


M_CONCRETE = None
M_DARK = None
M_TRIM = None
M_CYAN = None
M_ROCK = None


def setup_materials():
    global M_CONCRETE, M_DARK, M_TRIM, M_CYAN, M_ROCK
    M_CONCRETE = material("M_Clean_CitadelConcrete", (0.026, 0.034, 0.040), 0.32, 0.64)
    M_DARK = material("M_Clean_Recess", (0.003, 0.006, 0.008), 0.48, 0.45)
    M_TRIM = material("M_Clean_Trim", (0.010, 0.017, 0.022), 0.62, 0.40)
    M_CYAN = material(
        "M_Clean_Cyan", (0.02, 0.34, 0.38), 0.15, 0.24,
        emission=((0.0, 0.82, 0.95), 4.0),
    )
    M_ROCK = material("M_Clean_Rock", (0.014, 0.017, 0.019), 0.0, 0.94)


def clear_generated():
    for collection in list(bpy.data.collections):
        if collection.name.startswith("CLEAN_RETOPO_"):
            bpy.data.collections.remove(collection)
    for obj in list(bpy.data.objects):
        if obj.name.startswith(("CleanRetopo_", "PreviewTerrain_")):
            bpy.data.objects.remove(obj, do_unlink=True)


def link_to(obj, collection):
    for c in list(obj.users_collection):
        c.objects.unlink(obj)
    collection.objects.link(obj)


def bevel(obj, amount, segments):
    mod = obj.modifiers.new("EdgeBevel", "BEVEL")
    mod.width = amount
    mod.segments = segments
    mod.limit_method = "ANGLE"
    mod.angle_limit = math.radians(22.0)
    mod.harden_normals = True
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.modifier_apply(modifier=mod.name)
    obj.select_set(False)


def cube(name, center, size, mat, collection, bevel_width=0.0, bevel_segments=1):
    bpy.ops.mesh.primitive_cube_add(location=center)
    obj = bpy.context.object
    obj.name = name
    obj.scale = (size[0] * 0.5, size[1] * 0.5, size[2] * 0.5)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    obj.data.materials.append(mat)
    link_to(obj, collection)
    if bevel_width:
        bevel(obj, bevel_width, bevel_segments)
    return obj


def prism(name, polygon, z0, z1, mat, collection, bevel_width=0.0, bevel_segments=1):
    n = len(polygon)
    verts = [(x, y, z0) for x, y in polygon] + [(x, y, z1) for x, y in polygon]
    faces = [tuple(range(n - 1, -1, -1)), tuple(range(n, 2 * n))]
    for i in range(n):
        j = (i + 1) % n
        faces.append((i, j, n + j, n + i))
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(verts, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    obj.data.materials.append(mat)
    if bevel_width:
        bevel(obj, bevel_width, bevel_segments)
    return obj


def yz_prism(name, x0, x1, yz, mat, collection, bevel_width=0.0, bevel_segments=1):
    n = len(yz)
    verts = [(x0, y, z) for y, z in yz] + [(x1, y, z) for y, z in yz]
    faces = [tuple(range(n - 1, -1, -1)), tuple(range(n, 2 * n))]
    for i in range(n):
        j = (i + 1) % n
        faces.append((i, j, n + j, n + i))
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(verts, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    obj.data.materials.append(mat)
    if bevel_width:
        bevel(obj, bevel_width, bevel_segments)
    return obj


def ramp(name, p0, p1, width, thickness, mat, collection, bevel_width, bevel_segments):
    p0, p1 = Vector(p0), Vector(p1)
    d = p1 - p0
    horizontal = Vector((d.x, d.y, 0.0))
    side = Vector((-horizontal.y, horizontal.x, 0.0)).normalized() * (width * 0.5)
    down = Vector((0.0, 0.0, thickness))
    verts = [
        p0 - side, p0 + side, p1 + side, p1 - side,
        p0 - side - down, p0 + side - down, p1 + side - down, p1 - side - down,
    ]
    faces = [
        (0, 1, 2, 3), (7, 6, 5, 4),
        (0, 4, 5, 1), (1, 5, 6, 2), (2, 6, 7, 3), (3, 7, 4, 0),
    ]
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata([v[:] for v in verts], [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    obj.data.materials.append(mat)
    bevel(obj, bevel_width, bevel_segments)
    return obj


def add_rock(name, location, scale, collection, subdivisions):
    bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=subdivisions, radius=1.0, location=location)
    obj = bpy.context.object
    obj.name = name
    obj.scale = scale
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    # Deterministic displacement avoids repeated smooth spheres.
    for v in obj.data.vertices:
        f = 1.0 + 0.10 * math.sin(v.co.x * 17.0 + v.co.y * 11.0 + v.co.z * 13.0)
        v.co *= f
    obj.data.materials.append(M_ROCK)
    link_to(obj, collection)
    return obj


def build_variant(profile):
    label = profile["label"]
    seg = profile["bevel"]
    detail = profile["trim"]
    coll = bpy.data.collections.new(f"CLEAN_RETOPO_{label}")
    bpy.context.scene.collection.children.link(coll)
    parts = []

    def C(name, center, size, mat=M_CONCRETE, b=0.008):
        o = cube(f"CleanRetopo_{label}_{name}", center, size, mat, coll, b, seg)
        parts.append(o)
        return o

    def P(name, poly, z0, z1, mat=M_CONCRETE, b=0.008):
        o = prism(f"CleanRetopo_{label}_{name}", poly, z0, z1, mat, coll, b, seg)
        parts.append(o)
        return o

    def R(name, p0, p1, width, thickness=0.055, mat=M_CONCRETE, b=0.006):
        o = ramp(f"CleanRetopo_{label}_{name}", p0, p1, width, thickness, mat, coll, b, seg)
        parts.append(o)
        return o

    def Y(name, x0, x1, yz, mat=M_CONCRETE, b=0.006):
        o = yz_prism(f"CleanRetopo_{label}_{name}", x0, x1, yz, mat, coll, b, seg)
        parts.append(o)
        return o

    # Central monolithic foundation and entrance court.
    P("CoreFoundation", [(-0.39, -0.44), (0.43, -0.44), (0.47, 0.30), (-0.43, 0.30)], -0.39, -0.10, b=0.014)
    P("UpperDeck", [(-0.34, -0.24), (0.37, -0.24), (0.39, 0.33), (-0.37, 0.33)], -0.105, -0.035, b=0.010)
    C("FrontCourt", (0.0, -0.50, -0.235), (0.42, 0.50, 0.065), b=0.007)
    C("FrontCourtLip", (0.0, -0.745, -0.255), (0.46, 0.045, 0.14), M_TRIM, 0.005)

    # Main entrance: deep dark recess surrounded by clean structural jambs.
    C("EntryVoid", (0.0, -0.448, -0.185), (0.245, 0.025, 0.19), M_DARK, 0.003)
    C("EntryJambL", (-0.151, -0.463, -0.17), (0.058, 0.07, 0.25), b=0.006)
    C("EntryJambR", (0.151, -0.463, -0.17), (0.058, 0.07, 0.25), b=0.006)
    C("EntryHeader", (0.0, -0.463, -0.045), (0.36, 0.07, 0.065), b=0.006)
    C("EntryCyanL", (-0.095, -0.486, -0.17), (0.012, 0.010, 0.125), M_CYAN, 0.001)
    C("EntryCyanR", (0.095, -0.486, -0.17), (0.012, 0.010, 0.125), M_CYAN, 0.001)

    # Four straight access routes following the source silhouette.
    R("FrontRamp", (0.00, -0.95, -0.405), (0.00, -0.72, -0.225), 0.30, 0.070, b=0.008)
    R("RightRamp", (0.48, -0.94, -0.43), (0.39, 0.10, -0.035), 0.22, 0.070, b=0.008)
    R("LeftLowerRamp", (-0.61, -0.84, -0.43), (-0.31, -0.34, -0.095), 0.21, 0.065, b=0.008)
    R("LeftSideRamp", (-0.86, -0.31, -0.43), (-0.41, 0.14, -0.06), 0.22, 0.065, b=0.008)

    # Strong parallel road rails preserve straight silhouettes at low topology.
    for road_name, p0, p1, width in [
        ("Front", (0.0, -0.95, -0.395), (0.0, -0.72, -0.215), 0.30),
        ("Right", (0.48, -0.94, -0.42), (0.39, 0.10, -0.025), 0.22),
        ("LeftLow", (-0.61, -0.84, -0.42), (-0.31, -0.34, -0.085), 0.21),
        ("LeftSide", (-0.86, -0.31, -0.42), (-0.41, 0.14, -0.05), 0.22),
    ]:
        a, bpt = Vector(p0), Vector(p1)
        h = Vector((bpt.x - a.x, bpt.y - a.y, 0.0))
        side = Vector((-h.y, h.x, 0.0)).normalized()
        for sign in (-1, 1):
            off = side * sign * (width * 0.44)
            R(f"{road_name}Rail{sign}", a + off, bpt + off, 0.022, 0.028, M_TRIM, 0.003)

    # Flanking platform masses and horizontal ledges.
    P("LeftWing", [(-0.68, -0.28), (-0.36, -0.28), (-0.35, 0.30), (-0.68, 0.20)], -0.28, -0.07, b=0.010)
    P("RightWing", [(0.35, -0.24), (0.69, -0.20), (0.67, 0.30), (0.38, 0.33)], -0.28, -0.06, b=0.010)
    C("LeftLedge", (-0.52, 0.12, -0.005), (0.31, 0.13, 0.07), b=0.006)
    C("RightLedge", (0.53, 0.12, 0.005), (0.30, 0.13, 0.07), b=0.006)
    C("LeftLedgeCyan", (-0.52, 0.051, 0.005), (0.16, 0.008, 0.012), M_CYAN, 0.001)
    C("RightLedgeCyan", (0.53, 0.051, 0.015), (0.16, 0.008, 0.012), M_CYAN, 0.001)

    # Twin tapered tower blades, traced as planar YZ profiles.
    left_profile = [
        (-0.05, -0.05), (0.12, 0.06), (0.30, 0.17),
        (0.70, 0.47), (0.78, 0.48), (0.73, 0.32),
        (0.34, 0.02), (0.18, -0.06),
    ]
    right_profile = [
        (-0.05, -0.05), (0.14, 0.07), (0.32, 0.18),
        (0.72, 0.47), (0.80, 0.48), (0.75, 0.32),
        (0.36, 0.02), (0.20, -0.06),
    ]
    Y("TowerBladeL", -0.145, -0.045, left_profile, b=0.010)
    Y("TowerBladeR", 0.055, 0.155, right_profile, b=0.010)
    Y("TowerSpineL", -0.098, -0.080, [(0.02, 0.00), (0.72, 0.42), (0.74, 0.43), (0.05, 0.01)], M_CYAN, 0.002)
    Y("TowerSpineR", 0.102, 0.120, [(0.03, 0.00), (0.74, 0.42), (0.76, 0.43), (0.06, 0.01)], M_CYAN, 0.002)
    C("TowerBridge", (0.005, 0.26, 0.075), (0.30, 0.14, 0.09), b=0.007)

    # Buttresses make the tower read as integrated rather than placed on top.
    for x in (-0.27, 0.28):
        R(f"TowerButtress{x:+.2f}", (x, -0.03, -0.045), (x * 0.55, 0.33, 0.19), 0.105, 0.055, b=0.006)

    # Clean facade ribs, panel recesses and cyan identifiers.
    for x in (-0.31, -0.22, 0.22, 0.31):
        C(f"FacadeRib{x:+.2f}", (x, -0.455, -0.16), (0.035, 0.045, 0.22), M_TRIM, 0.004)
    for x in (-0.265, 0.265):
        C(f"FacadeLight{x:+.2f}", (x, -0.481, -0.155), (0.012, 0.008, 0.09), M_CYAN, 0.001)

    # Retained rock is only a transition collar; the mountain belongs to terrain.
    rock_positions = []
    count = profile["rocks"]
    for i in range(count):
        t = i / max(1, count - 1)
        angle = math.radians(198.0 - 216.0 * t)
        radius = 0.49 + 0.18 * (0.5 + 0.5 * math.sin(i * 2.17))
        x = math.cos(angle) * radius
        y = 0.04 + math.sin(angle) * radius * 0.78
        z = -0.27 + 0.055 * math.sin(i * 1.71)
        rock_positions.append((x, y, z))
    for i, pos in enumerate(rock_positions):
        scale = (0.10 + 0.035 * ((i * 7) % 4), 0.09 + 0.03 * ((i * 5) % 3), 0.13 + 0.04 * ((i * 3) % 4))
        o = add_rock(f"CleanRetopo_{label}_Rock{i:02d}", pos, scale, coll, 1 if detail == 0 else 2)
        parts.append(o)

    # Additional straight trim remains optional and drives the three detail tiers.
    if detail >= 1:
        for y in (-0.16, 0.02, 0.20):
            C(f"DeckTrim{y:+.2f}", (0.01, y, -0.021), (0.66, 0.018, 0.022), M_TRIM, 0.003)
        for x in (-0.60, -0.48, 0.48, 0.60):
            C(f"WingVent{x:+.2f}", (x, -0.235, -0.10), (0.075, 0.012, 0.045), M_DARK, 0.002)
    if detail >= 2:
        for side in (-1, 1):
            for j in range(5):
                x = side * (0.43 + j * 0.045)
                C(f"HeroPanel{side}_{j}", (x, 0.235, 0.006), (0.030, 0.11, 0.018), M_TRIM, 0.002)
        for j in range(7):
            x = -0.18 + j * 0.06
            C(f"CourtPanel{j}", (x, -0.52, -0.198), (0.045, 0.11, 0.010), M_TRIM, 0.002)

    # Join into one monolithic render mesh while retaining material slots.
    bpy.ops.object.select_all(action="DESELECT")
    for obj in parts:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = parts[0]
    bpy.ops.object.join()
    final = bpy.context.object
    final.name = f"CleanRetopo_{label}_Monolithic"
    final.data.name = final.name + "_Mesh"
    # Remove duplicate co-located vertices inside each original part where possible.
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.remove_doubles(threshold=0.00001)
    # Produce a complete non-overlapping UV layout now so the 4K Meshy maps
    # can be projection-baked onto the clean trace without another topology
    # pass.  UV seams do not alter the render silhouette or triangle budget.
    bpy.ops.uv.smart_project(angle_limit=math.radians(66.0), island_margin=0.008)
    bpy.ops.object.mode_set(mode="OBJECT")
    bpy.ops.object.select_all(action="DESELECT")
    return final


def triangle_count(obj):
    return sum(max(1, len(p.vertices) - 2) for p in obj.data.polygons)


def export_fbx(obj, path):
    bpy.ops.object.select_all(action="DESELECT")
    obj.hide_set(False)
    obj.hide_render = False
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(
        filepath=str(path), use_selection=True, object_types={"MESH"},
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_UNITS",
        add_leaf_bones=False, bake_anim=False, path_mode="STRIP",
        mesh_smooth_type="FACE", use_triangles=True,
    )
    obj.select_set(False)


def look_at(obj, point):
    obj.rotation_euler = (Vector(point) - obj.location).to_track_quat("-Z", "Y").to_euler()


def setup_render():
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1600
    scene.render.resolution_y = 1000
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    scene.world.color = (0.0015, 0.0025, 0.0035)
    scene.view_settings.look = "AgX - Medium High Contrast"

    for obj in list(bpy.data.objects):
        if obj.type in {"CAMERA", "LIGHT"}:
            bpy.data.objects.remove(obj, do_unlink=True)
    bpy.ops.object.camera_add(location=(2.65, -3.20, 2.12))
    camera = bpy.context.object
    camera.name = "CleanRetopo_Camera"
    camera.data.lens = 55
    look_at(camera, (0.0, -0.03, -0.08))
    scene.camera = camera

    bpy.ops.object.light_add(type="AREA", location=(-1.6, -1.8, 2.6))
    key = bpy.context.object
    key.data.energy = 210
    key.data.shape = "DISK"
    key.data.size = 4.0
    look_at(key, (0.0, 0.0, -0.1))
    bpy.ops.object.light_add(type="AREA", location=(1.8, 0.4, 1.1))
    fill = bpy.context.object
    fill.data.energy = 105
    fill.data.color = (0.26, 0.55, 0.68)
    fill.data.size = 3.0
    look_at(fill, (0.0, 0.0, -0.1))
    bpy.ops.object.light_add(type="AREA", location=(0.0, 1.9, 2.0))
    rim = bpy.context.object
    rim.data.energy = 165
    rim.data.color = (0.18, 0.65, 0.78)
    rim.data.size = 2.5
    look_at(rim, (0.0, 0.25, 0.0))
    return camera


def add_preview_terrain():
    mat = material("M_Clean_PreviewTerrain", (0.030, 0.034, 0.018), 0.0, 0.96)
    obj = cube("PreviewTerrain_Plane", (0.0, 0.0, -0.505), (2.25, 2.25, 0.035), mat, bpy.context.scene.collection, 0.02, 2)
    return obj


def render_candidates(candidates, camera):
    scene = bpy.context.scene
    for candidate in candidates.values():
        candidate.hide_render = True
    views = {
        "front": ((2.65, -3.20, 2.12), (0.0, -0.02, -0.08), 55),
        "top": ((0.0, -0.02, 4.15), (0.0, 0.0, -0.12), 55),
    }
    for label, candidate in candidates.items():
        candidate.hide_render = False
        for view, (location, target, lens) in views.items():
            camera.location = location
            camera.data.lens = lens
            look_at(camera, target)
            scene.render.filepath = str(PREVIEWS / f"ObsidianCitadel_CleanRetopo_{label}_{view}.png")
            bpy.ops.render.render(write_still=True)
        candidate.hide_render = True


def main():
    ensure_dirs()
    clear_generated()
    setup_materials()
    source = bpy.data.objects.get(SOURCE_NAME)
    if source is None:
        raise RuntimeError(f"Missing tracing reference {SOURCE_NAME}")
    source.hide_render = True
    source.hide_set(True)
    source.display_type = "WIRE"
    source.name = "REFERENCE_Meshy_ObsidianCitadel_Hidden"

    candidates = {}
    stats = {}
    for profile in PROFILES:
        obj = build_variant(profile)
        label = profile["label"]
        candidates[label] = obj
        stats[label] = {
            "vertices": len(obj.data.vertices),
            "polygons": len(obj.data.polygons),
            "triangles": triangle_count(obj),
        }
        export_fbx(obj, FBX_DIR / f"ObsidianCitadel_CleanRetopo_{label}.fbx")
        obj.hide_set(True)
        obj.hide_render = True

    add_preview_terrain()
    camera = setup_render()
    render_candidates(candidates, camera)
    for obj in candidates.values():
        obj.hide_set(False)
        obj.hide_render = True
    candidates["Balanced"].hide_render = False
    candidates["Balanced"].hide_set(False)

    blend_path = OUT / "ObsidianCitadel_CleanRetopo_Candidates.blend"
    bpy.ops.wm.save_as_mainfile(filepath=str(blend_path))
    manifest = {
        "blend": str(blend_path),
        "source_role": "hidden tracing reference only",
        "unity_touched": False,
        "stats": stats,
        "fbx": {label: str(FBX_DIR / f"ObsidianCitadel_CleanRetopo_{label}.fbx") for label in candidates},
        "previews": [str(p) for p in sorted(PREVIEWS.glob("*.png"))],
    }
    (OUT / "manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    globals()["result"] = manifest


main()
