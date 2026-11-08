import bpy
import math
import os
from math import pi, radians
from mathutils import Vector


BLEND_PATH = "/Users/koshy/Tarsiege-URP/Tools/blender/generated/spinfusor_heavy/SpinfusorHeavy_Production.blend"
FBX_PATH = "/Users/koshy/Tarsiege-URP/Assets/Art/Weapons/SpinfusorHeavy/SpinfusorHeavy_Production.fbx"
PREVIEW_PATH = "/Users/koshy/Tarsiege-URP/Assets/Art/Weapons/SpinfusorHeavy/SpinfusorHeavy_Production_Preview.png"
PAINT_BASE = "/Users/koshy/Tarsiege-URP/Assets/Content/SharedMaterials/CC0/ambientCG/Generated/PaintedMetal007_NeutralBase.png"
PAINT_MASK = "/Users/koshy/Tarsiege-URP/Assets/Content/SharedMaterials/CC0/ambientCG/Generated/PaintedMetal007_Mask_MAHS.png"
PAINT_NORMAL = "/Users/koshy/Tarsiege-URP/Assets/Content/SharedMaterials/CC0/ambientCG/Generated/PaintedMetal007_NormalGL.jpg"
RUBBER_BASE = "/Users/koshy/Tarsiege-URP/Assets/Content/SharedMaterials/CC0/ambientCG/Generated/Rubber004_NeutralBase.png"
RUBBER_MASK = "/Users/koshy/Tarsiege-URP/Assets/Content/SharedMaterials/CC0/ambientCG/Generated/Rubber004_Mask_MAHS.png"
RUBBER_NORMAL = "/Users/koshy/Tarsiege-URP/Assets/Content/SharedMaterials/CC0/ambientCG/Generated/Rubber004_NormalGL.jpg"


def reset_scene():
    if bpy.context.object and bpy.context.object.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    for collection in list(bpy.data.collections):
        bpy.data.collections.remove(collection)
    for datablocks in (bpy.data.meshes, bpy.data.curves, bpy.data.cameras, bpy.data.lights, bpy.data.materials):
        for block in list(datablocks):
            if block.users == 0:
                datablocks.remove(block)


def image_texture(nodes, path, non_color=False):
    node = nodes.new("ShaderNodeTexImage")
    node.image = bpy.data.images.load(path, check_existing=True)
    if non_color:
        node.image.colorspace_settings.name = "Non-Color"
    node.interpolation = "Linear"
    return node


def pbr_material(name, tint, metallic, roughness, family="paint", emission=None, emission_strength=0.0):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    links = mat.node_tree.links
    bsdf = nodes.get("Principled BSDF")
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness

    if family in {"paint", "metal", "rubber"}:
        base_path, mask_path, normal_path = (
            (RUBBER_BASE, RUBBER_MASK, RUBBER_NORMAL)
            if family == "rubber"
            else (PAINT_BASE, PAINT_MASK, PAINT_NORMAL)
        )
        texcoord = nodes.new("ShaderNodeTexCoord")
        mapping = nodes.new("ShaderNodeMapping")
        mapping.inputs["Scale"].default_value = (3.2, 3.2, 3.2) if family != "rubber" else (5.0, 5.0, 5.0)
        links.new(texcoord.outputs["UV"], mapping.inputs["Vector"])

        base = image_texture(nodes, base_path)
        mask = image_texture(nodes, mask_path, True)
        normal = image_texture(nodes, normal_path, True)
        links.new(mapping.outputs["Vector"], base.inputs["Vector"])
        links.new(mapping.outputs["Vector"], mask.inputs["Vector"])
        links.new(mapping.outputs["Vector"], normal.inputs["Vector"])

        tint_node = nodes.new("ShaderNodeRGB")
        tint_node.outputs[0].default_value = (*tint, 1)
        multiply = nodes.new("ShaderNodeMixRGB")
        multiply.blend_type = "MULTIPLY"
        multiply.inputs[0].default_value = 1.0
        links.new(base.outputs["Color"], multiply.inputs[1])
        links.new(tint_node.outputs[0], multiply.inputs[2])

        separate = nodes.new("ShaderNodeSeparateColor")
        links.new(mask.outputs["Color"], separate.inputs["Color"])
        ao_mix = nodes.new("ShaderNodeMixRGB")
        ao_mix.blend_type = "MULTIPLY"
        ao_mix.inputs[0].default_value = .35
        links.new(multiply.outputs["Color"], ao_mix.inputs[1])
        links.new(separate.outputs["Green"], ao_mix.inputs[2])
        links.new(ao_mix.outputs["Color"], bsdf.inputs["Base Color"])

        if family != "rubber":
            metallic_scale = nodes.new("ShaderNodeMath")
            metallic_scale.operation = "MULTIPLY"
            metallic_scale.inputs[1].default_value = metallic
            links.new(separate.outputs["Red"], metallic_scale.inputs[0])
            links.new(metallic_scale.outputs[0], bsdf.inputs["Metallic"])

        invert = nodes.new("ShaderNodeMath")
        invert.operation = "SUBTRACT"
        invert.inputs[0].default_value = 1.0
        links.new(mask.outputs["Alpha"], invert.inputs[1])
        rough_mix = nodes.new("ShaderNodeMix")
        rough_mix.data_type = "FLOAT"
        rough_mix.inputs[0].default_value = .60
        rough_mix.inputs[2].default_value = max(0, roughness - .12)
        rough_mix.inputs[3].default_value = min(1, roughness + .12)
        links.new(invert.outputs[0], rough_mix.inputs[0])
        links.new(rough_mix.outputs[0], bsdf.inputs["Roughness"])

        normal_map = nodes.new("ShaderNodeNormalMap")
        normal_map.inputs["Strength"].default_value = .42 if family == "paint" else (.22 if family == "metal" else .55)
        links.new(normal.outputs["Color"], normal_map.inputs["Color"])
        links.new(normal_map.outputs["Normal"], bsdf.inputs["Normal"])
    else:
        bsdf.inputs["Base Color"].default_value = (*tint, 1)

    if emission:
        emission_input = "Emission Color" if "Emission Color" in bsdf.inputs else "Emission"
        bsdf.inputs[emission_input].default_value = (*emission, 1)
        bsdf.inputs["Emission Strength"].default_value = emission_strength
    return mat


def build():
    os.makedirs(os.path.dirname(BLEND_PATH), exist_ok=True)
    os.makedirs(os.path.dirname(FBX_PATH), exist_ok=True)
    reset_scene()
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1280
    scene.render.resolution_y = 768
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.filepath = PREVIEW_PATH
    scene.view_settings.look = "AgX - Medium High Contrast"

    high_col = bpy.data.collections.new("HIGH_POLY")
    low_col = bpy.data.collections.new("GAME_MESH")
    presentation_col = bpy.data.collections.new("PRESENTATION")
    scene.collection.children.link(high_col)
    scene.collection.children.link(low_col)
    scene.collection.children.link(presentation_col)

    root = bpy.data.objects.new("SPINFUSOR_HEAVY_PRODUCTION_ROOT", None)
    root.empty_display_type = "PLAIN_AXES"
    root.empty_display_size = .05
    low_col.objects.link(root)

    armor = pbr_material("M_SpinfusorHeavy_Armor_Ivory", (.22, .24, .23), .72, .52, "paint")
    gunmetal = pbr_material("M_SpinfusorHeavy_Gunmetal", (.012, .009, .007), .86, .50, "metal")
    steel = pbr_material("M_SpinfusorHeavy_Edge_Steel", (.07, .075, .078), .94, .32, "metal")
    rubber = pbr_material("M_SpinfusorHeavy_Rubber", (.024, .018, .015), .02, .78, "rubber")
    energy = pbr_material("M_SpinfusorHeavy_Energy_Cyan", (.004, .025, .085), .06, .14, "energy", (0.0, .18, 1.0), 3.5)
    accent = pbr_material("M_SpinfusorHeavy_Warning_Orange", (.48, .035, .012), .38, .48, "paint", (.55, .008, 0.0), .35)

    def link_object(obj, collection=high_col):
        for current in list(obj.users_collection):
            current.objects.unlink(obj)
        collection.objects.link(obj)
        return obj

    def loft(name, stations, material, sides=12, exponent=3.2, subdivision=2):
        verts = []
        for x, center_z, half_height, half_width in stations:
            for index in range(sides):
                angle = 2 * pi * index / sides
                c, s = math.cos(angle), math.sin(angle)
                y = half_width * math.copysign(abs(c) ** (2.0 / exponent), c)
                z = center_z + half_height * math.copysign(abs(s) ** (2.0 / exponent), s)
                verts.append((x, y, z))
        faces = []
        rings = len(stations)
        faces.append(tuple(range(sides - 1, -1, -1)))
        faces.append(tuple((rings - 1) * sides + i for i in range(sides)))
        for ring in range(rings - 1):
            for index in range(sides):
                nxt = (index + 1) % sides
                a = ring * sides + index
                b = ring * sides + nxt
                cidx = (ring + 1) * sides + nxt
                d = (ring + 1) * sides + index
                faces.append((a, b, cidx, d))
        mesh = bpy.data.meshes.new(name + "_Mesh")
        mesh.from_pydata(verts, [], faces)
        mesh.update()
        obj = bpy.data.objects.new(name, mesh)
        high_col.objects.link(obj)
        obj.data.materials.append(material)
        for polygon in obj.data.polygons:
            polygon.use_smooth = subdivision > 0
        if subdivision:
            sub = obj.modifiers.new("SculptedSurface", "SUBSURF")
            sub.subdivision_type = "CATMULL_CLARK"
            sub.levels = subdivision
            sub.render_levels = subdivision
        return obj

    def extruded_profile(name, points, width, material, bevel_width=.006):
        verts = []
        for x, z in points:
            verts.extend(((x, -width, z), (x, width, z)))
        count = len(points)
        faces = [tuple(2 * i for i in range(count)), tuple(2 * i + 1 for i in reversed(range(count)))]
        for i in range(count):
            j = (i + 1) % count
            faces.append((2 * i, 2 * j, 2 * j + 1, 2 * i + 1))
        mesh = bpy.data.meshes.new(name + "_Mesh")
        mesh.from_pydata(verts, [], faces)
        mesh.update()
        obj = bpy.data.objects.new(name, mesh)
        high_col.objects.link(obj)
        obj.data.materials.append(material)
        bevel = obj.modifiers.new("HandFinishedEdges", "BEVEL")
        bevel.width = bevel_width
        bevel.segments = 3
        bevel.limit_method = "ANGLE"
        bevel.angle_limit = radians(22)
        bevel.harden_normals = True
        return obj

    def cylinder(name, location, radius, depth, material, rotation=(0, 0, 0), vertices=48, bevel_width=.0025):
        bpy.ops.mesh.primitive_cylinder_add(vertices=vertices, radius=radius, depth=depth, location=location, rotation=rotation)
        obj = bpy.context.object
        obj.name = name
        link_object(obj)
        obj.data.materials.append(material)
        bevel = obj.modifiers.new("MachinedChamfer", "BEVEL")
        bevel.width = bevel_width
        bevel.segments = 3
        return obj

    def curve(name, points, radius, material):
        data = bpy.data.curves.new(name + "_Curve", "CURVE")
        data.dimensions = "3D"
        data.bevel_depth = radius
        data.bevel_resolution = 4
        spline = data.splines.new("BEZIER")
        spline.bezier_points.add(len(points) - 1)
        for point, coordinates in zip(spline.bezier_points, points):
            point.co = coordinates
            point.handle_left_type = "AUTO"
            point.handle_right_type = "AUTO"
        obj = bpy.data.objects.new(name, data)
        high_col.objects.link(obj)
        obj.data.materials.append(material)
        return obj

    def cutter_box(name, location, dimensions, rotation=(0, 0, 0)):
        bpy.ops.mesh.primitive_cube_add(location=location, rotation=rotation)
        obj = bpy.context.object
        obj.name = name
        obj.dimensions = dimensions
        bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
        link_object(obj)
        return obj

    def boolean_difference(target, cutter):
        bpy.context.view_layer.objects.active = target
        modifier = target.modifiers.new("AuthoredRecess", "BOOLEAN")
        modifier.operation = "DIFFERENCE"
        modifier.solver = "EXACT"
        modifier.object = cutter
        bpy.ops.object.modifier_apply(modifier=modifier.name)
        bpy.data.objects.remove(cutter, do_unlink=True)

    # Sculpted continuous core: duplicate stations hold deliberate silhouette breaks.
    main = loft("HP_ContinuousChassis", [
        (-.695, .020, .040, .050), (-.680, .020, .055, .065),
        (-.610, .045, .120, .105), (-.500, .072, .175, .135),
        (-.340, .085, .205, .150), (-.170, .087, .215, .157),
        (.020, .078, .205, .158), (.210, .060, .185, .150),
        (.395, .035, .145, .130), (.555, .010, .095, .100),
        (.665, -.002, .050, .064), (.700, -.004, .030, .045)
    ], gunmetal, 10, 4.4, 0)

    front_armor = loft("HP_FrontArmor", [
        (-.590, .080, .080, .125), (-.565, .090, .115, .145),
        (-.455, .120, .155, .158), (-.305, .125, .170, .164),
        (-.155, .110, .145, .160), (-.105, .095, .095, .148)
    ], armor, 10, 4.8, 0)
    rear_armor = loft("HP_RearArmor", [
        (-.045, .095, .100, .150), (.000, .105, .135, .162),
        (.160, .105, .155, .165), (.335, .078, .140, .157),
        (.500, .035, .105, .132), (.625, .005, .072, .094),
        (.680, -.002, .038, .060)
    ], armor, 10, 4.8, 0)
    top_spine = loft("HP_TopSpine", [
        (-.260, .255, .035, .095), (-.210, .272, .052, .115),
        (-.060, .280, .062, .125), (.110, .265, .058, .125),
        (.275, .220, .050, .110), (.350, .175, .030, .085)
    ], gunmetal, 10, 4.6, 0)

    # Circular aperture recessed into both armor faces.
    for side in (-1, 1):
        y = .158 * side
        bpy.ops.mesh.primitive_cylinder_add(vertices=64, radius=.073, depth=.040, location=(-.485, y, .070), rotation=(pi / 2, 0, 0))
        cutter = bpy.context.object
        link_object(cutter)
        boolean_difference(front_armor, cutter)

    # Long shallow panel breaks and rear heat vents, cut rather than attached.
    for side in (-1, 1):
        y = .162 * side
        for x, z, length, angle in ((-.325, .145, .220, -8), (.205, .120, .260, -10)):
            cutter = cutter_box("PanelGroove", (x, y, z), (length, .030, .010), (0, radians(angle), 0))
            boolean_difference(front_armor if x < 0 else rear_armor, cutter)
        for index in range(3):
            cutter = cutter_box("HeatVent", (.390 + index * .040, y, .055), (.020, .030, .054), (0, radians(-12), 0))
            boolean_difference(rear_armor, cutter)

    # Smaller machined aperture nested below the armor surface.
    for side in (-1, 1):
        y = .143 * side
        cylinder("HP_ApertureBezel", (-.485, y, .070), .069, .018, steel, (pi / 2, 0, 0), 64, .002)
        cylinder("HP_ApertureDark", (-.485, y + side * .008, .070), .056, .012, gunmetal, (pi / 2, 0, 0), 64, .0015)
        cylinder("HP_ApertureLens", (-.485, y + side * .016, .070), .041, .008, energy, (pi / 2, 0, 0), 64, .001)

    # Reference-accurate upper drum and articulated charging bridge.
    for side in (-1, 1):
        y = .165 * side
        cylinder("HP_DrumHousing", (-.175, y, .260), .073, .040, gunmetal, (pi / 2, 0, 0), 64, .003)
        cylinder("HP_DrumRing", (-.175, y + side * .018, .260), .055, .014, steel, (pi / 2, 0, 0), 64, .002)
        cylinder("HP_DrumHub", (-.175, y + side * .027, .260), .024, .010, gunmetal, (pi / 2, 0, 0), 48, .0015)
        cylinder("HP_LinkPivot", (.010, y, .235), .046, .034, steel, (pi / 2, 0, 0), 56, .0025)
        cylinder("HP_LinkPivotHub", (.010, y + side * .018, .235), .019, .010, gunmetal, (pi / 2, 0, 0), 40, .001)
    bridge = extruded_profile("HP_ChargingBridge", [
        (-.225, .285), (-.195, .335), (.125, .315), (.265, .225),
        (.218, .190), (.095, .265), (-.155, .270)
    ], .052, gunmetal, .005)

    # Recessed cooling slots cut through the top linkage housing.
    for index, x in enumerate((-.070, -.015, .040, .095)):
        cutter = cutter_box("TopCoolingSlot", (x, 0, .325), (.026, .150, .030), (0, radians(-7), 0))
        boolean_difference(top_spine, cutter)

    # Muzzle sleeve and front bore are compact, not a separate toy barrel.
    cylinder("HP_MuzzleSleeve", (-.665, 0, .025), .068, .090, gunmetal, (0, pi / 2, 0), 64, .003)
    cylinder("HP_MuzzleLip", (-.713, 0, .025), .057, .014, steel, (0, pi / 2, 0), 64, .0015)
    cylinder("HP_MuzzleBore", (-.722, 0, .025), .038, .009, energy, (0, pi / 2, 0), 64, .001)

    # Grip: curved profile, recessed rubber, and a protected trigger.
    grip = extruded_profile("HP_GripFrame", [
        (.255, -.095), (.400, -.105), (.438, -.335), (.380, -.430),
        (.305, -.405), (.278, -.315), (.255, -.175)
    ], .078, gunmetal, .009)
    grip_insert = extruded_profile("HP_GripInsert", [
        (.300, -.170), (.376, -.175), (.402, -.325), (.360, -.385),
        (.320, -.355), (.300, -.245)
    ], .084, rubber, .004)
    bpy.context.view_layer.objects.active = grip_insert
    for modifier in list(grip_insert.modifiers):
        bpy.ops.object.modifier_apply(modifier=modifier.name)
    for side in (-1, 1):
        for index, z in enumerate((-.225, -.270, -.315, -.355)):
            cutter = cutter_box("GripGroove", (.352, .086 * side, z), (.105, .026, .011), (0, radians(-7), 0))
            boolean_difference(grip_insert, cutter)
    grip_bevel = grip_insert.modifiers.new("GripEdgeFinish", "BEVEL")
    grip_bevel.width = .003
    grip_bevel.segments = 2
    grip_bevel.limit_method = "ANGLE"
    curve("HP_TriggerGuard_L", [(.225, -.088, -.105), (.220, -.088, -.180), (.285, -.088, -.205), (.332, -.088, -.125)], .007, steel)
    curve("HP_TriggerGuard_R", [(.225, .088, -.105), (.220, .088, -.180), (.285, .088, -.205), (.332, .088, -.125)], .007, steel)
    trigger = extruded_profile("HP_Trigger", [(.270, -.115), (.293, -.118), (.302, -.170), (.284, -.180)], .024, accent, .002)

    # Underside mechanism and restrained cabling.
    underside = loft("HP_UnderMechanism", [
        (-.420, -.120, .045, .090), (-.300, -.145, .060, .108),
        (.000, -.150, .065, .115), (.260, -.145, .050, .100), (.365, -.125, .030, .075)
    ], rubber, 10, 4.2, 0)
    curve("HP_Conduit_L", [(-.060, -.166, .175), (.020, -.170, .185), (.095, -.162, .160)], .0045, accent)
    curve("HP_Conduit_R", [(-.060, .166, .175), (.020, .170, .185), (.095, .162, .160)], .0045, accent)

    # Only a few functional fasteners; no decorative bolt field.
    for side in (-1, 1):
        y = .166 * side
        for index, (x, z) in enumerate(((-.315, .020), (.155, .020), (.495, .030))):
            cylinder(f"HP_Fastener_{side}_{index}", (x, y, z), .010, .010, steel, (pi / 2, 0, 0), 32, .001)
        cylinder("HP_RearControlDial", (.350, y, .055), .028, .012, gunmetal, (pi / 2, 0, 0), 48, .0015)
        cylinder("HP_RearControlHub", (.350, y + side * .008, .055), .012, .008, steel, (pi / 2, 0, 0), 32, .001)
        for index in range(3):
            vent = cutter_box("HP_RecessedVent", (.405 + index * .040, y - side * .010, .055), (.020, .010, .048), (0, radians(-12), 0))
            vent.data.materials.append(rubber)
            vent_bevel = vent.modifiers.new("VentEdge", "BEVEL")
            vent_bevel.width = .0012
            vent_bevel.segments = 2

    def side_label(name, body, location, size):
        bpy.ops.object.text_add(location=location, rotation=(pi / 2, 0, 0))
        text = bpy.context.object
        text.name = name
        text.data.body = body
        text.data.align_x = "CENTER"
        text.data.align_y = "CENTER"
        text.data.size = size
        text.data.extrude = .00045
        text.data.bevel_depth = .00015
        text.data.materials.append(gunmetal)
        bpy.ops.object.convert(target="MESH")
        link_object(text)
        return text

    side_label("HP_ModelMark", "SPINFUSOR // MK-V", (.475, -.169, -.020), .015)
    side_label("HP_SerialMark", "H-40", (.195, -.169, .120), .013)
    side_label("HP_Chevrons", "△▽△", (.425, -.169, .010), .020)

    # Selective chamfers preserve the large control planes and only soften
    # edges that would be broken by machining or wear.
    for obj, width in ((main, .006), (front_armor, .007), (rear_armor, .007), (top_spine, .005), (underside, .006)):
        chamfer = obj.modifiers.new("ProductionChamfer", "BEVEL")
        chamfer.width = width
        chamfer.segments = 3
        chamfer.limit_method = "ANGLE"
        chamfer.angle_limit = radians(18)
        chamfer.harden_normals = True
        normals = obj.modifiers.new("ProductionNormals", "WEIGHTED_NORMAL")
        normals.keep_sharp = True
        normals.weight = 40

    # Convert curves and apply local chamfers for the final high-poly state.
    for obj in list(high_col.all_objects):
        if obj.type == "CURVE":
            bpy.ops.object.select_all(action="DESELECT")
            obj.select_set(True)
            bpy.context.view_layer.objects.active = obj
            bpy.ops.object.convert(target="MESH")
    for obj in list(high_col.all_objects):
        if obj.type != "MESH":
            continue
        bpy.context.view_layer.objects.active = obj
        for modifier in list(obj.modifiers):
            bpy.ops.object.modifier_apply(modifier=modifier.name)

    # UV every authored piece before consolidating by material.
    for obj in high_col.all_objects:
        if obj.type != "MESH" or not obj.data.polygons:
            continue
        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.uv.smart_project(angle_limit=radians(58), island_margin=.018)
        bpy.ops.object.mode_set(mode="OBJECT")

    # Consolidate to six production renderers while retaining the full high-poly geometry.
    groups = {}
    for obj in high_col.all_objects:
        if obj.type == "MESH" and obj.data.materials:
            groups.setdefault(obj.data.materials[0].name, []).append(obj)
    for material_name, objects in groups.items():
        bpy.ops.object.select_all(action="DESELECT")
        for obj in objects:
            obj.select_set(True)
        bpy.context.view_layer.objects.active = objects[0]
        if len(objects) > 1:
            bpy.ops.object.join()
        objects[0].name = "HP_" + material_name.replace("M_SpinfusorHeavy_", "")

    # Create an export copy with restrained decimation; the high-poly remains in the blend.
    game_meshes = []
    for source in list(high_col.all_objects):
        if source.type != "MESH":
            continue
        low = source.copy()
        low.data = source.data.copy()
        low.name = source.name.replace("HP_", "GM_")
        low_col.objects.link(low)
        low.parent = root
        decimate = low.modifiers.new("ProductionReduction", "DECIMATE")
        decimate.decimate_type = "COLLAPSE"
        decimate.ratio = .62
        decimate.use_collapse_triangulate = True
        bpy.context.view_layer.objects.active = low
        bpy.ops.object.modifier_apply(modifier=decimate.name)
        game_meshes.append(low)
        source.hide_render = False

    for source in high_col.all_objects:
        source.hide_viewport = False
    for low in game_meshes:
        low.hide_render = True
        low.hide_viewport = True

    for name, location in (
        ("SOCKET_Muzzle", (-.728, 0, .025)),
        ("SOCKET_Grip", (.350, 0, -.285)),
        ("SOCKET_Drum", (-.175, 0, .260)),
        ("SOCKET_VFX_Eject", (-.175, -.185, .260)),
    ):
        empty = bpy.data.objects.new(name, None)
        empty.location = location
        empty.empty_display_type = "SPHERE"
        empty.empty_display_size = .016
        empty.parent = root
        low_col.objects.link(empty)

    # Cinematic inspection environment.
    floor_mat = pbr_material("ProductionFloor", (.07, .075, .08), .0, .78, "rubber")
    bpy.ops.mesh.primitive_plane_add(size=8, location=(0, 0, -.455))
    floor = bpy.context.object
    floor.data.materials.append(floor_mat)
    link_object(floor, presentation_col)

    def look_at(obj, target):
        obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()

    bpy.ops.object.camera_add(location=(.35, -3.50, .68))
    camera = bpy.context.object
    camera.name = "ProductionCamera"
    camera.data.lens = 78
    look_at(camera, (-.02, 0, -.065))
    link_object(camera, presentation_col)
    scene.camera = camera

    def area(name, location, energy, color, size):
        bpy.ops.object.light_add(type="AREA", location=location)
        light = bpy.context.object
        light.name = name
        light.data.energy = energy
        light.data.color = color
        light.data.shape = "DISK"
        light.data.size = size
        look_at(light, (0, 0, 0))
        link_object(light, presentation_col)

    area("Production_Key", (-1.2, -1.7, 1.6), 270, (.72, .82, 1.0), 1.3)
    area("Production_Fill", (1.5, -1.2, .55), 72, (1.0, .45, .24), 1.1)
    area("Production_Rim", (.2, 1.8, 1.2), 310, (.06, .26, 1.0), 1.0)
    world = bpy.data.worlds.get("ProductionWorld") or bpy.data.worlds.new("ProductionWorld")
    scene.world = world
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (.004, .006, .010, 1)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = .22

    # Export only the game mesh collection.
    bpy.ops.object.select_all(action="DESELECT")
    for obj in low_col.all_objects:
        obj.hide_viewport = False
        obj.hide_render = False
        obj.select_set(True)
    bpy.context.view_layer.objects.active = root
    bpy.context.view_layer.active_layer_collection = bpy.context.view_layer.layer_collection.children[low_col.name]
    bpy.ops.export_scene.fbx(
        filepath=FBX_PATH,
        use_selection=False,
        use_active_collection=True,
        object_types={"EMPTY", "MESH"},
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_ALL",
        use_mesh_modifiers=True,
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
        axis_forward="-Z",
        axis_up="Y",
        bake_anim=False,
    )
    for low in game_meshes:
        low.hide_viewport = True
        low.hide_render = True
    bpy.ops.object.select_all(action="DESELECT")
    root.select_set(True)
    bpy.context.view_layer.objects.active = root
    bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)

    high_meshes = [obj for obj in high_col.all_objects if obj.type == "MESH"]
    return {
        "blend": BLEND_PATH,
        "fbx": FBX_PATH,
        "preview": PREVIEW_PATH,
        "high_meshes": len(high_meshes),
        "high_vertices": sum(len(obj.data.vertices) for obj in high_meshes),
        "game_meshes": len(game_meshes),
        "game_vertices": sum(len(obj.data.vertices) for obj in game_meshes),
        "uv_game_meshes": sum(1 for obj in game_meshes if obj.data.uv_layers),
    }


result = build()
