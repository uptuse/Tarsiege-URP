"""Build a Kite upper-body / Roamer pelvis-and-legs hybrid review model."""

from pathlib import Path
import importlib

import bpy
from mathutils import Matrix, Vector


REPO = Path("/Users/koshy/Tarsiege-URP")
DONOR_FBX = REPO / "Assets/FaxLab3D/SciFiRobotCharactersPack/Models/SK_Tactical.fbx"
TEXTURES = REPO / "Assets/FaxLab3D/SciFiRobotCharactersPack/Textures"
TEAM_TEXTURES = REPO / "Assets/Resources/Textures/Character/TeamArmor"
OUT_BLEND = REPO / (
    "Tools/blender/generated/hunter/"
    "SK_Kite_RoamerLowerBody_HybridV4.blend"
)
OUT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/roamer-lowerbody-hybrid-v4"

LIGHT_BODY = "HunterOriginalHead_Body"
LIGHT_RIG = "root"
LIGHT_CUT_Z = 1.035
DONOR_CUT_Z = 1.090
TARGET_DONOR_TOP_Z = 1.095


def patch_fbx_lights():
    try:
        importer = importlib.import_module("io_scene_fbx.import_fbx")
        if hasattr(importer, "blen_read_light"):
            importer.blen_read_light = lambda *args, **kwargs: None
    except Exception:
        pass


def socket(shader, *names):
    for name in names:
        found = shader.inputs.get(name)
        if found is not None:
            return found
    raise RuntimeError("Missing Principled socket: " + "/".join(names))


def image_node(nodes, path, name, non_color=False):
    image = bpy.data.images.load(str(path), check_existing=True)
    if non_color:
        image.colorspace_settings.name = "Non-Color"
    node = nodes.new("ShaderNodeTexImage")
    node.image = image
    node.name = name
    return node


def roamer_gale_material():
    material = bpy.data.materials.get("Hybrid_Roamer_Gale_PBR")
    if material is None:
        material = bpy.data.materials.new("Hybrid_Roamer_Gale_PBR")
    material.use_nodes = True
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    nodes.clear()
    output = nodes.new("ShaderNodeOutputMaterial")
    shader = nodes.new("ShaderNodeBsdfPrincipled")
    links.new(shader.outputs["BSDF"], output.inputs["Surface"])
    shader.inputs["Metallic"].default_value = 0.20
    shader.inputs["Roughness"].default_value = 0.48
    socket(shader, "Coat Weight", "Clearcoat").default_value = 0.14

    base = image_node(
        nodes,
        TEAM_TEXTURES / "T_Tactical_BaseColor_GalePaint.png",
        "Roamer Gale authored paint",
    )
    links.new(base.outputs["Color"], shader.inputs["Base Color"])

    packed = image_node(
        nodes,
        TEXTURES / "T_Tactical_RoughMetAO.png",
        "Roamer rough/metal/AO",
        True,
    )
    channels = nodes.new("ShaderNodeSeparateColor")
    links.new(packed.outputs["Color"], channels.inputs["Color"])
    links.new(channels.outputs["Red"], shader.inputs["Roughness"])
    links.new(channels.outputs["Green"], shader.inputs["Metallic"])

    normal = image_node(
        nodes,
        TEXTURES / "T_Tactical_NormalGL.png",
        "Roamer normal",
        True,
    )
    normal_map = nodes.new("ShaderNodeNormalMap")
    normal_map.inputs["Strength"].default_value = 0.78
    links.new(normal.outputs["Color"], normal_map.inputs["Color"])
    links.new(normal_map.outputs["Normal"], shader.inputs["Normal"])

    emissive = image_node(
        nodes,
        TEXTURES / "T_Tactical_Emissive.png",
        "Roamer emissive",
        True,
    )
    tint = nodes.new("ShaderNodeMixRGB")
    tint.blend_type = "MULTIPLY"
    tint.inputs[0].default_value = 1.0
    tint.inputs[2].default_value = (0.05, 1.0, 0.82, 1.0)
    links.new(emissive.outputs["Color"], tint.inputs[1])
    links.new(tint.outputs["Color"], socket(shader, "Emission Color", "Emission"))
    socket(shader, "Emission Strength").default_value = 3.0
    return material


def delete_selected_vertices(obj, predicate):
    bpy.ops.object.mode_set(mode="OBJECT") if bpy.context.object and bpy.context.object.mode != "OBJECT" else None
    bpy.ops.object.select_all(action="DESELECT")
    obj.hide_set(False)
    obj.hide_viewport = False
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    matrix = obj.matrix_world.copy()
    # Imported FBX meshes may carry face/edge selection even when vertex flags
    # look clear. Reset all edit-selection domains before marking the cut.
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="DESELECT")
    bpy.ops.object.mode_set(mode="OBJECT")
    selected = 0
    for vertex in obj.data.vertices:
        vertex.select = bool(predicate(matrix @ vertex.co))
        selected += int(vertex.select)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.delete(type="VERT")
    bpy.ops.object.mode_set(mode="OBJECT")
    obj.data.update()
    return selected


light_body = bpy.data.objects[LIGHT_BODY]
light_rig = bpy.data.objects[LIGHT_RIG]

# Remove Kite's central pelvis and complete leg assembly while preserving its arms
# and hands, which occupy the same vertical range but sit outside this X corridor.
light_removed = delete_selected_vertices(
    light_body,
    lambda point: point.z < LIGHT_CUT_Z and abs(point.x) < 0.320,
)

# The custom pelvis shell belonged to Kite's previous lower body; exclude it so
# the donor pelvis is the only visible hip construction.
archived_hip_objects = []
for obj in bpy.data.objects:
    if obj.name.startswith("HunterPelvisParity_"):
        obj.hide_render = True
        obj.hide_set(True)
        obj["design_status"] = "archived: replaced by Roamer donor lower body"
        archived_hip_objects.append(obj.name)

patch_fbx_lights()
before = set(bpy.data.objects)
bpy.ops.import_scene.fbx(filepath=str(DONOR_FBX), automatic_bone_orientation=False)
imported = [obj for obj in bpy.data.objects if obj not in before]
donor_rig = next(obj for obj in imported if obj.type == "ARMATURE")
donor = next(obj for obj in imported if obj.type == "MESH" and "LOD0" in obj.name)

# Remove unused donor LODs immediately.
for obj in list(imported):
    if obj.type == "MESH" and obj is not donor:
        data = obj.data
        bpy.data.objects.remove(obj, do_unlink=True)
        if data.users == 0:
            bpy.data.meshes.remove(data)

# Keep the complete central donor from its natural waist cut downward; discard
# donor arms/hands if their relaxed pose crosses below that height.
donor_removed = delete_selected_vertices(
    donor,
    lambda point: point.z > DONOR_CUT_Z or abs(point.x) > 0.380,
)

# Transfer from the donor skeleton, scale feet-to-waist to Kite's seam, and ground it.
# Both FBXs store mesh coordinates in centimeters beneath a 0.01-scaled root.
# Scale vertex data directly so the replacement remains in that native rig space.
for modifier in list(donor.modifiers):
    if modifier.type == "ARMATURE":
        donor.modifiers.remove(modifier)

points = [donor.matrix_world @ vertex.co for vertex in donor.data.vertices]
donor_min_z = min(point.z for point in points)
scale = TARGET_DONOR_TOP_Z / (DONOR_CUT_Z - donor_min_z)
for vertex in donor.data.vertices:
    vertex.co *= scale
minimum_local_z = min(vertex.co.z for vertex in donor.data.vertices)
for vertex in donor.data.vertices:
    vertex.co.z -= minimum_local_z
donor.data.update()
donor.name = "Kite_Roamer_Donor_PelvisAndLegs"
donor.data.name = "Kite_Roamer_Donor_PelvisAndLegs_Mesh"

donor.data.materials.clear()
donor.data.materials.append(roamer_gale_material())

# Both packs use the exact same bone names. Bind in the same centimeter-native
# parent space as Kite's body so pose pivots and animation scaling remain valid.
donor.parent = light_rig
donor.matrix_parent_inverse = Matrix.Identity(4)
donor.location = (0.0, 0.0, 0.0)
donor.rotation_euler = (0.0, 0.0, 0.0)
donor.scale = (1.0, 1.0, 1.0)
armature_modifier = donor.modifiers.new("Kite shared rig", "ARMATURE")
armature_modifier.object = light_rig

# Remove the now-unused donor armature.
donor_rig_data = donor_rig.data
bpy.data.objects.remove(donor_rig, do_unlink=True)
if donor_rig_data.users == 0:
    bpy.data.armatures.remove(donor_rig_data)

donor["hybrid_role"] = "Roamer donor pelvis and legs on Kite rig"
donor["donor_scale"] = scale
donor["donor_cut_source_z"] = DONOR_CUT_Z
light_body["hybrid_role"] = "Kite upper body above waist"


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


camera = bpy.data.objects.get("HybridReviewCamera")
if camera is None:
    camera_data = bpy.data.cameras.new("HybridReviewCamera")
    camera = bpy.data.objects.new("HybridReviewCamera", camera_data)
    bpy.context.scene.collection.objects.link(camera)
camera.data.type = "ORTHO"
bpy.context.scene.camera = camera


def ensure_light(name, location, energy, size):
    light = bpy.data.objects.get(name)
    if light is None:
        data = bpy.data.lights.new(name, "AREA")
        light = bpy.data.objects.new(name, data)
        bpy.context.scene.collection.objects.link(light)
    light.location = location
    light.data.energy = energy
    light.data.shape = "DISK"
    light.data.size = size
    look_at(light, (0.0, 0.0, 0.88))


ensure_light("HybridReviewKey", (-1.8, -2.5, 1.9), 760, 2.3)
ensure_light("HybridReviewFill", (1.9, -1.0, 1.2), 430, 2.0)
ensure_light("HybridReviewRim", (0.0, 1.9, 1.5), 680, 1.6)

scene = bpy.context.scene
scene.render.engine = "BLENDER_EEVEE"
scene.render.image_settings.file_format = "PNG"
scene.render.film_transparent = False
scene.render.resolution_percentage = 100
scene.world.color = (0.002, 0.003, 0.004)

OUT_DIR.mkdir(parents=True, exist_ok=True)
OUT_BLEND.parent.mkdir(parents=True, exist_ok=True)

views = {
    "front": ((0.0, -3.4, 0.82), (0.0, 0.0, 0.82), 1.86, (760, 980)),
    "threequarter": ((2.1, -3.0, 0.83), (0.0, 0.0, 0.83), 1.88, (760, 980)),
    "side": ((3.6, 0.0, 0.83), (0.0, 0.0, 0.83), 1.88, (760, 980)),
    "back": ((0.0, 3.4, 0.82), (0.0, 0.0, 0.82), 1.86, (760, 980)),
    "waist_front": ((0.0, -2.8, 1.02), (0.0, 0.0, 1.02), 0.56, (900, 760)),
    "waist_threequarter": ((1.8, -2.5, 1.02), (0.0, 0.0, 1.02), 0.58, (900, 760)),
}

for name, (location, target, ortho_scale, resolution) in views.items():
    camera.location = location
    camera.data.ortho_scale = ortho_scale
    look_at(camera, target)
    scene.render.resolution_x, scene.render.resolution_y = resolution
    scene.render.filepath = str(OUT_DIR / f"{name}.png")
    bpy.ops.render.render(write_still=True)

bpy.ops.wm.save_as_mainfile(filepath=str(OUT_BLEND))

result = {
    "output_blend": str(OUT_BLEND),
    "render_dir": str(OUT_DIR),
    "donor_scale": scale,
    "light_vertices_removed": light_removed,
    "donor_vertices_removed": donor_removed,
    "archived_hip_objects": archived_hip_objects,
}
