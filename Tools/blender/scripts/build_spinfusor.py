import bpy
import math
import os
from math import pi, radians
from mathutils import Vector


BLEND_PATH = "/Users/koshy/Tarsiege-URP/Tools/blender/generated/spinfusor/Spinfusor.blend"
FBX_PATH = "/Users/koshy/Tarsiege-URP/Assets/Art/Weapons/Spinfusor/Spinfusor.fbx"
RENDER_PATH = "/Users/koshy/Tarsiege-URP/Assets/Art/Weapons/Spinfusor/Spinfusor_PBR_Preview.png"
ASSET_SCALE = 0.36


def clear_scene():
    if bpy.context.object and bpy.context.object.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    # Collections remain scene-linked even after their objects are deleted, so
    # remove them explicitly to keep repeated builds free of .001 suffixes.
    for collection in list(bpy.data.collections):
        bpy.data.collections.remove(collection)
    for datablocks in (
        bpy.data.meshes,
        bpy.data.curves,
        bpy.data.cameras,
        bpy.data.lights,
        bpy.data.materials,
    ):
        for block in list(datablocks):
            if getattr(block, "users", 0) == 0:
                datablocks.remove(block)


def build():
    os.makedirs(os.path.dirname(BLEND_PATH), exist_ok=True)
    os.makedirs(os.path.dirname(FBX_PATH), exist_ok=True)
    # The live session is already a dedicated copy. Keep rebuilds deterministic.
    clear_scene()

    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.length_unit = "METERS"
    scene.unit_settings.scale_length = 1.0
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1100
    scene.render.resolution_y = 700
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.film_transparent = False
    scene.render.filepath = RENDER_PATH
    try:
        scene.view_settings.look = "AgX - Medium High Contrast"
    except TypeError:
        pass

    model_col = bpy.data.collections.new("SPINFUSOR_MODEL")
    scene.collection.children.link(model_col)
    presentation_col = bpy.data.collections.new("PRESENTATION")
    scene.collection.children.link(presentation_col)

    def link_to(obj, collection):
        for current in list(obj.users_collection):
            current.objects.unlink(obj)
        collection.objects.link(obj)

    def material(name, color, metallic=0.0, roughness=0.45, emission=None, strength=0.0):
        mat = bpy.data.materials.new(name)
        mat.diffuse_color = (*color, 1.0)
        mat.use_nodes = True
        nodes = mat.node_tree.nodes
        links = mat.node_tree.links
        bsdf = nodes.get("Principled BSDF")
        bsdf.inputs["Base Color"].default_value = (*color, 1.0)
        bsdf.inputs["Metallic"].default_value = metallic
        bsdf.inputs["Roughness"].default_value = roughness
        coordinates = nodes.new("ShaderNodeTexCoord")
        coordinates.name = "PBR_Coordinates"
        coordinates.location = (-900, 20)
        micro = nodes.new("ShaderNodeTexNoise")
        micro.name = "PBR_MicroSurface"
        micro.location = (-680, -180)
        micro.noise_dimensions = "3D"
        is_rubber = "Rubber" in name
        is_energy = "Energy" in name
        micro.inputs["Scale"].default_value = 62.0 if is_rubber else (8.0 if is_energy else 95.0)
        micro.inputs["Detail"].default_value = 3.0
        micro.inputs["Roughness"].default_value = .72
        links.new(coordinates.outputs["Generated"], micro.inputs["Vector"])

        if not is_energy:
            macro = nodes.new("ShaderNodeTexNoise")
            macro.name = "PBR_MacroVariation"
            macro.location = (-680, 100)
            macro.noise_dimensions = "3D"
            macro.inputs["Scale"].default_value = 34.0 if is_rubber else 5.5
            macro.inputs["Detail"].default_value = 4.0
            macro.inputs["Roughness"].default_value = .68
            links.new(coordinates.outputs["Generated"], macro.inputs["Vector"])
            color_ramp = nodes.new("ShaderNodeValToRGB")
            color_ramp.name = "PBR_BaseColorVariation"
            color_ramp.location = (-430, 120)
            color_ramp.color_ramp.elements[0].position = .18
            color_ramp.color_ramp.elements[0].color = tuple(max(0.0, c * .62) for c in color) + (1.0,)
            color_ramp.color_ramp.elements[1].position = .82
            color_ramp.color_ramp.elements[1].color = tuple(min(1.0, c * 1.18 + .012) for c in color) + (1.0,)
            links.new(macro.outputs["Fac"], color_ramp.inputs["Fac"])
            links.new(color_ramp.outputs["Color"], bsdf.inputs["Base Color"])

        roughness_ramp = nodes.new("ShaderNodeValToRGB")
        roughness_ramp.name = "PBR_RoughnessVariation"
        roughness_ramp.location = (-420, -170)
        roughness_ramp.color_ramp.elements[0].color = (max(0.0, roughness - .10),) * 3 + (1.0,)
        roughness_ramp.color_ramp.elements[1].color = (min(1.0, roughness + .12),) * 3 + (1.0,)
        links.new(micro.outputs["Fac"], roughness_ramp.inputs["Fac"])
        links.new(roughness_ramp.outputs["Color"], bsdf.inputs["Roughness"])
        bump = nodes.new("ShaderNodeBump")
        bump.name = "PBR_MicroNormal"
        bump.location = (-180, -210)
        bump.inputs["Strength"].default_value = .16 if is_rubber else (.035 if is_energy else .075)
        bump.inputs["Distance"].default_value = .025
        links.new(micro.outputs["Fac"], bump.inputs["Height"])
        links.new(bump.outputs["Normal"], bsdf.inputs["Normal"])
        if emission:
            emission_input = "Emission Color" if "Emission Color" in bsdf.inputs else "Emission"
            if is_energy:
                energy_ramp = nodes.new("ShaderNodeValToRGB")
                energy_ramp.name = "PBR_EnergyVariation"
                energy_ramp.location = (-400, 120)
                energy_ramp.color_ramp.elements[0].color = tuple(c * .22 for c in emission) + (1.0,)
                energy_ramp.color_ramp.elements[1].color = (*emission, 1.0)
                links.new(micro.outputs["Fac"], energy_ramp.inputs["Fac"])
                links.new(energy_ramp.outputs["Color"], bsdf.inputs[emission_input])
            else:
                bsdf.inputs[emission_input].default_value = (*emission, 1.0)
            bsdf.inputs["Emission Strength"].default_value = strength
        return mat

    ivory = material("M_Spinfusor_Armor_Ivory", (0.42, 0.46, 0.45), 0.72, 0.42)
    edge = material("M_Spinfusor_Edge_Steel", (0.12, 0.15, 0.17), 0.95, 0.26)
    dark = material("M_Spinfusor_Gunmetal", (0.035, 0.045, 0.055), 0.88, 0.48)
    black = material("M_Spinfusor_Rubber", (0.018, 0.022, 0.025), 0.02, 0.76)
    blue = material("M_Spinfusor_Energy_Blue", (0.005, 0.04, 0.16), 0.12, 0.14, (0.0, 0.55, 1.0), 8.0)
    cyan = material("M_Spinfusor_Energy_Cyan", (0.005, 0.18, 0.32), 0.08, 0.08, (0.0, 0.95, 1.0), 18.0)
    orange = material("M_Spinfusor_Warning_Orange", (0.75, 0.16, 0.025), 0.45, 0.52, (1.0, 0.04, 0.0), 1.2)
    glass = material("M_Spinfusor_Energy_Glass", (0.008, 0.10, 0.18), 0.04, 0.05, (0.0, 0.75, 1.0), 5.0)
    floor_mat = material("Studio_Floor", (0.025, 0.03, 0.04), 0.05, 0.6)

    root = bpy.data.objects.new("SPINFUSOR_ROOT", None)
    root.empty_display_type = "PLAIN_AXES"
    root.empty_display_size = 0.25
    model_col.objects.link(root)

    def parent_model(obj):
        obj.parent = root
        return obj

    def add_bevel(obj, width=0.025, segments=2):
        modifier = obj.modifiers.new("EdgeBevel", "BEVEL")
        modifier.width = width
        modifier.segments = segments
        modifier.limit_method = "ANGLE"
        modifier.angle_limit = radians(28)
        for polygon in obj.data.polygons:
            polygon.use_smooth = True

    def add_box(name, location, dimensions, mat, rotation=(0, 0, 0), bevel=0.025):
        bpy.ops.mesh.primitive_cube_add(location=location, rotation=rotation)
        obj = bpy.context.object
        obj.name = name
        obj.dimensions = dimensions
        bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
        link_to(obj, model_col)
        obj.data.materials.append(mat)
        add_bevel(obj, min(bevel, min(dimensions) * 0.22), 2)
        return parent_model(obj)

    def add_cylinder(name, location, radius, depth, mat, rotation=(0, 0, 0), vertices=32, bevel=0.012):
        bpy.ops.mesh.primitive_cylinder_add(
            vertices=vertices, radius=radius, depth=depth, location=location, rotation=rotation
        )
        obj = bpy.context.object
        obj.name = name
        link_to(obj, model_col)
        obj.data.materials.append(mat)
        add_bevel(obj, bevel, 2)
        return parent_model(obj)

    def add_torus(name, location, major, minor, mat, rotation=(pi / 2, 0, 0)):
        bpy.ops.mesh.primitive_torus_add(
            major_radius=major,
            minor_radius=minor,
            major_segments=48,
            minor_segments=12,
            location=location,
            rotation=rotation,
        )
        obj = bpy.context.object
        obj.name = name
        link_to(obj, model_col)
        obj.data.materials.append(mat)
        for polygon in obj.data.polygons:
            polygon.use_smooth = True
        return parent_model(obj)

    def add_prism(name, points_xz, half_width, mat, bevel=0.025):
        vertices = []
        for x, z in points_xz:
            vertices.extend(((x, -half_width, z), (x, half_width, z)))
        count = len(points_xz)
        faces = [tuple(2 * i for i in range(count)), tuple(2 * i + 1 for i in reversed(range(count)))]
        for i in range(count):
            j = (i + 1) % count
            faces.append((2 * i, 2 * j, 2 * j + 1, 2 * i + 1))
        mesh = bpy.data.meshes.new(name + "_Mesh")
        mesh.from_pydata(vertices, [], faces)
        mesh.update()
        obj = bpy.data.objects.new(name, mesh)
        model_col.objects.link(obj)
        obj.data.materials.append(mat)
        add_bevel(obj, bevel, 2)
        return parent_model(obj)

    def add_curve(name, points, bevel, mat, cyclic=False):
        curve = bpy.data.curves.new(name + "_Curve", "CURVE")
        curve.dimensions = "3D"
        curve.resolution_u = 2
        curve.bevel_depth = bevel
        curve.bevel_resolution = 3
        spline = curve.splines.new("POLY")
        spline.points.add(len(points) - 1)
        for point, coordinates in zip(spline.points, points):
            point.co = (*coordinates, 1)
        spline.use_cyclic_u = cyclic
        obj = bpy.data.objects.new(name, curve)
        model_col.objects.link(obj)
        obj.data.materials.append(mat)
        return parent_model(obj)

    def add_bolt(name, x, z, y, mat=edge, radius=0.045):
        return add_cylinder(name, (x, y, z), radius, 0.035, mat, (pi / 2, 0, 0), 20, 0.005)

    # Original layered chassis silhouette.
    add_prism("SF_Core_Chassis", [(-1.48, .16), (-1.28, .56), (-.72, .74), (.18, .76), (.92, .62), (1.38, .38), (1.45, .12), (1.16, -.10), (-.78, -.10)], .205, dark, .035)
    add_prism("SF_Lower_Frame", [(-1.22, .08), (-.82, .18), (.42, .17), (1.22, .02), (1.12, -.18), (-.52, -.23), (-1.18, -.11)], .235, edge, .028)
    add_prism("SF_Upper_Armor", [(-1.10, .54), (-.72, .78), (.18, .79), (.70, .64), (.57, .43), (-.78, .39)], .27, ivory, .035)
    add_prism("SF_Rear_Armor", [(.58, .43), (.72, .64), (1.28, .49), (1.42, .27), (1.19, .10), (.62, .17)], .272, ivory, .032)
    add_prism("SF_Front_Shroud", [(-1.48, .16), (-1.25, .55), (-.91, .58), (-.74, .39), (-.94, .08), (-1.25, -.02)], .265, ivory, .028)
    add_prism("SF_Belly_Armor", [(-.74, .10), (-.30, .20), (.52, .17), (.76, .02), (.50, -.12), (-.60, -.16)], .26, dark, .025)

    # Central disc chamber.
    add_cylinder("SF_Disc_Core", (-.05, 0, .36), .31, .49, glass, (pi / 2, 0, 0), 48, .012)
    add_torus("SF_Disc_Outer_Ring", (-.05, 0, .36), .425, .085, edge)
    add_torus("SF_Disc_Energy_Ring", (-.05, -.006, .36), .325, .045, cyan)
    add_torus("SF_Disc_Inner_Ring", (-.05, -.012, .36), .235, .025, blue)
    # Exposed side faces keep the disc readable beyond the armor silhouette.
    for side in (-1, 1):
        suffix = "L" if side < 0 else "R"
        y = .315 * side
        add_cylinder(f"SF_Disc_Face_{suffix}", (-.05, y, .36), .255, .034, glass, (pi / 2, 0, 0), 48, .008)
        add_torus(f"SF_Disc_FaceRing_{suffix}", (-.05, y + side * .022, .36), .335, .052, cyan)
        add_torus(f"SF_Disc_FaceTrim_{suffix}", (-.05, y + side * .012, .36), .405, .035, edge)
    add_cylinder("SF_Disc_Hub_L", (-.05, -.37, .36), .11, .055, edge, (pi / 2, 0, 0), 32, .01)
    add_cylinder("SF_Disc_Hub_R", (-.05, .37, .36), .11, .055, edge, (pi / 2, 0, 0), 32, .01)
    add_cylinder("SF_Disc_Hub_Glow_L", (-.05, -.405, .36), .065, .02, cyan, (pi / 2, 0, 0), 32, .006)
    add_cylinder("SF_Disc_Hub_Glow_R", (-.05, .405, .36), .065, .02, cyan, (pi / 2, 0, 0), 32, .006)
    for index, (angle, mat) in enumerate(((45, ivory), (135, edge), (225, edge), (315, ivory))):
        angle_rad = radians(angle)
        x = -.05 + math.cos(angle_rad) * .43
        z = .36 + math.sin(angle_rad) * .43
        add_box(f"SF_Disc_Clamp_{index:02d}", (x, 0, z), (.22, .58, .09), mat, (0, -angle_rad, 0), .018)

    # Muzzle and forward rails.
    add_cylinder("SF_Muzzle_Body", (-1.43, 0, .18), .205, .48, dark, (0, pi / 2, 0), 32, .018)
    add_cylinder("SF_Muzzle_Collar", (-1.67, 0, .18), .245, .16, edge, (0, pi / 2, 0), 32, .014)
    add_cylinder("SF_Muzzle_Inner", (-1.755, 0, .18), .145, .028, cyan, (0, pi / 2, 0), 32, .006)
    add_cylinder("SF_Muzzle_Aperture", (-1.775, 0, .18), .075, .035, black, (0, pi / 2, 0), 24, .004)
    add_box("SF_Top_Rail", (-1.02, 0, .76), (.95, .18, .12), edge, bevel=.018)
    add_box("SF_Top_Emitter", (-1.32, 0, .83), (.40, .24, .12), ivory, (0, radians(-5), 0), .018)
    for index, x in enumerate((-1.38, -1.16, -.94, -.72)):
        add_box(f"SF_Rail_Rib_{index:02d}", (x, 0, .84), (.08, .32, .10), dark, (0, radians(-8), 0), .01)
    for side in (-1, 1):
        y = .29 * side
        suffix = "L" if side < 0 else "R"
        add_curve(f"SF_Forward_Conduit_{suffix}", [(-1.48, y, .50), (-1.20, y, .66), (-.86, y, .68), (-.58, y, .57)], .027, blue)

    # Rear power housing.
    add_box("SF_Rear_Power_Block", (.88, 0, .38), (.66, .51, .48), dark, (0, radians(-5), 0), .055)
    add_cylinder("SF_Rear_Coil", (1.22, 0, .31), .20, .50, edge, (pi / 2, 0, 0), 32, .015)
    add_cylinder("SF_Rear_Coil_Glow_L", (1.22, -.27, .31), .135, .025, blue, (pi / 2, 0, 0), 32, .006)
    add_cylinder("SF_Rear_Coil_Glow_R", (1.22, .27, .31), .135, .025, blue, (pi / 2, 0, 0), 32, .006)
    add_box("SF_Rear_Cap", (1.46, 0, .29), (.28, .42, .32), edge, (0, radians(-8), 0), .045)
    add_box("SF_Spine_Plate", (.63, 0, .72), (.72, .24, .13), ivory, (0, radians(-4), 0), .022)

    # Side vents, energy bars, and warning accents.
    for side in (-1, 1):
        y = .292 * side
        suffix = "L" if side < 0 else "R"
        for index, x in enumerate((-.88, -.69, -.50)):
            add_box(f"SF_Vent_{suffix}_{index:02d}", (x, y, .55), (.12, .035, .17), black, (0, radians(-9), 0), .008)
            add_box(f"SF_VentGlow_{suffix}_{index:02d}", (x, y + side * .022, .565), (.07, .018, .055), cyan, (0, radians(-9), 0), .005)
        for index, z in enumerate((.22, .34, .46)):
            add_box(f"SF_RearGlow_{suffix}_{index:02d}", (.83, y + side * .015, z), (.19, .025, .035), blue, (0, radians(-3), 0), .006)
        add_box(f"SF_WarningBar_{suffix}", (.48, .298 * side, .55), (.26, .025, .035), orange, (0, radians(-5), 0), .004)

    # Grip and trigger assembly.
    add_prism("SF_Grip_Frame", [(.67, .03), (1.03, .00), (1.17, -.82), (.92, -.98), (.73, -.31)], .145, edge, .035)
    add_prism("SF_Grip_Rubber", [(.77, -.18), (1.00, -.18), (1.08, -.76), (.93, -.88), (.80, -.31)], .158, black, .025)
    for index in range(5):
        z = -.36 - index * .105
        add_box(f"SF_Grip_Ridge_{index:02d}", (.95, -.17, z), (.28, .035, .035), dark, (0, radians(-8), 0), .006)
    add_curve("SF_Trigger_Guard_L", [(.60, -.22, -.04), (.55, -.22, -.30), (.78, -.22, -.42), (.91, -.22, -.16)], .025, edge)
    add_curve("SF_Trigger_Guard_R", [(.60, .22, -.04), (.55, .22, -.30), (.78, .22, -.42), (.91, .22, -.16)], .025, edge)
    add_box("SF_Trigger", (.77, 0, -.18), (.08, .12, .24), orange, (0, radians(-18), 0), .012)
    add_box("SF_Bottom_Fin", (-.48, 0, -.29), (.35, .22, .40), edge, (0, radians(20), 0), .022)

    # Charging loop and sight.
    for side in (-1, 1):
        suffix = "L" if side < 0 else "R"
        y = .19 * side
        add_curve(f"SF_Charge_Loop_{suffix}", [(.50, y, .78), (.69, y, 1.00), (1.08, y, .99), (1.31, y, .69)], .035, black)
    add_box("SF_Charge_Bridge", (.88, 0, .995), (.42, .42, .08), edge, bevel=.018)
    add_box("SF_Iron_Sight", (.18, 0, .94), (.16, .12, .28), ivory, (0, radians(-8), 0), .018)
    add_box("SF_Sight_Glow", (.16, -.066, .96), (.07, .018, .08), cyan, (0, radians(-8), 0), .005)

    # Mechanical fasteners.
    bolt_positions = ((-1.27, .38), (-.88, .66), (.45, .60), (.98, .45), (1.28, .18), (.52, .03), (-.73, .02))
    for side in (-1, 1):
        suffix = "L" if side < 0 else "R"
        for index, (x, z) in enumerate(bolt_positions):
            add_bolt(f"SF_Bolt_{suffix}_{index:02d}", x, z, .294 * side)

    # Raised model number.
    bpy.ops.object.text_add(location=(.88, -.305, .57), rotation=(pi / 2, 0, 0))
    text = bpy.context.object
    text.name = "SF17_SideMark"
    text.data.body = "SF-17"
    text.data.align_x = "CENTER"
    text.data.align_y = "CENTER"
    text.data.size = .18
    text.data.extrude = .008
    text.data.bevel_depth = .003
    text.data.materials.append(dark)
    bpy.ops.object.convert(target="MESH")
    link_to(text, model_col)
    parent_model(text)

    # Unity-facing sockets.
    for name, location in (
        ("SOCKET_Muzzle", (-1.80, 0, .18)),
        ("SOCKET_Grip", (.93, 0, -.52)),
        ("SOCKET_Disc", (-.05, 0, .36)),
        ("SOCKET_VFX_Eject", (-.05, -.36, .36)),
    ):
        empty = bpy.data.objects.new(name, None)
        empty.location = location
        empty.empty_display_type = "SPHERE"
        empty.empty_display_size = .055
        model_col.objects.link(empty)
        empty.parent = root

    # Studio presentation setup.
    bpy.ops.mesh.primitive_plane_add(size=20, location=(0, 0, -1.06))
    floor = bpy.context.object
    floor.name = "StudioFloor"
    floor.data.materials.append(floor_mat)
    link_to(floor, presentation_col)

    def look_at(obj, target):
        direction = Vector(target) - obj.location
        obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()

    bpy.ops.object.camera_add(location=(4.35, -6.8, 2.85))
    camera = bpy.context.object
    camera.name = "Spinfusor_Preview_Camera"
    camera.data.lens = 57
    look_at(camera, (0, 0, .10))
    link_to(camera, presentation_col)
    scene.camera = camera

    def add_area(name, location, energy, color, size):
        bpy.ops.object.light_add(type="AREA", location=location)
        light = bpy.context.object
        light.name = name
        light.data.energy = energy
        light.data.color = color
        light.data.shape = "DISK"
        light.data.size = size
        look_at(light, (0, 0, .15))
        link_to(light, presentation_col)

    add_area("Studio_Key", (-3.0, -3.8, 5.2), 1100, (0.72, 0.84, 1.0), 4.0)
    add_area("Studio_Fill", (4.0, -1.2, 2.4), 750, (1.0, 0.48, 0.24), 3.0)
    add_area("Studio_Rim", (.5, 4.2, 4.0), 1350, (0.05, 0.35, 1.0), 3.0)
    bpy.ops.object.light_add(type="POINT", location=(-.05, -1.0, .36))
    point = bpy.context.object
    point.name = "Disc_Bounce"
    point.data.energy = 90
    point.data.color = (0.0, 0.65, 1.0)
    point.data.shadow_soft_size = 1.2
    link_to(point, presentation_col)

    world = bpy.data.worlds.get("Spinfusor_Studio_World") or bpy.data.worlds.new("Spinfusor_Studio_World")
    scene.world = world
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.008, 0.012, 0.022, 1)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = .32

    # Freeze beveled conduits into meshes for a deterministic FBX import.
    for obj in list(model_col.all_objects):
        if obj.type == "CURVE":
            bpy.ops.object.select_all(action="DESELECT")
            obj.select_set(True)
            bpy.context.view_layer.objects.active = obj
            bpy.ops.object.convert(target="MESH")

    # Bake the weapon to an FPS-friendly 1.2 m class size while keeping the
    # exported root at identity scale and all sockets in model space.
    for obj in model_col.all_objects:
        if obj is root:
            continue
        obj.location = obj.location * ASSET_SCALE
        if obj.type == "MESH":
            for vertex in obj.data.vertices:
                vertex.co *= ASSET_SCALE
            for modifier in obj.modifiers:
                if modifier.type == "BEVEL":
                    modifier.width *= ASSET_SCALE
        elif obj.type == "EMPTY":
            obj.empty_display_size *= ASSET_SCALE

    floor.location.z *= ASSET_SCALE
    for obj in presentation_col.all_objects:
        if obj.type not in {"CAMERA", "LIGHT"}:
            continue
        obj.location = obj.location * ASSET_SCALE
        if obj.type == "CAMERA":
            look_at(obj, (0, 0, .10 * ASSET_SCALE))
        else:
            obj.data.energy *= ASSET_SCALE * ASSET_SCALE
            if obj.data.type == "AREA":
                obj.data.size *= ASSET_SCALE
            elif obj.data.type == "POINT":
                obj.data.shadow_soft_size *= ASSET_SCALE

    # Every exported mesh receives a UV0 channel so the Unity PBR maps tile
    # consistently across both primitives and custom hard-surface prisms.
    for obj in model_col.all_objects:
        if obj.type != "MESH" or not obj.data.polygons:
            continue
        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.uv.smart_project(angle_limit=radians(66), island_margin=.025)
        bpy.ops.object.mode_set(mode="OBJECT")

    # Export only the game asset collection.
    bpy.ops.object.select_all(action="DESELECT")
    for obj in model_col.all_objects:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = root
    bpy.ops.export_scene.fbx(
        filepath=FBX_PATH,
        use_selection=True,
        object_types={"EMPTY", "MESH"},
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_ALL",
        use_mesh_modifiers=True,
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
        axis_forward="-Z",
        axis_up="Y",
        bake_anim=False,
        path_mode="AUTO",
    )

    bpy.ops.object.select_all(action="DESELECT")
    root.select_set(True)
    bpy.context.view_layer.objects.active = root
    bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)

    return {
        "blend_path": BLEND_PATH,
        "fbx_path": FBX_PATH,
        "render_path": RENDER_PATH,
        "model_objects": len(model_col.all_objects),
        "mesh_objects": sum(1 for obj in model_col.all_objects if obj.type == "MESH"),
        "vertices_before_modifiers": sum(len(obj.data.vertices) for obj in model_col.all_objects if obj.type == "MESH"),
        "materials": [mat.name for mat in bpy.data.materials if mat.name.startswith("M_Spinfusor_")],
        "camera": camera.name,
    }


result = build()
