#!/usr/bin/env -S blender --background --python
"""Bake the approved Kite body AO, metallic-smoothness, and livery zone atlas.

The two faction FBXs must have identical geometry and UVs.  Baking aborts before
writing assets when the body atlas contains overlapping UV faces, because a
single role-aware packed map cannot represent overlapping material islands.

Run:
    /opt/homebrew/bin/blender --background --python \
        Tools/blender/bake_kite_body_masks.py
"""

from __future__ import annotations

import hashlib
import json
import struct
import sys
from pathlib import Path

import bpy


ROOT = Path("/Users/koshy/Tarsiege-URP")
GALE_FBX = ROOT / "Assets/Meshes/Character/Approved/Light/SK_Kite_Light_Gale_v1.fbx"
FORGE_FBX = ROOT / "Assets/Meshes/Character/Approved/Light/SK_Kite_Light_Forge_v1.fbx"
OUTPUT = ROOT / "Assets/Resources/Textures/Character/KiteLightApproved"
BODY_NAME = "LFM_V3_DonorHead_LOD0"
RESOLUTION = 2048

# Shared BRDF language from the armor review.  Values are metallic/smoothness.
ROLE_SURFACE = {
    "Armor": (0.06, 0.46),
    "Cloth": (0.00, 0.30),
    "ShoulderCloth": (0.00, 0.30),
    "Graphite": (0.12, 0.38),
    "LayerEdge": (0.30, 0.50),
    "Undersuit": (0.04, 0.32),
    "Webbing": (0.00, 0.28),
}

# Stable RGB IDs for the P3 livery recolor.  They are categorical, not display
# colours, and intentionally remain far apart after texture compression.
ZONE_COLOR = {
    "Armor": (1.0, 0.0, 0.0, 1.0),
    "Cloth": (0.0, 1.0, 0.0, 1.0),
    "ShoulderCloth": (0.0, 0.0, 1.0, 1.0),
    "Graphite": (1.0, 1.0, 0.0, 1.0),
    "LayerEdge": (1.0, 0.0, 1.0, 1.0),
    "Undersuit": (0.0, 1.0, 1.0, 1.0),
    "Webbing": (1.0, 0.5, 0.0, 1.0),
}


def fail(code: int, message: str, **details):
    payload = {"status": "blocked" if code == 1 else "error",
               "code": code, "message": message, **details}
    print("KITE_BODY_MASKS=" + json.dumps(payload, sort_keys=True))
    raise SystemExit(code)


def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def import_fbx(path: Path):
    if not path.is_file():
        fail(2, "missing source FBX", path=str(path))
    before = set(bpy.context.scene.objects)
    bpy.ops.import_scene.fbx(filepath=str(path))
    return [obj for obj in bpy.context.scene.objects if obj not in before]


def body_object(imported):
    body = next((obj for obj in imported
                 if obj.type == "MESH" and obj.name == BODY_NAME), None)
    if body is None:
        fail(2, "approved Kite body mesh missing", expected=BODY_NAME)
    return body


def object_digest(obj) -> str:
    """Hash topology, positions, material indices, and active UV coordinates."""
    uv = obj.data.uv_layers.active
    if uv is None:
        fail(2, "mesh has no active UV set", mesh=obj.name)
    digest = hashlib.sha256()
    digest.update(struct.pack("<III", len(obj.data.vertices),
                              len(obj.data.polygons), len(uv.data)))
    for vertex in obj.data.vertices:
        digest.update(struct.pack("<3f", *vertex.co))
    for polygon in obj.data.polygons:
        digest.update(struct.pack("<II", polygon.material_index,
                                  len(polygon.vertices)))
        for index in polygon.vertices:
            digest.update(struct.pack("<I", index))
    for loop in uv.data:
        digest.update(struct.pack("<2f", *loop.uv))
    return digest.hexdigest()


def fbx_signature(path: Path):
    reset_scene()
    imported = import_fbx(path)
    meshes = sorted((obj for obj in imported if obj.type == "MESH"),
                    key=lambda obj: obj.name)
    return {obj.name: object_digest(obj) for obj in meshes}


def assert_faction_match():
    gale = fbx_signature(GALE_FBX)
    forge = fbx_signature(FORGE_FBX)
    if gale != forge:
        gale_names = set(gale)
        forge_names = set(forge)
        changed = sorted(name for name in gale_names & forge_names
                         if gale[name] != forge[name])
        fail(2, "Gale and Forge FBX geometry/UVs differ",
             gale_only=sorted(gale_names - forge_names),
             forge_only=sorted(forge_names - gale_names),
             changed=changed)


def overlapping_uv_face_count(obj) -> int:
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="DESELECT")
    if not bpy.ops.uv.select_overlap.poll():
        bpy.ops.object.mode_set(mode="OBJECT")
        fail(2, "Blender UV overlap operator is unavailable")
    bpy.ops.uv.select_overlap()
    bpy.ops.object.mode_set(mode="OBJECT")
    selected = obj.data.attributes.get(".uv_select_face")
    return sum(int(item.value) for item in selected.data) if selected else 0


def role_for_material(material) -> str | None:
    if material is None:
        return None
    name = material.name.lower()
    if "undersuit" in name:
        return "Undersuit"
    if "shoulder_plate" in name:
        return "ShoulderCloth"
    if "layeredge" in name:
        return "LayerEdge"
    if "graphite" in name:
        return "Graphite"
    if "webbing" in name:
        return "Webbing"
    if "cloth" in name:
        return "Cloth"
    if "tactical_deep" in name:
        return "Armor"
    return None


def new_image(name: str, alpha: bool = False):
    image = bpy.data.images.new(name, width=RESOLUTION, height=RESOLUTION,
                                alpha=alpha, float_buffer=False)
    image.colorspace_settings.name = "Non-Color"
    image.generated_color = (0.0, 0.0, 0.0, 0.0 if alpha else 1.0)
    return image


def set_bake_target(obj, image):
    for material in obj.data.materials:
        if material is None:
            continue
        material.use_nodes = True
        nodes = material.node_tree.nodes
        for old in [node for node in nodes if node.name == "KITE_BAKE_TARGET"]:
            nodes.remove(old)
        target = nodes.new("ShaderNodeTexImage")
        target.name = "KITE_BAKE_TARGET"
        target.image = image
        target.select = True
        nodes.active = target


def configure_bake(obj):
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 32
    scene.render.bake.margin = 16
    scene.render.bake.use_clear = True
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj


def save_png(image, path: Path):
    path.parent.mkdir(parents=True, exist_ok=True)
    image.filepath_raw = str(path)
    image.file_format = "PNG"
    image.save()


def emission_material(name: str, color):
    material = bpy.data.materials.new(name)
    material.use_nodes = True
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    nodes.clear()
    output = nodes.new("ShaderNodeOutputMaterial")
    emission = nodes.new("ShaderNodeEmission")
    emission.inputs["Color"].default_value = color
    emission.inputs["Strength"].default_value = 1.0
    links.new(emission.outputs["Emission"], output.inputs["Surface"])
    return material


def curvature_material():
    material = bpy.data.materials.new("Kite_Curvature_Bake")
    material.use_nodes = True
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    nodes.clear()
    output = nodes.new("ShaderNodeOutputMaterial")
    geometry = nodes.new("ShaderNodeNewGeometry")
    ramp = nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.elements[0].position = 0.32
    ramp.color_ramp.elements[1].position = 0.68
    emission = nodes.new("ShaderNodeEmission")
    links.new(geometry.outputs["Pointiness"], ramp.inputs["Fac"])
    links.new(ramp.outputs["Color"], emission.inputs["Color"])
    links.new(emission.outputs["Emission"], output.inputs["Surface"])
    return material


def bake_ao(obj):
    image = new_image("T_Kite_Light_Body_AO")
    set_bake_target(obj, image)
    configure_bake(obj)
    bpy.ops.object.bake(type="AO", target="IMAGE_TEXTURES")
    save_png(image, OUTPUT / "T_Kite_Light_Body_AO.png")
    return image


def bake_role_image(obj):
    image = new_image("T_Kite_Light_Body_ZoneMask")
    originals = list(obj.data.materials)
    try:
        for index, material in enumerate(originals):
            role = role_for_material(material)
            if role is None:
                if any(poly.material_index == index for poly in obj.data.polygons):
                    fail(2, "unmapped non-empty body material slot",
                         slot=index, material=material.name if material else None)
                continue
            obj.data.materials[index] = emission_material(
                "Kite_Zone_" + role, ZONE_COLOR[role])
        set_bake_target(obj, image)
        configure_bake(obj)
        bpy.ops.object.bake(type="EMIT", target="IMAGE_TEXTURES")
    finally:
        for index, material in enumerate(originals):
            obj.data.materials[index] = material
    save_png(image, OUTPUT / "T_Kite_Light_Body_ZoneMask.png")
    return image


def bake_curvature(obj):
    image = new_image("Kite_Body_Curvature")
    originals = list(obj.data.materials)
    material = curvature_material()
    try:
        for index in range(len(obj.data.materials)):
            obj.data.materials[index] = material
        set_bake_target(obj, image)
        configure_bake(obj)
        bpy.ops.object.bake(type="EMIT", target="IMAGE_TEXTURES")
    finally:
        for index, original in enumerate(originals):
            obj.data.materials[index] = original
    return image


def nearest_role(rgb):
    return min(ZONE_COLOR, key=lambda role: sum(
        (rgb[index] - ZONE_COLOR[role][index]) ** 2 for index in range(3)))


def compose_metallic_smoothness(ao, curvature, zones):
    ao_pixels = list(ao.pixels)
    curvature_pixels = list(curvature.pixels)
    zone_pixels = list(zones.pixels)
    output = [0.0] * len(zone_pixels)
    # The map is shared, so use the midpoint of Gale/Forge wear and dirt. Runtime
    # colour remains faction-specific; this pass only establishes BRDF variation.
    wear = 0.26
    dirt = 0.17
    paint_roughness = 0.55
    for offset in range(0, len(output), 4):
        role = nearest_role(zone_pixels[offset:offset + 3])
        metallic, base_smoothness = ROLE_SURFACE[role]
        occlusion = ao_pixels[offset]
        pointiness = curvature_pixels[offset]
        edge = max(0.0, min(1.0, (pointiness - 0.50) * 2.0))
        cavity = 1.0 - max(0.0, min(1.0, occlusion))
        smoothness = (base_smoothness + edge * 0.12 * wear -
                      cavity * 0.20 * dirt - 0.02 * paint_roughness)
        smoothness = max(0.0, min(1.0, smoothness))
        output[offset:offset + 4] = [metallic, metallic, metallic, smoothness]
    image = new_image("T_Kite_Light_Body_MetallicSmoothness", alpha=True)
    image.pixels.foreach_set(output)
    image.update()
    save_png(image, OUTPUT / "T_Kite_Light_Body_MetallicSmoothness.png")


def main():
    assert_faction_match()
    reset_scene()
    imported = import_fbx(GALE_FBX)
    body = body_object(imported)
    overlap_faces = overlapping_uv_face_count(body)
    if overlap_faces:
        fail(1, "Kite body UV atlas contains overlapping faces; refusing mask bake",
             mesh=body.name, overlap_faces=overlap_faces,
             total_faces=len(body.data.polygons))
    ao = bake_ao(body)
    zones = bake_role_image(body)
    curvature = bake_curvature(body)
    compose_metallic_smoothness(ao, curvature, zones)
    print("KITE_BODY_MASKS=" + json.dumps({
        "status": "ok", "resolution": RESOLUTION,
        "outputs": [
            str(OUTPUT / "T_Kite_Light_Body_AO.png"),
            str(OUTPUT / "T_Kite_Light_Body_MetallicSmoothness.png"),
            str(OUTPUT / "T_Kite_Light_Body_ZoneMask.png"),
        ],
    }, sort_keys=True))


if __name__ == "__main__":
    try:
        main()
    except SystemExit:
        raise
    except Exception as exc:
        fail(2, "unexpected bake failure", exception=repr(exc))
