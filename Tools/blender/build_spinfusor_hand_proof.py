import bpy
import math
import bmesh
from mathutils import Vector


PROJECT = "/Users/koshy/Tarsiege-URP"
ARM_FBX = PROJECT + "/Assets/FaxLab3D/SciFiRobotCharactersPack/Models/SK_Tactical.fbx"
OUTPUT_BLEND = PROJECT + "/Tools/blender/generated/handgun/FP_Spinfusor_HandRig_Proof.blend"
OUTPUT_DIR = PROJECT + "/Artifacts/HandRigBlenderProof"


def deselect_all():
    bpy.ops.object.mode_set(mode="OBJECT") if bpy.context.object and bpy.context.object.mode != "OBJECT" else None
    bpy.ops.object.select_all(action="DESELECT")


def point_at(obj, point):
    obj.rotation_euler = (Vector(point) - obj.location).to_track_quat("-Z", "Y").to_euler()


def add_area(name, location, energy, size, color, target):
    data = bpy.data.lights.new(name, "AREA")
    data.energy = energy
    data.shape = "DISK"
    data.size = size
    data.color = color
    obj = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = location
    point_at(obj, target)
    return obj


scene = bpy.context.scene
scene.frame_set(1)

# Preserve the authored weapon exactly, but give every top-level part one clean motion root.
weapon_objects = list(bpy.data.objects)
for obj in weapon_objects:
    if obj.animation_data:
        obj.animation_data_clear()

gun_root = bpy.data.objects.new("FP_Spinfusor_MotionRoot", None)
bpy.context.scene.collection.objects.link(gun_root)
for obj in weapon_objects:
    if obj.parent is None and obj is not gun_root:
        world = obj.matrix_world.copy()
        obj.parent = gun_root
        obj.matrix_world = world

gun_root.location = (-0.02, -0.47, 1.08)
gun_root.rotation_mode = "XYZ"
gun_root.rotation_euler = (math.radians(1.5), math.radians(-1.5), math.radians(-55.0))
gun_root.scale = (0.078, 0.078, 0.078)
bpy.context.view_layer.update()

# These are contact points on the authored mesh: rear underside trigger housing and
# forward underside cradle. They remain children of the weapon through all motion.
def add_target(name, local_location):
    obj = bpy.data.objects.new(name, None)
    bpy.context.scene.collection.objects.link(obj)
    obj.empty_display_type = "SPHERE"
    obj.empty_display_size = 0.10
    obj.parent = gun_root
    obj.location = local_location
    return obj


right_contact = add_target("Contact_Grip_Right", (-1.20, 0.08, 0.24))
left_contact = add_target("Contact_Grip_Left", (1.15, -0.16, 0.18))
# Wrist anchors were measured from the first valid three-bone solve. Keeping them
# separate from the palm contacts lets the artist rotate each hand without breaking
# the shoulder/elbow reach.
right_target = add_target("IK_Wrist_Right", tuple(gun_root.matrix_world.inverted() @ Vector((-0.11, -0.31, 1.19))))
left_target = add_target("IK_Wrist_Left", tuple(gun_root.matrix_world.inverted() @ Vector((0.08, -0.42, 1.19))))

# Import the same Tactical skeleton used by TerraformerArms_1P in Unity.
before = set(bpy.data.objects)
deselect_all()
bpy.ops.import_scene.fbx(filepath=ARM_FBX, use_anim=False)
imported = [obj for obj in bpy.data.objects if obj not in before]
armature = next(obj for obj in imported if obj.type == "ARMATURE")
armature.name = "FP_Tactical_Arms_Rig"
lod0 = next(obj for obj in imported if obj.type == "MESH" and obj.name.startswith("Tactical_LOD0"))

# Keep only vertices actually weighted to the shoulder/arm/hand/finger chains.
# This makes a real skinned first-person arm mesh without showing the head or torso.
group_names = {group.index: group.name.lower() for group in lod0.vertex_groups}
hand_prefixes = ("c_index", "c_middle", "c_ring", "c_pinky", "c_thumb")
wrists = {
    side: armature.matrix_world @ armature.data.bones[f"hand.{side}"].head_local
    for side in ("l", "r")
}
lod0.data = lod0.data.copy()
lod0.name = "FP_Tactical_Arms_LOD0"
bm = bmesh.new()
bm.from_mesh(lod0.data)
deform = bm.verts.layers.deform.active
remove = [
    vert for vert in bm.verts
    if deform is None or not (
        any(
            weight > 0.025 and group_names.get(group, "").startswith(hand_prefixes)
            for group, weight in vert[deform].items()
        )
        or (
            any(
                weight > 0.025 and (
                    "forearm_" in group_names.get(group, "")
                    or "hand." in group_names.get(group, "")
                )
                for group, weight in vert[deform].items()
            )
            and min((lod0.matrix_world @ vert.co - wrist).length for wrist in wrists.values()) < 0.14
        )
    )
]
bmesh.ops.delete(bm, geom=remove, context="VERTS")
bm.to_mesh(lod0.data)
bm.free()
lod0.data.update()
for obj in imported:
    if obj.type == "MESH" and obj is not lod0:
        obj.hide_render = True
        obj.hide_viewport = True

# Rebuild the Tactical material directly from its shipped PBR texture set.
mat = bpy.data.materials.new("M_Tactical_FirstPerson_Proof")
mat.use_nodes = True
nodes = mat.node_tree.nodes
links = mat.node_tree.links
nodes.clear()
out = nodes.new("ShaderNodeOutputMaterial")
bsdf = nodes.new("ShaderNodeBsdfPrincipled")
bsdf.inputs["Roughness"].default_value = 0.44
bsdf.inputs["Metallic"].default_value = 0.55
links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

def image_node(label, filename, noncolor=False):
    node = nodes.new("ShaderNodeTexImage")
    node.label = label
    node.image = bpy.data.images.load(PROJECT + "/Assets/FaxLab3D/SciFiRobotCharactersPack/Textures/" + filename, check_existing=True)
    if noncolor:
        node.image.colorspace_settings.name = "Non-Color"
    return node


base = image_node("Base Color", "T_Tactical_BaseColor.png")
rough = image_node("Roughness", "T_Tactical_Rough.png", True)
metal = image_node("Metallic", "T_Tactical_Metallic.png", True)
normal_tex = image_node("Normal", "T_Tactical_NormalGL.png", True)
normal = nodes.new("ShaderNodeNormalMap")
normal.inputs["Strength"].default_value = 0.72
links.new(base.outputs["Color"], bsdf.inputs["Base Color"])
links.new(rough.outputs["Color"], bsdf.inputs["Roughness"])
links.new(metal.outputs["Color"], bsdf.inputs["Metallic"])
links.new(normal_tex.outputs["Color"], normal.inputs["Color"])
links.new(normal.outputs["Normal"], bsdf.inputs["Normal"])
lod0.data.materials.clear()
lod0.data.materials.append(mat)

# Three-bone IK reaches from the real shoulder chain to fixed mesh contact points.
def make_pole(name, location):
    pole = bpy.data.objects.new(name, None)
    bpy.context.scene.collection.objects.link(pole)
    pole.location = location
    pole.empty_display_type = "CUBE"
    pole.empty_display_size = 0.06
    return pole


left_pole = make_pole("IK_Elbow_Left", (0.52, -0.32, 1.22))
right_pole = make_pole("IK_Elbow_Right", (-0.52, -0.30, 1.20))

def add_ik(bone_name, target, pole, pole_angle):
    bone = armature.pose.bones[bone_name]
    constraint = bone.constraints.new("IK")
    constraint.name = "FP Weapon Grip"
    constraint.target = target
    constraint.pole_target = pole
    constraint.chain_count = 2
    constraint.use_rotation = False
    constraint.pole_angle = pole_angle
    return constraint


add_ik("forearm_stretch.l", left_target, left_pole, math.radians(90.0))
add_ik("forearm_stretch.r", right_target, right_pole, math.radians(-90.0))

# Static grip pose: fingers do not animate independently, but they are curled around
# the weapon instead of remaining in the import's open bind pose.
for side, sign in (("l", 1.0), ("r", -1.0)):
    for finger in ("index", "middle", "ring", "pinky"):
        for segment, bend in ((1, 0.28), (2, 0.55), (3, 0.46)):
            bone = armature.pose.bones.get(f"c_{finger}{segment}.{side}")
            if bone:
                bone.rotation_mode = "XYZ"
                bone.rotation_euler.x = sign * bend
    for segment, bend in ((1, 0.28), (2, 0.42), (3, 0.28)):
        bone = armature.pose.bones.get(f"c_thumb{segment}.{side}")
        if bone:
            bone.rotation_mode = "XYZ"
            bone.rotation_euler.y = -sign * bend

# Gentle viewmodel movement proves the contacts persist while the weapon moves.
base_location = gun_root.location.copy()
base_rotation = gun_root.rotation_euler.copy()
keys = {
    1: ((0.0, 0.0, 0.0), (0.0, 0.0, 0.0)),
    18: ((-0.012, -0.012, 0.010), (1.0, -1.2, -1.1)),
    36: ((0.006, 0.020, -0.016), (-1.1, 0.8, 1.4)),
    48: ((0.0, 0.045, 0.018), (2.2, 0.0, 0.0)),
    60: ((0.012, -0.010, 0.006), (-0.7, 1.0, -1.0)),
    72: ((0.0, 0.0, 0.0), (0.0, 0.0, 0.0)),
}
for frame, (offset, degrees) in keys.items():
    gun_root.location = base_location + Vector(offset)
    gun_root.rotation_euler = (
        base_rotation.x + math.radians(degrees[0]),
        base_rotation.y + math.radians(degrees[1]),
        base_rotation.z + math.radians(degrees[2]),
    )
    gun_root.keyframe_insert("location", frame=frame)
    gun_root.keyframe_insert("rotation_euler", frame=frame)
# Gameplay camera: actual head height, wide first-person FOV, slight downward aim.
camera_data = bpy.data.cameras.new("FP_Gameplay_Camera")
camera = bpy.data.objects.new("FP_Gameplay_Camera", camera_data)
bpy.context.scene.collection.objects.link(camera)
camera.location = (0.0, 0.12, 1.75)
camera_data.lens = 27.0
camera_data.sensor_width = 36.0
camera_data.clip_start = 0.035
point_at(camera, (0.0, -1.10, 0.96))
scene.camera = camera

# Studio-quality gameplay lighting: broad key, cool fill, and a narrow rim.
for obj in list(bpy.data.objects):
    if obj.type == "LIGHT" and obj.name not in {"FP_Key", "FP_Fill", "FP_Rim"}:
        bpy.data.objects.remove(obj, do_unlink=True)
add_area("FP_Key", (-1.25, -1.15, 2.60), 190.0, 2.4, (1.0, 0.86, 0.72), (-0.10, -0.60, 1.25))
add_area("FP_Fill", (1.30, -0.45, 1.85), 105.0, 1.9, (0.48, 0.68, 1.0), (-0.08, -0.65, 1.24))
add_area("FP_Rim", (0.35, 0.45, 2.15), 230.0, 1.5, (0.30, 0.62, 1.0), (-0.10, -0.45, 1.32))

scene.world.color = (0.006, 0.009, 0.016)
if scene.world.use_nodes:
    background = scene.world.node_tree.nodes.get("Background")
    if background:
        background.inputs["Color"].default_value = (0.006, 0.010, 0.020, 1.0)
        background.inputs["Strength"].default_value = 0.18

scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = 960
scene.render.resolution_y = 540
scene.render.resolution_percentage = 100
scene.render.image_settings.file_format = "PNG"
scene.render.film_transparent = False
scene.render.image_settings.color_mode = "RGBA"
scene.render.fps = 30
scene.frame_start = 1
scene.frame_end = 72
scene.render.filepath = OUTPUT_DIR + "/spinfusor_handrig_gameplay.png"
scene.render.image_settings.file_format = "PNG"
scene.frame_set(1)
bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)
bpy.ops.render.render(write_still=True)

# A second camera angle is QA evidence for shoulder, elbow, wrist, and contact placement.
gameplay_location = camera.location.copy()
gameplay_rotation = camera.rotation_euler.copy()
camera.location = (-1.35, -1.55, 1.72)
camera_data.lens = 48.0
point_at(camera, (-0.04, -0.34, 1.24))
scene.render.filepath = OUTPUT_DIR + "/spinfusor_handrig_diagnostic.png"
bpy.ops.render.render(write_still=True)
camera.location = gameplay_location
camera.rotation_euler = gameplay_rotation
camera_data.lens = 27.0
scene.render.filepath = OUTPUT_DIR + "/spinfusor_handrig_gameplay.png"
bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)

result = {
    "blend": OUTPUT_BLEND,
    "render": scene.render.filepath,
    "arm_vertices": len(lod0.data.vertices),
    "right_grip_world": list(right_contact.matrix_world.translation),
    "left_grip_world": list(left_contact.matrix_world.translation),
    "right_hand_world": list(armature.matrix_world @ armature.pose.bones["hand.r"].head),
    "left_hand_world": list(armature.matrix_world @ armature.pose.bones["hand.l"].head),
}
