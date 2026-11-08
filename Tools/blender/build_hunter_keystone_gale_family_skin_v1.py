#!/usr/bin/env -S blender --background --python
"""Skin the approved Light candidate with the official Medium/Heavy Gale language."""

import json
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneBackWaistV1.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneGaleFamilySkinV1.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-gale-family-skin-v1"
TEXTURES = REPO / "Assets/FaxLab3D/SciFiRobotCharactersPack/Textures"
TEAM_TEXTURES = REPO / "Assets/Resources/Textures/Character/TeamArmor"


def srgb_channel_to_linear(value):
    value /= 255.0
    if value <= 0.04045:
        return value / 12.92
    return ((value + 0.055) / 1.055) ** 2.4


def srgb(rgb):
    return tuple(srgb_channel_to_linear(value) for value in rgb) + (1.0,)


def image(path, non_color=False):
    datablock = bpy.data.images.load(str(path), check_existing=True)
    if non_color:
        datablock.colorspace_settings.name = "Non-Color"
    return datablock


def hunter_pbr_material(name, value=1.0, saturation=1.0, roughness_bias=0.0):
    material = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    material.use_nodes = True
    tree = material.node_tree
    tree.nodes.clear()

    output = tree.nodes.new("ShaderNodeOutputMaterial")
    bsdf = tree.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Coat Weight"].default_value = 0.12
    bsdf.inputs["Coat Roughness"].default_value = 0.06
    tree.links.new(bsdf.outputs["BSDF"], output.inputs["Surface"])

    base = tree.nodes.new("ShaderNodeTexImage")
    base.name = "Hunter Gale family paint"
    base.image = image(TEAM_TEXTURES / "T_Hunter_BaseColor_GalePaint.png")
    grade = tree.nodes.new("ShaderNodeHueSaturation")
    grade.inputs["Saturation"].default_value = saturation
    grade.inputs["Value"].default_value = value
    tree.links.new(base.outputs["Color"], grade.inputs["Color"])
    tree.links.new(grade.outputs["Color"], bsdf.inputs["Base Color"])

    rma = tree.nodes.new("ShaderNodeTexImage")
    rma.name = "Hunter rough metal AO"
    rma.image = image(TEXTURES / "T_Hunter_RoughMetAO.png", non_color=True)
    separate = tree.nodes.new("ShaderNodeSeparateColor")
    tree.links.new(rma.outputs["Color"], separate.inputs["Color"])
    if abs(roughness_bias) > 1e-6:
        roughness = tree.nodes.new("ShaderNodeMath")
        roughness.operation = "ADD"
        roughness.inputs[1].default_value = roughness_bias
        roughness.use_clamp = True
        tree.links.new(separate.outputs["Red"], roughness.inputs[0])
        tree.links.new(roughness.outputs[0], bsdf.inputs["Roughness"])
    else:
        tree.links.new(separate.outputs["Red"], bsdf.inputs["Roughness"])
    tree.links.new(separate.outputs["Green"], bsdf.inputs["Metallic"])

    normal = tree.nodes.new("ShaderNodeTexImage")
    normal.name = "Hunter normal"
    normal.image = image(TEXTURES / "T_Hunter_NormalGL.png", non_color=True)
    normal_map = tree.nodes.new("ShaderNodeNormalMap")
    normal_map.inputs["Strength"].default_value = 0.82
    tree.links.new(normal.outputs["Color"], normal_map.inputs["Color"])
    tree.links.new(normal_map.outputs["Normal"], bsdf.inputs["Normal"])

    emissive = tree.nodes.new("ShaderNodeTexImage")
    emissive.name = "Hunter emissive"
    emissive.image = image(TEXTURES / "T_Hunter_Emissive.png", non_color=True)
    tint = tree.nodes.new("ShaderNodeMixRGB")
    tint.blend_type = "MULTIPLY"
    tint.inputs[0].default_value = 1.0
    tint.inputs[2].default_value = srgb((88, 255, 221))
    tree.links.new(emissive.outputs["Color"], tint.inputs[1])
    tree.links.new(tint.outputs["Color"], bsdf.inputs["Emission Color"])
    bsdf.inputs["Emission Strength"].default_value = 0.65
    return material


def solid_family_material(name, color, metallic, roughness, coat=0.08):
    """Material for UV-less bridge shells; color stays deterministic and part-led."""
    material = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    material.use_nodes = True
    tree = material.node_tree
    tree.nodes.clear()
    output = tree.nodes.new("ShaderNodeOutputMaterial")
    bsdf = tree.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Base Color"].default_value = color
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Coat Weight"].default_value = coat
    bsdf.inputs["Coat Roughness"].default_value = 0.07
    tree.links.new(bsdf.outputs["BSDF"], output.inputs["Surface"])

    # UV-less plates receive only fine roughness variation. It does not create a
    # color pattern or override the authored part boundaries.
    texture = tree.nodes.new("ShaderNodeTexNoise")
    texture.inputs["Scale"].default_value = 82.0
    texture.inputs["Detail"].default_value = 2.0
    texture.inputs["Roughness"].default_value = 0.42
    ramp = tree.nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.elements[0].position = 0.25
    ramp.color_ramp.elements[0].color = (roughness - 0.055,) * 3 + (1.0,)
    ramp.color_ramp.elements[1].position = 0.78
    ramp.color_ramp.elements[1].color = (roughness + 0.055,) * 3 + (1.0,)
    tree.links.new(texture.outputs["Fac"], ramp.inputs["Fac"])
    tree.links.new(ramp.outputs["Color"], bsdf.inputs["Roughness"])
    return material


def assign_single(obj, material):
    obj.data.materials.clear()
    obj.data.materials.append(material)
    for polygon in obj.data.polygons:
        polygon.material_index = 0


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))

    body = bpy.data.objects["Hunter_LOD0_BackWaistV1"]
    plates = {
        obj.get("source_plate", ""): obj
        for obj in bpy.data.objects
        if obj.type == "MESH" and obj.name.endswith("_BackWaistV1")
        and obj.get("candidate_role") == "armor_plate"
    }
    if len(plates) != 9:
        raise RuntimeError(f"Expected 9 approved plates, found {len(plates)}")

    native = hunter_pbr_material("FAMILY_Hunter_Gale_NativePBR")
    graphite_texture = hunter_pbr_material(
        "FAMILY_Hunter_Gale_GraphitePBR", value=0.42, saturation=0.34, roughness_bias=0.10)
    flex_texture = hunter_pbr_material(
        "FAMILY_Hunter_Gale_FlexPBR", value=0.30, saturation=0.22, roughness_bias=0.16)

    primary = solid_family_material(
        "FAMILY_Gale_PrimaryArmor", srgb((124, 162, 141)), 0.28, 0.34, coat=0.14)
    secondary = solid_family_material(
        "FAMILY_Gale_SecondaryArmor", srgb((83, 104, 95)), 0.25, 0.39, coat=0.09)
    graphite = solid_family_material(
        "FAMILY_Gale_Graphite", srgb((35, 37, 40)), 0.22, 0.47, coat=0.04)

    # The segmented body keeps its exact face partition and native Hunter UVs.
    indices = [polygon.material_index for polygon in body.data.polygons]
    body.data.materials.clear()
    for material in (native, native, graphite_texture, native, flex_texture, native):
        body.data.materials.append(material)
    for polygon, index in zip(body.data.polygons, indices):
        polygon.material_index = index

    tactical_source = bpy.data.materials.get("Hybrid_Roamer_Gale_PBR.002")
    if tactical_source is None:
        raise RuntimeError("Native Tactical PBR material is missing")
    tactical = tactical_source.copy()
    tactical.name = "FAMILY_Tactical_Gale_NativePBR"

    role_map = {
        "STYLE_01_KEYSTONE_ChestKeystone": primary,
        "STYLE_01_KEYSTONE_AbdomenKey": secondary,
        "STYLE_01_KEYSTONE_BeltV2": graphite,
        "STYLE_01_KEYSTONE_PelvicBridgeV3": graphite,
        "STYLE_01_KEYSTONE_ShoulderClean_L": tactical,
        "STYLE_01_KEYSTONE_ShoulderClean_R": tactical,
        "STYLE_01_KEYSTONE_ForearmClean_L": tactical,
        "STYLE_01_KEYSTONE_ForearmClean_R": tactical,
        "STYLE_01_KEYSTONE_TorsoFoundation": tactical,
    }
    report = []
    for source_name, material in role_map.items():
        obj = plates[source_name]
        assign_single(obj, material)
        obj["family_material_role"] = material.name
        report.append({"object": obj.name, "source": source_name, "material": material.name})

    body["family_material_language"] = "Official Medium + Heavy Gale"
    body["native_uvs_preserved"] = True
    bpy.context.scene["hunter_revision"] = "LightKeystoneGaleFamilySkinV1"
    bpy.context.scene["material_language"] = "Official Medium + Heavy Gale"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))

    result = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "body_material_slots": [material.name for material in body.data.materials],
        "plate_assignments": report,
        "native_hunter_uvs_preserved": True,
        "native_tactical_uvs_preserved": True,
        "geometry_changed": False,
        "team": "Gale",
        "reference_language": ["OFFICIAL_Medium.blend", "OFFICIAL_Heavy.blend"],
    }
    (ARTIFACT_DIR / "material_manifest.json").write_text(json.dumps(result, indent=2, sort_keys=True))
    return result


if __name__ == "__main__":
    print("HUNTER_KEYSTONE_GALE_FAMILY_SKIN_V1", json.dumps(main(), sort_keys=True))
