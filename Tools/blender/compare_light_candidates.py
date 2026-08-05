#!/usr/bin/env -S blender --background --python
"""Render a side-by-side comparison of Light armor body candidates.

Produces a contact sheet: columns = models, rows = camera angles.
Models: humanized Hunter (Path C) | Trooper (Path B) | Tactical reference (Medium)

Usage:
    blender --background --python Tools/blender/compare_light_candidates.py

Output: Screenshots/Comparison/light_candidates_comparison.png
"""

import bpy, os, sys, math

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))

MODELS = [
    ("Humanized Hunter\n(Path C)",
     os.path.join(REPO, "Assets", "Meshes", "Character", "SK_Hunter_Codex.fbx"),
     0.94),
    ("Trooper\n(Path B)",
     os.path.join(REPO, "Assets", "ThirdParty", "SciFiTrooper", "Models",
                  "SK_SciFiTrooperManV3.fbx"),
     0.94),
    ("Tactical\n(Medium ref)",
     os.path.join(REPO, "Assets", "FaxLab3D", "SciFiRobotCharactersPack",
                  "Models", "SK_Tactical.fbx"),
     1.0),
]

ANGLES = [
    ("front",   0),
    ("3/4",    45),
    ("side",   90),
    ("back",  180),
]

TILE_W = 400
TILE_H = 600
OUT_DIR = os.path.join(REPO, "Screenshots", "Comparison")
OUT_FILE = os.path.join(OUT_DIR, "light_candidates_comparison.png")

CAMERA_DISTANCE = 3.2
CAMERA_HEIGHT = 1.0
LOOK_AT_HEIGHT = 0.9


def patch_fbx_lights():
    try:
        import importlib
        m = importlib.import_module("io_scene_fbx.import_fbx")
        if hasattr(m, "blen_read_light"):
            m.blen_read_light = lambda *a, **k: None
    except Exception:
        pass


def fresh_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def import_model(path):
    patch_fbx_lights()
    before = set(bpy.data.objects.keys())
    bpy.ops.import_scene.fbx(filepath=path)
    after = set(bpy.data.objects.keys())
    new_names = after - before
    return [bpy.data.objects[n] for n in new_names]


def get_model_bounds(objects):
    """Get the combined bounding box of all mesh objects."""
    min_co = [1e9, 1e9, 1e9]
    max_co = [-1e9, -1e9, -1e9]
    for obj in objects:
        if obj.type != 'MESH':
            continue
        for v in obj.data.vertices:
            world = obj.matrix_world @ v.co
            for i in range(3):
                min_co[i] = min(min_co[i], world[i])
                max_co[i] = max(max_co[i], world[i])
    return min_co, max_co


def center_model(objects):
    """Center the model at the origin, feet on the ground plane."""
    min_co, max_co = get_model_bounds(objects)
    cx = (min_co[0] + max_co[0]) / 2.0
    cy = (min_co[1] + max_co[1]) / 2.0
    cz = min_co[2]
    for obj in objects:
        obj.location.x -= cx
        obj.location.y -= cy
        obj.location.z -= cz


def scale_model(objects, factor):
    """Apply uniform scale to all objects."""
    for obj in objects:
        if obj.parent is None:
            obj.scale *= factor


def setup_lighting():
    """Three-point studio lighting."""
    # Key light
    key = bpy.data.lights.new("Key", 'AREA')
    key.energy = 200
    key.size = 2
    key_obj = bpy.data.objects.new("Key", key)
    bpy.context.collection.objects.link(key_obj)
    key_obj.location = (2, -2, 3)
    key_obj.rotation_euler = (math.radians(45), 0, math.radians(45))

    # Fill light
    fill = bpy.data.lights.new("Fill", 'AREA')
    fill.energy = 80
    fill.size = 3
    fill_obj = bpy.data.objects.new("Fill", fill)
    bpy.context.collection.objects.link(fill_obj)
    fill_obj.location = (-2, -1, 2)
    fill_obj.rotation_euler = (math.radians(60), 0, math.radians(-30))

    # Rim light
    rim = bpy.data.lights.new("Rim", 'POINT')
    rim.energy = 120
    rim_obj = bpy.data.objects.new("Rim", rim)
    bpy.context.collection.objects.link(rim_obj)
    rim_obj.location = (0, 2, 2.5)

    # Ambient world
    world = bpy.data.worlds.new("Studio")
    world.use_nodes = True
    bg = world.node_tree.nodes['Background']
    bg.inputs[0].default_value = (0.12, 0.12, 0.13, 1)
    bg.inputs[1].default_value = 0.5
    bpy.context.scene.world = world


def setup_camera(angle_deg, distance=CAMERA_DISTANCE, height=CAMERA_HEIGHT):
    """Position camera at the given angle around the origin."""
    cam_data = bpy.data.cameras.new("RenderCam")
    cam_data.lens = 80
    cam_data.clip_start = 0.1
    cam_data.clip_end = 100

    cam = bpy.data.objects.new("RenderCam", cam_data)
    bpy.context.collection.objects.link(cam)

    rad = math.radians(angle_deg)
    cam.location = (
        math.sin(rad) * distance,
        -math.cos(rad) * distance,
        height
    )

    # Point at the model center
    direction = bpy.data.objects.new("LookTarget", None)
    direction.location = (0, 0, LOOK_AT_HEIGHT)
    bpy.context.collection.objects.link(direction)

    constraint = cam.constraints.new('TRACK_TO')
    constraint.target = direction
    constraint.track_axis = 'TRACK_NEGATIVE_Z'
    constraint.up_axis = 'UP_Y'

    bpy.context.scene.camera = cam
    return cam, direction


def render_tile(filepath):
    """Render the current scene to a file."""
    scene = bpy.context.scene
    scene.render.resolution_x = TILE_W
    scene.render.resolution_y = TILE_H
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = 'PNG'
    scene.render.filepath = filepath
    scene.render.film_transparent = True

    scene.render.engine = 'BLENDER_WORKBENCH'
    if hasattr(scene, 'display') and hasattr(scene.display, 'shading'):
        scene.display.shading.light = 'STUDIO'
        scene.display.shading.color_type = 'MATERIAL'

    bpy.ops.render.render(write_still=True)


def composite_tiles(tiles, n_cols, n_rows, labels_col, labels_row):
    """Combine rendered tiles into a single contact sheet with labels."""
    try:
        from PIL import Image, ImageDraw, ImageFont
        has_pil = True
    except ImportError:
        has_pil = False

    if not has_pil:
        print("WARN: Pillow not available — tiles saved individually, no composite")
        return

    label_h = 30
    label_w = 80
    margin = 4

    sheet_w = label_w + n_cols * (TILE_W + margin) + margin
    sheet_h = label_h + n_rows * (TILE_H + margin) + margin

    sheet = Image.new('RGBA', (sheet_w, sheet_h), (30, 30, 32, 255))
    draw = ImageDraw.Draw(sheet)

    try:
        font = ImageFont.truetype("/System/Library/Fonts/Helvetica.ttc", 14)
        font_small = ImageFont.truetype("/System/Library/Fonts/Helvetica.ttc", 12)
    except Exception:
        font = ImageFont.load_default()
        font_small = font

    # Column headers (model names)
    for col, label in enumerate(labels_col):
        x = label_w + margin + col * (TILE_W + margin) + TILE_W // 2
        for i, line in enumerate(label.split('\n')):
            draw.text((x, 4 + i * 16), line, fill=(220, 220, 220), font=font_small,
                      anchor='mt')

    # Row labels (angles) and tiles
    for row, angle_label in enumerate(labels_row):
        y = label_h + margin + row * (TILE_H + margin) + TILE_H // 2
        draw.text((4, y), angle_label, fill=(180, 180, 180), font=font, anchor='lm')

        for col in range(n_cols):
            idx = row * n_cols + col
            if idx < len(tiles) and os.path.isfile(tiles[idx]):
                tile = Image.open(tiles[idx])
                # Composite onto dark bg
                bg = Image.new('RGBA', tile.size, (42, 42, 44, 255))
                bg.paste(tile, mask=tile)
                px = label_w + margin + col * (TILE_W + margin)
                py = label_h + margin + row * (TILE_H + margin)
                sheet.paste(bg, (px, py))

    sheet.save(OUT_FILE)
    print("OK: composite saved to %s" % OUT_FILE)


def main():
    print("=" * 60)
    print("Light armor candidate comparison")
    print("=" * 60)

    os.makedirs(OUT_DIR, exist_ok=True)
    tile_paths = []
    n_cols = len(MODELS)
    n_rows = len(ANGLES)
    col_labels = []
    row_labels = [a[0] for a in ANGLES]

    for col, (label, fbx_path, scale) in enumerate(MODELS):
        col_labels.append(label)
        if not os.path.isfile(fbx_path):
            print("SKIP: %s not found" % fbx_path)
            for row in range(n_rows):
                tile_paths.append("")
            continue

        print("\nModel %d: %s" % (col, label.replace('\n', ' ')))
        print("  FBX: %s" % fbx_path)

        for row, (angle_name, angle_deg) in enumerate(ANGLES):
            fresh_scene()
            objects = import_model(fbx_path)
            print("  %s: %d objects imported" % (angle_name, len(objects)))

            center_model(objects)
            if not (abs(scale - 1.0) < 0.001):
                scale_model(objects, scale)

            setup_lighting()
            cam, target = setup_camera(angle_deg)

            # Force depsgraph update
            bpy.context.view_layer.update()

            tile_name = "tile_%d_%d.png" % (col, row)
            tile_path = os.path.join(OUT_DIR, tile_name)
            render_tile(tile_path)
            tile_paths.append(tile_path)
            print("  rendered: %s" % tile_name)

    # Composite
    print("\nCompositing %d tiles into contact sheet..." % len(tile_paths))
    composite_tiles(tile_paths, n_cols, n_rows, col_labels, row_labels)

    # Cleanup individual tiles
    for p in tile_paths:
        if p and os.path.isfile(p):
            try:
                os.remove(p)
            except Exception:
                pass

    print("\nDone.")


if __name__ == "__main__":
    main()
