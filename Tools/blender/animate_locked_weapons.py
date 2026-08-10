import bpy
import math
import sys
from pathlib import Path
from mathutils import Matrix, Vector


ROOT = Path(__file__).resolve().parents[2]
BLENDER_DIR = ROOT / "Tools" / "Blender"
VIEWER_MODELS = ROOT / "Tools" / "gun-viewer" / "models"


def clear_animation():
    for obj in bpy.context.scene.objects:
        obj.animation_data_clear()
    for action in list(bpy.data.actions):
        bpy.data.actions.remove(action)


def set_timeline():
    scene = bpy.context.scene
    scene.frame_start = 0
    scene.frame_end = 24
    scene.render.fps = 24


def make_root(name, location=(0, 0, 0)):
    root = bpy.data.objects.new(name, None)
    bpy.context.scene.collection.objects.link(root)
    root.empty_display_type = "CIRCLE"
    root.empty_display_size = 0.08
    root.location = location
    return root


def parent_preserve(obj, parent):
    world = obj.matrix_world.copy()
    obj.parent = parent
    obj.matrix_parent_inverse = Matrix.Identity(4)
    obj.matrix_basis = parent.matrix_world.inverted() @ world


def key_transform(obj, frame, location=None, rotation=None, scale=None):
    if location is not None:
        obj.location = location
        obj.keyframe_insert(data_path="location", frame=frame, group="FireMechanism")
    if rotation is not None:
        obj.rotation_mode = "XYZ"
        obj.rotation_euler = rotation
        obj.keyframe_insert(data_path="rotation_euler", frame=frame, group="FireMechanism")
    if scale is not None:
        obj.scale = scale
        obj.keyframe_insert(data_path="scale", frame=frame, group="FireMechanism")


def name_actions(prefix):
    for index, action in enumerate(bpy.data.actions):
        action.name = prefix if index == 0 else f"{prefix}_{index + 1:02d}"


def set_interpolation(kind="LINEAR"):
    for action in bpy.data.actions:
        for layer in action.layers:
            for strip in layer.strips:
                for channelbag in strip.channelbags:
                    for curve in channelbag.fcurves:
                        for point in curve.keyframe_points:
                            point.interpolation = kind


def export_glb(path):
    bpy.context.scene.frame_set(0)
    bpy.ops.object.mode_set(mode="OBJECT") if bpy.context.object and bpy.context.object.mode != "OBJECT" else None
    bpy.ops.object.select_all(action="DESELECT")
    for obj in bpy.context.scene.objects:
        if obj.type in {"MESH", "EMPTY"} and not obj.hide_render and not obj.hide_get():
            obj.select_set(True)
    bpy.ops.export_scene.gltf(
        filepath=str(path),
        export_format="GLB",
        export_materials="EXPORT",
        export_image_format="AUTO",
        export_yup=True,
        use_selection=True,
        export_animations=True,
        export_animation_mode="ACTIVE_ACTIONS",
        export_force_sampling=True,
        export_frame_range=True,
        export_cameras=False,
        export_lights=False,
        export_draco_mesh_compression_enable=True,
        export_draco_mesh_compression_level=6,
    )


def world_center(obj):
    corners = [obj.matrix_world @ Vector(corner) for corner in obj.bound_box]
    low = Vector((min(v.x for v in corners), min(v.y for v in corners), min(v.z for v in corners)))
    high = Vector((max(v.x for v in corners), max(v.y for v in corners), max(v.z for v in corners)))
    return (low + high) * 0.5


def objects_world_center(objects):
    corners = [obj.matrix_world @ Vector(corner) for obj in objects for corner in obj.bound_box]
    low = Vector((min(v.x for v in corners), min(v.y for v in corners), min(v.z for v in corners)))
    high = Vector((max(v.x for v in corners), max(v.y for v in corners), max(v.z for v in corners)))
    return (low + high) * 0.5


def flatten_and_remove(names):
    for name in names:
        root = bpy.data.objects.get(name)
        if root is None:
            continue
        for child in list(root.children):
            world = child.matrix_world.copy()
            child.parent = root.parent
            child.matrix_world = world
        bpy.data.objects.remove(root, do_unlink=True)


def animate_disc_launcher():
    bpy.context.scene.frame_set(0)
    clear_animation()
    set_timeline()
    flatten_and_remove(("DiscTopRailRecoil",))
    disc = bpy.data.objects.get("DiscProjectile")
    loaded_socket = bpy.data.objects.get("SOCKET_DISC_LOADED")
    disc_center = loaded_socket.matrix_world.translation.copy() if loaded_socket else Vector((1.74, 0, 1.44))
    if disc is None:
        projectile = bpy.data.objects.get("DISC_PROJECTILE_ROOT")
        if projectile is None:
            raise RuntimeError("DISC_PROJECTILE_ROOT is missing")
        disc_meshes = [obj for obj in projectile.children_recursive if obj.type == "MESH"]
        if not disc_meshes:
            raise RuntimeError("Disc projectile donor meshes are missing")
        for obj in disc_meshes:
            world = obj.matrix_world.copy()
            obj.parent = None
            obj.matrix_world = world
        for name in ("DISC_PROJECTILE_ROOT", "DiscSpinRoot", "DiscMotionRoot"):
            root = bpy.data.objects.get(name)
            if root:
                bpy.data.objects.remove(root, do_unlink=True)
        current_center = objects_world_center(disc_meshes)
        offset = disc_center - current_center
        for obj in disc_meshes:
            obj.matrix_world.translation += offset
        bpy.ops.object.select_all(action="DESELECT")
        for obj in disc_meshes:
            obj.select_set(True)
        bpy.context.view_layer.objects.active = disc_meshes[0]
        bpy.ops.object.join()
        disc = bpy.context.object
        disc.name = "DiscProjectile"
        bpy.context.scene.cursor.location = disc_center
        bpy.ops.object.origin_set(type="ORIGIN_CURSOR", center="MEDIAN")
    else:
        disc.parent = None
        current_center = world_center(disc)
        disc.matrix_world.translation += disc_center - current_center

    base_location = disc.location.copy()
    base_rotation = disc.rotation_euler.copy()
    # Animate the joined donor projectile directly around its centered origin.
    # X/Y tilt never changes, so the disc remains frisbee-flat.
    for frame, x_offset in ((0, 0), (5, -0.10), (7, 0), (10, 5.4),
                            (14, 15.0), (24, 15.0)):
        key_transform(disc, frame, base_location + Vector((x_offset, 0, 0)))
    for frame, turns in ((0, 0), (5, 2), (7, 4), (10, 8), (14, 12), (24, 22)):
        key_transform(disc, frame, rotation=(base_rotation.x, base_rotation.y,
                                             base_rotation.z + math.tau * turns))

    top_collection = bpy.data.collections.get("TOP_RAIL")
    top_objects = list(top_collection.all_objects) if top_collection else []
    top_objects.extend(obj for obj in bpy.context.scene.objects
                       if obj.name.startswith("TOP_RAIL_TRIM_") or obj.name == "TOP_REAR_GUSSET")
    top_objects = list(dict.fromkeys(obj for obj in top_objects if obj.type == "MESH"))
    if not top_objects:
        raise RuntimeError("Top rail donor assembly is missing")
    top_root = make_root("DiscTopRailRecoil")
    for obj in top_objects:
        parent_preserve(obj, top_root)
    for frame, offset in ((0, 0), (7, 0), (9, -0.18), (13, -0.045), (18, 0), (24, 0)):
        key_transform(top_root, frame, (offset, 0, 0))
    name_actions("DiscLauncher_Fire")
    set_interpolation("LINEAR")
    bpy.context.scene.frame_set(0)
    blend = ROOT / "Tools" / "weapons" / "build" / "amk48_disc_launcher" / "AMK48_DiscLauncher.blend"
    bpy.ops.wm.save_as_mainfile(filepath=str(blend))
    export_glb(VIEWER_MODELS / "amk-48-disc-launcher.glb")


def animate_sniper():
    clear_animation()
    set_timeline()
    barrel_names = {"silencer_low", "sylencer2_low", "sylencer3_low", "cylinderFront2_low", "cylinderFront3_low"}
    bolt_names = {"up2_low", "up3_low", "up4_low", "up5_low"}
    barrel_objects = [bpy.data.objects[name] for name in barrel_names if name in bpy.data.objects]
    bolt_objects = [bpy.data.objects[name] for name in bolt_names if name in bpy.data.objects]
    if not barrel_objects or not bolt_objects:
        raise RuntimeError("Sniper barrel or bolt donor parts are missing")
    barrel_root = make_root("SniperBarrelRecoil")
    bolt_root = make_root("SniperBoltCycle")
    for obj in barrel_objects:
        parent_preserve(obj, barrel_root)
    for obj in bolt_objects:
        parent_preserve(obj, bolt_root)
    for frame, offset in ((0, 0), (2, 0), (4, 0.13), (8, 0.035), (13, 0), (24, 0)):
        key_transform(barrel_root, frame, (offset, 0, 0))
    for frame, offset in ((0, 0), (4, 0), (6, 0.20), (10, 0), (24, 0)):
        key_transform(bolt_root, frame, (offset, 0, 0))
    name_actions("Sniper_FireCycle")
    blend = BLENDER_DIR / "sci-fi-sniper-locked.blend"
    bpy.context.scene.frame_set(0)
    bpy.ops.wm.save_as_mainfile(filepath=str(blend))
    export_glb(VIEWER_MODELS / "sci-fi-sniper-rifle.glb")


def animate_mortar():
    clear_animation()
    set_timeline()
    body = next((obj for obj in bpy.context.scene.objects if obj.type == "MESH"), None)
    if body is None:
        raise RuntimeError("Mortar mesh is missing")
    before = set(bpy.context.scene.objects)
    bpy.ops.object.select_all(action="DESELECT")
    body.select_set(True)
    bpy.context.view_layer.objects.active = body
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="DESELECT")
    bpy.ops.object.mode_set(mode="OBJECT")
    for polygon in body.data.polygons:
        polygon.select = polygon.material_index != 0
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.separate(type="SELECTED")
    bpy.ops.object.mode_set(mode="OBJECT")
    separated = [obj for obj in set(bpy.context.scene.objects) - before if obj.type == "MESH"]
    if not separated:
        raise RuntimeError("Mortar donor barrel material group could not be separated")
    mechanism = separated[0]
    mechanism.name = "MortarDonorMechanism"
    before_loose = set(bpy.context.scene.objects)
    bpy.ops.object.select_all(action="DESELECT")
    mechanism.select_set(True)
    bpy.context.view_layer.objects.active = mechanism
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.separate(type="LOOSE")
    bpy.ops.object.mode_set(mode="OBJECT")
    parts = [mechanism] + [obj for obj in set(bpy.context.scene.objects) - before_loose if obj.type == "MESH"]
    barrel_root = make_root("MortarBarrelRecoil")
    collar_root = make_root("MortarRecoilCollar")
    for obj in parts:
        center = world_center(obj)
        parent_preserve(obj, barrel_root if center.y < -0.48 else collar_root)
    for frame, offset in ((0, 0), (2, 0), (5, 0.11), (10, 0.035), (16, 0), (24, 0)):
        key_transform(barrel_root, frame, (0, offset, 0))
    for frame, offset, angle in ((0, 0, 0), (4, 0, 0), (7, 0.045, math.radians(12)),
                                 (12, 0.015, math.radians(4)), (18, 0, 0), (24, 0, 0)):
        key_transform(collar_root, frame, (0, offset, 0), (0, angle, 0))
    name_actions("Mortar_FireCycle")
    locked = BLENDER_DIR / "mortar-locked.blend"
    bpy.context.scene.frame_set(0)
    bpy.ops.wm.save_as_mainfile(filepath=str(locked))
    export_glb(VIEWER_MODELS / "mortar.glb")


def animate_plasma():
    clear_animation()
    set_timeline()
    group_a_names = {"Cylinder.001", "Cylinder.003", "Cylinder.005", "Torus.005"}
    group_b_names = {"Cylinder.002", "Cylinder.004", "Cylinder.006", "Cylinder.013", "Cylinder.014", "Torus.006"}
    group_a = [bpy.data.objects[name] for name in group_a_names if name in bpy.data.objects]
    group_b = [bpy.data.objects[name] for name in group_b_names if name in bpy.data.objects]
    if not group_a or not group_b:
        raise RuntimeError("Plasma chamber donor rings are missing")
    center = sum((world_center(obj) for obj in group_a + group_b), Vector()) / len(group_a + group_b)
    rotor_a = make_root("PlasmaChamberRotorA", center)
    rotor_b = make_root("PlasmaChamberRotorB", center)
    for obj in group_a:
        parent_preserve(obj, rotor_a)
    for obj in group_b:
        parent_preserve(obj, rotor_b)
    base_a = rotor_a.location.copy()
    base_b = rotor_b.location.copy()
    for frame, angle, shift in ((0, 0, 0), (5, math.radians(35), -5), (9, math.radians(85), -11),
                                (12, math.radians(120), 4), (18, math.radians(20), 0), (24, 0, 0)):
        key_transform(rotor_a, frame, base_a + Vector((0, shift, 0)), (0, angle, 0))
        key_transform(rotor_b, frame, base_b - Vector((0, shift * 0.55, 0)), (0, -angle * 0.72, 0))
    name_actions("PlasmaGun_Discharge")
    locked = BLENDER_DIR / "plasma-gun-locked.blend"
    bpy.context.scene.frame_set(0)
    bpy.ops.wm.save_as_mainfile(filepath=str(locked))
    export_glb(VIEWER_MODELS / "tech-gun.glb")


def animate_laser():
    clear_animation()
    set_timeline()
    barrel = bpy.data.objects.get("LaserBarrel")
    if barrel is None:
        raise RuntimeError("LaserBarrel is missing")
    base_location = barrel.location.copy()
    base_rotation = barrel.rotation_euler.copy()
    for frame, offset, angle in ((0, 0, 0), (5, 0, 0), (8, 0.055, math.radians(65)),
                                 (11, 0.018, math.radians(90)), (17, 0, 0), (24, 0, 0)):
        key_transform(barrel, frame, base_location + Vector((0, offset, 0)),
                      (base_rotation.x, base_rotation.y + angle, base_rotation.z))
    name_actions("LaserRifle_Pulse")
    locked = BLENDER_DIR / "renegade-laser-rifle-locked.blend"
    bpy.context.scene.frame_set(0)
    bpy.ops.wm.save_as_mainfile(filepath=str(locked))
    export_glb(VIEWER_MODELS / "laser-rifle.glb")


def remove_plasma_animation():
    bpy.context.scene.frame_set(0)
    clear_animation()
    flatten_and_remove(("PlasmaChamberRotorA", "PlasmaChamberRotorB"))
    set_timeline()
    locked = BLENDER_DIR / "plasma-gun-locked.blend"
    bpy.ops.wm.save_as_mainfile(filepath=str(locked))
    export_glb(VIEWER_MODELS / "tech-gun.glb")


def remove_laser_animation():
    bpy.context.scene.frame_set(0)
    clear_animation()
    set_timeline()
    locked = BLENDER_DIR / "renegade-laser-rifle-locked.blend"
    bpy.ops.wm.save_as_mainfile(filepath=str(locked))
    export_glb(VIEWER_MODELS / "laser-rifle.glb")


TASKS = {
    "disc": animate_disc_launcher,
    "sniper": animate_sniper,
    "mortar": animate_mortar,
    "plasma": animate_plasma,
    "laser": animate_laser,
    "remove_plasma": remove_plasma_animation,
    "remove_laser": remove_laser_animation,
}

task = sys.argv[sys.argv.index("--") + 1]
TASKS[task]()
print("ANIMATED", task)
