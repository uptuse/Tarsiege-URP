"""Flatten the approved Weathered Basalt Citadel into portable 4K PBR maps."""

from __future__ import annotations

import json
from pathlib import Path

import bpy
from mathutils import Vector


ROOT = Path("/Users/koshy/Tarsiege-URP")
BASE = ROOT / "Tools/blender/generated/obsidian-citadel/clean_retopo"
OUT = BASE / "final_weathered_basalt"
TEX = OUT / "Textures"
PREVIEWS = OUT / "Previews"
FBX_DIR = OUT / "Meshes"
SOURCE_NAME = "TexturedHero_WeatheredBasalt"
RESOLUTION = 4096


def ensure_dirs():
    for path in (OUT, TEX, PREVIEWS, FBX_DIR):
        path.mkdir(parents=True, exist_ok=True)


def set_active_target(obj, image, node_name):
    for slot in obj.material_slots:
        mat = slot.material
        if mat is None:
            continue
        mat.use_nodes = True
        nodes = mat.node_tree.nodes
        for node in list(nodes):
            if node.name.startswith("FINAL_BAKE_TARGET_"):
                nodes.remove(node)
        node = nodes.new("ShaderNodeTexImage")
        node.name = node_name
        node.label = node_name
        node.image = image
        node.select = True
        nodes.active = node


def create_image(name, color, non_color=False):
    old = bpy.data.images.get(name)
    if old:
        bpy.data.images.remove(old)
    image = bpy.data.images.new(
        name, width=RESOLUTION, height=RESOLUTION,
        alpha=False, float_buffer=False,
    )
    image.generated_color = (*color, 1.0)
    if non_color:
        image.colorspace_settings.name = "Non-Color"
    return image


def save_image(image, filename):
    path = TEX / filename
    image.filepath_raw = str(path)
    image.file_format = "PNG"
    image.save()
    return path


def bake_map(obj, image, bake_type, filename):
    set_active_target(obj, image, f"FINAL_BAKE_TARGET_{bake_type}")
    bpy.ops.object.select_all(action="DESELECT")
    obj.hide_set(False)
    obj.hide_render = False
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.bake(type=bake_type)
    return save_image(image, filename)


def build_final_material(base_color, normal, roughness, emission):
    old = bpy.data.materials.get("M_ObsidianCitadel_FinalWeatheredBasalt")
    if old:
        bpy.data.materials.remove(old)
    mat = bpy.data.materials.new("M_ObsidianCitadel_FinalWeatheredBasalt")
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    links = mat.node_tree.links
    nodes.clear()
    output = nodes.new("ShaderNodeOutputMaterial")
    bsdf = nodes.new("ShaderNodeBsdfPrincipled")
    albedo_node = nodes.new("ShaderNodeTexImage")
    albedo_node.image = base_color
    normal_node = nodes.new("ShaderNodeTexImage")
    normal_node.image = normal
    normal_node.image.colorspace_settings.name = "Non-Color"
    normal_map = nodes.new("ShaderNodeNormalMap")
    rough_node = nodes.new("ShaderNodeTexImage")
    rough_node.image = roughness
    rough_node.image.colorspace_settings.name = "Non-Color"
    emission_node = nodes.new("ShaderNodeTexImage")
    emission_node.image = emission
    emission_node.image.colorspace_settings.name = "sRGB"
    links.new(albedo_node.outputs["Color"], bsdf.inputs["Base Color"])
    links.new(normal_node.outputs["Color"], normal_map.inputs["Color"])
    links.new(normal_map.outputs["Normal"], bsdf.inputs["Normal"])
    links.new(rough_node.outputs["Color"], bsdf.inputs["Roughness"])
    links.new(emission_node.outputs["Color"], bsdf.inputs["Emission Color"])
    bsdf.inputs["Emission Strength"].default_value = 3.6
    bsdf.inputs["Metallic"].default_value = 0.26
    links.new(bsdf.outputs["BSDF"], output.inputs["Surface"])
    return mat


def look_at(obj, point):
    obj.rotation_euler = (Vector(point) - obj.location).to_track_quat("-Z", "Y").to_euler()


def render_final(obj):
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1600
    scene.render.resolution_y = 1000
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.exposure = 0.70
    for other in bpy.data.objects:
        if other.type == "MESH":
            other.hide_render = other is not obj
    camera = bpy.data.objects.get("CleanRetopo_Camera")
    if not camera:
        bpy.ops.object.camera_add()
        camera = bpy.context.object
    scene.camera = camera
    views = {
        "front": ((2.65, -3.20, 2.12), (0.0, -0.02, -0.08), 55),
        "top": ((0.0, -0.02, 4.15), (0.0, 0.0, -0.12), 55),
    }
    paths = []
    for label, (location, target, lens) in views.items():
        camera.location = location
        camera.data.lens = lens
        look_at(camera, target)
        path = PREVIEWS / f"ObsidianCitadel_FinalWeatheredBasalt_{label}.png"
        scene.render.filepath = str(path)
        bpy.ops.render.render(write_still=True)
        paths.append(path)
    return paths


def export_fbx(obj, path):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(
        filepath=str(path), use_selection=True, object_types={"MESH"},
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_UNITS",
        add_leaf_bones=False, bake_anim=False, path_mode="STRIP",
        mesh_smooth_type="FACE", use_triangles=True,
    )


def main():
    ensure_dirs()
    obj = bpy.data.objects.get(SOURCE_NAME)
    if not obj:
        raise RuntimeError(f"Approved source object {SOURCE_NAME} is missing")

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 1
    scene.render.bake.margin = 24
    scene.render.bake.use_selected_to_active = False
    scene.render.bake.use_clear = True
    scene.render.bake.use_pass_direct = False
    scene.render.bake.use_pass_indirect = False
    scene.render.bake.use_pass_color = True
    scene.render.bake.normal_space = "TANGENT"

    base_color = create_image("ObsidianCitadel_Final_BaseColor4K", (0.03, 0.04, 0.04))
    normal = create_image("ObsidianCitadel_Final_Normal4K", (0.5, 0.5, 1.0), True)
    roughness = create_image("ObsidianCitadel_Final_Roughness4K", (0.72, 0.72, 0.72), True)
    emission = create_image("ObsidianCitadel_Final_Emission4K", (0.0, 0.0, 0.0))

    paths = {}
    paths["base_color"] = bake_map(obj, base_color, "DIFFUSE", "ObsidianCitadel_Final_BaseColor4K.png")
    paths["normal"] = bake_map(obj, normal, "NORMAL", "ObsidianCitadel_Final_Normal4K.png")
    paths["roughness"] = bake_map(obj, roughness, "ROUGHNESS", "ObsidianCitadel_Final_Roughness4K.png")
    paths["emission"] = bake_map(obj, emission, "EMIT", "ObsidianCitadel_Final_Emission4K.png")

    final = obj.copy()
    final.data = obj.data.copy()
    final.name = "ObsidianCitadel_FinalWeatheredBasalt"
    final.data.name = final.name + "_Mesh"
    bpy.context.collection.objects.link(final)
    final.data.materials.clear()
    final.data.materials.append(build_final_material(base_color, normal, roughness, emission))
    for poly in final.data.polygons:
        poly.material_index = 0
    obj.hide_render = True
    obj.hide_set(True)

    fbx_path = FBX_DIR / "ObsidianCitadel_FinalWeatheredBasalt_15K.fbx"
    export_fbx(final, fbx_path)
    preview_paths = render_final(final)
    blend_path = OUT / "ObsidianCitadel_FinalWeatheredBasalt.blend"
    bpy.ops.wm.save_as_mainfile(filepath=str(blend_path))

    triangles = sum(max(1, len(p.vertices) - 2) for p in final.data.polygons)
    manifest = {
        "blend": str(blend_path),
        "fbx": str(fbx_path),
        "triangles": triangles,
        "vertices": len(final.data.vertices),
        "materials": len(final.data.materials),
        "textures": {key: str(value) for key, value in paths.items()},
        "previews": [str(path) for path in preview_paths],
        "unity_touched": False,
    }
    (OUT / "manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    globals()["result"] = manifest


main()
