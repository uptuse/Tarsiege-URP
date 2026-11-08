#!/usr/bin/env -S blender --background --python
"""Render the exact Hunter production mesh with its authored PBR/team inputs.

This is an offline visual gate while Unity's MCP heartbeat is unavailable.  Unity
remains the final import, animation, and gameplay authority; these renders exist so
silhouette/material mistakes are rejected before touching the production prefab.
"""

import bpy
import math
import os
from mathutils import Vector


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter", "SK_Hunter_Human.blend")
OUTPUT = os.path.join(
    REPO, "Artifacts", "concepts", "light-hunter-rescue", "mesh-pbr-gate")
TEXTURES = os.path.join(
    REPO, "Assets", "FaxLab3D", "SciFiRobotCharactersPack", "Textures")
TEAM_TEXTURES = os.path.join(REPO, "Assets", "Textures", "Character")

TEAMS = {
    "gale": {
        "primary": (0.027, 0.239, 0.165, 1.0),
        "secondary": (0.400, 0.620, 0.470, 1.0),
        "marking": (0.530, 0.720, 0.360, 1.0),
        "emissive": (0.08, 0.90, 0.78, 1.0),
        "control": "T_Hunter_ArmorControl_Gale.png",
        "normal": "T_Hunter_NormalGL_GaleTattoo.png",
    },
    "forge": {
        "primary": (0.318, 0.137, 0.078, 1.0),
        "secondary": (0.770, 0.470, 0.240, 1.0),
        "marking": (0.950, 0.420, 0.120, 1.0),
        "emissive": (1.00, 0.50, 0.10, 1.0),
        "control": "T_Hunter_ArmorControl_Forge.png",
        "normal": "T_Hunter_NormalGL_ForgeTattoo.png",
    },
}

VIEWS = {
    "front": ((0.0, -3.35, 1.30), (0.0, 0.0, .91)),
    "threequarter": ((2.55, -2.65, 1.34), (0.0, 0.0, .93)),
    "side": ((3.42, 0.0, 1.30), (0.0, 0.0, .91)),
    "back": ((-2.35, 2.85, 1.34), (0.0, 0.0, .93)),
}


def image_texture(nodes, path, name, non_color=False):
    image = bpy.data.images.load(path, check_existing=True)
    if non_color:
        image.colorspace_settings.name = "Non-Color"
    node = nodes.new("ShaderNodeTexImage")
    node.name = name
    node.image = image
    node.interpolation = "Linear"
    return node


def principled_input(shader, *names):
    for name in names:
        socket = shader.inputs.get(name)
        if socket is not None:
            return socket
    raise RuntimeError("Missing Principled input: " + "/".join(names))


def body_material(team_name, values):
    material = bpy.data.materials.new("Hunter_%s_PBR" % team_name)
    material.use_nodes = True
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    nodes.clear()

    output = nodes.new("ShaderNodeOutputMaterial")
    shader = nodes.new("ShaderNodeBsdfPrincipled")
    shader.inputs["Metallic"].default_value = .16
    shader.inputs["Roughness"].default_value = .52
    principled_input(shader, "Coat Weight", "Clearcoat").default_value = .17
    principled_input(shader, "Coat Roughness", "Clearcoat Roughness").default_value = .28
    links.new(shader.outputs["BSDF"], output.inputs["Surface"])

    base = image_texture(nodes, os.path.join(
        TEXTURES, "T_Hunter_BaseColor_NeutralPaint.png"), "Neutral PBR albedo")
    control = image_texture(nodes, os.path.join(
        TEAM_TEXTURES, values["control"]), "Authored team control", True)
    control_channels = nodes.new("ShaderNodeSeparateColor")
    links.new(control.outputs["Color"], control_channels.inputs["Color"])

    primary_secondary = nodes.new("ShaderNodeMixRGB")
    primary_secondary.blend_type = "MIX"
    primary_secondary.inputs[1].default_value = values["primary"]
    primary_secondary.inputs[2].default_value = values["secondary"]
    links.new(control_channels.outputs["Red"], primary_secondary.inputs[0])

    markings = nodes.new("ShaderNodeMixRGB")
    markings.blend_type = "MIX"
    markings.inputs[2].default_value = values["marking"]
    links.new(primary_secondary.outputs["Color"], markings.inputs[1])
    links.new(control_channels.outputs["Green"], markings.inputs[0])

    color_detail = nodes.new("ShaderNodeMixRGB")
    color_detail.blend_type = "MULTIPLY"
    # Keep the authored palette dominant.  The neutral vendor albedo contributes
    # only surface variation; multiplying it at full strength bleaches/blackens the
    # team read depending on the source texel and is not how the Unity shader works.
    color_detail.inputs[0].default_value = .30
    links.new(markings.outputs["Color"], color_detail.inputs[1])
    links.new(base.outputs["Color"], color_detail.inputs[2])
    value_lift = nodes.new("ShaderNodeHueSaturation")
    value_lift.inputs["Value"].default_value = 1.10
    links.new(color_detail.outputs["Color"], value_lift.inputs["Color"])
    links.new(value_lift.outputs["Color"], shader.inputs["Base Color"])

    packed = image_texture(nodes, os.path.join(
        TEXTURES, "T_Hunter_RoughMetAO.png"), "Vendor rough-metal-AO", True)
    packed_channels = nodes.new("ShaderNodeSeparateColor")
    links.new(packed.outputs["Color"], packed_channels.inputs["Color"])
    links.new(packed_channels.outputs["Red"], shader.inputs["Roughness"])
    links.new(packed_channels.outputs["Green"], shader.inputs["Metallic"])

    normal = image_texture(nodes, os.path.join(
        TEAM_TEXTURES, values["normal"]), "Vendor normal plus authored etching", True)
    normal_decode = nodes.new("ShaderNodeNormalMap")
    normal_decode.inputs["Strength"].default_value = .78
    links.new(normal.outputs["Color"], normal_decode.inputs["Color"])
    links.new(normal_decode.outputs["Normal"], shader.inputs["Normal"])

    emissive = image_texture(nodes, os.path.join(
        TEXTURES, "T_Hunter_Emissive.png"), "Vendor emissive mask", True)
    emission_tint = nodes.new("ShaderNodeMixRGB")
    emission_tint.blend_type = "MULTIPLY"
    emission_tint.inputs[0].default_value = 1.0
    emission_tint.inputs[2].default_value = values["emissive"]
    links.new(emissive.outputs["Color"], emission_tint.inputs[1])
    links.new(emission_tint.outputs["Color"],
              principled_input(shader, "Emission Color", "Emission"))
    principled_input(shader, "Emission Strength").default_value = 3.8
    return material


def belt_material():
    material = bpy.data.materials.new("Hunter_Belt_PBR")
    material.use_nodes = True
    shader = material.node_tree.nodes.get("Principled BSDF")
    shader.inputs["Base Color"].default_value = (.026, .014, .008, 1.0)
    shader.inputs["Metallic"].default_value = .08
    shader.inputs["Roughness"].default_value = .68
    principled_input(shader, "Coat Weight", "Clearcoat").default_value = .10
    principled_input(shader, "Coat Roughness", "Clearcoat Roughness").default_value = .42
    return material


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


def setup_scene():
    bpy.ops.wm.open_mainfile(filepath=BLEND)
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 760
    scene.render.resolution_y = 900
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    scene.render.image_settings.color_mode = "RGBA"
    scene.view_settings.look = "AgX - Medium High Contrast"

    for obj in scene.objects:
        if obj.type == "MESH":
            obj.hide_render = not obj.name.endswith("LOD0")

    world = bpy.data.worlds.new("Hunter PBR gate world")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (
        .008, .012, .019, 1.0)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = .22
    scene.world = world

    bpy.ops.mesh.primitive_plane_add(size=14, location=(0, 0, -.012))
    ground = bpy.context.object
    ground.name = "StudioGround"
    ground_mat = bpy.data.materials.new("StudioGround")
    ground_mat.use_nodes = True
    ground_shader = ground_mat.node_tree.nodes["Principled BSDF"]
    ground_shader.inputs["Base Color"].default_value = (.025, .034, .046, 1.0)
    ground_shader.inputs["Roughness"].default_value = .70
    ground.data.materials.append(ground_mat)

    def area(name, energy, size, color, location, target):
        data = bpy.data.lights.new(name, "AREA")
        data.energy = energy
        data.shape = "DISK"
        data.size = size
        data.color = color
        obj = bpy.data.objects.new(name, data)
        bpy.context.collection.objects.link(obj)
        obj.location = location
        look_at(obj, target)

    area("Key", 300, 3.0, (1.0, .89, .76), (-2.4, -3.1, 3.7), (0, 0, .95))
    area("Fill", 125, 3.6, (.44, .67, 1.0), (2.7, -1.0, 2.4), (0, 0, 1.0))
    area("Rim", 360, 2.5, (.38, .80, 1.0), (0.8, 2.6, 3.1), (0, 0, 1.15))

    camera_data = bpy.data.cameras.new("HunterGateCamera")
    camera_data.lens = 62
    camera_data.sensor_width = 36
    camera = bpy.data.objects.new("HunterGateCamera", camera_data)
    bpy.context.collection.objects.link(camera)
    scene.camera = camera
    return scene, camera


def main():
    os.makedirs(OUTPUT, exist_ok=True)
    scene, camera = setup_scene()
    belt = belt_material()
    bodies = [obj for obj in scene.objects
              if obj.type == "MESH" and obj.name == "Hunter_LOD0"]
    belts = [obj for obj in scene.objects
             if obj.type == "MESH" and obj.name == "HunterBelt_LOD0"]
    if len(bodies) != 1 or len(belts) != 1:
        raise RuntimeError("Expected one Hunter and one belt LOD0")
    belts[0].data.materials.clear()
    belts[0].data.materials.append(belt)

    for team_name, values in TEAMS.items():
        material = body_material(team_name, values)
        bodies[0].data.materials.clear()
        bodies[0].data.materials.append(material)
        team_output = os.path.join(OUTPUT, team_name)
        os.makedirs(team_output, exist_ok=True)
        for view_name, (position, target) in VIEWS.items():
            camera.location = position
            look_at(camera, target)
            scene.render.filepath = os.path.join(team_output, view_name + ".png")
            bpy.ops.render.render(write_still=True)
            print("rendered", scene.render.filepath)


if __name__ == "__main__":
    main()
