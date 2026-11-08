"""Unify the Kite upper plate finish with the 80%-width Roamer lower armor."""

from pathlib import Path

import bpy
from mathutils import Vector


REPO = Path("/Users/koshy/Tarsiege-URP")
OUT_BLEND = REPO / "Tools/blender/generated/hunter/SK_Kite_Roamer80_UpperPlateUnifiedV1.blend"
OUT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/roamer80-upper-unified-v1"


def insert_hsv(material, source_name, target_name, saturation, value, node_name):
    """Add a reversible palette bridge without discarding authored textures."""
    material = material.copy()
    material.name = f"{material.name}_RoamerUnified"
    tree = material.node_tree
    source = tree.nodes[source_name]
    target = tree.nodes[target_name]
    hsv = tree.nodes.new("ShaderNodeHueSaturation")
    hsv.name = node_name
    hsv.label = "Roamer lower-plate color language"
    hsv.inputs["Hue"].default_value = 0.5
    hsv.inputs["Saturation"].default_value = saturation
    hsv.inputs["Value"].default_value = value
    # Remove only the direct base-color link being replaced.
    for link in list(tree.links):
        if link.to_node == target and link.to_socket.name == "Base Color":
            tree.links.remove(link)
    tree.links.new(source.outputs["Color"], hsv.inputs["Color"])
    tree.links.new(hsv.outputs["Color"], target.inputs["Base Color"])
    material["unification_role"] = "Kite texture detail with Roamer plate response"
    return material


# Integrated Hunter armor retains its correct UV-specific texture, normals,
# packed roughness/metal channels, and tattoo detail. Only its paint chroma is
# moved toward the more neutral Roamer lower plates.
body_source = bpy.data.materials["OriginalTarget_Hunter_Gale_PBR"]
body_unified = insert_hsv(
    body_source,
    "Approved Gale paint",
    "Principled BSDF",
    saturation=0.42,
    value=1.10,
    node_name="Roamer plate palette bridge",
)

# Added chest/rib/spine shells have their own texture atlas. Preserve it while
# giving those shells the same matte painted-metal hierarchy as the donor legs.
panel_source = bpy.data.materials["OriginalTarget_Hunter_Panels_Gale_PBR"]
panel_unified = insert_hsv(
    panel_source,
    "Authored panel color",
    "Principled BSDF",
    saturation=0.34,
    value=1.06,
    node_name="Roamer shell palette bridge",
)
panel_bsdf = panel_unified.node_tree.nodes["Principled BSDF"]
panel_bsdf.inputs["Metallic"].default_value = 0.18
panel_bsdf.inputs["Roughness"].default_value = 0.48
if "Coat Weight" in panel_bsdf.inputs:
    panel_bsdf.inputs["Coat Weight"].default_value = 0.08

body_names = {"HunterOriginalHead_Body", "HunterOriginalSource_Helmet"}
for name in body_names:
    obj = bpy.data.objects.get(name)
    if obj:
        for index in range(len(obj.data.materials)):
            obj.data.materials[index] = body_unified

for obj in bpy.data.objects:
    if obj.type == "MESH" and obj.name.startswith("HunterParity_Plate_"):
        if "Helmet_Visor" in obj.name:
            continue
        for index in range(len(obj.data.materials)):
            obj.data.materials[index] = panel_unified


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


scene = bpy.context.scene
camera = bpy.data.objects.get("HybridReviewCamera")
scene.camera = camera
scene.render.engine = "BLENDER_EEVEE"
scene.render.image_settings.file_format = "PNG"
scene.render.resolution_percentage = 100
OUT_DIR.mkdir(parents=True, exist_ok=True)
OUT_BLEND.parent.mkdir(parents=True, exist_ok=True)

views = {
    "front": ((0.0, -3.4, 0.82), (0.0, 0.0, 0.82), 1.86, (760, 980)),
    "threequarter": ((2.1, -3.0, 0.83), (0.0, 0.0, 0.83), 1.88, (760, 980)),
    "side": ((3.6, 0.0, 0.83), (0.0, 0.0, 0.83), 1.88, (760, 980)),
    "back": ((0.0, 3.4, 0.82), (0.0, 0.0, 0.82), 1.86, (760, 980)),
    "upper_front": ((0.0, -2.7, 1.34), (0.0, 0.0, 1.34), 0.83, (900, 900)),
    "upper_threequarter": ((1.75, -2.45, 1.34), (0.0, 0.0, 1.34), 0.85, (900, 900)),
}
for name, (location, target, scale, resolution) in views.items():
    camera.location = location
    camera.data.ortho_scale = scale
    look_at(camera, target)
    scene.render.resolution_x, scene.render.resolution_y = resolution
    scene.render.filepath = str(OUT_DIR / f"{name}.png")
    bpy.ops.render.render(write_still=True)

bpy.ops.wm.save_as_mainfile(filepath=str(OUT_BLEND))
result = {
    "output_blend": str(OUT_BLEND),
    "render_dir": str(OUT_DIR),
    "body_material": body_unified.name,
    "panel_material": panel_unified.name,
    "lower_body": "80% width, original height",
}
