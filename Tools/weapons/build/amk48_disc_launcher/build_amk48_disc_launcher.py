"""Build the PDF-directed AMK-48 disc launcher kitbash in Blender.

Outputs a working .blend, FBX, and GLB plus a side-view review render.
Run with:
  blender --background --python Tools/weapons/build/amk48_disc_launcher/build_amk48_disc_launcher.py
"""

import bpy
import inspect
import math
from pathlib import Path
from bpy.props import BoolProperty
from mathutils import Matrix, Vector

ROOT = Path('/Users/koshy/Tarsiege-URP')
SOURCE = ROOT / 'Assets/ThirdParty/Weapons/amk-48-lazer-gun/amk-48-lazer-gun.fbx'
OUT = ROOT / 'Tools/weapons/build/amk48_disc_launcher'
OUT.mkdir(parents=True, exist_ok=True)

# Blender 5.1 compatibility for the bundled FBX importer.
try:
    bpy.types.CyclesLightSettings.cast_shadow = BoolProperty(default=True)
except Exception:
    pass

try:
    from io_scene_fbx import import_fbx
    source = inspect.getsource(import_fbx.blen_read_light)
    source = source.replace('lamp.cycles.cast_shadow = lamp.use_shadow', 'pass')
    exec(source, import_fbx.__dict__)
except Exception as error:
    print('FBX compatibility patch unavailable:', error)


def collection(name, parent=None):
    value = bpy.data.collections.new(name)
    (parent.children if parent else bpy.context.scene.collection.children).link(value)
    return value


def move_to_collection(obj, target):
    for current in tuple(obj.users_collection):
        current.objects.unlink(obj)
    target.objects.link(obj)


def world_bounds(objects):
    points = [obj.matrix_world @ Vector(corner) for obj in objects for corner in obj.bound_box]
    low = Vector((min(point.x for point in points), min(point.y for point in points), min(point.z for point in points)))
    high = Vector((max(point.x for point in points), max(point.y for point in points), max(point.z for point in points)))
    return low, high


def bevel_box(name, location, scale, material, target):
    bpy.ops.mesh.primitive_cube_add(location=location)
    obj = bpy.context.object
    obj.name = name
    obj.scale = scale
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    bevel = obj.modifiers.new('Machined edge', 'BEVEL')
    bevel.width = min(scale) * .22
    bevel.segments = 3
    obj.data.materials.append(material)
    move_to_collection(obj, target)
    return obj


def profile_prism(name, profile, half_depth, material, target, bevel=.035):
    """Extrude an angular side profile across Y for a non-boxy structural rail."""
    count = len(profile)
    vertices = [(x, -half_depth, z) for x, z in profile] + [(x, half_depth, z) for x, z in profile]
    faces = [tuple(range(count)), tuple(range(count, count * 2))[::-1]]
    for index in range(count):
        following = (index + 1) % count
        faces.append((index, following, following + count, index + count))
    mesh = bpy.data.meshes.new(name + '_MESH')
    mesh.from_pydata(vertices, [], faces)
    mesh.materials.append(material)
    obj = bpy.data.objects.new(name, mesh)
    target.objects.link(obj)
    modifier = obj.modifiers.new('Machined edge', 'BEVEL')
    modifier.width = bevel
    modifier.segments = 3
    return obj


def side_profile_plate(name, profile, center_y, thickness, material, target):
    """Create a thin chamfered casing plate on one side of the weapon."""
    count = len(profile)
    low_y = center_y - thickness * .5
    high_y = center_y + thickness * .5
    vertices = [(x, low_y, z) for x, z in profile] + [(x, high_y, z) for x, z in profile]
    faces = [tuple(range(count)), tuple(range(count, count * 2))[::-1]]
    for index in range(count):
        following = (index + 1) % count
        faces.append((index, following, following + count, index + count))
    mesh = bpy.data.meshes.new(name + '_MESH')
    mesh.from_pydata(vertices, [], faces)
    mesh.materials.append(material)
    obj = bpy.data.objects.new(name, mesh)
    target.objects.link(obj)
    bevel = obj.modifiers.new('Casing edge', 'BEVEL')
    bevel.width = .018
    bevel.segments = 2
    return obj


def duplicate_detail(source, name, target, offset):
    duplicate = source.copy()
    duplicate.data = source.data.copy()
    duplicate.name = name
    target.objects.link(duplicate)
    duplicate.matrix_world = source.matrix_world.copy()
    duplicate.matrix_world.translation += Vector(offset)
    return duplicate


bpy.ops.object.select_all(action='SELECT')
bpy.ops.object.delete(use_global=False)
bpy.ops.import_scene.fbx(filepath=str(SOURCE))

root_collection = collection('AMK48_DISC_LAUNCHER')
body_collection = collection('BODY_AND_RECEIVER', root_collection)
top_collection = collection('TOP_RAIL', root_collection)
bottom_collection = collection('BOTTOM_RAIL', root_collection)
disc_collection = collection('DISC_PROJECTILE_SEPARATE', root_collection)
feature_collection = collection('PLAYER_VIEW_FEATURES', root_collection)
removed_collection = collection('REMOVED_CENTRAL_BARREL_REFERENCE', root_collection)
removed_collection.hide_render = True
removed_collection.hide_viewport = True

meshes = [obj for obj in bpy.context.scene.objects if obj.type == 'MESH']

# The source model's detachable disc is a multi-object assembly below the receiver.
# Keep all authored materials and detail meshes, but move them under one explicit
# transform so the projectile can be animated or exported independently.
disc_names = {
    'Cube.004', 'Cube.032', 'Cylinder', 'Cylinder.004', 'Cylinder.009',
    'Cylinder.017', 'Cylinder.033', 'Cylinder.042', 'Cylinder.043',
    'flatfaceport.001', 'flatfaceport.002', 'flatfaceport.003',
    'long_thread.001', 'Plane.007', 'reactorcore.002', 'Span_Head.004',
}
disc_objects = [obj for obj in meshes if obj.name in disc_names]
disc_low, disc_high = world_bounds(disc_objects)
disc_center = (disc_low + disc_high) * .5

disc_root = bpy.data.objects.new('DISC_PROJECTILE_ROOT', None)
disc_collection.objects.link(disc_root)
for obj in disc_objects:
    matrix = obj.matrix_world.copy()
    move_to_collection(obj, disc_collection)
    obj.parent = disc_root
    obj.matrix_world = matrix

# Restore the authored disc scale, rotate its face horizontal, and stage it close
# to the rear structure with a small non-contact loading clearance.
disc_source_diameter = max(disc_high.x - disc_low.x, disc_high.z - disc_low.z)
disc_scale = 1.0
disc_source_thickness = disc_high.y - disc_low.y
disc_loaded_thickness = 1.00
disc_thickness_scale = disc_loaded_thickness / disc_source_thickness
disc_rotation = Matrix.Rotation(math.radians(90), 4, 'X')
disc_target = Vector((1.74, 0.0, 1.44))
disc_root.scale = (disc_scale, disc_thickness_scale, disc_scale)
disc_root.rotation_euler = (math.radians(90), 0, 0)
scaled_disc_center = Vector((disc_center.x * disc_scale,
                             disc_center.y * disc_thickness_scale,
                             disc_center.z * disc_scale))
disc_root.location = disc_target - (disc_rotation @ scaled_disc_center)
disc_root['kitbash_part'] = 'detachable_disc_projectile'
disc_root['fire_direction'] = '+X'
disc_root['orientation'] = 'horizontal'
disc_root['loaded_thickness'] = disc_loaded_thickness

# Preserve the authored asymmetric shell as a hidden reference. It is deliberately
# excluded from the projectile and export, leaving the thick disc fully exposed.
disc_holder_source = bpy.data.objects.get('Cylinder.004')
disc_holder = None
if disc_holder_source:
    source_world = disc_holder_source.matrix_world.copy()
    disc_holder_source.parent = None
    disc_holder_source.matrix_world = source_world
    move_to_collection(disc_holder_source, removed_collection)
    disc_holder_source.name = 'SOURCE_DISC_SHELL_REFERENCE'
    disc_holder_source.hide_render = True
    disc_holder_source.hide_viewport = True
    disc_objects = [obj for obj in disc_objects if obj is not disc_holder_source]

# Remove the central tube/cage while preserving its original source pieces in a
# hidden reference collection. The remaining authored upper and lower shells are
# the two rails requested in the brief.
central_barrel_names = {
    'BezierCircle', 'BezierCurve.002', 'BezierCurve.006', 'BezierCurve.007',
    'BezierCurve.008',
    'Cube.003', 'Cube.014', 'Cube.017', 'Cube.025', 'Cube.028', 'Cube.039',
    'Cylinder.002', 'Cylinder.006',
    'Cylinder.005', 'Cylinder.010', 'Cylinder.011', 'Cylinder.015',
    'Cylinder.016', 'Cylinder.023', 'Cylinder.027', 'Cylinder.038',
    'Cylinder.039', 'Cylinder.041', 'Cylinder.044',
    'couplerdiskalt', 'couplerdiskalt.001',
    'cylinoid1', 'cylinoid1.001', 'doublecylinoid', 'flatfaceport',
    'flatfaceport.004', 'hatchcoupler', 'Hex', 'holethree_circle.001',
    'holethree_circle.002', 'innerport', 'long_thread',
    'Plane.006',
    'Plane.008', 'Plane.009', 'Plane.010', 'Square', 'Text.001',
    'Roundcube.001', 'Roundcube.003', 'sidehandlesingle',
    'split_flatdouble', 'splitslider.001', 'Torus', 'Torus.001',
}

for obj in meshes:
    if obj in disc_objects or obj is disc_holder_source:
        continue
    if obj.name in central_barrel_names:
        move_to_collection(obj, removed_collection)
        continue
    low, high = world_bounds([obj])
    if high.x > .45 and low.z >= 1.72:
        move_to_collection(obj, top_collection)
    elif high.x > .45 and high.z <= 1.18:
        move_to_collection(obj, bottom_collection)
    else:
        move_to_collection(obj, body_collection)

# Reinforce the rear junction without closing the launch end. These short bridges
# sit entirely behind the loaded disc; the front remains open along +X.
white = next((material for material in bpy.data.materials if 'бел' in material.name.lower()), None)
black = next((material for material in bpy.data.materials if 'черный металл' in material.name.lower()), None)
fallback = bpy.data.materials.new('Rail reinforcement')
fallback.diffuse_color = (.12, .15, .2, 1)
rail_material = white or black or fallback
top_weld = profile_prism(
    'TOP_RAIL_RECEIVER_WELD',
    [(-.80, 1.87), (-.66, 2.11), (.05, 2.11), (.22, 2.05),
     (1.18, 2.05), (1.50, 1.96), (1.50, 1.87)],
    .27, rail_material, top_collection,
)
bottom_weld = profile_prism(
    'BOTTOM_RAIL_RECEIVER_WELD',
    [(-1.20, .96), (-1.02, .87), (2.68, .87), (3.20, .96),
     (3.20, 1.11), (-.92, 1.11), (-1.20, 1.04)],
    .27, rail_material, bottom_collection,
)

# Double both rails' side-to-side width without narrowing the vertical launch gap.
for obj in tuple(top_collection.objects) + tuple(bottom_collection.objects):
    if obj.type != 'MESH':
        continue
    center = obj.matrix_world.translation.copy()
    widen = Matrix.Translation(center) @ Matrix.Diagonal((1, 2, 1, 1)) @ Matrix.Translation(-center)
    obj.matrix_world = widen @ obj.matrix_world
    obj['rail_width_multiplier'] = 2.0

# Echo actual muzzle detailing at the receiver weld rather than adding unrelated
# decoration. The source Hex mesh is a perforated front-rail strip; mirrored copies
# make the long rear weld read as an intentional machined structure.
front_hex = bpy.data.objects.get('Hex')
if front_hex:
    left_vents = duplicate_detail(front_hex, 'REAR_WELD_HEX_VENTS_LEFT', feature_collection, (-4.38, 0, .005))
    right_vents = duplicate_detail(front_hex, 'REAR_WELD_HEX_VENTS_RIGHT', feature_collection, (-4.38, .36, .005))
    for detail in (left_vents, right_vents):
        detail['kitbash_source'] = 'AMK48 front rail Hex'

# Player-view readability: restrained cyan guide strips converge visually on the
# open muzzle and communicate the firing direction without text or HUD dependence.
guide_material = bpy.data.materials.new('Disc guide cyan')
guide_material.diffuse_color = (.025, .34, .52, 1)
guide_material.use_nodes = True
guide_bsdf = guide_material.node_tree.nodes.get('Principled BSDF')
guide_bsdf.inputs['Base Color'].default_value = (.015, .18, .28, 1)
guide_bsdf.inputs['Emission Color'].default_value = (.02, .55, .85, 1)
guide_bsdf.inputs['Emission Strength'].default_value = 2.2
for side in (-1, 1):
    strip = bevel_box(
        f'PLAYER_GUIDE_{"LEFT" if side < 0 else "RIGHT"}',
        (.68, side * .47, 2.135),
        (.72, .025, .018),
        guide_material,
        feature_collection,
    )
    strip['player_view_feature'] = 'disc trajectory guide'

# A pair of dark rear gussets visually welds the rails into the receiver and breaks
# the former plain rectangular silhouette without intruding into the flight path.
gusset_material = black or fallback
profile_prism(
    'TOP_REAR_GUSSET',
    [(-.73, 2.10), (-.49, 2.34), (.13, 2.34), (.46, 2.10)],
    .39, gusset_material, feature_collection, bevel=.025,
)
profile_prism(
    'BOTTOM_REAR_GUSSET',
    [(-1.08, .88), (-.78, .66), (-.06, .66), (.27, .88)],
    .39, gusset_material, feature_collection, bevel=.025,
)

# Slim dark insets carry the receiver's black structural language down both rear
# rails. They stay on the outer faces so the white rail edges remain readable and
# the disc flight corridor remains completely open.
rail_trim_material = black or fallback
top_trim_profile = [
    (-.55, 1.91), (-.40, 2.02), (1.12, 2.02),
    (1.38, 1.95), (1.38, 1.91),
]
bottom_trim_profile = [
    (-.88, .92), (-.67, 1.04), (2.58, 1.04),
    (2.96, .98), (2.96, .92),
]
for side, label in ((-1, 'LEFT'), (1, 'RIGHT')):
    top_trim = side_profile_plate(
        f'TOP_RAIL_TRIM_{label}', top_trim_profile,
        side * .55, .025, rail_trim_material, feature_collection,
    )
    bottom_trim = side_profile_plate(
        f'BOTTOM_RAIL_TRIM_{label}', bottom_trim_profile,
        side * .55, .025, rail_trim_material, feature_collection,
    )
    top_trim['rail_trim'] = 'black outer inset'
    bottom_trim['rail_trim'] = 'black outer inset'

# Remove typography everywhere by remapping font material slots to the authored
# white body material. Text mesh objects are already in the hidden reference group.
if white:
    for obj in bpy.context.scene.objects:
        if obj.type != 'MESH':
            continue
        for slot in obj.material_slots:
            if slot.material and 'шрифт' in slot.material.name.lower():
                slot.material = white
    clean_panel_profile = [
        (-1.95, 2.45), (-1.82, 2.78), (-.43, 2.78),
        (-.27, 2.62), (-.34, 2.45),
    ]
    side_profile_plate('CLEAN_CASING_LEFT', clean_panel_profile, -.296, .025, white, feature_collection)
    side_profile_plate('CLEAN_CASING_RIGHT', clean_panel_profile, .296, .025, white, feature_collection)

# Scene-level semantics for downstream Unity/animation work.
scene_root = bpy.data.objects.new('AMK48_DISC_LAUNCHER_ROOT', None)
root_collection.objects.link(scene_root)
scene_root['muzzle_axis'] = '+X'
scene_root['disc_diameter'] = disc_source_diameter
scene_root['brief'] = 'Separate disc; top and bottom rails connected at rear; muzzle open.'

if disc_holder:
    holder_world = disc_holder.matrix_world.copy()
    disc_holder.parent = scene_root
    disc_holder.matrix_world = holder_world

# Add explicit muzzle and disc sockets without changing the visible design.
for name, location in (
    ('SOCKET_DISC_LOADED', (1.74, 0, 1.44)),
    ('SOCKET_MUZZLE', (7.18, 0, 1.44)),
    ('SOCKET_RAIL_REAR', (.2, 0, 1.44)),
):
    marker = bpy.data.objects.new(name, None)
    root_collection.objects.link(marker)
    marker.location = location
    marker.empty_display_type = 'ARROWS'
    marker.empty_display_size = .18
    marker.parent = scene_root

# Save the editable source before export.
bpy.ops.wm.save_as_mainfile(filepath=str(OUT / 'AMK48_DiscLauncher.blend'))

# Export visible parts only. The hidden central barrel reference remains in .blend.
bpy.ops.object.select_all(action='DESELECT')
for obj in tuple(body_collection.objects) + tuple(top_collection.objects) + tuple(bottom_collection.objects) + tuple(disc_collection.objects) + tuple(feature_collection.objects) + (disc_root, scene_root):
    obj.select_set(True)
bpy.context.view_layer.objects.active = scene_root
bpy.ops.export_scene.fbx(
    filepath=str(OUT / 'AMK48_DiscLauncher.fbx'),
    use_selection=True,
    add_leaf_bones=False,
    path_mode='COPY',
    embed_textures=True,
    axis_forward='X',
    axis_up='Z',
)
bpy.ops.export_scene.gltf(
    filepath=str(OUT / 'AMK48_DiscLauncher.glb'),
    export_format='GLB',
    export_materials='EXPORT',
    export_image_format='AUTO',
    export_yup=True,
    use_selection=True,
    export_draco_mesh_compression_enable=True,
    export_draco_mesh_compression_level=6,
)

# Side-view validation render matching the annotated PDF.
removed_collection.hide_render = True
bpy.context.scene.render.engine = 'BLENDER_EEVEE'
bpy.context.scene.render.resolution_x = 1600
bpy.context.scene.render.resolution_y = 800
bpy.context.scene.render.resolution_percentage = 100
bpy.context.scene.render.image_settings.file_format = 'PNG'
bpy.context.scene.render.filepath = str(OUT / 'AMK48_DiscLauncher_preview.png')
bpy.context.scene.world.color = (.008, .012, .02)

bpy.ops.object.camera_add(location=(0, -27, 1.0), rotation=(math.radians(90), 0, 0))
camera = bpy.context.object
camera.name = 'REVIEW_CAMERA'
camera.data.type = 'ORTHO'
camera.data.ortho_scale = 16.2
bpy.context.scene.camera = camera

bpy.ops.object.light_add(type='AREA', location=(0, -6, 8))
key = bpy.context.object
key.data.energy = 1600
key.data.shape = 'RECTANGLE'
key.data.size = 9
key.rotation_euler = (math.radians(28), 0, 0)
bpy.ops.object.light_add(type='AREA', location=(3, 2, 5))
rim = bpy.context.object
rim.data.energy = 1100
rim.data.color = (.35, .62, 1.0)
rim.data.size = 7

bpy.ops.render.render(write_still=True)

# Three-quarter validation render: confirms the restored disc is horizontal and
# the upper/lower rails are twice the source width.
camera.data.type = 'PERSP'
camera.data.lens = 58
camera.location = (1.4, -18.5, 7.2)
camera.rotation_euler = (Vector((1.2, 0, 1.25)) - camera.location).to_track_quat('-Z', 'Y').to_euler()
bpy.context.scene.render.filepath = str(OUT / 'AMK48_DiscLauncher_preview_3q.png')
bpy.ops.render.render(write_still=True)

# Approximate in-game camera: elevated, behind the receiver, looking down the rails.
camera.data.lens = 54
camera.location = (-10.8, -5.8, 8.4)
camera.rotation_euler = (Vector((1.55, 0, 1.28)) - camera.location).to_track_quat('-Z', 'Y').to_euler()
bpy.context.scene.render.filepath = str(OUT / 'AMK48_DiscLauncher_preview_player.png')
bpy.ops.render.render(write_still=True)
print('BUILT', OUT / 'AMK48_DiscLauncher.blend')
print('DISC_OBJECTS', len(disc_objects), 'SOURCE_DIAMETER', round(disc_source_diameter, 3), 'SCALE', round(disc_scale, 4))
