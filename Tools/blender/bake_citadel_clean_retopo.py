"""Project the Meshy 4K surface onto the approved Hero clean retopology.

Creates three Blender-only material treatments.  The high-poly source is used
only as the selected-to-active bake source and is never exported.
"""

from __future__ import annotations

import json
from pathlib import Path

import bpy
from mathutils import Vector


ROOT = Path("/Users/koshy/Tarsiege-URP")
BASE = ROOT / "Tools/blender/generated/obsidian-citadel/clean_retopo"
OUT = BASE / "coverage_repair"
TEX = OUT / "Textures"
PREVIEWS = OUT / "Previews"
FBX = OUT / "Candidates"
HERO_NAME = "CleanRetopo_Hero_Monolithic"
SOURCE_NAME = "REFERENCE_Meshy_ObsidianCitadel_Hidden"
RESOLUTION = 4096


def ensure_dirs():
    for path in (OUT, TEX, PREVIEWS, FBX):
        path.mkdir(parents=True, exist_ok=True)


def remove_old():
    for obj in list(bpy.data.objects):
        if obj.name.startswith("TexturedHero_"):
            bpy.data.objects.remove(obj, do_unlink=True)
    for mat in list(bpy.data.materials):
        if mat.name.startswith("M_TexturedHero_"):
            bpy.data.materials.remove(mat)


def prepare_bake_target(hero, image):
    for slot in hero.material_slots:
        mat = slot.material
        if mat is None:
            continue
        mat.use_nodes = True
        nodes = mat.node_tree.nodes
        for node in list(nodes):
            if node.name.startswith("BAKE_TARGET_"):
                nodes.remove(node)
        node = nodes.new("ShaderNodeTexImage")
        node.name = "BAKE_TARGET_ALBEDO"
        node.label = "BAKE TARGET — projected Meshy albedo"
        node.image = image
        node.select = True
        nodes.active = node


def bake_albedo(source, hero):
    image = bpy.data.images.get("ObsidianCitadel_CleanHero_Albedo4K")
    if image:
        bpy.data.images.remove(image)
    image = bpy.data.images.new(
        "ObsidianCitadel_CleanHero_Albedo4K",
        width=RESOLUTION, height=RESOLUTION, alpha=False, float_buffer=False,
    )
    image.generated_color = (0.035, 0.042, 0.046, 1.0)
    prepare_bake_target(hero, image)

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 1
    scene.render.bake.use_pass_direct = False
    scene.render.bake.use_pass_indirect = False
    scene.render.bake.use_pass_color = True
    scene.render.bake.margin = 24
    scene.render.bake.use_selected_to_active = True
    scene.render.bake.cage_extrusion = 0.10
    scene.render.bake.max_ray_distance = 0.28

    source.hide_set(False)
    source.hide_render = False
    hero.hide_set(False)
    hero.hide_render = False
    bpy.ops.object.select_all(action="DESELECT")
    source.select_set(True)
    hero.select_set(True)
    bpy.context.view_layer.objects.active = hero
    bpy.ops.object.bake(type="DIFFUSE")

    path = TEX / "ObsidianCitadel_CleanHero_Albedo4K.png"
    image.filepath_raw = str(path)
    image.file_format = "PNG"
    image.save()
    source.hide_render = True
    source.hide_set(True)
    return image, path


def bake_coverage(source, hero):
    """Bake an explicit white hit mask so ray misses can receive a fallback."""
    image = bpy.data.images.get("ObsidianCitadel_CleanHero_Coverage4K")
    if image:
        bpy.data.images.remove(image)
    image = bpy.data.images.new(
        "ObsidianCitadel_CleanHero_Coverage4K",
        width=RESOLUTION, height=RESOLUTION, alpha=False, float_buffer=False,
    )
    image.generated_color = (0.0, 0.0, 0.0, 1.0)
    image.colorspace_settings.name = "Non-Color"
    prepare_bake_target(hero, image)

    white = bpy.data.materials.get("M_BAKE_CoverageWhite") or bpy.data.materials.new("M_BAKE_CoverageWhite")
    white.use_nodes = True
    nodes = white.node_tree.nodes
    links = white.node_tree.links
    nodes.clear()
    emission = nodes.new("ShaderNodeEmission")
    emission.inputs["Color"].default_value = (1.0, 1.0, 1.0, 1.0)
    emission.inputs["Strength"].default_value = 1.0
    output = nodes.new("ShaderNodeOutputMaterial")
    links.new(emission.outputs["Emission"], output.inputs["Surface"])

    original_materials = [mat for mat in source.data.materials]
    source.data.materials.clear()
    source.data.materials.append(white)
    source.hide_set(False)
    source.hide_render = False
    hero.hide_set(False)
    hero.hide_render = False
    bpy.ops.object.select_all(action="DESELECT")
    source.select_set(True)
    hero.select_set(True)
    bpy.context.view_layer.objects.active = hero
    bpy.ops.object.bake(type="EMIT")
    source.data.materials.clear()
    for mat in original_materials:
        source.data.materials.append(mat)

    path = TEX / "ObsidianCitadel_CleanHero_Coverage4K.png"
    image.filepath_raw = str(path)
    image.file_format = "PNG"
    image.save()
    source.hide_render = True
    source.hide_set(True)
    return image, path


def make_surface_material(name, albedo, coverage, treatment, role):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    links = mat.node_tree.links
    nodes.clear()
    out = nodes.new("ShaderNodeOutputMaterial")
    bsdf = nodes.new("ShaderNodeBsdfPrincipled")
    tex = nodes.new("ShaderNodeTexImage")
    tex.image = albedo
    tex.interpolation = "Linear"
    hue = nodes.new("ShaderNodeHueSaturation")
    tint = nodes.new("ShaderNodeMixRGB")
    tint.blend_type = "MULTIPLY"
    noise = nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = 7.5 if role != "Rock" else 4.0
    noise.inputs["Detail"].default_value = 4.0
    noise.inputs["Roughness"].default_value = 0.72
    bump = nodes.new("ShaderNodeBump")
    bump.inputs["Strength"].default_value = 0.22 if role != "Rock" else 0.38
    bump.inputs["Distance"].default_value = 0.018
    coord = nodes.new("ShaderNodeTexCoord")

    # All three options preserve the approved terrain-integrated grade.  They
    # differ only in how uncovered reconstructed faces are completed.
    hue.inputs["Saturation"].default_value = 0.55
    hue.inputs["Value"].default_value = 0.82
    tint.inputs[0].default_value = 0.50
    tint.inputs[2].default_value = (0.48, 0.42, 0.27, 1.0)
    bsdf.inputs["Metallic"].default_value = 0.30 if role != "Rock" else 0.0
    bsdf.inputs["Roughness"].default_value = 0.76 if role != "Rock" else 0.96

    mask = nodes.new("ShaderNodeTexImage")
    mask.image = coverage
    mask.interpolation = "Linear"
    mask_ramp = nodes.new("ShaderNodeValToRGB")
    mask_ramp.color_ramp.elements[0].position = 0.14
    mask_ramp.color_ramp.elements[1].position = 0.62
    fallback_image = bpy.data.images.load(
        str(ROOT / "Assets/Resources/Structures/RelayTower/Textures/ground_color.jpeg"),
        check_existing=True,
    )
    fallback_tex = nodes.new("ShaderNodeTexImage")
    fallback_tex.image = fallback_image
    fallback_tex.projection = "BOX"
    fallback_tex.projection_blend = 0.28
    fallback_tex.extension = "REPEAT"
    mapping = nodes.new("ShaderNodeMapping")
    mapping.inputs["Scale"].default_value = (3.5, 3.5, 3.5)
    fallback_hue = nodes.new("ShaderNodeHueSaturation")
    fallback_tint = nodes.new("ShaderNodeMixRGB")
    fallback_tint.blend_type = "MULTIPLY"
    if treatment == "CleanStone":
        fallback_hue.inputs["Saturation"].default_value = 0.42
        fallback_hue.inputs["Value"].default_value = 0.52
        fallback_tint.inputs[0].default_value = 0.46
        fallback_tint.inputs[2].default_value = (0.26, 0.32, 0.32, 1.0)
        noise.inputs["Scale"].default_value = 9.0
    elif treatment == "WeatheredBasalt":
        fallback_hue.inputs["Saturation"].default_value = 0.34
        fallback_hue.inputs["Value"].default_value = 0.42
        fallback_tint.inputs[0].default_value = 0.56
        fallback_tint.inputs[2].default_value = (0.18, 0.22, 0.16, 1.0)
        noise.inputs["Scale"].default_value = 13.0
        bump.inputs["Strength"].default_value *= 1.25
    else:  # TerrainDust
        fallback_hue.inputs["Saturation"].default_value = 0.52
        fallback_hue.inputs["Value"].default_value = 0.58
        fallback_tint.inputs[0].default_value = 0.50
        fallback_tint.inputs[2].default_value = (0.34, 0.23, 0.11, 1.0)
        noise.inputs["Scale"].default_value = 6.5
        bump.inputs["Strength"].default_value *= 1.10
    mix_coverage = nodes.new("ShaderNodeMixRGB")
    mix_coverage.blend_type = "MIX"

    links.new(tex.outputs["Color"], hue.inputs["Color"])
    links.new(hue.outputs["Color"], tint.inputs[1])
    links.new(coord.outputs["Generated"], noise.inputs["Vector"])
    links.new(mask.outputs["Color"], mask_ramp.inputs["Fac"])
    links.new(mask_ramp.outputs["Color"], mix_coverage.inputs[0])
    links.new(tint.outputs["Color"], mix_coverage.inputs[2])
    links.new(mix_coverage.outputs["Color"], bsdf.inputs["Base Color"])
    links.new(coord.outputs["Generated"], mapping.inputs["Vector"])
    links.new(mapping.outputs["Vector"], fallback_tex.inputs["Vector"])
    links.new(fallback_tex.outputs["Color"], fallback_hue.inputs["Color"])
    links.new(fallback_hue.outputs["Color"], fallback_tint.inputs[1])
    links.new(fallback_tint.outputs["Color"], mix_coverage.inputs[1])
    links.new(noise.outputs["Fac"], bump.inputs["Height"])
    links.new(bump.outputs["Normal"], bsdf.inputs["Normal"])
    links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    return mat


def make_flat_material(name, color, metallic, roughness, emission=None):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if emission:
        bsdf.inputs["Emission Color"].default_value = (*emission[0], 1.0)
        bsdf.inputs["Emission Strength"].default_value = emission[1]
    return mat


def build_treatment(hero, albedo, coverage, label):
    obj = hero.copy()
    obj.data = hero.data.copy()
    obj.name = f"TexturedHero_{label}"
    obj.data.name = obj.name + "_Mesh"
    bpy.context.collection.objects.link(obj)

    concrete = make_surface_material(f"M_TexturedHero_{label}_Concrete", albedo, coverage, label, "Concrete")
    trim = make_surface_material(f"M_TexturedHero_{label}_Trim", albedo, coverage, label, "Trim")
    rock = make_surface_material(f"M_TexturedHero_{label}_Rock", albedo, coverage, label, "Rock")
    recess = make_flat_material(f"M_TexturedHero_{label}_Recess", (0.002, 0.004, 0.006), 0.45, 0.46)
    cyan_color = {
        "CleanStone": (0.0, 0.86, 0.96),
        "WeatheredBasalt": (0.0, 0.88, 0.96),
        "TerrainDust": (0.02, 0.82, 0.94),
    }[label]
    cyan = make_flat_material(
        f"M_TexturedHero_{label}_Cyan", (0.01, 0.22, 0.26), 0.12, 0.25,
        emission=(cyan_color, 5.0),
    )
    mapping = {
        "M_Clean_CitadelConcrete": concrete,
        "M_Clean_Trim": trim,
        "M_Clean_Recess": recess,
        "M_Clean_Cyan": cyan,
        "M_Clean_Rock": rock,
    }
    for slot in obj.material_slots:
        if slot.material and slot.material.name in mapping:
            slot.material = mapping[slot.material.name]
    return obj


def look_at(obj, point):
    obj.rotation_euler = (Vector(point) - obj.location).to_track_quat("-Z", "Y").to_euler()


def render_variants(variants):
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1600
    scene.render.resolution_y = 1000
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.exposure = 0.70
    camera = bpy.data.objects.get("CleanRetopo_Camera")
    camera.location = (2.65, -3.20, 2.12)
    camera.data.lens = 55
    look_at(camera, (0.0, -0.02, -0.08))
    scene.camera = camera
    for obj in variants.values():
        obj.hide_render = True
    views = {
        "front": ((2.65, -3.20, 2.12), (0.0, -0.02, -0.08), 55),
        "top": ((0.0, -0.02, 4.15), (0.0, 0.0, -0.12), 55),
    }
    for label, obj in variants.items():
        obj.hide_render = False
        for view, (location, target, lens) in views.items():
            camera.location = location
            camera.data.lens = lens
            look_at(camera, target)
            scene.render.filepath = str(PREVIEWS / f"ObsidianCitadel_TexturedHero_{label}_{view}.png")
            bpy.ops.render.render(write_still=True)
        obj.hide_render = True


def export_fbx(obj, path):
    bpy.ops.object.select_all(action="DESELECT")
    obj.hide_set(False)
    obj.hide_render = False
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(
        filepath=str(path), use_selection=True, object_types={"MESH"},
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_UNITS",
        add_leaf_bones=False, bake_anim=False, path_mode="STRIP",
        mesh_smooth_type="FACE", use_triangles=True,
    )
    obj.select_set(False)
    obj.hide_render = True


def main():
    ensure_dirs()
    remove_old()
    hero = bpy.data.objects.get(HERO_NAME)
    source = bpy.data.objects.get(SOURCE_NAME)
    if not hero or not source:
        raise RuntimeError("Clean Hero or hidden Meshy tracing source is missing")

    # Isolate the approved Hero while baking.
    for obj in bpy.data.objects:
        if obj.type == "MESH" and obj is not source and obj is not hero:
            obj.hide_render = True
    albedo, albedo_path = bake_albedo(source, hero)
    coverage, coverage_path = bake_coverage(source, hero)
    hero.hide_render = True
    hero.hide_set(True)

    variants = {
        label: build_treatment(hero, albedo, coverage, label)
        for label in ("CleanStone", "WeatheredBasalt", "TerrainDust")
    }
    for label, obj in variants.items():
        export_fbx(obj, FBX / f"ObsidianCitadel_CleanHero_{label}.fbx")
        obj.hide_render = True
    render_variants(variants)
    variants["WeatheredBasalt"].hide_render = False
    variants["WeatheredBasalt"].hide_set(False)

    blend_path = OUT / "ObsidianCitadel_CleanHero_TexturedOptions.blend"
    bpy.ops.wm.save_as_mainfile(filepath=str(blend_path))
    manifest = {
        "blend": str(blend_path),
        "albedo_4k": str(albedo_path),
        "coverage_4k": str(coverage_path),
        "triangles_each": sum(max(1, len(p.vertices) - 2) for p in hero.data.polygons),
        "unity_touched": False,
        "previews": [str(p) for p in sorted(PREVIEWS.glob("*.png"))],
        "fbx": {k: str(FBX / f"ObsidianCitadel_CleanHero_{k}.fbx") for k in variants},
    }
    (OUT / "manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    globals()["result"] = manifest


main()
