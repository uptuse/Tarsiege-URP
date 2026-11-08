import bpy
import math
import os
from mathutils import Vector


ROOT = "/Users/koshy/Tarsiege-URP"
OUT = os.path.join(ROOT, "Assets/Content/Weapons/DisplayModules")
PREVIEW = os.path.join(ROOT, "Artifacts/DisplayConcepts/display_modules_preview.png")


def reset_scene():
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    for datablocks in (bpy.data.meshes, bpy.data.curves, bpy.data.materials,
                       bpy.data.cameras, bpy.data.lights):
        pass


def material(name, color, metallic=0.0, roughness=0.45, emission=None):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.diffuse_color = (*color, 1.0)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if emission:
        bsdf.inputs["Emission Color"].default_value = (*emission, 1.0)
        bsdf.inputs["Emission Strength"].default_value = 5.0
    return mat


def finish_mesh(obj, bevel=0.0025, segments=2, smooth_angle=0.55):
    if bevel > 0:
        mod = obj.modifiers.new("Authored edge breaks", "BEVEL")
        mod.width = bevel
        mod.segments = segments
        mod.limit_method = "ANGLE"
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.modifier_apply(modifier=mod.name)
    for poly in obj.data.polygons:
        poly.use_smooth = False
    obj.data.set_sharp_from_angle(angle=smooth_angle)
    return obj


def mesh_obj(name, verts, faces, mat, bevel=0.0025):
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(verts, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    obj.data.materials.append(mat)
    return finish_mesh(obj, bevel)


def extruded_profile(name, profile_yz, half_widths, mat, bevel=0.003):
    # Blender model space: X is weapon lateral, -Y is muzzle-forward, Z is up.
    if isinstance(half_widths, (float, int)):
        half_widths = [float(half_widths)] * len(profile_yz)
    verts = []
    count = len(profile_yz)
    for xsign in (-1.0, 1.0):
        for i, (y, z) in enumerate(profile_yz):
            verts.append((xsign * half_widths[i], y, z))
    faces = []
    faces.append(tuple(range(count - 1, -1, -1)))
    faces.append(tuple(range(count, count * 2)))
    for i in range(count):
        j = (i + 1) % count
        faces.append((i, j, count + j, count + i))
    return mesh_obj(name, verts, faces, mat, bevel)


def hard_box(name, size, location, mat, bevel=0.002, rotation=(0, 0, 0)):
    bpy.ops.mesh.primitive_cube_add(location=location, rotation=rotation)
    obj = bpy.context.object
    obj.name = name
    obj.dimensions = size
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    obj.data.materials.append(mat)
    return finish_mesh(obj, min(bevel, min(size) * 0.22), 2)


def rear_plane(name, width, height, y, z, mat):
    # Winding faces the player (+Y in Blender / -Z in Unity).
    verts = [(-width/2, y, z-height/2), (width/2, y, z-height/2),
             (width/2, y, z+height/2), (-width/2, y, z+height/2)]
    obj = mesh_obj(name, verts, [(0, 3, 2, 1)], mat, 0)
    uv = obj.data.uv_layers.new(name="UVMap")
    coords = ((0, 0), (1, 0), (1, 1), (0, 1))
    for loop, uvco in zip(uv.data, coords):
        loop.uv = uvco
    return obj


def bolt(name, x, y, z, mat, radius=0.0043):
    # Cylinder axis points toward the player; shallow socket breaks the silhouette.
    bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=radius, depth=0.0025,
                                        location=(x, y, z), rotation=(math.pi/2, 0, 0))
    obj = bpy.context.object
    obj.name = name
    obj.data.materials.append(mat)
    finish_mesh(obj, 0.00045, 1)
    slot = hard_box(name + "_Slot", (radius * 1.25, 0.0012, radius * 0.24),
                    (x, y + 0.0015, z), mat, 0.00015)
    return obj, slot


def add_readout(prefix, y, screen_z, screen_w, screen_h, mats):
    housing, trim, screen, emissive = mats
    rear_plane(prefix + "_ScreenGlass", screen_w, screen_h, y, screen_z, screen)

    digit_w = screen_w * 0.205
    digit_h = screen_h * 0.58
    gap = digit_w * 0.15
    group_w = digit_w * 3 + gap * 2
    for i, x in enumerate((-group_w/2 + digit_w/2, 0,
                           group_w/2 - digit_w/2)):
        rear_plane(prefix + f"_Digit_{i}", digit_w, digit_h,
                   y + 0.0010, screen_z + screen_h * 0.095, emissive)
        bpy.context.collection.objects[-1].location.x = x

    bar_w = screen_w * 0.122
    bar_gap = screen_w * 0.025
    total = bar_w * 5 + bar_gap * 4
    for i in range(5):
        x = -total/2 + bar_w/2 + i * (bar_w + bar_gap)
        bar = rear_plane(prefix + f"_Ready_{i}", bar_w, screen_h * 0.095,
                         y + 0.0012, screen_z - screen_h * 0.340, emissive)
        bar.location.x = x


def parent_variant(prefix):
    root = bpy.data.objects.new(prefix, None)
    bpy.context.collection.objects.link(root)
    for obj in list(bpy.context.collection.objects):
        if obj != root and obj.parent is None and obj.name.startswith(prefix + "_"):
            obj.parent = root
    return root


def build_rail(mats):
    housing, trim, screen, emissive = mats
    p = "Display_Rail"
    body_profile = [(0.035, 0.006), (0.034, 0.072), (0.010, 0.090),
                    (-0.095, 0.066), (-0.168, 0.034), (-0.160, 0.008)]
    body = extruded_profile(p + "_Housing", body_profile,
                            [0.058, 0.058, 0.055, 0.050, 0.031, 0.045], housing, 0.004)
    # Asymmetrical armor cheek and sloped cable spine keep it from reading as a box.
    cheek = extruded_profile(p + "_TrimCheek",
        [(0.028, 0.008), (0.027, 0.066), (0.000, 0.082),
         (-0.112, 0.057), (-0.142, 0.030), (-0.132, 0.011)],
        [0.067, 0.067, 0.063, 0.058, 0.042, 0.054], trim, 0.0023)
    # Remove the center visually by scaling the trim very thin along X and shifting right.
    cheek.scale.x = 0.13
    cheek.location.x = 0.063
    hard_box(p + "_FootL", (0.027, 0.103, 0.010), (-0.036, -0.067, 0.003), trim, 0.0015)
    hard_box(p + "_FootR", (0.027, 0.103, 0.010), (0.036, -0.067, 0.003), trim, 0.0015)
    hard_box(p + "_TopSpine", (0.048, 0.123, 0.008), (0.0, -0.059, 0.076), trim,
             0.0016, rotation=(math.radians(-9), 0, 0))
    # Deep, chamfered rear bezel; display survives when emissive is black.
    hard_box(p + "_BezelTop", (0.110, 0.010, 0.009), (0, 0.038, 0.070), trim, 0.0018)
    hard_box(p + "_BezelBottom", (0.110, 0.010, 0.009), (0, 0.038, 0.015), trim, 0.0018)
    hard_box(p + "_BezelL", (0.010, 0.010, 0.054), (-0.050, 0.038, 0.0425), trim, 0.0018)
    hard_box(p + "_BezelR", (0.010, 0.010, 0.054), (0.050, 0.038, 0.0425), trim, 0.0018)
    add_readout(p, 0.0435, 0.0425, 0.089, 0.043, mats)
    for i, (x, z) in enumerate(((-.052, .073), (.052, .073), (-.052, .012), (.052, .012))):
        bolt(p + f"_Bolt{i}", x, 0.044, z, trim, 0.0035)
    return parent_variant(p)


def build_heavy(mats):
    housing, trim, screen, emissive = mats
    p = "Display_Heavy"
    body_profile = [(0.042, 0.004), (0.042, 0.084), (0.012, 0.106),
                    (-0.084, 0.096), (-0.150, 0.058), (-0.156, 0.012)]
    extruded_profile(p + "_Housing", body_profile,
                     [0.074, 0.074, 0.069, 0.068, 0.056, 0.064], housing, 0.0048)
    # Receiver-matched clamp saddle and armored side ears.
    hard_box(p + "_ClampBridge", (0.105, 0.125, 0.012), (0, -0.070, 0.006), trim, 0.0024)
    left = extruded_profile(p + "_TrimEarL",
        [(0.038, 0.013), (0.038, 0.082), (0.009, 0.100),
         (-0.090, 0.087), (-0.143, 0.052), (-0.142, 0.017)], 0.009, trim, 0.002)
    left.location.x = -0.078
    right = left.copy(); right.data = left.data.copy(); right.name = p + "_TrimEarR"
    bpy.context.collection.objects.link(right); right.location.x = 0.078
    # Raised brow protects glass and creates a readable silhouette.
    hard_box(p + "_Brow", (0.130, 0.030, 0.012), (0, 0.044, 0.089), trim,
             0.0025, rotation=(math.radians(8), 0, 0))
    hard_box(p + "_Chin", (0.126, 0.012, 0.013), (0, 0.046, 0.015), trim, 0.0022)
    hard_box(p + "_BezelL", (0.012, 0.012, 0.065), (-0.057, 0.046, 0.048), trim, 0.002)
    hard_box(p + "_BezelR", (0.012, 0.012, 0.065), (0.057, 0.046, 0.048), trim, 0.002)
    add_readout(p, 0.0525, 0.049, 0.102, 0.057, mats)
    for i, (x, z) in enumerate(((-.065, .090), (.065, .090), (-.065, .011), (.065, .011))):
        bolt(p + f"_Bolt{i}", x, 0.052, z, trim, 0.0042)
    return parent_variant(p)


def build_energy(mats):
    housing, trim, screen, emissive = mats
    p = "Display_Energy"
    # Curved energy-instrument pod with an inset center and swept mounting tail.
    body_profile = [(0.033, 0.010), (0.031, 0.061), (0.017, 0.081),
                    (-0.030, 0.094), (-0.103, 0.074), (-0.158, 0.040),
                    (-0.151, 0.015)]
    extruded_profile(p + "_Housing", body_profile,
                     [0.060, 0.060, 0.057, 0.052, 0.044, 0.029, 0.047], housing, 0.005)
    # Split metallic halo follows the pod contour, leaving a purposeful lower gap.
    hard_box(p + "_HaloTop", (0.104, 0.012, 0.010), (0, 0.035, 0.068), trim, 0.003)
    hard_box(p + "_HaloL", (0.010, 0.012, 0.044), (-0.048, 0.035, 0.044), trim, 0.003)
    hard_box(p + "_HaloR", (0.010, 0.012, 0.044), (0.048, 0.035, 0.044), trim, 0.003)
    hard_box(p + "_TailSpine", (0.030, 0.126, 0.010), (0, -0.079, 0.025), trim,
             0.002, rotation=(math.radians(-6), 0, 0))
    hard_box(p + "_FootL", (0.022, 0.085, 0.009), (-0.031, -0.084, 0.006), trim, 0.0015)
    hard_box(p + "_FootR", (0.022, 0.085, 0.009), (0.031, -0.084, 0.006), trim, 0.0015)
    add_readout(p, 0.0415, 0.044, 0.086, 0.044, mats)
    for i, (x, z) in enumerate(((-.052, .071), (.052, .071), (-.052, .018), (.052, .018))):
        bolt(p + f"_Bolt{i}", x, 0.042, z, trim, 0.0034)
    return parent_variant(p)


def build_inset(mats):
    housing, trim, screen, emissive = mats
    p = "Display_Inset"
    # A shallow trapezoidal instrument intended to live inside an existing guard/handle.
    # The host weapon supplies the protective silhouette; this mesh is only the recessed
    # backing, chamfered bezel, readout glass and two retained fasteners.
    extruded_profile(p + "_Housing",
        [(0.011, 0.004), (0.011, 0.064), (-0.010, 0.071),
         (-0.020, 0.058), (-0.020, 0.010)],
        [0.061, 0.061, 0.052, 0.058, 0.058], housing, 0.0028)
    hard_box(p + "_BezelTop", (0.108, 0.007, 0.007),
             (0, 0.014, 0.060), trim, 0.0014)
    hard_box(p + "_BezelBottom", (0.108, 0.007, 0.007),
             (0, 0.014, 0.012), trim, 0.0014)
    hard_box(p + "_BezelL", (0.007, 0.007, 0.046),
             (-0.0505, 0.014, 0.036), trim, 0.0014)
    hard_box(p + "_BezelR", (0.007, 0.007, 0.046),
             (0.0505, 0.014, 0.036), trim, 0.0014)
    add_readout(p, 0.018, 0.036, 0.094, 0.040, mats)
    bolt(p + "_Bolt0", -0.057, 0.0185, 0.063, trim, 0.0032)
    bolt(p + "_Bolt1", 0.057, 0.0185, 0.009, trim, 0.0032)
    return parent_variant(p)


def export_variant(root, filename):
    bpy.ops.object.select_all(action="DESELECT")
    root.select_set(True)
    for child in root.children_recursive:
        child.select_set(True)
    bpy.context.view_layer.objects.active = root
    bpy.ops.export_scene.fbx(
        filepath=os.path.join(OUT, filename), use_selection=True,
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z", axis_up="Y", add_leaf_bones=False,
        bake_anim=False, path_mode="AUTO", mesh_smooth_type="FACE")


def preview(roots, mats):
    # Duplicate the three authored modules into a simple material/shape inspection scene.
    for i, root in enumerate(roots):
        root.location.x = (i - 1) * 0.22
        root.rotation_euler = (0, 0, math.radians((i - 1) * -9))
    bpy.ops.object.camera_add(location=(0.0, 0.62, 0.29),
                              rotation=(math.radians(66), 0, math.pi))
    camera = bpy.context.object
    bpy.context.scene.camera = camera

    def point_camera(obj, point):
        obj.rotation_euler = (Vector(point) - obj.location).to_track_quat("-Z", "Y").to_euler()
    point_camera(camera, (0, -0.02, 0.03))
    camera.data.lens = 64
    bpy.ops.object.light_add(type="AREA", location=(-0.42, 0.22, 0.55))
    key = bpy.context.object; key.data.energy = 78; key.data.shape = "DISK"; key.data.size = 0.45
    point_camera(key, (0, -0.04, 0.04))
    bpy.ops.object.light_add(type="AREA", location=(0.48, -0.15, 0.30))
    rim = bpy.context.object; rim.data.energy = 56; rim.data.color = (0.18, 0.48, 1.0); rim.data.size = 0.35
    point_camera(rim, (0, -0.02, 0.04))
    bpy.ops.object.light_add(type="AREA", location=(0, 0.28, 0.04))
    fill = bpy.context.object; fill.data.energy = 32; fill.data.size = 0.28
    point_camera(fill, (0, 0.0, 0.035))
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1440
    scene.render.resolution_y = 640
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.filepath = PREVIEW
    scene.world.color = (0.008, 0.012, 0.022)
    scene.view_settings.exposure = -0.8
    scene.view_settings.look = "AgX - Medium High Contrast"
    source_dir = os.path.join(ROOT, "Tools/Art/Source")
    os.makedirs(source_dir, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(
        filepath=os.path.join(source_dir, "IntegratedWeaponDisplays.blend"))
    bpy.ops.render.render(write_still=True)


def main():
    os.makedirs(OUT, exist_ok=True)
    os.makedirs(os.path.dirname(PREVIEW), exist_ok=True)
    reset_scene()
    housing = material("Housing_Donor", (0.055, 0.075, 0.105), 0.72, 0.30)
    trim = material("Trim_Donor", (0.22, 0.29, 0.34), 0.85, 0.22)
    screen = material("ScreenGlass", (0.006, 0.016, 0.021), 0.25, 0.12)
    emissive = material("ReadoutEmissive", (0.01, 0.12, 0.14), 0.0, 0.18,
                        emission=(0.0, 0.95, 1.0))
    mats = (housing, trim, screen, emissive)
    roots = (build_rail(mats), build_heavy(mats), build_energy(mats),
             build_inset(mats))
    export_variant(roots[0], "Display_Rail.fbx")
    export_variant(roots[1], "Display_Heavy.fbx")
    export_variant(roots[2], "Display_Energy.fbx")
    export_variant(roots[3], "Display_Inset.fbx")
    preview(roots[:3], mats)


if __name__ == "__main__":
    main()
