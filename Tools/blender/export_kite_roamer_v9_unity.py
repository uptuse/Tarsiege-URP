#!/usr/bin/env -S blender --background --python
"""Export the approved-for-review Kite/Roamer V9 candidate for Unity.

This script is intentionally non-destructive: it edits the in-memory Blender scene,
exports only the candidate rig and visible production meshes, and never saves the
source .blend. The existing SK_Hunter_PelvisParity.fbx remains the rollback asset.
"""

import os

import bpy
from mathutils import Euler


REPO = "/Users/koshy/Tarsiege-URP"
OUTPUT = os.path.join(
    REPO, "Assets", "Meshes", "Character",
    "SK_Kite_Roamer80_PelvisDepthFitV9.fbx")

ARMATURE = "root"
BODY_MESHES = {
    "HunterOriginalHead_Body",
    "HunterOriginalSource_Helmet",
}
PANEL_MESHES = {
    "HunterParity_Plate_Collar",
    "HunterParity_Plate_Chest_Core",
    "HunterParity_Plate_Abdomen_Upper",
    "HunterParity_Plate_Abdomen_Lower",
    "HunterParity_Plate_Scapula_L",
    "HunterParity_Plate_Scapula_R",
}
DONOR_MESHES = {"Kite_Roamer_Donor_PelvisAndLegs"}
EXPORT_MESHES = BODY_MESHES | PANEL_MESHES | DONOR_MESHES


def require_object(name, object_type=None):
    obj = bpy.data.objects.get(name)
    if obj is None:
        raise RuntimeError("Missing required V9 object: " + name)
    if object_type is not None and obj.type != object_type:
        raise RuntimeError(
            "%s must be %s, got %s" % (name, object_type, obj.type))
    return obj


def export_material(name):
    material = bpy.data.materials.get(name)
    if material is None:
        material = bpy.data.materials.new(name)
    return material


def assign_single_material(obj, material):
    obj.data.materials.clear()
    obj.data.materials.append(material)
    for polygon in obj.data.polygons:
        polygon.material_index = 0


def validate_skin(obj, armature):
    armature_modifiers = [m for m in obj.modifiers if m.type == "ARMATURE"]
    if not armature_modifiers:
        raise RuntimeError(obj.name + " has no Armature modifier")
    if any(modifier.object != armature for modifier in armature_modifiers):
        raise RuntimeError(obj.name + " is bound to a different armature")
    unweighted = [vertex.index for vertex in obj.data.vertices if not vertex.groups]
    if unweighted:
        raise RuntimeError(
            "%s has %d unweighted vertices" % (obj.name, len(unweighted)))


def main():
    armature = require_object(ARMATURE, "ARMATURE")
    meshes = [require_object(name, "MESH") for name in sorted(EXPORT_MESHES)]

    # Ensure a neutral export pose without changing the source file on disk.
    armature.data.pose_position = "REST"
    armature.animation_data_clear()
    for bone in armature.pose.bones:
        bone.rotation_mode = "XYZ"
        bone.rotation_euler = Euler((0.0, 0.0, 0.0), "XYZ")
        bone.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        bone.location = (0.0, 0.0, 0.0)
        bone.scale = (1.0, 1.0, 1.0)

    hunter_body = export_material("HunterBody")
    hunter_panel = export_material("HunterPanel")
    hunter_donor = export_material("HunterDonor")

    for obj in meshes:
        validate_skin(obj, armature)
        obj.hide_set(False)
        obj.hide_viewport = False
        obj.hide_render = False
        if obj.name in BODY_MESHES:
            assign_single_material(obj, hunter_body)
        elif obj.name in PANEL_MESHES:
            assign_single_material(obj, hunter_panel)
        else:
            assign_single_material(obj, hunter_donor)

    bpy.context.view_layer.update()
    bpy.ops.object.select_all(action="DESELECT")
    armature.hide_set(False)
    armature.hide_viewport = False
    armature.hide_render = False
    armature.select_set(True)
    for obj in meshes:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = armature

    os.makedirs(os.path.dirname(OUTPUT), exist_ok=True)
    bpy.ops.export_scene.fbx(
        filepath=OUTPUT,
        use_selection=True,
        apply_scale_options="FBX_SCALE_ALL",
        bake_space_transform=False,
        object_types={"ARMATURE", "MESH"},
        use_mesh_modifiers=True,
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
        primary_bone_axis="Y",
        secondary_bone_axis="X",
        armature_nodetype="NULL",
        bake_anim=False,
        path_mode="STRIP",
    )
    print({
        "exported": OUTPUT,
        "armature": armature.name,
        "bones": len(armature.data.bones),
        "meshes": sorted(EXPORT_MESHES),
    })


if __name__ == "__main__":
    main()
