import bpy
import json
import math
import os
from mathutils import Vector


ROOT = "/Users/koshy/Tarsiege-URP"
MEDIUM_BLEND = os.path.join(ROOT, "Tools/blender/generated/official-armor/OFFICIAL_Medium.blend")
HEAVY_BLEND = os.path.join(ROOT, "Tools/blender/generated/official-armor/OFFICIAL_Heavy.blend")
OUTPUT_DIR = os.path.join(ROOT, "Artifacts/reviews/armor-proportions-v2")
OUTPUT_BLEND = os.path.join(ROOT, "Tools/blender/generated/official-armor/OFFICIAL_Light_Medium_Heavy_ProportionComparisonV2.blend")
os.makedirs(OUTPUT_DIR, exist_ok=True)


def append_collection(path, collection_name):
    with bpy.data.libraries.load(path, link=False) as (data_from, data_to):
        if collection_name not in data_from.collections:
            raise RuntimeError(f"Missing collection {collection_name} in {path}")
        data_to.collections = [collection_name]
    collection = data_to.collections[0]
    if collection.name not in bpy.context.scene.collection.children:
        bpy.context.scene.collection.children.link(collection)
    return collection


def ensure_material(name, color):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Metallic"].default_value = 0.22
    bsdf.inputs["Roughness"].default_value = 0.34
    return mat


def set_material(objects, material):
    for obj in objects:
        if obj.type != "MESH":
            continue
        obj.data.materials.clear()
        obj.data.materials.append(material)


def visible_bounds(objects):
    depsgraph = bpy.context.evaluated_depsgraph_get()
    points = []
    for obj in objects:
        if obj.type != "MESH" or obj.hide_render:
            continue
        evaluated = obj.evaluated_get(depsgraph)
        for corner in evaluated.bound_box:
            points.append(evaluated.matrix_world @ Vector(corner))
    if not points:
        raise RuntimeError("No visible mesh bounds")
    mins = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
    maxs = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
    return mins, maxs


def reset_pose(rig):
    if not rig or rig.type != "ARMATURE":
        return
    for pb in rig.pose.bones:
        pb.matrix_basis.identity()
    rig.data.pose_position = "POSE"


def create_pivot(name, top_level_objects):
    pivot = bpy.data.objects.new(name, None)
    bpy.context.scene.collection.objects.link(pivot)
    for obj in top_level_objects:
        world = obj.matrix_world.copy()
        obj.parent = pivot
        obj.matrix_world = world
    return pivot


def bone_point(rig, bone_name, which="head"):
    bone = rig.data.bones.get(bone_name)
    if bone is None:
        return None
    local = bone.head_local if which == "head" else bone.tail_local
    return rig.matrix_world @ local


def dist(a, b):
    return (a - b).length if a is not None and b is not None else None


def model_metrics(label, rig, meshes):
    mins, maxs = visible_bounds(meshes)
    height = maxs.z - mins.z
    left_shoulder = bone_point(rig, "arm_stretch.l")
    right_shoulder = bone_point(rig, "arm_stretch.r")
    elbow = bone_point(rig, "forearm_stretch.l")
    wrist = bone_point(rig, "hand.l")
    fingertip = bone_point(rig, "hand.l", "tail")
    left_hip = bone_point(rig, "thigh_stretch.l")
    right_hip = bone_point(rig, "thigh_stretch.r")
    knee = bone_point(rig, "leg_stretch.l")
    ankle = bone_point(rig, "foot.l")
    toe = bone_point(rig, "toe.l", "tail") or bone_point(rig, "foot.l", "tail")

    values = {
        "visible_height_m": height,
        "shoulder_joint_span_m": dist(left_shoulder, right_shoulder),
        "hip_joint_span_m": dist(left_hip, right_hip),
        "upper_arm_m": dist(left_shoulder, elbow),
        "forearm_m": dist(elbow, wrist),
        "hand_m": dist(wrist, fingertip),
        "arm_shoulder_to_fingertip_m": dist(left_shoulder, fingertip),
        "thigh_m": dist(left_hip, knee),
        "shin_m": dist(knee, ankle),
        "leg_hip_to_ankle_m": dist(left_hip, ankle),
        "foot_m": dist(ankle, toe),
    }
    ratios = {}
    for key, value in values.items():
        if key != "visible_height_m" and value is not None:
            ratios[key.replace("_m", "_pct_height")] = 100.0 * value / height
    return {"label": label, **values, **ratios}


def point_camera(camera, target):
    camera.rotation_euler = (Vector(target) - camera.location).to_track_quat("-Z", "Y").to_euler()


def configure_render():
    scene = bpy.context.scene
    try:
        scene.render.engine = "BLENDER_EEVEE_NEXT"
    except Exception:
        scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1600
    scene.render.resolution_y = 1000
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    scene.render.image_settings.color_mode = "RGBA"
    scene.view_settings.look = "AgX - Medium High Contrast"
    scene.render.resolution_percentage = 100
    if scene.world is None:
        scene.world = bpy.data.worlds.new("ProportionCompareWorld")
        scene.world.use_nodes = True
    scene.world.color = (0.006, 0.009, 0.012)
    if scene.world.use_nodes:
        bg = scene.world.node_tree.nodes.get("Background")
        bg.inputs["Color"].default_value = (0.004, 0.007, 0.01, 1)
        bg.inputs["Strength"].default_value = 0.2

    camera_data = bpy.data.cameras.new("ProportionCompareCamera")
    camera = bpy.data.objects.new("ProportionCompareCamera", camera_data)
    bpy.context.scene.collection.objects.link(camera)
    camera.data.type = "ORTHO"
    camera.data.lens = 55
    scene.camera = camera

    def area(name, location, energy, size, color):
        data = bpy.data.lights.new(name, "AREA")
        data.energy = energy
        data.shape = "DISK"
        data.size = size
        data.color = color
        obj = bpy.data.objects.new(name, data)
        bpy.context.scene.collection.objects.link(obj)
        obj.location = location
        point_camera(obj, (0, 0, 1.0))
        return obj

    area("Compare_Key", (-3.5, -4.5, 5.0), 1200, 4.0, (0.82, 0.94, 1.0))
    area("Compare_Fill", (4.0, -2.0, 2.7), 800, 3.2, (0.55, 0.76, 1.0))
    area("Compare_Rim", (1.5, 3.0, 4.2), 1350, 3.0, (0.55, 1.0, 0.86))

    floor_mat = ensure_material("CompareFloor", (0.018, 0.025, 0.03))
    bpy.ops.mesh.primitive_plane_add(size=20, location=(0, 0, -0.012))
    floor = bpy.context.object
    floor.name = "CompareFloor"
    floor.data.materials.append(floor_mat)
    return camera


def apply_layout(models, heights, axis="x", spacing=1.25):
    for model in models:
        pivot = model["pivot"]
        pivot.scale = (1, 1, 1)
        pivot.location = (0, 0, 0)
    bpy.context.view_layer.update()

    for model, target_height in zip(models, heights):
        mins, maxs = visible_bounds(model["meshes"])
        current_height = maxs.z - mins.z
        scale = target_height / current_height
        model["pivot"].scale = (scale, scale, scale)
    bpy.context.view_layer.update()

    positions = [-spacing, 0.0, spacing]
    for model, pos in zip(models, positions):
        mins, maxs = visible_bounds(model["meshes"])
        pivot = model["pivot"]
        pivot.location.z -= mins.z
        if axis == "x":
            pivot.location.x += pos
        else:
            pivot.location.y += pos
    bpy.context.view_layer.update()


def render_view(camera, path, view, ortho_scale):
    if view == "front":
        camera.location = (0, -9.0, 1.08)
    elif view == "side":
        camera.location = (9.0, 0, 1.08)
    elif view == "back":
        camera.location = (0, 9.0, 1.08)
    else:
        camera.location = (6.5, -6.5, 1.08)
    point_camera(camera, (0, 0, 1.08))
    camera.data.ortho_scale = ortho_scale
    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


# Keep only the current approved Light body visible in the source scene.
light_body = bpy.data.objects.get("Hunter_LOD0_BackWaistV1")
light_rig = bpy.data.objects.get("root")
if light_body is None or light_rig is None:
    raise RuntimeError("Current Light candidate or rig is missing")
for obj in bpy.context.scene.objects:
    if obj.type == "MESH":
        obj.hide_render = obj != light_body
light_body.hide_render = False
reset_pose(light_rig)

medium_collection = append_collection(MEDIUM_BLEND, "OFFICIAL_MEDIUM_ARMOR")
heavy_collection = append_collection(HEAVY_BLEND, "OFFICIAL_HEAVY_ARMOR")
medium_rig = bpy.data.objects.get("OFFICIAL_MEDIUM_RIG")
heavy_rig = bpy.data.objects.get("OFFICIAL_HEAVY_RIG")
reset_pose(medium_rig)
reset_pose(heavy_rig)

medium_meshes = [o for o in medium_collection.all_objects if o.type == "MESH"]
heavy_meshes = [o for o in heavy_collection.all_objects if o.type == "MESH"]
for obj in medium_meshes:
    obj.hide_render = False
for obj in heavy_meshes:
    obj.hide_render = obj.name != "Exterminator_LOD0"
heavy_meshes = [o for o in heavy_meshes if o.name == "Exterminator_LOD0"]

light_mat = ensure_material("Compare_Light", (0.08, 0.24, 0.23))
medium_mat = ensure_material("Compare_Medium", (0.12, 0.19, 0.25))
heavy_mat = ensure_material("Compare_Heavy", (0.23, 0.19, 0.16))
set_material([light_body], light_mat)
set_material(medium_meshes, medium_mat)
set_material(heavy_meshes, heavy_mat)

metrics = [
    model_metrics("Light", light_rig, [light_body]),
    model_metrics("Medium", medium_rig, medium_meshes),
    model_metrics("Heavy", heavy_rig, heavy_meshes),
]

light_pivot = create_pivot("PIVOT_Light", [light_rig])
medium_pivot = create_pivot("PIVOT_Medium", [medium_rig])
heavy_pivot = create_pivot("PIVOT_Heavy", [heavy_rig])
models = [
    {"label": "Light", "pivot": light_pivot, "meshes": [light_body]},
    {"label": "Medium", "pivot": medium_pivot, "meshes": medium_meshes},
    {"label": "Heavy", "pivot": heavy_pivot, "meshes": heavy_meshes},
]

camera = configure_render()

# Equal-height comparison isolates internal proportions.
apply_layout(models, [1.83, 1.83, 1.83], axis="x", spacing=1.18)
render_view(camera, os.path.join(OUTPUT_DIR, "equal_height_front.png"), "front", 3.80)
apply_layout(models, [1.83, 1.83, 1.83], axis="y", spacing=0.92)
render_view(camera, os.path.join(OUTPUT_DIR, "equal_height_side.png"), "side", 3.80)

# Intended class heights show the actual in-game silhouette relationship.
apply_layout(models, [1.7375935, 1.83, 2.15], axis="x", spacing=1.35)
render_view(camera, os.path.join(OUTPUT_DIR, "production_height_front.png"), "front", 4.25)
apply_layout(models, [1.7375935, 1.83, 2.15], axis="y", spacing=1.02)
render_view(camera, os.path.join(OUTPUT_DIR, "production_height_side.png"), "side", 4.25)

with open(os.path.join(OUTPUT_DIR, "metrics.json"), "w", encoding="utf-8") as handle:
    json.dump(metrics, handle, indent=2)

headers = [
    "Model", "Height", "Shoulder span %H", "Arm %H", "Upper arm %H",
    "Forearm %H", "Hip span %H", "Leg %H", "Thigh %H", "Shin %H"
]
rows = []
for m in metrics:
    rows.append([
        m["label"], f'{m["visible_height_m"]:.3f} m',
        f'{m.get("shoulder_joint_span_pct_height", 0):.1f}%',
        f'{m.get("arm_shoulder_to_fingertip_pct_height", 0):.1f}%',
        f'{m.get("upper_arm_pct_height", 0):.1f}%',
        f'{m.get("forearm_pct_height", 0):.1f}%',
        f'{m.get("hip_joint_span_pct_height", 0):.1f}%',
        f'{m.get("leg_hip_to_ankle_pct_height", 0):.1f}%',
        f'{m.get("thigh_pct_height", 0):.1f}%',
        f'{m.get("shin_pct_height", 0):.1f}%'
    ])
with open(os.path.join(OUTPUT_DIR, "metrics.md"), "w", encoding="utf-8") as handle:
    handle.write("# Armor proportion comparison\n\n")
    handle.write("| " + " | ".join(headers) + " |\n")
    handle.write("| " + " | ".join(["---"] * len(headers)) + " |\n")
    for row in rows:
        handle.write("| " + " | ".join(row) + " |\n")

bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)
result = {"blend": OUTPUT_BLEND, "output_dir": OUTPUT_DIR, "metrics": metrics}
