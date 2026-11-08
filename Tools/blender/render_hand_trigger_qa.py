"""Render trigger-side and articulated-arm QA views from a cleanup .blend.

Caller supplies QA_SLUG before executing this file through Blender MCP. Nothing is
saved back to the .blend; all diagnostic geometry exists only in the background run.
"""

import bpy
import math
import os
from mathutils import Vector


PROJECT = "/Users/koshy/Tarsiege-URP"
OUTPUT = PROJECT + "/Artifacts/HandRigBlenderProof/trigger_qa"


def material(name, color, emission=0.0):
    mat = bpy.data.materials.new(name)
    mat.diffuse_color = (*color, 1.0)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.32
    if emission:
        bsdf.inputs["Emission Color"].default_value = (*color, 1.0)
        bsdf.inputs["Emission Strength"].default_value = emission
    return mat


def sphere(name, location, radius, mat):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=20, ring_count=12, radius=radius,
                                        location=location)
    obj = bpy.context.object
    obj.name = name
    obj.data.materials.append(mat)
    return obj


def segment(name, start, end, radius, mat):
    start = Vector(start)
    end = Vector(end)
    delta = end - start
    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=radius,
                                       depth=delta.length,
                                       location=(start + end) * 0.5)
    obj = bpy.context.object
    obj.name = name
    obj.rotation_mode = "QUATERNION"
    obj.rotation_quaternion = delta.to_track_quat("Z", "Y")
    obj.data.materials.append(mat)
    return obj


def point_at(camera, target):
    camera.rotation_euler = (Vector(target) - camera.location).to_track_quat("-Z", "Y").to_euler()


def bone_point(rig, bone_name, tail=False):
    bone = rig.pose.bones[bone_name]
    point = bone.tail if tail else bone.head
    return rig.matrix_world @ point


def arm_chain(side):
    shoulder = bone_point(rig, "arm_stretch." + side)
    elbow = bone_point(rig, "forearm_stretch." + side)
    wrist = bone_point(rig, "hand." + side)
    palm = bone_point(rig, "hand." + side, True)
    return shoulder, elbow, wrist, palm


os.makedirs(OUTPUT, exist_ok=True)
scene = bpy.context.scene
scene.frame_set(1)
scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = 1200
scene.render.resolution_y = 760
scene.render.resolution_percentage = 100
scene.render.image_settings.file_format = "PNG"

gun = bpy.data.objects["CTRL_Weapon_Motion"]
rig = bpy.data.objects["RIG_Tactical_Hands"]
arm_mesh = bpy.data.objects["FP_Tactical_Hands_CleanupMesh"]
right_contact = bpy.data.objects["CONTACT_Right_TriggerGrip"]
left_contact = bpy.data.objects["CONTACT_Left_SupportGrip"]

arm_mat = material("QA_Arms", (0.08, 0.72, 1.0), 0.18)
right_mat = material("QA_RightChain", (1.0, 0.16, 0.05), 1.2)
left_mat = material("QA_LeftChain", (0.05, 0.42, 1.0), 1.0)
contact_mat = material("QA_TriggerContact", (1.0, 0.02, 0.48), 2.0)

arm_mesh.data.materials.clear()
arm_mesh.data.materials.append(arm_mat)

diagnostics = []
for side, mat, contact in (("r", right_mat, right_contact),
                           ("l", left_mat, left_contact)):
    points = list(arm_chain(side)) + [contact.matrix_world.translation]
    for index, point in enumerate(points):
        diagnostics.append(sphere("QA_%s_Joint_%d" % (side, index), point,
                                  0.026 if index < 4 else 0.038, mat if index < 4 else contact_mat))
    for index in range(len(points) - 1):
        diagnostics.append(segment("QA_%s_Segment_%d" % (side, index),
                                   points[index], points[index + 1], 0.010, mat))

index_tip = bone_point(rig, "c_index3.r", True)
diagnostics.append(sphere("QA_RightIndexTip", index_tip, 0.018, contact_mat))
diagnostics.append(segment("QA_RightIndexToContact", index_tip,
                           right_contact.matrix_world.translation, 0.006, contact_mat))

camera_data = bpy.data.cameras.new("CAM_TriggerQA")
camera = bpy.data.objects.new("CAM_TriggerQA", camera_data)
scene.collection.objects.link(camera)
scene.camera = camera
camera_data.sensor_width = 36.0
camera_data.clip_start = 0.02

axes = gun.matrix_world.to_3x3()
right = (axes @ Vector((1.0, 0.0, 0.0))).normalized()
back = (axes @ Vector((0.0, 1.0, 0.0))).normalized()
up = (axes @ Vector((0.0, 0.0, 1.0))).normalized()
trigger = right_contact.matrix_world.translation

# Close view from the player's right side. The magenta sphere is the authored
# trigger contact, making a wrong target immediately obvious against the mesh.
for obj in diagnostics:
    obj.hide_render = not obj.name.endswith("Joint_4")
    if obj.name.endswith("Joint_4"):
        obj.scale = (0.30, 0.30, 0.30)
arm_mesh.hide_render = False
# Low/right inspection angle keeps the forearm behind the glove instead of letting
# its armor shell occlude the trigger guard in a level side view.
camera.location = trigger - right * 0.72 + back * 0.08 - up * 0.26
camera_data.lens = 66.0
point_at(camera, trigger)
trigger_path = OUTPUT + "/" + QA_SLUG + "_trigger_side.png"
scene.render.filepath = trigger_path
bpy.ops.render.render(write_still=True)

# Wider view with luminous shoulder-elbow-wrist-palm-contact chains and bright arms.
for obj in diagnostics:
    obj.hide_render = False
    obj.scale = (1.0, 1.0, 1.0)
arm_mesh.hide_render = False
center = gun.matrix_world.translation + back * -0.05
camera.location = center - right * 1.55 + back * 0.38 + up * 0.52
camera_data.lens = 55.0
point_at(camera, center)
arms_path = OUTPUT + "/" + QA_SLUG + "_arms.png"
scene.render.filepath = arms_path
bpy.ops.render.render(write_still=True)

result = {
    "trigger_side": trigger_path,
    "arms": arms_path,
    "right_chain": [list(point) for point in arm_chain("r")]
                   + [list(right_contact.matrix_world.translation)],
    "left_chain": [list(point) for point in arm_chain("l")]
                  + [list(left_contact.matrix_world.translation)],
}
