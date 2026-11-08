#!/usr/bin/env -S blender --background --python
"""Render the current Kite, Roamer, and Breaker in one review setup."""

import bpy
import importlib
import math
import os
from mathutils import Matrix, Vector


REPO = "/Users/koshy/Tarsiege-URP"
LIGHT_BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter",
    "SK_Hunter_OriginalTarget_TrueHead.blend")
OUTPUT = os.path.join(REPO, "Artifacts", "team-identity",
                      "armor-current-comparison")
VENDOR = os.path.join(
    REPO, "Assets", "FaxLab3D", "SciFiRobotCharactersPack", "Textures")
TEAM = os.path.join(REPO, "Assets", "Resources", "Textures",
                    "Character", "TeamArmor")
MODELS = {
    "light_kite": None,
    "medium_roamer": os.path.join(
        REPO, "Assets", "FaxLab3D", "SciFiRobotCharactersPack", "Models",
        "SK_Tactical.fbx"),
    "heavy_breaker": os.path.join(
        REPO, "Assets", "FaxLab3D", "SciFiRobotCharactersPack", "Models",
        "SK_Exterminator.fbx"),
}
TARGET_HEIGHTS = {"medium_roamer": 1.83, "heavy_breaker": 2.15}


def socket(shader, *names):
    for name in names:
        found = shader.inputs.get(name)
        if found is not None:
            return found
    raise RuntimeError("Missing Principled socket " + "/".join(names))


def image_node(nodes, path, name, non_color=False):
    image = bpy.data.images.load(path, check_existing=True)
    if non_color:
        image.colorspace_settings.name = "Non-Color"
    node = nodes.new("ShaderNodeTexImage")
    node.image = image
    node.name = name
    return node


def robot_material(robot):
    name = "CurrentComparison_%s_Gale" % robot
    material = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    material.use_nodes = True
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    nodes.clear()
    output = nodes.new("ShaderNodeOutputMaterial")
    shader = nodes.new("ShaderNodeBsdfPrincipled")
    links.new(shader.outputs["BSDF"], output.inputs["Surface"])
    shader.inputs["Metallic"].default_value = .20
    shader.inputs["Roughness"].default_value = .48
    socket(shader, "Coat Weight", "Clearcoat").default_value = .14
    base = image_node(nodes, os.path.join(
        TEAM, "T_%s_BaseColor_GalePaint.png" % robot), "Gale authored paint")
    links.new(base.outputs["Color"], shader.inputs["Base Color"])
    packed = image_node(nodes, os.path.join(
        VENDOR, "T_%s_RoughMetAO.png" % robot), "Rough metal AO", True)
    channels = nodes.new("ShaderNodeSeparateColor")
    links.new(packed.outputs["Color"], channels.inputs["Color"])
    links.new(channels.outputs["Red"], shader.inputs["Roughness"])
    links.new(channels.outputs["Green"], shader.inputs["Metallic"])
    normal = image_node(nodes, os.path.join(
        VENDOR, "T_%s_NormalGL.png" % robot), "Normal", True)
    decode = nodes.new("ShaderNodeNormalMap")
    decode.inputs["Strength"].default_value = .78
    links.new(normal.outputs["Color"], decode.inputs["Color"])
    links.new(decode.outputs["Normal"], shader.inputs["Normal"])
    emissive = image_node(nodes, os.path.join(
        VENDOR, "T_%s_Emissive.png" % robot), "Emissive", True)
    tint = nodes.new("ShaderNodeMixRGB")
    tint.blend_type = "MULTIPLY"
    tint.inputs[0].default_value = 1.0
    tint.inputs[2].default_value = (.05, 1.0, .82, 1.0)
    links.new(emissive.outputs["Color"], tint.inputs[1])
    links.new(tint.outputs["Color"], socket(shader, "Emission Color", "Emission"))
    socket(shader, "Emission Strength").default_value = 3.0
    return material


def patch_fbx_lights():
    try:
        importer = importlib.import_module("io_scene_fbx.import_fbx")
        if hasattr(importer, "blen_read_light"):
            importer.blen_read_light = lambda *args, **kwargs: None
    except Exception:
        pass


def bounds(meshes):
    minimum = Vector((1e9, 1e9, 1e9))
    maximum = Vector((-1e9, -1e9, -1e9))
    for obj in meshes:
        for corner in obj.bound_box:
            point = obj.matrix_world @ Vector(corner)
            for index in range(3):
                minimum[index] = min(minimum[index], point[index])
                maximum[index] = max(maximum[index], point[index])
    return minimum, maximum


def import_model(name, path, robot):
    patch_fbx_lights()
    before = set(bpy.context.scene.objects)
    bpy.ops.import_scene.fbx(filepath=path)
    imported = [obj for obj in bpy.context.scene.objects if obj not in before]
    meshes = [obj for obj in imported if obj.type == "MESH"]
    lod0 = [obj for obj in meshes if "LOD0" in obj.name]
    if not lod0:
        lod0 = meshes
    for obj in meshes:
        obj.hide_render = obj not in lod0
    material = robot_material(robot)
    for obj in lod0:
        obj.data.materials.clear()
        obj.data.materials.append(material)
        for polygon in obj.data.polygons:
            polygon.material_index = 0
            polygon.use_smooth = True
    bpy.context.view_layer.update()
    minimum, maximum = bounds(lod0)
    height = maximum.z - minimum.z
    scale = TARGET_HEIGHTS[name] / height
    pivot = bpy.data.objects.new(name + "_pivot", None)
    bpy.context.scene.collection.objects.link(pivot)
    for obj in imported:
        if obj.parent is None:
            obj.parent = pivot
    pivot.scale = (scale, scale, scale)
    pivot.location = (-(minimum.x + maximum.x) * .5 * scale,
                      -(minimum.y + maximum.y) * .5 * scale,
                      -minimum.z * scale)
    bpy.context.view_layer.update()
    armature = next((obj for obj in imported if obj.type == "ARMATURE"), None)
    return {"name": name, "objects": imported, "meshes": lod0,
            "armature": armature, "pivot": pivot,
            "height": TARGET_HEIGHTS[name]}


def visible_light_model():
    meshes = [obj for obj in bpy.context.scene.objects
              if obj.type == "MESH" and not obj.hide_render]
    armature = bpy.data.objects.get("root")
    minimum, maximum = bounds(meshes)
    return {"name": "light_kite", "objects": meshes + [armature],
            "meshes": meshes, "armature": armature, "pivot": None,
            "height": maximum.z - minimum.z}


def pose_relaxed(model):
    armature = model["armature"]
    if armature is None:
        return
    for name, degrees in (("arm_stretch.l", 28.0),
                          ("arm_stretch.r", -28.0)):
        pose = armature.pose.bones.get(name)
        if pose is None:
            continue
        head = pose.head.copy()
        rotation = Matrix.Rotation(math.radians(degrees), 4, "Y")
        pose.matrix = (Matrix.Translation(head) @ rotation @
                       Matrix.Translation(-head) @ pose.matrix)


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat(
        "-Z", "Y").to_euler()


def setup_scene():
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 700
    scene.render.resolution_y = 900
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.look = "AgX - Medium High Contrast"
    world = bpy.data.worlds.new("CurrentArmorComparisonWorld")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (
        .006, .010, .016, 1.0)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = .22
    scene.world = world

    def area(name, energy, size, color, location):
        data = bpy.data.lights.new(name, "AREA")
        data.energy = energy
        data.shape = "DISK"
        data.size = size
        data.color = color
        obj = bpy.data.objects.new(name, data)
        scene.collection.objects.link(obj)
        obj.location = location
        look_at(obj, (0, 0, 1.05))

    area("TierKey", 300, 3.0, (1.0, .88, .75), (-2.5, -3.2, 3.7))
    area("TierFill", 125, 3.5, (.42, .68, 1.0), (2.7, -1.2, 2.5))
    area("TierRim", 360, 2.6, (.32, .80, 1.0), (.7, 2.7, 3.0))
    data = bpy.data.cameras.new("TierCamera")
    data.type = "ORTHO"
    camera = bpy.data.objects.new("TierCamera", data)
    scene.collection.objects.link(camera)
    scene.camera = camera
    bpy.ops.mesh.primitive_plane_add(size=12, location=(0, 0, -.015))
    ground = bpy.context.object
    ground.name = "TierGround"
    ground_mat = bpy.data.materials.new("TierGroundMaterial")
    ground_mat.use_nodes = True
    shader = ground_mat.node_tree.nodes["Principled BSDF"]
    shader.inputs["Base Color"].default_value = (.018, .027, .040, 1.0)
    shader.inputs["Roughness"].default_value = .72
    ground.data.materials.append(ground_mat)
    return scene, camera


def main():
    os.makedirs(OUTPUT, exist_ok=True)
    bpy.ops.wm.open_mainfile(filepath=LIGHT_BLEND)
    light = visible_light_model()
    medium = import_model("medium_roamer", MODELS["medium_roamer"], "Tactical")
    heavy = import_model("heavy_breaker", MODELS["heavy_breaker"], "Exterminator")
    models = [light, medium, heavy]
    for model in models:
        pose_relaxed(model)
    bpy.context.view_layer.update()
    scene, camera = setup_scene()
    views = {
        "front": 0.0,
        "threequarter": 38.0,
        "back": 180.0,
    }
    paths = []
    all_meshes = [mesh for model in models for mesh in model["meshes"]]
    for model in models:
        model_dir = os.path.join(OUTPUT, model["name"])
        os.makedirs(model_dir, exist_ok=True)
        for mesh in all_meshes:
            mesh.hide_render = mesh not in model["meshes"]
        camera.data.ortho_scale = model["height"] * 1.08
        target = Vector((0, 0, model["height"] * .51))
        for view, degrees in views.items():
            angle = math.radians(degrees)
            camera.location = (math.sin(angle) * 4.0,
                               -math.cos(angle) * 4.0,
                               target.z)
            look_at(camera, target)
            path = os.path.join(model_dir, view + ".png")
            scene.render.filepath = path
            bpy.ops.render.render(write_still=True)
            paths.append(path)
    return paths


if __name__ == "__main__":
    print("\n".join(main()))
