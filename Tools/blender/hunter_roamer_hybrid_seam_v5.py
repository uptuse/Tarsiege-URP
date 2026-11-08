"""Bridge Kite's cut torso to the Roamer donor pelvis with a fitted flex seam."""

from pathlib import Path
import collections

import bpy
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree


REPO = Path("/Users/koshy/Tarsiege-URP")
OUT_BLEND = REPO / "Tools/blender/generated/hunter/SK_Kite_RoamerLowerBody_HybridV5.blend"
OUT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/roamer-lowerbody-hybrid-v5"
BODY_NAME = "HunterOriginalHead_Body"
DONOR_NAME = "Kite_Roamer_Donor_PelvisAndLegs"
RIG_NAME = "root"


body = bpy.data.objects[BODY_NAME]
donor = bpy.data.objects[DONOR_NAME]
rig = bpy.data.objects[RIG_NAME]

depsgraph = bpy.context.evaluated_depsgraph_get()
evaluated_body = body.evaluated_get(depsgraph)
body_mesh = evaluated_body.to_mesh()
body_world_vertices = [body.matrix_world @ vertex.co for vertex in body_mesh.vertices]
body_faces = [polygon.vertices[:] for polygon in body_mesh.polygons]
body_bvh = BVHTree.FromPolygons(body_world_vertices, body_faces, all_triangles=False)

# Identify the actual open donor cut, not a guessed horizontal band.
edge_faces = collections.Counter()
for polygon in donor.data.polygons:
    for edge_key in polygon.edge_keys:
        edge_faces[tuple(sorted(edge_key))] += 1
boundary_edges = [edge for edge, count in edge_faces.items() if count == 1]
boundary_ids = sorted({index for edge in boundary_edges for index in edge})

root_inverse = rig.matrix_world.inverted()
lower_world = {}
upper_world = {}
distances = []
for index in boundary_ids:
    point = donor.matrix_world @ donor.data.vertices[index].co
    nearest = body_bvh.find_nearest(point)
    if nearest is None:
        raise RuntimeError(f"No Kite waist surface found for donor boundary vertex {index}")
    target, _normal, _face, distance = nearest
    lower_world[index] = point
    upper_world[index] = target
    distances.append(distance)

evaluated_body.to_mesh_clear()

# Two matching rings connected edge-for-edge form a fitted transition collar.
index_map = {}
vertices = []
for source_index in boundary_ids:
    lower_index = len(vertices)
    vertices.append(root_inverse @ lower_world[source_index])
    upper_index = len(vertices)
    vertices.append(root_inverse @ upper_world[source_index])
    index_map[source_index] = (lower_index, upper_index)

faces = []
for a, b in boundary_edges:
    lower_a, upper_a = index_map[a]
    lower_b, upper_b = index_map[b]
    faces.append((lower_a, lower_b, upper_b, upper_a))

mesh = bpy.data.meshes.new("Kite_Roamer_WaistTransition_Mesh")
mesh.from_pydata(vertices, [], faces)
mesh.update()
transition = bpy.data.objects.new("Kite_Roamer_WaistTransition", mesh)
bpy.context.scene.collection.objects.link(transition)
transition.parent = rig
transition.matrix_parent_inverse = Matrix.Identity(4)
transition.location = (0.0, 0.0, 0.0)
transition.rotation_euler = (0.0, 0.0, 0.0)
transition.scale = (1.0, 1.0, 1.0)

material = bpy.data.materials.get("OriginalTarget_Flex")
if material is None:
    material = bpy.data.materials.new("Hybrid_Waist_Flex")
    material.use_nodes = True
    shader = material.node_tree.nodes.get("Principled BSDF")
    shader.inputs["Base Color"].default_value = (0.025, 0.045, 0.050, 1.0)
    shader.inputs["Metallic"].default_value = 0.12
    shader.inputs["Roughness"].default_value = 0.62
mesh.materials.append(material)

for polygon in mesh.polygons:
    polygon.use_smooth = True

# The seam behaves as a rigid pelvis-mounted gasket on the shared rig.
root_group = transition.vertex_groups.new(name="root.x")
root_group.add(list(range(len(mesh.vertices))), 1.0, "REPLACE")
armature = transition.modifiers.new("Kite shared rig", "ARMATURE")
armature.object = rig
solidify = transition.modifiers.new("Seam thickness", "SOLIDIFY")
solidify.thickness = 0.24  # centimeters under the root's 0.01 world scale
solidify.offset = 0.0
bevel = transition.modifiers.new("Seam edge softening", "BEVEL")
bevel.width = 0.10
bevel.segments = 2

transition["hybrid_role"] = "Fitted donor-to-torso waist seam"
transition["boundary_vertices"] = len(boundary_ids)
transition["median_fit_distance_mm"] = sorted(distances)[len(distances) // 2] * 1000.0
transition["max_fit_distance_mm"] = max(distances) * 1000.0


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
    "waist_front": ((0.0, -2.8, 1.04), (0.0, 0.0, 1.04), 0.56, (900, 760)),
    "waist_threequarter": ((1.8, -2.5, 1.04), (0.0, 0.0, 1.04), 0.58, (900, 760)),
    "waist_back": ((0.0, 2.8, 1.04), (0.0, 0.0, 1.04), 0.56, (900, 760)),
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
    "boundary_vertices": len(boundary_ids),
    "boundary_edges": len(boundary_edges),
    "median_fit_distance_mm": transition["median_fit_distance_mm"],
    "max_fit_distance_mm": transition["max_fit_distance_mm"],
}
