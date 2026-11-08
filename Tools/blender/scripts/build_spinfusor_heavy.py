import bpy
import math
import os
from math import pi, radians
from mathutils import Vector


BLEND_PATH = "/Users/koshy/Tarsiege-URP/Tools/blender/generated/spinfusor_heavy/SpinfusorHeavy.blend"
FBX_PATH = "/Users/koshy/Tarsiege-URP/Assets/Art/Weapons/SpinfusorHeavy/SpinfusorHeavy.fbx"
PREVIEW_PATH = "/Users/koshy/Tarsiege-URP/Assets/Art/Weapons/SpinfusorHeavy/SpinfusorHeavy_PBR_Preview.png"
REFERENCE_PATH = "/tmp/codex-remote-attachments/01a02bd5-4e04-7ed1-9210-c22e7c0883a9/3DDE575D-D69B-4521-BE25-75738C132827/1-Pasted-Image-1.jpg"


def clear_scene():
    if bpy.context.object and bpy.context.object.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    for collection in list(bpy.data.collections):
        bpy.data.collections.remove(collection)
    for datablocks in (bpy.data.meshes, bpy.data.curves, bpy.data.cameras, bpy.data.lights, bpy.data.materials):
        for block in list(datablocks):
            if block.users == 0:
                datablocks.remove(block)


def build():
    os.makedirs(os.path.dirname(BLEND_PATH), exist_ok=True)
    os.makedirs(os.path.dirname(FBX_PATH), exist_ok=True)
    clear_scene()

    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.length_unit = "METERS"
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1200
    scene.render.resolution_y = 720
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.filepath = PREVIEW_PATH
    scene.view_settings.look = "AgX - Medium High Contrast"

    model_col = bpy.data.collections.new("SPINFUSOR_HEAVY_MODEL")
    scene.collection.children.link(model_col)
    presentation_col = bpy.data.collections.new("PRESENTATION")
    scene.collection.children.link(presentation_col)
    reference_col = bpy.data.collections.new("REFERENCE")
    scene.collection.children.link(reference_col)

    root = bpy.data.objects.new("SPINFUSOR_HEAVY_ROOT", None)
    root.empty_display_type = "PLAIN_AXES"
    root.empty_display_size = .055
    model_col.objects.link(root)

    def link_to(obj, collection):
        for current in list(obj.users_collection):
            current.objects.unlink(obj)
        collection.objects.link(obj)

    def make_material(name, color, metallic, roughness, emission=None, emission_strength=0.0, kind="metal"):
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
        macro = nodes.new("ShaderNodeTexNoise")
        macro.noise_dimensions = "3D"
        macro.inputs["Scale"].default_value = 4.2 if kind == "paint" else (58.0 if kind == "rubber" else 9.0)
        macro.inputs["Detail"].default_value = 3.0
        macro.inputs["Roughness"].default_value = .62
        links.new(coordinates.outputs["Generated"], macro.inputs["Vector"])

        if kind != "energy":
            ramp = nodes.new("ShaderNodeValToRGB")
            ramp.color_ramp.elements[0].position = .20
            ramp.color_ramp.elements[0].color = tuple(c * .78 for c in color) + (1.0,)
            ramp.color_ramp.elements[1].position = .80
            ramp.color_ramp.elements[1].color = tuple(min(1.0, c * 1.10 + .008) for c in color) + (1.0,)
            links.new(macro.outputs["Fac"], ramp.inputs["Fac"])
            links.new(ramp.outputs["Color"], bsdf.inputs["Base Color"])

            micro = nodes.new("ShaderNodeTexNoise")
            micro.noise_dimensions = "3D"
            micro.inputs["Scale"].default_value = 115.0 if kind in {"metal", "paint"} else 72.0
            micro.inputs["Detail"].default_value = 2.0
            links.new(coordinates.outputs["Generated"], micro.inputs["Vector"])
            bump = nodes.new("ShaderNodeBump")
            bump.inputs["Strength"].default_value = .055 if kind == "paint" else (.14 if kind == "rubber" else .035)
            bump.inputs["Distance"].default_value = .008
            links.new(micro.outputs["Fac"], bump.inputs["Height"])
            links.new(bump.outputs["Normal"], bsdf.inputs["Normal"])

            rough_ramp = nodes.new("ShaderNodeValToRGB")
            rough_ramp.color_ramp.elements[0].color = (max(0, roughness - .08),) * 3 + (1,)
            rough_ramp.color_ramp.elements[1].color = (min(1, roughness + .10),) * 3 + (1,)
            links.new(macro.outputs["Fac"], rough_ramp.inputs["Fac"])
            links.new(rough_ramp.outputs["Color"], bsdf.inputs["Roughness"])

        if emission:
            emission_input = "Emission Color" if "Emission Color" in bsdf.inputs else "Emission"
            bsdf.inputs[emission_input].default_value = (*emission, 1.0)
            bsdf.inputs["Emission Strength"].default_value = emission_strength
        return mat

    armor = make_material("M_Spinfusor_Armor_Ivory", (.29, .31, .30), .72, .47, kind="paint")
    steel = make_material("M_Spinfusor_Edge_Steel", (.11, .12, .13), .94, .27)
    gunmetal = make_material("M_Spinfusor_Gunmetal", (.038, .035, .032), .86, .48)
    rubber = make_material("M_Spinfusor_Rubber", (.018, .016, .015), .02, .78, kind="rubber")
    cyan = make_material("M_Spinfusor_Energy_Cyan", (.005, .10, .18), .08, .10, (0.0, .75, 1.0), 12.0, "energy")
    orange = make_material("M_Spinfusor_Warning_Orange", (.55, .055, .018), .38, .52, (.9, .015, 0.0), .6, "paint")

    def parent(obj):
        obj.parent = root
        return obj

    def bevel(obj, width=.006, segments=2):
        modifier = obj.modifiers.new("ControlledEdgeBevel", "BEVEL")
        modifier.width = width
        modifier.segments = segments
        modifier.limit_method = "ANGLE"
        modifier.angle_limit = radians(24)
        modifier.harden_normals = True
        return obj

    def profile(name, points_xz, half_width, mat, bevel_width=.006):
        vertices = []
        for x, z in points_xz:
            vertices.extend(((x, -half_width, z), (x, half_width, z)))
        count = len(points_xz)
        faces = [tuple(2 * i for i in range(count)), tuple(2 * i + 1 for i in reversed(range(count)))]
        for index in range(count):
            nxt = (index + 1) % count
            faces.append((2 * index, 2 * nxt, 2 * nxt + 1, 2 * index + 1))
        mesh = bpy.data.meshes.new(name + "_Mesh")
        mesh.from_pydata(vertices, [], faces)
        mesh.update()
        obj = bpy.data.objects.new(name, mesh)
        model_col.objects.link(obj)
        obj.data.materials.append(mat)
        bevel(obj, bevel_width, 3)
        return parent(obj)

    def box(name, location, dimensions, mat, rotation=(0, 0, 0), bevel_width=.004):
        bpy.ops.mesh.primitive_cube_add(location=location, rotation=rotation)
        obj = bpy.context.object
        obj.name = name
        obj.dimensions = dimensions
        bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
        link_to(obj, model_col)
        obj.data.materials.append(mat)
        bevel(obj, min(bevel_width, min(dimensions) * .2), 2)
        return parent(obj)

    def cylinder(name, location, radius, depth, mat, rotation=(0, 0, 0), vertices=32, bevel_width=.003):
        bpy.ops.mesh.primitive_cylinder_add(vertices=vertices, radius=radius, depth=depth, location=location, rotation=rotation)
        obj = bpy.context.object
        obj.name = name
        link_to(obj, model_col)
        obj.data.materials.append(mat)
        bevel(obj, bevel_width, 2)
        return parent(obj)

    def gear(name, location, radius, depth, teeth, mat, side=-1):
        verts = []
        rings = teeth * 2
        for y in (-depth / 2, depth / 2):
            for index in range(rings):
                angle = 2 * pi * index / rings
                r = radius if index % 2 == 0 else radius * .88
                verts.append((location[0] + math.cos(angle) * r, y + location[1], location[2] + math.sin(angle) * r))
        faces = []
        faces.append(tuple(range(rings - 1, -1, -1)))
        faces.append(tuple(range(rings, rings * 2)))
        for index in range(rings):
            nxt = (index + 1) % rings
            faces.append((index, nxt, rings + nxt, rings + index))
        mesh = bpy.data.meshes.new(name + "_Mesh")
        mesh.from_pydata(verts, [], faces)
        mesh.update()
        obj = bpy.data.objects.new(name, mesh)
        model_col.objects.link(obj)
        obj.data.materials.append(mat)
        bevel(obj, .0025, 2)
        return parent(obj)

    def curve(name, points, radius, mat):
        data = bpy.data.curves.new(name + "_Curve", "CURVE")
        data.dimensions = "3D"
        data.resolution_u = 2
        data.bevel_depth = radius
        data.bevel_resolution = 3
        spline = data.splines.new("POLY")
        spline.points.add(len(points) - 1)
        for point, coordinates in zip(spline.points, points):
            point.co = (*coordinates, 1)
        obj = bpy.data.objects.new(name, data)
        model_col.objects.link(obj)
        obj.data.materials.append(mat)
        return parent(obj)

    # Continuous primary and secondary forms traced from the Heavy reference.
    profile("Heavy_MainChassis", [
        (-.61, .015), (-.53, .155), (-.32, .245), (-.08, .235),
        (.16, .205), (.55, .105), (.675, .015), (.605, -.075),
        (.26, -.145), (-.40, -.125), (-.585, -.070)
    ], .108, gunmetal, .009)
    profile("Heavy_Underframe", [
        (-.52, -.060), (-.27, -.095), (.34, -.125), (.39, -.175),
        (-.43, -.195), (-.60, -.125)
    ], .096, rubber, .006)
    profile("Heavy_FrontArmorShell", [
        (-.565, .020), (-.505, .155), (-.325, .247), (-.115, .185),
        (-.155, .000), (-.390, -.085)
    ], .119, armor, .0065)
    profile("Heavy_RearArmorShell", [
        (-.040, .175), (.135, .215), (.520, .120), (.665, .025),
        (.580, -.045), (.190, -.075), (.015, .015)
    ], .120, armor, .0065)
    profile("Heavy_UpperRearArmor", [
        (.015, .190), (.110, .270), (.315, .260), (.550, .135),
        (.455, .105), (.125, .165)
    ], .122, armor, .006)

    # Large integrated muzzle from the reference's left circular emitter.
    cylinder("Heavy_MuzzleHousing", (-.565, 0, .035), .115, .155, gunmetal, (0, pi / 2, 0), 40, .004)
    cylinder("Heavy_MuzzleArmorCollar", (-.635, 0, .035), .099, .050, armor, (0, pi / 2, 0), 40, .003)
    cylinder("Heavy_MuzzleSteelRing", (-.664, 0, .035), .074, .018, steel, (0, pi / 2, 0), 40, .002)
    cylinder("Heavy_MuzzleEnergy", (-.675, 0, .035), .050, .012, cyan, (0, pi / 2, 0), 40, .0015)

    # Compact exposed drum and the characteristic upper linkage.
    for side in (-1, 1):
        y = .132 * side
        gear("Heavy_Drum_Outer_" + ("L" if side < 0 else "R"), (-.165, y, .270), .078, .030, 14, gunmetal)
        cylinder("Heavy_Drum_Hub_" + ("L" if side < 0 else "R"), (-.165, y + side * .018, .270), .047, .018, steel, (pi / 2, 0, 0), 28, .002)
        cylinder("Heavy_Drum_Pin_" + ("L" if side < 0 else "R"), (-.165, y + side * .030, .270), .020, .012, gunmetal, (pi / 2, 0, 0), 24, .0015)
        gear("Heavy_LinkPivot_" + ("L" if side < 0 else "R"), (.005, y, .245), .055, .026, 12, steel)
        cylinder("Heavy_LinkPivotHub_" + ("L" if side < 0 else "R"), (.005, y + side * .016, .245), .028, .015, gunmetal, (pi / 2, 0, 0), 24, .0015)

    profile("Heavy_ChargingLink", [
        (-.210, .300), (-.180, .355), (.135, .330), (.275, .225),
        (.225, .195), (.105, .275), (-.135, .285)
    ], .055, gunmetal, .005)
    box("Heavy_LinkWearStrip", (.025, -.058, .310), (.280, .010, .021), steel, (0, radians(-4), 0), .002)

    # Blue side aperture visible in the supplied Heavy profile.
    for side in (-1, 1):
        suffix = "L" if side < 0 else "R"
        y = .132 * side
        cylinder(f"Heavy_SideApertureRing_{suffix}", (-.505, y, .045), .064, .018, steel, (pi / 2, 0, 0), 36, .002)
        cylinder(f"Heavy_SideApertureEnergy_{suffix}", (-.505, y + side * .013, .045), .043, .010, cyan, (pi / 2, 0, 0), 36, .0015)
        cylinder(f"Heavy_SideApertureHub_{suffix}", (-.505, y + side * .020, .045), .015, .008, gunmetal, (pi / 2, 0, 0), 24, .001)

    # Grip and trigger are one authored assembly rather than floating primitives.
    profile("Heavy_GripFrame", [
        (.270, -.070), (.420, -.095), (.465, -.350), (.370, -.440),
        (.295, -.370), (.270, -.175)
    ], .072, gunmetal, .007)
    profile("Heavy_GripRubber", [
        (.305, -.155), (.402, -.170), (.425, -.335), (.370, -.397),
        (.325, -.355)
    ], .078, rubber, .004)
    for index in range(4):
        box(f"Heavy_GripGroove_{index:02d}", (.370, -.081, -.210 - index * .045), (.100, .010, .010), gunmetal, (0, radians(-8), 0), .001)
    curve("Heavy_TriggerGuard_L", [(.235, -.082, -.080), (.220, -.082, -.165), (.300, -.082, -.205), (.340, -.082, -.120)], .008, steel)
    curve("Heavy_TriggerGuard_R", [(.235, .082, -.080), (.220, .082, -.165), (.300, .082, -.205), (.340, .082, -.120)], .008, steel)
    profile("Heavy_Trigger", [(.278, -.095), (.302, -.100), (.315, -.165), (.292, -.175)], .026, orange, .002)

    # Functional underside latch and rear cap.
    profile("Heavy_UndersideLatch", [(-.050, -.140), (.075, -.145), (.035, -.245), (-.020, -.260)], .050, steel, .004)
    box("Heavy_RearButtCap", (.610, 0, .015), (.110, .205, .110), gunmetal, (0, radians(-9), 0), .009)

    # Recessed vents and restrained mechanical details.
    for side in (-1, 1):
        suffix = "L" if side < 0 else "R"
        y = .126 * side
        for index in range(3):
            box(f"Heavy_RearVent_{suffix}_{index:02d}", (.390 + index * .040, y + side * .003, .045 + index * .004), (.021, .008, .042), rubber, (0, radians(-12), 0), .0015)
        curve(f"Heavy_RedConduit_{suffix}", [(-.020, y, .160), (.050, y, .175), (.105, y, .160)], .006, orange)
        for index, (x, z) in enumerate(((-.425, .115), (-.290, -.015), (.090, .105), (.245, .015), (.515, .055))):
            cylinder(f"Heavy_Fastener_{suffix}_{index:02d}", (x, y + side * .006, z), .012, .010, steel, (pi / 2, 0, 0), 20, .001)

    # Engraved panel seams sit flush to the armor and follow its flow.
    curve("Heavy_FrontPanelSeam", [(-.470, -.125, .120), (-.350, -.125, .175), (-.215, -.125, .135)], .0022, gunmetal)
    curve("Heavy_RearPanelSeam", [(.145, -.126, .155), (.290, -.126, .125), (.500, -.126, .070)], .0022, gunmetal)

    bpy.ops.object.text_add(location=(.455, -.129, .005), rotation=(pi / 2, 0, 0))
    label = bpy.context.object
    label.name = "Heavy_SpinfusorMark"
    label.data.body = "SPINFUSOR"
    label.data.align_x = "CENTER"
    label.data.align_y = "CENTER"
    label.data.size = .018
    label.data.extrude = .0008
    label.data.materials.append(gunmetal)
    bpy.ops.object.convert(target="MESH")
    link_to(label, model_col)
    parent(label)

    bpy.ops.object.text_add(location=(.330, -.130, .035), rotation=(pi / 2, 0, 0))
    chevrons = bpy.context.object
    chevrons.name = "Heavy_ChevronMark"
    chevrons.data.body = "△▽△"
    chevrons.data.align_x = "CENTER"
    chevrons.data.align_y = "CENTER"
    chevrons.data.size = .026
    chevrons.data.extrude = .0007
    chevrons.data.materials.append(gunmetal)
    bpy.ops.object.convert(target="MESH")
    link_to(chevrons, model_col)
    parent(chevrons)

    for name, location in (
        ("SOCKET_Muzzle", (-.688, 0, .035)),
        ("SOCKET_Grip", (.370, 0, -.285)),
        ("SOCKET_Drum", (-.165, 0, .270)),
        ("SOCKET_VFX_Eject", (-.165, -.155, .270)),
    ):
        empty = bpy.data.objects.new(name, None)
        empty.location = location
        empty.empty_display_type = "SPHERE"
        empty.empty_display_size = .018
        empty.parent = root
        model_col.objects.link(empty)

    # Keep the supplied composite available inside Blender for side-by-side inspection.
    if os.path.exists(REFERENCE_PATH):
        image = bpy.data.images.load(REFERENCE_PATH, check_existing=True)
        reference = bpy.data.objects.new("REFERENCE_HeavySpinfusor", None)
        reference.empty_display_type = "IMAGE"
        reference.data = image
        reference.color[3] = .35
        reference.empty_display_size = 1.4
        reference.location = (0, .55, .02)
        reference.rotation_euler = (pi / 2, 0, 0)
        reference.hide_render = True
        reference_col.objects.link(reference)

    # Convert curves, apply authored bevels, then consolidate by material.
    for obj in list(model_col.all_objects):
        if obj.type == "CURVE":
            bpy.ops.object.select_all(action="DESELECT")
            obj.select_set(True)
            bpy.context.view_layer.objects.active = obj
            bpy.ops.object.convert(target="MESH")

    for obj in list(model_col.all_objects):
        if obj.type != "MESH":
            continue
        bpy.context.view_layer.objects.active = obj
        for modifier in list(obj.modifiers):
            bpy.ops.object.modifier_apply(modifier=modifier.name)

    material_meshes = {}
    for obj in model_col.all_objects:
        if obj.type == "MESH" and obj.data.materials:
            material_meshes.setdefault(obj.data.materials[0].name, []).append(obj)
    for material_name, objects in material_meshes.items():
        bpy.ops.object.select_all(action="DESELECT")
        for obj in objects:
            obj.select_set(True)
        bpy.context.view_layer.objects.active = objects[0]
        if len(objects) > 1:
            bpy.ops.object.join()
        objects[0].name = material_name.replace("M_Spinfusor_", "Heavy_")
        objects[0].parent = root

    # UV0 for Unity PBR textures.
    for obj in model_col.all_objects:
        if obj.type != "MESH" or not obj.data.polygons:
            continue
        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.uv.smart_project(angle_limit=radians(62), island_margin=.025)
        bpy.ops.object.mode_set(mode="OBJECT")

    # Studio render.
    floor_mat = make_material("StudioFloor", (.018, .020, .024), .05, .70, kind="rubber")
    bpy.ops.mesh.primitive_plane_add(size=8, location=(0, 0, -.455))
    floor = bpy.context.object
    floor.data.materials.append(floor_mat)
    link_to(floor, presentation_col)

    def look_at(obj, target):
        obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()

    bpy.ops.object.camera_add(location=(1.55, -3.10, .82))
    camera = bpy.context.object
    camera.name = "HeavyPreviewCamera"
    camera.data.lens = 72
    look_at(camera, (0, 0, -.070))
    link_to(camera, presentation_col)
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
        link_to(light, presentation_col)

    area("Heavy_Key", (-1.2, -1.4, 1.8), 420, (.68, .80, 1.0), 1.5)
    area("Heavy_Fill", (1.5, -1.0, .7), 240, (1.0, .48, .24), 1.2)
    area("Heavy_Rim", (.1, 1.8, 1.1), 500, (.05, .32, 1.0), 1.0)
    world = bpy.data.worlds.get("HeavyStudioWorld") or bpy.data.worlds.new("HeavyStudioWorld")
    scene.world = world
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (.006, .008, .014, 1)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = .28

    # Export only the consolidated game asset.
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
    )
    bpy.ops.object.select_all(action="DESELECT")
    root.select_set(True)
    bpy.context.view_layer.objects.active = root
    bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)

    meshes = [obj for obj in model_col.all_objects if obj.type == "MESH"]
    return {
        "blend": BLEND_PATH,
        "fbx": FBX_PATH,
        "preview": PREVIEW_PATH,
        "mesh_objects": len(meshes),
        "vertices": sum(len(obj.data.vertices) for obj in meshes),
        "uv_meshes": sum(1 for obj in meshes if obj.data.uv_layers),
        "materials": sorted({slot.material.name for obj in meshes for slot in obj.material_slots if slot.material}),
    }


result = build()
