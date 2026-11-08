"""Replace the wrist-only mesh in the active hand-cleanup .blend with full arms.

Run through Blender MCP's background/CLI execution against each generated cleanup
file. The authored weapon, IK controls, palm controls, animation, and camera remain
untouched; only the skinned Tactical mesh datablock is replaced.
"""

import bpy
import bmesh
import os


PROJECT = "/Users/koshy/Tarsiege-URP"
ARM_FBX = PROJECT + "/Assets/FaxLab3D/SciFiRobotCharactersPack/Models/SK_Tactical.fbx"

FINGER_PREFIXES = ("c_index", "c_middle", "c_ring", "c_pinky", "c_thumb")
HIDDEN_SLEEVE_LENGTH = 0.32


def extract_extended_forearms(mesh_object, armature):
    group_names = {group.index: group.name.lower() for group in mesh_object.vertex_groups}
    wrists = {
        side: armature.matrix_world @ armature.data.bones[f"hand.{side}"].head_local
        for side in ("l", "r")
    }
    mesh_object.data = mesh_object.data.copy()
    bm = bmesh.new()
    bm.from_mesh(mesh_object.data)
    deform = bm.verts.layers.deform.active
    remove = []
    for vert in bm.verts:
        weights = vert[deform].items() if deform is not None else ()
        finger = any(
            weight > 0.025
            and group_names.get(group, "").startswith(FINGER_PREFIXES)
            for group, weight in weights
        )
        forearm = any(
            weight > 0.025 and (
                "forearm_" in group_names.get(group, "")
                or "hand." in group_names.get(group, "")
            )
            for group, weight in weights
        )
        within_hidden_sleeve = min(
            (mesh_object.matrix_world @ vert.co - wrist).length
            for wrist in wrists.values()
        ) < HIDDEN_SLEEVE_LENGTH
        if not (finger or (forearm and within_hidden_sleeve)):
            remove.append(vert)
    bmesh.ops.delete(bm, geom=remove, context="VERTS")

    # The extended forearms terminate below the first-person camera. Seal that hidden
    # seam so an extreme FOV or animation can never reveal a hollow backface.
    boundary = [edge for edge in bm.edges if edge.is_boundary]
    if boundary:
        filled = bmesh.ops.holes_fill(bm, edges=boundary, sides=0).get("faces", [])
        if filled:
            bmesh.ops.recalc_face_normals(bm, faces=filled)

    bm.to_mesh(mesh_object.data)
    bm.free()
    mesh_object.data.update()
    return len(mesh_object.data.vertices)


def open_boundary_edges(mesh):
    bm = bmesh.new()
    bm.from_mesh(mesh)
    count = sum(1 for edge in bm.edges if edge.is_boundary)
    bm.free()
    return count


def upgrade_current_file():
    old_mesh = bpy.data.objects.get("FP_Tactical_Hands_CleanupMesh")
    rig = bpy.data.objects.get("RIG_Tactical_Hands")
    if old_mesh is None or rig is None:
        raise RuntimeError("Cleanup mesh or Tactical rig missing in " + bpy.data.filepath)

    old_materials = list(old_mesh.data.materials)
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=ARM_FBX, use_anim=False)
    imported = [obj for obj in bpy.data.objects if obj not in before]
    source_mesh = next(
        obj for obj in imported
        if obj.type == "MESH" and obj.name.startswith("Tactical_LOD0")
    )
    source_rig = next(obj for obj in imported if obj.type == "ARMATURE")

    vertex_count = extract_extended_forearms(source_mesh, source_rig)
    source_group_names = [group.name for group in source_mesh.vertex_groups]
    source_weights = [
        [(membership.group, membership.weight) for membership in vertex.groups]
        for vertex in source_mesh.data.vertices
    ]
    replacement_data = source_mesh.data.copy()
    replacement_data.name = "FP_Tactical_Hands_ExtendedForearms_CleanupMesh"
    replacement_data.materials.clear()
    for material in old_materials:
        replacement_data.materials.append(material)

    old_data = old_mesh.data
    old_mesh.data = replacement_data
    old_mesh.vertex_groups.clear()
    for group_name in source_group_names:
        old_mesh.vertex_groups.new(name=group_name)
    # Vertex-group membership belongs to the Object API even though the deform layer
    # rides with the mesh. Assigning a copied Mesh datablock to another Object does not
    # reliably expose those memberships, so transfer them explicitly before removing
    # the imported source object.
    for vertex_index, memberships in enumerate(source_weights):
        for group_index, weight in memberships:
            old_mesh.vertex_groups[group_index].add(
                [vertex_index], weight, "REPLACE"
            )
    old_mesh.name = "FP_Tactical_Hands_CleanupMesh"

    for obj in imported:
        bpy.data.objects.remove(obj, do_unlink=True)
    if old_data.users == 0:
        bpy.data.meshes.remove(old_data)

    readme = bpy.data.texts.get("README_HAND_RIG.txt")
    note = (
        "\nArm geometry: extended forearms terminate below the gameplay camera. "
        "Their hidden seams are sealed and are not intended to enter frame.\n"
    )
    if readme is not None:
        current = readme.as_string()
        current = current.replace(
            "\nArm geometry: complete forearms and upper arms extend behind the gameplay "
            "camera. Shoulder seams are sealed but are not intended to enter frame.\n",
            "",
        )
        if "Arm geometry: extended forearms" not in current:
            current += note
        readme.clear()
        readme.write(current)

    bpy.context.view_layer.update()
    boundary_count = open_boundary_edges(old_mesh.data)
    bpy.ops.wm.save_as_mainfile(filepath=bpy.data.filepath)
    return {
        "file": bpy.data.filepath,
        "mesh": old_mesh.name,
        "vertices": vertex_count,
        "open_boundary_edges": boundary_count,
        "armature_modifier": next(
            (modifier.object.name for modifier in old_mesh.modifiers
             if modifier.type == "ARMATURE" and modifier.object is not None),
            None,
        ),
        "materials": [material.name for material in old_mesh.data.materials],
        "weighted_vertices": sum(
            1 for vertex in old_mesh.data.vertices if len(vertex.groups) > 0
        ),
    }


result = upgrade_current_file()
