#!/usr/bin/env python3
"""Build an A/B Light-from-Medium head feel test.

Option A keeps the current sculpted Hunter helmet. Option B replaces only the
Hunter polygons with the previously staged lightweight armor_m_helm donor and
uses the same restrained green / graphite / mint material language.
"""

from pathlib import Path
import math

import bpy
import bmesh
from mathutils import Matrix, Vector


ROOT = Path("/Users/koshy/Tarsiege-URP")
MASTER = ROOT / "Tools/blender/generated/light-from-medium/LIGHT_FROM_MEDIUM_5_VARIANTS.blend"
DONOR_OBJ = ROOT / "Tools/blender/generated/hunter/donors/armor_m_helm.obj"
OUT_BLEND = ROOT / "Tools/blender/generated/light-from-medium/LFM_V3_HUNTER_VS_DONOR_HEAD_FEEL_TEST.blend"
OUT_FBX = ROOT / "Assets/Meshes/Character/Candidates/LightFromMedium/SK_LightFromMedium_V3_DonorHeadFeelTest.fbx"
RENDER_DIR = ROOT / "Artifacts/concepts/light-from-medium/donor-head-feel-test"


def principled_material(name, color, metallic, roughness, emission=None):
    material = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    material.use_nodes = True
    material.diffuse_color = (*color, 1.0)
    nodes = material.node_tree.nodes
    shader = nodes.get("Principled BSDF")
    shader.inputs["Base Color"].default_value = (*color, 1.0)
    shader.inputs["Metallic"].default_value = metallic
    shader.inputs["Roughness"].default_value = roughness
    if emission is not None:
        emission_input = shader.inputs.get("Emission Color") or shader.inputs.get("Emission")
        strength_input = shader.inputs.get("Emission Strength")
        if emission_input:
            emission_input.default_value = (*emission, 1.0)
        if strength_input:
            strength_input.default_value = 7.0
    return material


def delete_hunter_head_polygons(body):
    head_slots = {
        index for index, material in enumerate(body.data.materials)
        if material and material.name == "LFM_HunterHead_GreenBlack_PBR"
    }
    if not head_slots:
        raise RuntimeError("Hunter head material slot was not found on V3.")
    mesh = body.data
    bm = bmesh.new()
    bm.from_mesh(mesh)
    doomed = [face for face in bm.faces if face.material_index in head_slots]
    bmesh.ops.delete(bm, geom=doomed, context="FACES")
    bm.to_mesh(mesh)
    bm.free()
    mesh.update()


def import_and_fit_donor(rig):
    before = set(bpy.data.objects)
    bpy.ops.wm.obj_import(
        filepath=str(DONOR_OBJ),
        forward_axis="NEGATIVE_Y",
        up_axis="Z",
    )
    imported = [
        obj for obj in bpy.data.objects
        if obj not in before and obj.type == "MESH"
    ]
    if len(imported) != 1:
        raise RuntimeError(f"Expected one donor mesh, got {len(imported)}")
    donor = imported[0]
    donor.name = "LFM_V3_DonorHelmet_LOD0"
    donor.data.name = "LFM_V3_DonorHelmet_LOD0_Mesh"

    # The donor was staged in the same centimeter convention as the armor.
    # Narrow it to a human helmet, shorten its crown, lower it into the collar,
    # and bias the shell forward enough to give the face a readable chin.
    for vertex in donor.data.vertices:
        point = vertex.co
        point.x *= .76
        point.y = point.y * .90 - 2.35
        point.z = 154.4 + (point.z - 159.5) * .84
    donor.data.update()

    green = principled_material(
        "LFM_DonorHelmet_TacticalGreen", (0.451, 0.584, 0.510), .34, .43)
    graphite = principled_material(
        "LFM_DonorHelmet_Graphite", (0.129, 0.137, 0.149), .22, .53)
    visor = principled_material(
        "LFM_DonorHelmet_MintVisor", (0.50, 0.94, 0.78), .08, .24,
        emission=(0.50, 0.94, 0.78))
    donor.data.materials.clear()
    for material in (green, graphite, visor):
        donor.data.materials.append(material)

    # Broad zones only. Coordinates below are the fitted coordinates, not the
    # donor's original 159.5--185 cm vertical range. The recessed horizontal
    # slit is the sole emissive read; the side band is graphite, and every
    # other face remains one green shell.
    for polygon in donor.data.polygons:
        center = polygon.center
        if center.y < -9.0 and 165.35 < center.z < 169.55:
            polygon.material_index = 2
        elif ((center.y < -5.8 and 164.55 < center.z < 170.45) or
              (abs(center.x) > 5.45 and 158.0 < center.z < 170.6)):
            polygon.material_index = 1
        else:
            polygon.material_index = 0
        polygon.use_smooth = True

    # The source is intentionally low-poly, but the reference read is a molded
    # shell rather than a faceted placeholder. A restrained bevel catches the
    # light while smooth normals remove triangle-strip zebraing.
    bevel = donor.modifiers.new("LFM donor molded edge cleanup", "BEVEL")
    bevel.width = .28
    bevel.segments = 2
    bevel.limit_method = "ANGLE"
    bevel.angle_limit = math.radians(34.0)

    donor.parent = rig
    donor.matrix_parent_inverse = Matrix.Identity(4)
    donor.location = (0.0, 0.0, 0.0)
    donor.rotation_euler = (0.0, 0.0, 0.0)
    donor.scale = (1.0, 1.0, 1.0)
    group = donor.vertex_groups.new(name="head.x")
    group.add(range(len(donor.data.vertices)), 1.0, "REPLACE")
    modifier = donor.modifiers.new("LFM donor head armature", "ARMATURE")
    modifier.object = rig
    donor["source_asset"] = str(DONOR_OBJ.relative_to(ROOT))
    donor["feel_test_role"] = "simple thin-slit donor helmet"
    donor["palette"] = "Tactical Gale green / graphite / mint visor"
    return donor


def point_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


def set_only_visible(names):
    names = set(names)
    for obj in bpy.data.objects:
        if obj.type == "MESH":
            obj.hide_render = obj.name not in names


def render_pair(hunter, donor_body, donor_head):
    RENDER_DIR.mkdir(parents=True, exist_ok=True)
    scene = bpy.context.scene
    scene.render.resolution_x = 900
    scene.render.resolution_y = 900
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"

    camera_data = bpy.data.cameras.new("LFM_DonorFeelTestCamera_Data")
    camera_data.lens = 66
    camera = bpy.data.objects.new("LFM_DonorFeelTestCamera", camera_data)
    scene.collection.objects.link(camera)
    scene.camera = camera

    outputs = []
    views = {
        "full_threequarter": ((1.05, -5.1, 1.14), (0.0, 0.0, .91)),
        "head_threequarter": ((.38, -.48, 1.69), (0.0, -.01, 1.65)),
        "head_profile": ((.60, -.01, 1.67), (0.0, -.01, 1.65)),
    }
    options = {
        "A_Hunter": (hunter,),
        "B_Donor": (donor_body, donor_head),
    }
    for option, visible in options.items():
        set_only_visible(obj.name for obj in visible)
        for view, (location, target) in views.items():
            camera.location = location
            point_at(camera, target)
            path = RENDER_DIR / f"{option}_{view}.png"
            scene.render.filepath = str(path)
            bpy.ops.render.render(write_still=True)
            outputs.append(str(path))
    return outputs


def export_donor(rig, body, donor):
    OUT_FBX.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    for obj in (rig, body, donor):
        obj.hide_set(False)
        obj.hide_viewport = False
        obj.select_set(True)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.export_scene.fbx(
        filepath=str(OUT_FBX),
        use_selection=True,
        object_types={"ARMATURE", "MESH"},
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_ALL",
        use_space_transform=True,
        bake_space_transform=False,
        add_leaf_bones=False,
        use_armature_deform_only=True,
        armature_nodetype="NULL",
        bake_anim=False,
        mesh_smooth_type="FACE",
        use_mesh_modifiers=True,
        path_mode="AUTO",
    )


def main():
    if Path(bpy.data.filepath).resolve() != MASTER.resolve():
        raise RuntimeError(f"Open the master blend first: {MASTER}")
    hunter = bpy.data.objects["LFM_V3_Recon_LOD0"]
    rig = bpy.data.objects["LFM_V3_Recon_Rig"]
    donor_body = hunter.copy()
    donor_body.data = hunter.data.copy()
    donor_body.name = "LFM_V3_DonorHead_LOD0"
    donor_body.data.name = "LFM_V3_DonorHead_LOD0_Mesh"
    hunter.users_collection[0].objects.link(donor_body)
    delete_hunter_head_polygons(donor_body)
    donor_body["head_option"] = "armor_m_helm donor"
    donor = import_and_fit_donor(rig)

    renders = render_pair(hunter, donor_body, donor)
    export_donor(rig, donor_body, donor)
    set_only_visible((donor_body.name, donor.name))
    bpy.ops.wm.save_as_mainfile(filepath=str(OUT_BLEND))
    print({
        "blend": str(OUT_BLEND),
        "fbx": str(OUT_FBX),
        "renders": renders,
        "donor_vertices": len(donor.data.vertices),
        "donor_faces": len(donor.data.polygons),
    })


if __name__ == "__main__":
    main()
