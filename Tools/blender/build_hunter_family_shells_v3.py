import bpy
import bmesh
import collections
import json
import math
import os
from mathutils import Vector
from mathutils.kdtree import KDTree


ROOT = "/Users/koshy/Tarsiege-URP"
OUTPUT_BLEND = os.path.join(
    ROOT, "Tools/blender/generated/hunter/SK_Hunter_Light_GaleFamilyShellsV3.blend")
REPORT_PATH = os.path.join(
    ROOT, "Artifacts/reviews/light-family-shells-v3/build_report.json")
BODY_NAME = "Hunter_LOD0_BackWaistV1"
RIG_NAME = "root"

# Light uses the same construction language as Medium, but stays visibly thinner.
# Values are in the Hunter's centimeter-local mesh space (the rig converts to meters).
SHELL_SPECS = {
    "Chest": ("CMP_Light_LOD0_Chest", 1.20),
    "Abdomen": ("CMP_Light_LOD0_Abdomen", 0.62),
    "Shoulder_L": ("CMP_Light_LOD0_Shoulder_L", 0.95),
    "Shoulder_R": ("CMP_Light_LOD0_Shoulder_R", 0.95),
    "Pelvis": ("CMP_Light_LOD0_Pelvis", 0.62),
    "Thigh_L": ("CMP_Light_LOD0_Thigh_L", 0.78),
    "Thigh_R": ("CMP_Light_LOD0_Thigh_R", 0.78),
    "Knee_L": ("CMP_Light_LOD0_Knee_L", 0.72),
    "Knee_R": ("CMP_Light_LOD0_Knee_R", 0.72),
    "Shin_L": ("CMP_Light_LOD0_ShinFront_L", 0.66),
    "Shin_R": ("CMP_Light_LOD0_ShinFront_R", 0.66),
}


def current_mix_coordinates(obj):
    shape_keys = obj.data.shape_keys
    if shape_keys is None:
        return [v.co.copy() for v in obj.data.vertices]
    basis = shape_keys.key_blocks.get("Basis")
    coords = [point.co.copy() for point in basis.data]
    for key in shape_keys.key_blocks:
        if key == basis or abs(key.value) < 1e-8:
            continue
        for index, point in enumerate(key.data):
            coords[index] += (point.co - basis.data[index].co) * key.value
    return coords


def shell_modifiers(obj, rig, thickness, bevel_width=0.16):
    obj.modifiers.clear()
    # The exact component library pieces are already closed volumes. Solidify would
    # duplicate their cut caps and launch boundary vertices along cap normals. Offset
    # the existing closed surface directly for controlled, finite plate relief.
    obj.data.update()
    normals = [vertex.normal.copy() for vertex in obj.data.vertices]
    for vertex, normal in zip(obj.data.vertices, normals):
        vertex.co += normal * thickness

    bevel = obj.modifiers.new("Family edge softening", "BEVEL")
    bevel.width = bevel_width
    bevel.segments = 2
    bevel.limit_method = "ANGLE"
    bevel.angle_limit = math.radians(32.0)

    armature = obj.modifiers.new("Hunter_Rig", "ARMATURE")
    armature.object = rig
    armature.use_deform_preserve_volume = True


def assign_material(obj, material):
    obj.data.materials.clear()
    obj.data.materials.append(material)
    for polygon in obj.data.polygons:
        polygon.material_index = 0
        polygon.use_smooth = True


def copy_vertex_weights(source, target, old_to_new):
    for source_group in source.vertex_groups:
        target.vertex_groups.new(name=source_group.name)
    for old_index, new_index in old_to_new.items():
        source_vertex = source.data.vertices[old_index]
        for membership in source_vertex.groups:
            group_name = source.vertex_groups[membership.group].name
            target.vertex_groups[group_name].add([new_index], membership.weight, "REPLACE")


def create_subset_object(source, name, selected_face_indices, coordinates, collection):
    selected = [source.data.polygons[index] for index in selected_face_indices]
    used_vertices = sorted({vertex for poly in selected for vertex in poly.vertices})
    old_to_new = {old: new for new, old in enumerate(used_vertices)}
    vertices = [coordinates[index] for index in used_vertices]
    faces = [[old_to_new[index] for index in poly.vertices] for poly in selected]

    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    obj.parent = source.parent
    obj.matrix_parent_inverse = source.matrix_parent_inverse.copy()
    obj.matrix_basis = source.matrix_basis.copy()

    # Preserve UVs face-for-face so the existing PBR texture language remains usable.
    for source_uv in source.data.uv_layers:
        target_uv = mesh.uv_layers.new(name=source_uv.name)
        for new_poly, old_poly in zip(mesh.polygons, selected):
            for new_loop_index, old_loop_index in zip(new_poly.loop_indices, old_poly.loop_indices):
                target_uv.data[new_loop_index].uv = source_uv.data[old_loop_index].uv

    copy_vertex_weights(source, obj, old_to_new)
    return obj


body = bpy.data.objects.get(BODY_NAME)
rig = bpy.data.objects.get(RIG_NAME)
if body is None or rig is None:
    raise RuntimeError("V2 Hunter body or rig is missing")

native_material = bpy.data.materials.get("FAMILY_Hunter_Gale_NativePBR")
if native_material is None:
    raise RuntimeError("Hunter family PBR material is missing")

# The source neck UV island is deliberately dark because it represents exposed flex
# fabric.  Reusing it on a new armor gorget makes the fitted geometry look like the old
# faceted neck again.  Preserve the source normal/roughness/metallic graph, but give the
# gorget the median painted-armor color sampled from the upper chest.
collar_material = bpy.data.materials.get("FAMILY_Hunter_Gale_UpperArmorGorget")
if collar_material is None:
    collar_material = native_material.copy()
    collar_material.name = "FAMILY_Hunter_Gale_UpperArmorGorget"
principled = next(
    (node for node in collar_material.node_tree.nodes
     if node.bl_idname == "ShaderNodeBsdfPrincipled"), None)
if principled is None:
    raise RuntimeError("Hunter family PBR material has no Principled shader")
base_input = principled.inputs.get("Base Color")
for link in list(base_input.links):
    collar_material.node_tree.links.remove(link)
base_input.default_value = (0.453, 0.588, 0.516, 1.0)
# The original neck tangent-space normal is a deep pleated-fabric pattern.  On armor it
# recreates the exact radial/faceted artifact this gorget is meant to eliminate, so the
# collar uses its actual smoothed geometry for normals while retaining the PBR response.
normal_input = principled.inputs.get("Normal")
for link in list(normal_input.links):
    collar_material.node_tree.links.remove(link)

# Correct the native Light neck rather than masking it with a second object.  The lower
# sub-neck fans far wider than the Medium/Heavy neck seal; a smooth, weight-masked radial
# compression makes the existing continuous surface read as a fitted flex gasket.
pre_neck_coords = current_mix_coordinates(body)
neck_fix = body.data.shape_keys.key_blocks.get("FamilyNeckTransition_V3")
if neck_fix is None:
    neck_fix = body.shape_key_add(name="FamilyNeckTransition_V3", from_mix=False)
basis = body.data.shape_keys.key_blocks["Basis"]
subneck_group = body.vertex_groups.get("c_subneck_1.x")
neck_group = body.vertex_groups.get("neck.x")
if subneck_group is None or neck_group is None:
    raise RuntimeError("Neck weighting groups are missing")

def group_weight(group, vertex_index):
    try:
        return group.weight(vertex_index)
    except RuntimeError:
        return 0.0

neck_changed = 0
for index, coordinate in enumerate(pre_neck_coords):
    influence = max(
        group_weight(subneck_group, index), group_weight(neck_group, index))
    vertical = max(0.0, min(1.0, (153.0 - coordinate.z) / 11.0))
    # Smoothstep prevents a shelf where the corrected region meets the helmet seal.
    vertical = vertical * vertical * (3.0 - 2.0 * vertical)
    mask = influence * vertical
    target = coordinate.copy()
    if mask > 1e-5 and abs(coordinate.x) <= 14.0 and 141.5 <= coordinate.z <= 153.5:
        target.x *= 1.0 - 0.18 * mask
        center_y = -4.15
        target.y = center_y + (target.y - center_y) * (1.0 - 0.11 * mask)
        neck_changed += 1
    neck_fix.data[index].co = basis.data[index].co + (target - coordinate)
neck_fix.value = 1.0

# Keep the source and all earlier experiments intact but hidden.
for obj in bpy.context.scene.objects:
    if obj.type == "MESH" and obj != body:
        obj.hide_render = True
body.hide_render = False

shell_collection = bpy.data.collections.new("FAMILY_V3_CONFORMAL_SHELLS")
bpy.context.scene.collection.children.link(shell_collection)

# Components were extracted from exact source vertices. Recover those correspondences
# deterministically, then copy the current V2 mixed coordinates by vertex identity.
# This avoids nearest-surface ambiguity at the armpits, crotch, and opposing plate faces.
coords = current_mix_coordinates(body)
basis_coords = [point.co.copy() for point in body.data.shape_keys.key_blocks["Basis"].data]
vertex_tree = KDTree(len(basis_coords))
for index, coordinate in enumerate(basis_coords):
    vertex_tree.insert(coordinate, index)
vertex_tree.balance()

shells = []
snap_stats = {}
for label, (component_name, thickness) in SHELL_SPECS.items():
    source = bpy.data.objects.get(component_name)
    if source is None:
        raise RuntimeError(f"Missing exact Light component {component_name}")
    shell_name = "FAMILYV3_" + label
    shell = bpy.data.objects.new(shell_name, source.data.copy())
    shell_collection.objects.link(shell)
    copy_vertex_weights(
        source, shell, {index: index for index in range(len(source.data.vertices))})
    world_location, world_rotation, world_scale = body.matrix_world.decompose()
    shell.location = world_location
    shell.rotation_mode = "QUATERNION"
    shell.rotation_quaternion = world_rotation
    shell.scale = world_scale
    shell.matrix_world = shell.matrix_basis.copy()

    distances = []
    for vertex in shell.data.vertices:
        hit, body_index, distance = vertex_tree.find(vertex.co)
        if distance > 1.5:
            raise RuntimeError(
                f"Exact correspondence failed on {shell.name}: {distance:.4f} cm")
        vertex.co = coords[body_index]
        distances.append(distance)
    shell_modifiers(shell, rig, thickness)
    assign_material(shell, native_material)
    shell.hide_render = False
    shell.hide_set(False)
    shells.append(shell)
    snap_stats[shell.name] = {
        "vertices": len(distances),
        "median_snap_cm": sorted(distances)[len(distances) // 2],
        "max_snap_cm": max(distances),
        "thickness_cm": thickness,
    }

body["family_shell_version"] = "V3"
body["family_shell_construction"] = (
    "Exact Light component surfaces shrink-fitted to V2, then outward-solidified and beveled; "
    "native neck transition compressed with a continuous weighted shape correction."
)

os.makedirs(os.path.dirname(REPORT_PATH), exist_ok=True)
report = {
    "source": bpy.data.filepath,
    "output": OUTPUT_BLEND,
    "base_body": BODY_NAME,
    "shells": [obj.name for obj in shells],
    "neck_vertices_adjusted": neck_changed,
    "snap_stats": snap_stats,
}
with open(REPORT_PATH, "w", encoding="utf-8") as handle:
    json.dump(report, handle, indent=2)

bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)
result = report
