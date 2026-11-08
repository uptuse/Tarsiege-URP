#!/usr/bin/env -S blender --background --python
"""Render a read-only, normalized pelvis comparison for Hunter donor review.

This script imports each source into an empty Blender scene, normalizes it to a
1.74 m standing height, and renders the same lower-abdomen / upper-thigh crop
from front, three-quarter, side, and back views. It never writes model assets.
"""

import math
import os

import bpy
from mathutils import Vector


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT_DIR = os.path.join(
    REPO, "Artifacts", "concepts", "light-hunter-rescue", "pelvis-donor-review")

MODELS = (
    ("HUNTER CURRENT", "Assets/Meshes/Character/SK_Hunter_PelvisV2.fbx"),
    ("TACTICAL", "Assets/FaxLab3D/SciFiRobotCharactersPack/Models/SK_Tactical.fbx"),
    ("EXTERMINATOR", "Assets/FaxLab3D/SciFiRobotCharactersPack/Models/SK_Exterminator.fbx"),
    ("TROOPER", "Assets/ThirdParty/SciFiTrooper/Models/SK_SciFiTrooperManV3.fbx"),
)

ANGLES = (
    ("FRONT", 0.0),
    ("THREE QUARTER", 38.0),
    ("SIDE", 90.0),
    ("BACK", 180.0),
)

TILE = 560
TARGET_HEIGHT = 1.74
PELVIS_Z_FRACTION = 0.535
ORTHO_HEIGHT_FRACTION = 0.42


def patch_fbx_lights():
    try:
        import importlib
        importer = importlib.import_module("io_scene_fbx.import_fbx")
        if hasattr(importer, "blen_read_light"):
            importer.blen_read_light = lambda *args, **kwargs: None
    except Exception:
        pass


def world_bounds(objects):
    mins = Vector((1e9, 1e9, 1e9))
    maxs = Vector((-1e9, -1e9, -1e9))
    for obj in objects:
        if obj.type != "MESH":
            continue
        for corner in obj.bound_box:
            point = obj.matrix_world @ Vector(corner)
            mins.x = min(mins.x, point.x)
            mins.y = min(mins.y, point.y)
            mins.z = min(mins.z, point.z)
            maxs.x = max(maxs.x, point.x)
            maxs.y = max(maxs.y, point.y)
            maxs.z = max(maxs.z, point.z)
    return mins, maxs


def import_and_normalize(relative_path):
    patch_fbx_lights()
    path = os.path.join(REPO, relative_path)
    if not os.path.isfile(path):
        raise FileNotFoundError(path)
    before = set(bpy.context.scene.objects)
    bpy.ops.import_scene.fbx(filepath=path)
    imported = [obj for obj in bpy.context.scene.objects if obj not in before]
    meshes = [obj for obj in imported if obj.type == "MESH"]
    if not meshes:
        raise RuntimeError("No mesh objects imported from " + path)

    bpy.context.view_layer.update()
    mins, maxs = world_bounds(meshes)
    height = maxs.z - mins.z
    scale = TARGET_HEIGHT / height
    center_x = (mins.x + maxs.x) * 0.5
    center_y = (mins.y + maxs.y) * 0.5

    pivot = bpy.data.objects.new("ReviewPivot", None)
    bpy.context.collection.objects.link(pivot)
    for obj in imported:
        if obj.parent is None:
            obj.parent = pivot
    pivot.scale = (scale, scale, scale)
    pivot.location = (-center_x * scale, -center_y * scale, -mins.z * scale)
    bpy.context.view_layer.update()
    return meshes


def look_at(obj, point):
    obj.rotation_euler = (Vector(point) - obj.location).to_track_quat("-Z", "Y").to_euler()


def setup_scene(angle_degrees):
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.display.shading.light = "STUDIO"
    scene.display.shading.studio_light = "paint.sl"
    scene.display.shading.color_type = "SINGLE"
    scene.display.shading.single_color = (0.49, 0.67, 0.82)
    scene.display.shading.show_shadows = True
    scene.display.shading.show_cavity = True
    scene.display.shading.cavity_type = "WORLD"
    scene.display.shading.curvature_ridge_factor = 2.0
    scene.display.shading.curvature_valley_factor = 1.4
    scene.display.shading.show_specular_highlight = True
    scene.render.resolution_x = TILE
    scene.render.resolution_y = TILE
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    scene.world = bpy.data.worlds.new("PelvisReviewWorld")
    scene.world.color = (0.012, 0.016, 0.022)

    camera_data = bpy.data.cameras.new("PelvisReviewCamera")
    camera_data.type = "ORTHO"
    camera_data.ortho_scale = TARGET_HEIGHT * ORTHO_HEIGHT_FRACTION
    camera = bpy.data.objects.new("PelvisReviewCamera", camera_data)
    bpy.context.collection.objects.link(camera)

    radians = math.radians(angle_degrees)
    center = Vector((0.0, 0.0, TARGET_HEIGHT * PELVIS_Z_FRACTION))
    distance = 4.0
    camera.location = (
        math.sin(radians) * distance,
        -math.cos(radians) * distance,
        center.z,
    )
    look_at(camera, center)
    scene.camera = camera


def render_model(label, relative_path):
    paths = []
    slug = label.lower().replace(" ", "_")
    for angle_label, angle in ANGLES:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        import_and_normalize(relative_path)
        setup_scene(angle)
        angle_slug = angle_label.lower().replace(" ", "_")
        path = os.path.join(OUT_DIR, "%s_%s.png" % (slug, angle_slug))
        bpy.context.scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        paths.append(path)
    return paths


def make_sheet(render_paths):
    try:
        from PIL import Image, ImageDraw, ImageFont
    except ModuleNotFoundError:
        print("Pillow is unavailable in Blender Python; run "
              "Tools/blender/compose_pelvis_donor_sheet.py with system Python.")
        return None

    header = 56
    row_label = 42
    sheet = Image.new(
        "RGB", (len(MODELS) * TILE, header + len(ANGLES) * (TILE + row_label)),
        (18, 21, 27))
    draw = ImageDraw.Draw(sheet)
    try:
        title_font = ImageFont.truetype("/System/Library/Fonts/Helvetica.ttc", 24)
        label_font = ImageFont.truetype("/System/Library/Fonts/Helvetica.ttc", 18)
    except Exception:
        title_font = ImageFont.load_default()
        label_font = title_font

    for column, (label, _) in enumerate(MODELS):
        draw.text((column * TILE + TILE // 2, 18), label, fill=(235, 239, 245),
                  font=title_font, anchor="mt")

    for row, (angle_label, _) in enumerate(ANGLES):
        row_y = header + row * (TILE + row_label)
        draw.rectangle((0, row_y, sheet.width, row_y + row_label), fill=(29, 35, 44))
        draw.text((18, row_y + row_label // 2), angle_label, fill=(135, 221, 255),
                  font=label_font, anchor="lm")
        for column in range(len(MODELS)):
            tile = Image.open(render_paths[column][row]).convert("RGB")
            sheet.paste(tile, (column * TILE, row_y + row_label))

    output = os.path.join(OUT_DIR, "pelvis_donor_review_sheet.png")
    sheet.save(output)
    return output


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    all_paths = []
    for label, relative_path in MODELS:
        all_paths.append(render_model(label, relative_path))
    output = make_sheet(all_paths)
    if output:
        print("wrote:", output)


if __name__ == "__main__":
    main()
