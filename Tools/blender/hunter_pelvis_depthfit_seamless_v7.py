"""Measured pelvis depth fit and seamless donor-to-Kite waist attachment."""

from pathlib import Path
import collections
import heapq
import math
import statistics

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree


REPO = Path("/Users/koshy/Tarsiege-URP")
OUT_BLEND = REPO / "Tools/blender/generated/hunter/SK_Kite_Roamer80_PelvisDepthFitV9.blend"
OUT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/roamer80-pelvis-depthfit-v9"
DONOR_NAME = "Kite_Roamer_Donor_PelvisAndLegs"
BODY_NAME = "HunterOriginalHead_Body"
TRANSITION_NAME = "Kite_Roamer_WaistTransition"
DEPTH_FACTOR = 0.76
FULL_START_Z = 0.88
TAPER_START_Z = 0.74
SEAM_BLEND_RADIUS = 0.085
SEAM_OFFSET = 0.0015


donor = bpy.data.objects[DONOR_NAME]
body = bpy.data.objects[BODY_NAME]

archive = bpy.data.collections.get("Hunter_PelvisFit_Archive")
if archive is None:
    archive = bpy.data.collections.new("Hunter_PelvisFit_Archive")
    bpy.context.scene.collection.children.link(archive)

# Preserve the entire pre-fit lower body and old transition for instant rollback.
donor_world = donor.matrix_world.copy()
donor_backup = donor.copy()
donor_backup.data = donor.data.copy()
donor_backup.name = f"{DONOR_NAME}_PreDepthFitArchive"
archive.objects.link(donor_backup)
donor_backup.matrix_parent_inverse = donor.matrix_parent_inverse.copy()
donor_backup.matrix_basis = donor.matrix_basis.copy()
donor_backup.matrix_world = donor_world
donor_backup.hide_render = True
donor_backup.hide_viewport = True
donor_backup["archive_role"] = "Pre measured pelvis-depth fit"

old_transition = bpy.data.objects.get(TRANSITION_NAME)
if old_transition is not None:
    for collection in list(old_transition.users_collection):
        collection.objects.unlink(old_transition)
    archive.objects.link(old_transition)
    old_transition.name = f"{TRANSITION_NAME}_PreDepthFitArchive"
    old_transition.hide_render = True
    old_transition.hide_viewport = True
    old_transition["archive_role"] = "Superseded shelf-forming waist transition"


def smoothstep(value):
    value = max(0.0, min(1.0, value))
    return value * value * (3.0 - 2.0 * value)


def percentile(values, fraction):
    ordered = sorted(values)
    position = (len(ordered) - 1) * fraction
    lo = int(position)
    hi = min(lo + 1, len(ordered) - 1)
    blend = position - lo
    return ordered[lo] * (1.0 - blend) + ordered[hi] * blend


def section_stats(obj, levels):
    points = [obj.matrix_world @ vertex.co for vertex in obj.data.vertices]
    result = {}
    for level in levels:
        band = [point.y for point in points if abs(point.z - level) <= 0.012]
        if band:
            front = percentile(band, 0.02)
            back = percentile(band, 0.98)
            result[level] = {"front": front, "back": back, "depth": back - front, "center": (front + back) * 0.5}
    return result


levels = (1.09, 1.05, 1.00, 0.95, 0.90, 0.85, 0.80, 0.75)
before_sections = section_stats(donor, levels)

# Sample the donor's own sectional centerline. Scaling each cross-section around
# that measured center preserves its front/rear curvature ratio and avoids
# shifting the legs forward or backward as a rigid block.
anchors = []
world_points = [donor.matrix_world @ vertex.co for vertex in donor.data.vertices]
for index in range(38):
    level = TAPER_START_Z + index * 0.01
    band = [point.y for point in world_points if abs(point.z - level) <= 0.014]
    if len(band) >= 6:
        anchors.append((level, (percentile(band, 0.02) + percentile(band, 0.98)) * 0.5))


def centerline_at(z):
    if not anchors:
        return -0.035
    if z <= anchors[0][0]:
        return anchors[0][1]
    if z >= anchors[-1][0]:
        return anchors[-1][1]
    for (za, ya), (zb, yb) in zip(anchors, anchors[1:]):
        if za <= z <= zb:
            t = (z - za) / max(zb - za, 1e-8)
            return ya * (1.0 - t) + yb * t
    return anchors[-1][1]


donor_inverse = donor.matrix_world.inverted()
for vertex in donor.data.vertices:
    world = donor.matrix_world @ vertex.co
    if world.z <= TAPER_START_Z:
        continue
    influence = 1.0 if world.z >= FULL_START_Z else smoothstep((world.z - TAPER_START_Z) / (FULL_START_Z - TAPER_START_Z))
    local_factor = 1.0 + (DEPTH_FACTOR - 1.0) * influence
    center = centerline_at(world.z)
    world.y = center + (world.y - center) * local_factor
    vertex.co = donor_inverse @ world
donor.data.update()

# Build the unchanged Kite torso surface used only for exact rim targets.
depsgraph = bpy.context.evaluated_depsgraph_get()
evaluated_body = body.evaluated_get(depsgraph)
body_mesh = evaluated_body.to_mesh()
body_vertices = [body.matrix_world @ vertex.co for vertex in body_mesh.vertices]
body_faces = [polygon.vertices[:] for polygon in body_mesh.polygons]
body_bvh = BVHTree.FromPolygons(body_vertices, body_faces, all_triangles=False)

# Find the true donor cut boundary and graph-distance every vertex from it.
edge_faces = collections.Counter()
adjacency = collections.defaultdict(list)
for edge in donor.data.edges:
    a, b = edge.vertices
    pa = donor.matrix_world @ donor.data.vertices[a].co
    pb = donor.matrix_world @ donor.data.vertices[b].co
    length = (pa - pb).length
    adjacency[a].append((b, length))
    adjacency[b].append((a, length))
for polygon in donor.data.polygons:
    for edge_key in polygon.edge_keys:
        edge_faces[tuple(sorted(edge_key))] += 1
boundary_edges = [edge for edge, count in edge_faces.items() if count == 1]
boundary_ids = sorted({index for edge in boundary_edges for index in edge})
if len(boundary_ids) != 46:
    raise RuntimeError(f"Unexpected donor waist boundary: {len(boundary_ids)} vertices")

distances = [math.inf] * len(donor.data.vertices)
queue = []
for index in boundary_ids:
    distances[index] = 0.0
    heapq.heappush(queue, (0.0, index))
while queue:
    distance, index = heapq.heappop(queue)
    if distance != distances[index]:
        continue
    if distance > SEAM_BLEND_RADIUS:
        continue
    for neighbor, length in adjacency[index]:
        candidate = distance + length
        if candidate < distances[neighbor]:
            distances[neighbor] = candidate
            heapq.heappush(queue, (candidate, neighbor))

boundary_world = {}
boundary_displacement = {}
for index in boundary_ids:
    point = donor.matrix_world @ donor.data.vertices[index].co
    nearest = body_bvh.find_nearest(point)
    if nearest is None:
        raise RuntimeError(f"No Kite surface found for donor rim vertex {index}")
    target, normal, _face, _distance = nearest
    radial = Vector((target.x, target.y, 0.0))
    if radial.length_squared > 1e-10 and normal.dot(radial) < 0.0:
        normal = -normal
    target = target + normal.normalized() * SEAM_OFFSET
    boundary_world[index] = point
    boundary_displacement[index] = target - point

# Smoothly distribute measured rim displacements into the donor surface instead
# of inserting a belt/collar object. Boundary vertices meet the torso exactly;
# the correction fades to zero over 8.5 cm of existing donor topology.
for vertex in donor.data.vertices:
    graph_distance = distances[vertex.index]
    if graph_distance > SEAM_BLEND_RADIUS:
        continue
    point = donor.matrix_world @ vertex.co
    ranked = sorted(boundary_ids, key=lambda index: (point - boundary_world[index]).length_squared)[:4]
    weighted = Vector((0.0, 0.0, 0.0))
    total = 0.0
    for index in ranked:
        distance_sq = (point - boundary_world[index]).length_squared
        weight = 1.0 / max(distance_sq, 1e-8)
        weighted += boundary_displacement[index] * weight
        total += weight
    displacement = weighted / total
    t = graph_distance / SEAM_BLEND_RADIUS
    influence = 1.0 - smoothstep(t)
    point += displacement * influence
    vertex.co = donor_inverse @ point

# Pin the actual open rim last so averaging cannot leave a visible hairline gap.
for index in boundary_ids:
    point = boundary_world[index] + boundary_displacement[index]
    donor.data.vertices[index].co = donor_inverse @ point
donor.data.update()
donor["pelvis_fit_depth_factor"] = DEPTH_FACTOR
donor["pelvis_fit_preserved_axes"] = "X width and all Z heights"
donor["waist_attachment"] = "Direct rim fit; no belt/collar transition object"

evaluated_body.to_mesh_clear()
after_sections = section_stats(donor, levels)


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


scene = bpy.context.scene
camera = bpy.data.objects["HybridReviewCamera"]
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
    "pelvis_side": ((3.0, 0.0, 0.94), (0.0, 0.0, 0.94), 0.62, (900, 900)),
    "pelvis_threequarter": ((1.8, -2.5, 0.96), (0.0, 0.0, 0.96), 0.68, (900, 900)),
    "pelvis_back_threequarter": ((1.8, 2.5, 0.96), (0.0, 0.0, 0.96), 0.68, (900, 900)),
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
    "depth_factor": DEPTH_FACTOR,
    "boundary_vertices_glued": len(boundary_ids),
    "before_sections": before_sections,
    "after_sections": after_sections,
}
