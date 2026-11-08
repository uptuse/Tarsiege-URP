"""Apply the approved ImageGen Hunter language to the current parity branch.

The red character supplied later is a helmet-shape reference only.  This script
keeps that helmet construction, recolors it into the original Gale language,
and restores the authored Hunter PBR inputs across the approved body geometry.
No mesh vertices, weights, pelvis pieces, or helmet silhouettes are changed.
"""

import bpy
import os
import shutil


REPO = "/Users/koshy/Tarsiege-URP"
SOURCE_BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter",
    "SK_Hunter_FullBodyParityReview_LeftHelmet.blend")
PRESERVED_BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter",
    "SK_Hunter_FullBodyParityReview_LeftHelmet_preserved.blend")
OUTPUT_BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter",
    "SK_Hunter_OriginalTargetReview.blend")
VENDOR = os.path.join(
    REPO, "Assets", "FaxLab3D", "SciFiRobotCharactersPack", "Textures")
TEAM = os.path.join(REPO, "Assets", "Textures", "Character")
PANEL = os.path.join(
    REPO, "Assets", "Resources", "Textures", "Character", "TeamArmor")


def socket(shader, *names):
    for name in names:
        found = shader.inputs.get(name)
        if found is not None:
            return found
    raise RuntimeError("Missing Principled input: " + "/".join(names))


def image_node(nodes, path, name, non_color=False):
    image = bpy.data.images.load(path, check_existing=True)
    if non_color:
        image.colorspace_settings.name = "Non-Color"
    node = nodes.new("ShaderNodeTexImage")
    node.name = name
    node.image = image
    node.interpolation = "Linear"
    return node


def hunter_gale_material():
    name = "OriginalTarget_Hunter_Gale_PBR"
    material = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    material.use_nodes = True
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    nodes.clear()
    output = nodes.new("ShaderNodeOutputMaterial")
    shader = nodes.new("ShaderNodeBsdfPrincipled")
    shader.inputs["Metallic"].default_value = .16
    shader.inputs["Roughness"].default_value = .52
    socket(shader, "Coat Weight", "Clearcoat").default_value = .17
    socket(shader, "Coat Roughness", "Clearcoat Roughness").default_value = .28
    links.new(shader.outputs["BSDF"], output.inputs["Surface"])

    base = image_node(nodes, os.path.join(
        VENDOR, "T_Hunter_BaseColor_NeutralPaint.png"), "Neutral detail")
    control = image_node(nodes, os.path.join(
        TEAM, "T_Hunter_ArmorControl_Gale.png"), "Authored color placement", True)
    channels = nodes.new("ShaderNodeSeparateColor")
    links.new(control.outputs["Color"], channels.inputs["Color"])

    primary_secondary = nodes.new("ShaderNodeMixRGB")
    primary_secondary.blend_type = "MIX"
    primary_secondary.inputs[1].default_value = (.027, .239, .165, 1.0)
    primary_secondary.inputs[2].default_value = (.400, .620, .470, 1.0)
    links.new(channels.outputs["Red"], primary_secondary.inputs[0])
    marking = nodes.new("ShaderNodeMixRGB")
    marking.blend_type = "MIX"
    marking.inputs[2].default_value = (.530, .720, .360, 1.0)
    links.new(primary_secondary.outputs["Color"], marking.inputs[1])
    links.new(channels.outputs["Green"], marking.inputs[0])
    detail = nodes.new("ShaderNodeMixRGB")
    detail.blend_type = "MULTIPLY"
    detail.inputs[0].default_value = .30
    links.new(marking.outputs["Color"], detail.inputs[1])
    links.new(base.outputs["Color"], detail.inputs[2])
    value = nodes.new("ShaderNodeHueSaturation")
    value.inputs["Value"].default_value = 1.10
    links.new(detail.outputs["Color"], value.inputs["Color"])
    # Production already carries the intentionally hand-painted Gale result.
    # Use that final map as the review authority instead of reconstructing its
    # palette from the control texture; the latter is useful in the runtime
    # shader but washes the authored dark flex/armor hierarchy out in Blender.
    authored = image_node(nodes, os.path.join(
        PANEL, "T_Hunter_BaseColor_GalePaint_AuthoredV2.png"),
        "Approved Gale paint")
    links.new(authored.outputs["Color"], shader.inputs["Base Color"])

    packed = image_node(nodes, os.path.join(
        VENDOR, "T_Hunter_RoughMetAO.png"), "Roughness metallic AO", True)
    packed_channels = nodes.new("ShaderNodeSeparateColor")
    links.new(packed.outputs["Color"], packed_channels.inputs["Color"])
    links.new(packed_channels.outputs["Red"], shader.inputs["Roughness"])
    links.new(packed_channels.outputs["Green"], shader.inputs["Metallic"])
    normal = image_node(nodes, os.path.join(
        TEAM, "T_Hunter_NormalGL_GaleTattoo.png"), "Authored Gale etching", True)
    normal_map = nodes.new("ShaderNodeNormalMap")
    normal_map.inputs["Strength"].default_value = .78
    links.new(normal.outputs["Color"], normal_map.inputs["Color"])
    links.new(normal_map.outputs["Normal"], shader.inputs["Normal"])
    emissive = image_node(nodes, os.path.join(
        VENDOR, "T_Hunter_Emissive.png"), "Power mask", True)
    emission_tint = nodes.new("ShaderNodeMixRGB")
    emission_tint.blend_type = "MULTIPLY"
    emission_tint.inputs[0].default_value = 1.0
    emission_tint.inputs[2].default_value = (.08, .90, .78, 1.0)
    links.new(emissive.outputs["Color"], emission_tint.inputs[1])
    links.new(emission_tint.outputs["Color"],
              socket(shader, "Emission Color", "Emission"))
    socket(shader, "Emission Strength").default_value = 3.2
    return material


def panel_material():
    name = "OriginalTarget_Hunter_Panels_Gale_PBR"
    material = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    material.use_nodes = True
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    nodes.clear()
    output = nodes.new("ShaderNodeOutputMaterial")
    shader = nodes.new("ShaderNodeBsdfPrincipled")
    links.new(shader.outputs["BSDF"], output.inputs["Surface"])
    shader.inputs["Metallic"].default_value = .28
    shader.inputs["Roughness"].default_value = .40
    socket(shader, "Coat Weight", "Clearcoat").default_value = .14
    base = image_node(nodes, os.path.join(
        PANEL, "T_Hunter_Panels_Gale_BaseColor.png"), "Authored panel color")
    links.new(base.outputs["Color"], shader.inputs["Base Color"])
    normal = image_node(nodes, os.path.join(
        PANEL, "T_Hunter_Panels_Gale_NormalGL.png"), "Panel normal", True)
    normal_map = nodes.new("ShaderNodeNormalMap")
    normal_map.inputs["Strength"].default_value = .75
    links.new(normal.outputs["Color"], normal_map.inputs["Color"])
    links.new(normal_map.outputs["Normal"], shader.inputs["Normal"])
    return material


def flat_material(name, color, metallic, roughness, emission=None):
    material = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    material.use_nodes = True
    material.diffuse_color = (*color, 1.0)
    material.metallic = metallic
    material.roughness = roughness
    shader = material.node_tree.nodes.get("Principled BSDF")
    shader.inputs["Base Color"].default_value = (*color, 1.0)
    shader.inputs["Metallic"].default_value = metallic
    shader.inputs["Roughness"].default_value = roughness
    if emission:
        socket(shader, "Emission Color", "Emission").default_value = (*emission, 1.0)
        socket(shader, "Emission Strength").default_value = 3.5
    return material


def set_single_material(obj, material):
    obj.data.materials.clear()
    obj.data.materials.append(material)
    for polygon in obj.data.polygons:
        polygon.material_index = 0


def main():
    if os.path.abspath(bpy.data.filepath) != os.path.abspath(SOURCE_BLEND):
        bpy.ops.wm.open_mainfile(filepath=SOURCE_BLEND)
    if not os.path.exists(PRESERVED_BLEND):
        shutil.copy2(SOURCE_BLEND, PRESERVED_BLEND)

    body_pbr = hunter_gale_material()
    panels = panel_material()
    green = flat_material("OriginalTarget_GaleArmor", (.040, .275, .205), .45, .34)
    green_dark = flat_material("OriginalTarget_GaleDark", (.018, .105, .090), .38, .41)
    flex = flat_material("OriginalTarget_Flex", (.014, .025, .035), .18, .57)
    steel = flat_material("OriginalTarget_Steel", (.31, .38, .38), .72, .27)
    cyan = flat_material("OriginalTarget_Cyan", (.025, .60, .55), .16, .14,
                         emission=(.05, 1.0, .86))
    belt = flat_material("OriginalTarget_Belt", (.085, .055, .035), .12, .62)

    body = bpy.data.objects.get("HunterLeft_Body")
    if body is None:
        raise RuntimeError("HunterLeft_Body is missing")
    body.data.materials.clear()
    body.data.materials.append(body_pbr)
    body.data.materials.append(body_pbr)

    for obj in bpy.data.objects:
        if obj.name.startswith("HunterParity_Plate_") and not obj.hide_render:
            set_single_material(obj, panels)

    mapping = {
        "HunterPelvisParity_FittedYoke": green,
        "HunterPelvisParity_FrontInsetFrame": steel,
        "HunterPelvisParity_FrontInsetCore": green_dark,
        "HunterPelvisParity_BackInsetFrame": steel,
        "HunterPelvisParity_BackInsetCore": green_dark,
        "HunterPelvisParity_Belt": belt,
        "HunterPelvisParity_Buckle": steel,
        "HunterPelvisParity_BuckleInset": flex,
    }
    for name, material in mapping.items():
        obj = bpy.data.objects.get(name)
        if obj is not None:
            set_single_material(obj, material)

    # Preserve the copied helmet geometry while returning it to the original
    # ImageGen team's language.  Red-reference colors do not propagate to body.
    for obj in bpy.data.objects:
        if not obj.name.startswith("HunterLeft_Helmet_"):
            continue
        part = obj.name[len("HunterLeft_Helmet_"):]
        if part.startswith("Lens_"):
            material = cyan
        elif part in {"Cheek_L", "Cheek_R", "NoseBridge", "CrownSpine",
                      "CrownRail_L", "CrownRail_R"}:
            material = steel
        elif part.startswith("Vent_") or part == "Respirator":
            material = flex
        elif part in {"EyeFrame_L", "EyeFrame_R", "Helmet_Shell"}:
            material = green_dark
        else:
            material = green
        set_single_material(obj, material)

    bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)
    return {"blend": OUTPUT_BLEND, "body": body.name}


if __name__ == "__main__":
    print(main())
