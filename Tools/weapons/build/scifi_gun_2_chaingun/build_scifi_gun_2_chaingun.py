"""Forge Sci-Fi Gun 2 into an animation-ready six-barrel rotary machine gun.

Run with:
  blender --background --python Tools/weapons/build/scifi_gun_2_chaingun/build_scifi_gun_2_chaingun.py

The source gun remains untouched. The build removes its malformed authored
front assembly and replaces it with six clean procedural barrels positioned
at exact 60-degree intervals around one rotating centerline.
"""

import bpy
import math
import shutil
from collections import deque
from pathlib import Path
from mathutils import Vector


ROOT = Path('/Users/koshy/Tarsiege-URP')
BASE = ROOT / 'Tools/gun-viewer/models/sci-fi-gun-2.glb'
OUT = ROOT / 'Tools/weapons/build/scifi_gun_2_chaingun'
OUT.mkdir(parents=True, exist_ok=True)

ROTOR_COMPONENTS = {17, 18, 19, 20, 21, 22, 23}
TARGET_ROTOR_AXIS = Vector((5.15, 0.0, 0.90))
ROTOR_X_OFFSET = -0.90
BARREL_REAR_X = 4.40
BARREL_FRONT_X = 10.70
BARREL_RING_RADIUS = 1.32
BARREL_RADIUS = .66
BARREL_START_ANGLE = math.radians(15)


def collection(name, parent=None):
    value = bpy.data.collections.new(name)
    (parent.children if parent else bpy.context.scene.collection.children).link(value)
    return value


def move_to_collection(obj, target):
    for current in tuple(obj.users_collection):
        current.objects.unlink(obj)
    target.objects.link(obj)


def make_material(name, color, metallic, roughness, emission=None, emission_strength=0.0):
    material = bpy.data.materials.new(name)
    material.diffuse_color = (*color, 1.0)
    material.use_nodes = True
    bsdf = material.node_tree.nodes.get('Principled BSDF')
    bsdf.inputs['Base Color'].default_value = (*color, 1.0)
    bsdf.inputs['Metallic'].default_value = metallic
    bsdf.inputs['Roughness'].default_value = roughness
    if emission:
        bsdf.inputs['Emission Color'].default_value = (*emission, 1.0)
        bsdf.inputs['Emission Strength'].default_value = emission_strength
    return material


def make_glass_material(name, color, alpha=.22):
    material = bpy.data.materials.new(name)
    material.diffuse_color = (*color, alpha)
    material.use_nodes = True
    bsdf = material.node_tree.nodes.get('Principled BSDF')
    bsdf.inputs['Base Color'].default_value = (*color, 1.0)
    bsdf.inputs['Metallic'].default_value = .04
    bsdf.inputs['Roughness'].default_value = .08
    bsdf.inputs['Transmission Weight'].default_value = .92
    bsdf.inputs['IOR'].default_value = 1.45
    bsdf.inputs['Alpha'].default_value = alpha
    if hasattr(material, 'surface_render_method'):
        material.surface_render_method = 'DITHERED'
    return material


def connected_components(obj):
    """Return stable vertex components while welding glTF hard-edge duplicates."""
    mesh = obj.data
    adjacency = [set() for _ in mesh.vertices]
    for edge in mesh.edges:
        a, b = edge.vertices
        adjacency[a].add(b)
        adjacency[b].add(a)
    coincident = {}
    for vertex in mesh.vertices:
        key = tuple(round(value, 5) for value in vertex.co)
        coincident.setdefault(key, []).append(vertex.index)
    for group in coincident.values():
        if len(group) < 2:
            continue
        anchor = group[0]
        for duplicate in group[1:]:
            adjacency[anchor].add(duplicate)
            adjacency[duplicate].add(anchor)

    unseen = set(range(len(mesh.vertices)))
    components = []
    while unseen:
        seed = unseen.pop()
        queue = deque([seed])
        component = {seed}
        while queue:
            current = queue.popleft()
            for neighbor in adjacency[current]:
                if neighbor in unseen:
                    unseen.remove(neighbor)
                    component.add(neighbor)
                    queue.append(neighbor)
        components.append(component)
    return components


def isolate_components(source, component_ids, name, target):
    components = connected_components(source)
    keep = set().union(*(components[index] for index in component_ids))
    duplicate = source.copy()
    duplicate.data = source.data.copy()
    duplicate.name = name
    target.objects.link(duplicate)

    bpy.ops.object.select_all(action='DESELECT')
    duplicate.select_set(True)
    bpy.context.view_layer.objects.active = duplicate
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='DESELECT')
    bpy.ops.object.mode_set(mode='OBJECT')
    for vertex in duplicate.data.vertices:
        vertex.select = vertex.index not in keep
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.delete(type='VERT')
    bpy.ops.object.mode_set(mode='OBJECT')
    duplicate.select_set(False)
    return duplicate


def transform_world_vertices(obj, transform):
    matrix = obj.matrix_world.copy()
    inverse = matrix.inverted()
    for vertex in obj.data.vertices:
        vertex.co = inverse @ transform(matrix @ vertex.co)


def delete_world_vertices(obj, predicate):
    """Delete source geometry inside an explicitly bounded design-removal area."""
    matrix = obj.matrix_world.copy()
    bpy.ops.object.select_all(action='DESELECT')
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='DESELECT')
    bpy.ops.object.mode_set(mode='OBJECT')
    for vertex in obj.data.vertices:
        vertex.select = predicate(matrix @ vertex.co)
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.delete(type='VERT')
    bpy.ops.object.mode_set(mode='OBJECT')
    obj.select_set(False)


def translate_world_components(obj, predicate, delta):
    """Translate whole welded mesh islands selected by their world bounds."""
    matrix = obj.matrix_world.copy()
    inverse = matrix.inverted()
    shift = Vector(delta)
    for component in connected_components(obj):
        points = [matrix @ obj.data.vertices[index].co for index in component]
        minimum = Vector(tuple(min(point[axis] for point in points) for axis in range(3)))
        maximum = Vector(tuple(max(point[axis] for point in points) for axis in range(3)))
        if predicate(minimum, maximum):
            for index in component:
                vertex = obj.data.vertices[index]
                vertex.co = inverse @ (matrix @ vertex.co + shift)


def align_world_component_tops(obj, predicate, top_z):
    """Lower intact welded islands until their highest point reaches top_z."""
    matrix = obj.matrix_world.copy()
    inverse = matrix.inverted()
    for component in connected_components(obj):
        points = [matrix @ obj.data.vertices[index].co for index in component]
        minimum = Vector(tuple(min(point[axis] for point in points) for axis in range(3)))
        maximum = Vector(tuple(max(point[axis] for point in points) for axis in range(3)))
        if predicate(minimum, maximum) and maximum.z > top_z:
            shift = Vector((0.0, 0.0, top_z - maximum.z))
            for index in component:
                vertex = obj.data.vertices[index]
                vertex.co = inverse @ (matrix @ vertex.co + shift)


def align_world_component_group_top(obj, predicate, top_z):
    """Lower a set of welded islands together, preserving their spacing."""
    matrix = obj.matrix_world.copy()
    inverse = matrix.inverted()
    selected = []
    highest = None
    for component in connected_components(obj):
        points = [matrix @ obj.data.vertices[index].co for index in component]
        minimum = Vector(tuple(min(point[axis] for point in points) for axis in range(3)))
        maximum = Vector(tuple(max(point[axis] for point in points) for axis in range(3)))
        if predicate(minimum, maximum):
            selected.extend(component)
            highest = maximum.z if highest is None else max(highest, maximum.z)
    if highest is None or highest <= top_z:
        return
    shift = Vector((0.0, 0.0, top_z - highest))
    for index in selected:
        vertex = obj.data.vertices[index]
        vertex.co = inverse @ (matrix @ vertex.co + shift)


def scale_world_region_z(obj, predicate, pivot_z, factor):
    """Compress selected world-space vertices vertically around a fixed datum."""
    matrix = obj.matrix_world.copy()
    inverse = matrix.inverted()
    for vertex in obj.data.vertices:
        point = matrix @ vertex.co
        if predicate(point):
            point.z = pivot_z + (point.z - pivot_z) * factor
            vertex.co = inverse @ point


def override_material(obj, material):
    obj.data.materials.clear()
    obj.data.materials.append(material)
    for polygon in obj.data.polygons:
        polygon.material_index = 0


def parent_preserve(obj, parent):
    bpy.context.view_layer.update()
    world = obj.matrix_world.copy()
    parent_world = parent.matrix_world.copy()
    obj.parent = parent
    obj.matrix_parent_inverse = parent_world.inverted()
    obj.matrix_basis = world


def cylinder(name, location, radius, depth, material, target, parent=None, vertices=32):
    bpy.ops.mesh.primitive_cylinder_add(
        vertices=vertices,
        radius=radius,
        depth=depth,
        location=location,
        rotation=(0.0, math.radians(90), 0.0),
    )
    obj = bpy.context.object
    obj.name = name
    obj.data.materials.append(material)
    bevel = obj.modifiers.new('Machined edge', 'BEVEL')
    bevel.width = min(radius * .16, .055)
    bevel.segments = 2
    move_to_collection(obj, target)
    if parent:
        parent_preserve(obj, parent)
    return obj


def cylinder_sleeve(name, rear_x, front_x, radius, material, target, parent=None, segments=64):
    """Create an open-ended cylindrical shell along X for transparent casing."""
    vertices = []
    for x in (rear_x, front_x):
        for index in range(segments):
            angle = math.tau * index / segments
            vertices.append((x, math.cos(angle) * radius, math.sin(angle) * radius))
    faces = []
    for index in range(segments):
        following = (index + 1) % segments
        faces.append((index, following, following + segments, index + segments))
    mesh = bpy.data.meshes.new(name + '_MESH')
    mesh.from_pydata(vertices, [], faces)
    mesh.materials.append(material)
    obj = bpy.data.objects.new(name, mesh)
    target.objects.link(obj)
    solidify = obj.modifiers.new('Glass wall thickness', 'SOLIDIFY')
    solidify.thickness = .035
    solidify.offset = 0.0
    if parent:
        parent_preserve(obj, parent)
    return obj


def torus(name, location, major_radius, minor_radius, material, target, parent=None):
    bpy.ops.mesh.primitive_torus_add(
        major_radius=major_radius,
        minor_radius=minor_radius,
        major_segments=36,
        minor_segments=10,
        location=location,
        rotation=(0.0, math.radians(90), 0.0),
    )
    obj = bpy.context.object
    obj.name = name
    obj.data.materials.append(material)
    move_to_collection(obj, target)
    if parent:
        parent_preserve(obj, parent)
    return obj


def profile_prism(name, profile, half_depth, material, target, bevel=.045, parent=None):
    """Extrude an angular X/Z profile across Y for a fitted casing transition."""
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
    modifier = obj.modifiers.new('Fitted casing edge', 'BEVEL')
    modifier.width = bevel
    modifier.segments = 3
    if parent:
        parent_preserve(obj, parent)
    return obj


def add_empty(name, location, target, parent=None):
    obj = bpy.data.objects.new(name, None)
    target.objects.link(obj)
    obj.location = location
    if parent:
        obj.parent = parent
    return obj


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat('-Z', 'Y').to_euler()


bpy.ops.object.select_all(action='SELECT')
bpy.ops.object.delete(use_global=False)

root_collection = collection('SCIFI_GUN_2_CHAINGUN')
body_collection = collection('FIXED_RECEIVER', root_collection)
rotor_collection = collection('ROTATING_THREE_CHAMBER_ROTOR', root_collection)
housing_collection = collection('FIXED_OPEN_ROTOR_HOUSING', root_collection)
mechanism_collection = collection('ROTOR_INTERNAL_MECHANISM', root_collection)
socket_collection = collection('SOCKETS', root_collection)
donor_staging = collection('DONOR_STAGING_REFERENCE')
donor_staging.hide_viewport = True
donor_staging.hide_render = True

dark_metal = make_material('ChainGun Dark Bearing Metal', (.035, .045, .06), .92, .23)
mid_metal = make_material('ChainGun Housing Gunmetal', (.095, .13, .17), .82, .29)
accent = make_material('ChainGun Cyan Mechanism', (.02, .20, .27), .58, .24, (.01, .62, .92), 2.3)
muzzle_dark = make_material('ChainGun Bore', (.006, .008, .012), .15, .16)
glass_material = make_glass_material('ChainGun Glass Casing', (.18, .62, .78), .20)

# Import the source gun and remove its malformed authored front assembly.
bpy.ops.import_scene.gltf(filepath=str(BASE))
base_main = bpy.data.objects.get('meshId0')
if not base_main:
    raise RuntimeError('Sci-Fi Gun 2 meshId0 was not found')
base_components = connected_components(base_main)
if len(base_components) != 24:
    raise RuntimeError(f'Unexpected Sci-Fi Gun 2 topology: {len(base_components)} components')

body = isolate_components(base_main, set(range(len(base_components))) - ROTOR_COMPONENTS,
                          'SCIFI_GUN_2_FIXED_BODY', body_collection)

for obj in tuple(bpy.context.scene.objects):
    if obj == base_main:
        bpy.data.objects.remove(obj, do_unlink=True)
    elif obj.type == 'MESH' and obj.name.startswith('meshId1'):
        move_to_collection(obj, body_collection)

# Clear the entire front overhang and the authored upper-front shroud. The
# chain-gun pack is now the only geometry above/in front of the receiver nose.
delete_world_vertices(
    body,
    lambda point: point.x > 4.05 or (point.x > -2.45 and point.z > 3.80),
)

# The donor's forward receiver was much too tall for the new rotary pack.
# Compress only that nose section to 25% of its authored height, centered on
# the shared barrel datum, while leaving the grip and rear structure intact.
scale_world_region_z(
    body,
    lambda point: -2.30 < point.x <= 4.05,
    TARGET_ROTOR_AXIS.z,
    .25,
)

# Keep the split two-object sight mechanism in its proven connected position,
# then lower the rear stock mass to the exact top of the glass casing.
casing_top_z = TARGET_ROTOR_AXIS.z + 2.12
translate_world_components(
    body,
    lambda minimum, maximum: (
        minimum.x > -8.45 and maximum.x < -2.20 and minimum.z > 3.00
    ),
    (0.0, 0.0, -.78),
)
align_world_component_group_top(
    body,
    lambda minimum, maximum: maximum.x <= -7.50 and maximum.z > casing_top_z,
    casing_top_z,
)

root = add_empty('SCIFI_GUN_2_CHAINGUN_ROOT', (0, 0, 0), root_collection)
root['weapon_role'] = 'six-barrel rotary machine gun'
root['muzzle_axis'] = '+X'
root['player_view'] = 'elevated rear'

# Replace the removed floating upper shroud with one compact structural spine.
# It welds the stock/sight cluster back to the main receiver without extending
# over the chain-gun pack.
receiver_material = body.data.materials[0]
profile_prism(
    'RECEIVER_SPINE_BRIDGE',
    [(-8.55, 1.95), (-3.15, 1.95), (-2.30, 2.32), (-2.30, 2.72),
     (-4.10, 2.72), (-4.72, 3.02), (-7.85, 3.02), (-8.55, 2.65)],
    .74, receiver_material, housing_collection, bevel=.07, parent=root,
)
profile_prism(
    'RECEIVER_DIAGONAL_GUSSET',
    [(-6.15, 1.55), (-5.48, 1.55), (-4.72, 3.02), (-5.26, 3.02)],
    .58, receiver_material, housing_collection, bevel=.055, parent=root,
)
profile_prism(
    'RECEIVER_SIGHT_PEDESTAL',
    [(-6.30, 1.89), (-4.22, 1.89), (-4.22, 2.79), (-4.62, 3.02),
     (-5.90, 3.02), (-6.30, 2.71)],
    .50, receiver_material, housing_collection, bevel=.06, parent=root,
)

rotor_axis = TARGET_ROTOR_AXIS + Vector((ROTOR_X_OFFSET, 0, 0))
rotor_root = add_empty('CHAIN_ROTOR', rotor_axis, rotor_collection, root)
rotor_root.rotation_mode = 'XYZ'
rotor_root['animation_axis'] = 'local X'
rotor_root['barrel_count'] = 6
rotor_root['barrel_ring_radius'] = BARREL_RING_RADIUS
rotor_root['barrel_radius'] = BARREL_RADIUS
parent_preserve(body, root)
for obj in tuple(body_collection.objects):
    if obj != body:
        parent_preserve(obj, root)

# Build six simple, mechanically legible barrels. Every tube is identical and
# placed from the same radius, eliminating the malformed imported silhouette.
barrel_center_x = (BARREL_REAR_X + BARREL_FRONT_X) * .5
barrel_length = BARREL_FRONT_X - BARREL_REAR_X
procedural_barrels = []
for index in range(6):
    angle = BARREL_START_ANGLE + math.radians(index * 60)
    location = (
        barrel_center_x,
        TARGET_ROTOR_AXIS.y + math.cos(angle) * BARREL_RING_RADIUS,
        TARGET_ROTOR_AXIS.z + math.sin(angle) * BARREL_RING_RADIUS,
    )
    barrel = cylinder(
        f'PROCEDURAL_BARREL_{index}', location, BARREL_RADIUS, barrel_length,
        receiver_material, rotor_collection, rotor_root, vertices=32,
    )
    barrel['rotating_part'] = True
    barrel['barrel_index'] = index
    procedural_barrels.append(barrel)

    cylinder(
        f'PROCEDURAL_BORE_{index}',
        (BARREL_FRONT_X + .035, location[1], location[2]),
        BARREL_RADIUS * .62, .10, muzzle_dark, rotor_collection, rotor_root,
        vertices=32,
    )

# The tangent barrels meet a full-length central rotor hub.  The hub fills the
# exact radial void while a small cyan nose cap keeps the spin axis readable.
cylinder('ROTOR_CENTRAL_HUB', (barrel_center_x, 0.0, TARGET_ROTOR_AXIS.z),
         .64, barrel_length - .30, mid_metal, mechanism_collection, rotor_root, vertices=48)
cylinder('ROTOR_CENTRAL_SPINDLE', (BARREL_FRONT_X - .02, 0.0, TARGET_ROTOR_AXIS.z),
         .24, .16, accent, mechanism_collection, rotor_root, vertices=32)
cylinder('ROTOR_REAR_BEARING', (BARREL_REAR_X + .10, 0.0, TARGET_ROTOR_AXIS.z),
         .46, .20, mid_metal, mechanism_collection, rotor_root, vertices=32)
cylinder('ROTOR_FRONT_BEARING', (BARREL_FRONT_X - .08, 0.0, TARGET_ROTOR_AXIS.z),
         .34, .16, mid_metal, mechanism_collection, rotor_root, vertices=32)

# A static, open-ended glass sleeve protects the rotating bundle.  Its rear
# edge overlaps the receiver and is mechanically captured by a solid collar;
# only the inner rotor is parented to CHAIN_ROTOR and animated.
glass_casing = cylinder_sleeve(
    'GLASS_BARREL_CASING', 3.86, 10.86, 2.12,
    glass_material, housing_collection, root, segments=72,
)
glass_casing['static_casing'] = True
glass_casing.location.z = TARGET_ROTOR_AXIS.z
torus('GLASS_CASING_REAR_COLLAR', (3.96, 0.0, TARGET_ROTOR_AXIS.z),
      2.04, .10, receiver_material, housing_collection, root)

# Explicit sockets and semantics for downstream Unity animation/control.
for name, location in (
    ('SOCKET_MUZZLE', (11.66 + ROTOR_X_OFFSET, 0.0, TARGET_ROTOR_AXIS.z)),
    ('SOCKET_ROTOR_AXIS_REAR', (5.16 + ROTOR_X_OFFSET, 0.0, TARGET_ROTOR_AXIS.z)),
    ('SOCKET_ROTOR_AXIS_FRONT', (11.80 + ROTOR_X_OFFSET, 0.0, TARGET_ROTOR_AXIS.z)),
):
    marker = add_empty(name, location, socket_collection, root)
    marker.empty_display_type = 'ARROWS'
    marker.empty_display_size = .22

# A one-second linear rotation is embedded in FBX/GLB as a functional animation
# reference. Runtime code can instead rotate CHAIN_ROTOR on local X.
bpy.context.scene.frame_start = 1
bpy.context.scene.frame_end = 31
bpy.context.preferences.edit.keyframe_new_interpolation_type = 'LINEAR'
rotor_root.rotation_euler.x = 0.0
rotor_root.keyframe_insert(data_path='rotation_euler', index=0, frame=1, group='CHAIN_ROTOR_SPIN')
rotor_root.rotation_euler.x = math.tau
rotor_root.keyframe_insert(data_path='rotation_euler', index=0, frame=31, group='CHAIN_ROTOR_SPIN')
if rotor_root.animation_data and rotor_root.animation_data.action:
    rotor_root.animation_data.action.name = 'CHAIN_ROTOR_SPIN'
rotor_root.rotation_euler.x = 0.0
bpy.context.scene.frame_set(1)

# Save editable source, then export only the forged hierarchy.
bpy.ops.wm.save_as_mainfile(filepath=str(OUT / 'SciFiGun2_ChainGun.blend'))
bpy.ops.object.select_all(action='DESELECT')
export_objects = []
for target in (body_collection, rotor_collection, housing_collection, mechanism_collection, socket_collection):
    export_objects.extend(target.objects)
export_objects.append(root)
for obj in set(export_objects):
    obj.hide_viewport = False
    obj.hide_render = False
    obj.select_set(True)
bpy.context.view_layer.objects.active = root

bpy.ops.export_scene.fbx(
    filepath=str(OUT / 'SciFiGun2_ChainGun.fbx'),
    use_selection=True,
    add_leaf_bones=False,
    bake_anim=True,
    path_mode='COPY',
    embed_textures=True,
    axis_forward='X',
    axis_up='Z',
)
bpy.ops.export_scene.gltf(
    filepath=str(OUT / 'SciFiGun2_ChainGun.glb'),
    export_format='GLB',
    export_materials='EXPORT',
    export_image_format='AUTO',
    export_yup=True,
    use_selection=True,
    export_animations=True,
    export_draco_mesh_compression_enable=True,
    export_draco_mesh_compression_level=6,
)

# Lit validation renders, including the elevated rear angle used by the player.
scene = bpy.context.scene
scene.render.engine = 'BLENDER_EEVEE'
scene.render.resolution_x = 1500
scene.render.resolution_y = 900
scene.render.resolution_percentage = 100
scene.render.image_settings.file_format = 'PNG'
scene.world.color = (.006, .009, .015)
scene.view_settings.look = 'AgX - Medium High Contrast'

bpy.ops.object.camera_add(location=(22, -22, 14))
camera = bpy.context.object
camera.name = 'REVIEW_CAMERA'
camera.data.lens = 58
look_at(camera, (1.4, 0.0, 2.35))
scene.camera = camera

for index, (location, energy, color, size) in enumerate((
    ((2, -9, 15), 1750, (1.0, .93, .84), 8.0),
    ((8, 8, 10), 1200, (.30, .65, 1.0), 7.0),
    ((-8, 1, 8), 900, (.42, .55, .78), 6.0),
)):
    bpy.ops.object.light_add(type='AREA', location=location)
    light = bpy.context.object
    light.name = f'REVIEW_LIGHT_{index}'
    light.data.energy = energy
    light.data.color = color
    light.data.shape = 'DISK'
    light.data.size = size
    look_at(light, (2, 0, 2.3))

views = (
    ('SciFiGun2_ChainGun_preview_3q.png', (38, -45, 26), (0.0, 0, 2.05), 55),
    ('SciFiGun2_ChainGun_preview_side.png', (0.0, -48, 3.0), (0.0, 0, 2.05), 55),
    ('SciFiGun2_ChainGun_preview_front.png', (31, -1.5, 4.0), (4.0, 0, .95), 68),
    ('SciFiGun2_ChainGun_preview_player.png', (-25, -12, 17), (5.0, 0, 2.05), 50),
)
for filename, location, target, lens in views:
    camera.location = location
    camera.data.lens = lens
    look_at(camera, target)
    scene.render.filepath = str(OUT / filename)
    bpy.ops.render.render(write_still=True)

# Keep the review board synchronized with the reproducible Blender build.
viewer_model = ROOT / 'Tools/gun-viewer/models/sci-fi-gun-2-chain-gun.glb'
viewer_frame = ROOT / 'Tools/gun-viewer/frames/sci-fi-gun-2-chain-gun/06.png'
viewer_frame.parent.mkdir(parents=True, exist_ok=True)
shutil.copy2(OUT / 'SciFiGun2_ChainGun.glb', viewer_model)
shutil.copy2(OUT / 'SciFiGun2_ChainGun_preview_3q.png', viewer_frame)

print('BUILT', OUT / 'SciFiGun2_ChainGun.blend')
print('ROTOR_COMPONENTS', sorted(ROTOR_COMPONENTS))
print('PROCEDURAL_ROTOR', BARREL_RING_RADIUS, BARREL_RADIUS, BARREL_REAR_X, BARREL_FRONT_X)
