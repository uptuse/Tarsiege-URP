"""Rebuild marked pillow plates as clean, body-conformal armor shells."""

from pathlib import Path
import statistics

import bmesh
import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree


REPO = Path("/Users/koshy/Tarsiege-URP")
OUT_BLEND = REPO / "Tools/blender/generated/hunter/SK_Kite_Roamer80_UpperUnified_ConformalTorsoV3.blend"
OUT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/roamer80-conformal-torso-v3"
BODY_NAME = "HunterOriginalHead_Body"
TARGETS = (
    "HunterParity_Plate_Chest_L",
    "HunterParity_Plate_Chest_R",
    "HunterParity_Plate_Rib_L",
    "HunterParity_Plate_Rib_R",
)
SHELL_OFFSET = 0.0045  # world meters; outward face


body = bpy.data.objects[BODY_NAME]
depsgraph = bpy.context.evaluated_depsgraph_get()
evaluated_body = body.evaluated_get(depsgraph)
body_mesh = evaluated_body.to_mesh()
body_vertices = [body.matrix_world @ vertex.co for vertex in body_mesh.vertices]
body_faces = [polygon.vertices[:] for polygon in body_mesh.polygons]
body_bvh = BVHTree.FromPolygons(body_vertices, body_faces, all_triangles=False)

archive = bpy.data.collections.get("Hunter_Conform_Archive")
if archive is None:
    archive = bpy.data.collections.new("Hunter_Conform_Archive")
    bpy.context.scene.collection.children.link(archive)


def archive_object(source):
    backup = source.copy()
    backup.data = source.data.copy()
    backup.name = f"{source.name}_PreConformArchive"
    archive.objects.link(backup)
    backup.hide_render = True
    backup.hide_viewport = True
    backup["archive_role"] = "Pre-conform closed pillow plate"


report = {}
for name in TARGETS:
    plate = bpy.data.objects[name]
    archive_object(plate)
    is_chest = "Chest" in name
    side = 1.0 if name.endswith("_L") else -1.0
    outward = Vector((0.0, -1.0, 0.0)) if is_chest else Vector((0.32 * side, -1.0, 0.0)).normalized()
    normal_matrix = plate.matrix_world.to_3x3().inverted().transposed()

    # A plate imported as a closed rounded solid has two surface layers. Keep
    # only the layer facing away from the torso; the discarded inward layer is
    # what folded and produced the crumpled V2 result.
    mesh = plate.data
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.normal_update()
    original_face_count = len(bm.faces)
    remove = []
    for face in bm.faces:
        world_normal = (normal_matrix @ face.normal).normalized()
        if world_normal.dot(outward) <= 0.06:
            remove.append(face)
    bmesh.ops.delete(bm, geom=remove, context="FACES")
    loose_edges = [edge for edge in bm.edges if not edge.link_faces]
    loose_verts = [vert for vert in bm.verts if not vert.link_faces]
    if loose_edges:
        bmesh.ops.delete(bm, geom=loose_edges, context="EDGES")
    if loose_verts:
        bmesh.ops.delete(bm, geom=loose_verts, context="VERTS")
    bm.to_mesh(mesh)
    bm.free()
    mesh.update()

    inverse = plate.matrix_world.inverted()
    before = []
    for vertex in mesh.vertices:
        world = plate.matrix_world @ vertex.co
        nearest = body_bvh.find_nearest(world)
        if nearest is None:
            raise RuntimeError(f"No torso hit for {name} vertex {vertex.index}")
        point, normal, _face, distance = nearest
        if normal.dot(outward) < 0.0:
            normal = -normal
        before.append(distance * 1000.0)
        vertex.co = inverse @ (point + normal.normalized() * SHELL_OFFSET)
    mesh.update()
    for polygon in mesh.polygons:
        polygon.use_smooth = True

    # Recreate a real thin armor volume from the clean conformal outer face.
    for modifier in list(plate.modifiers):
        if modifier.type in {"SOLIDIFY", "BEVEL"}:
            plate.modifiers.remove(modifier)
    solidify = plate.modifiers.new("Conformal plate thickness", "SOLIDIFY")
    solidify.thickness = 0.25  # local centimeters = 2.5 mm in world
    solidify.offset = -1.0
    solidify.use_even_offset = True
    bevel = plate.modifiers.new("Conformal plate edge roll", "BEVEL")
    bevel.width = 0.08  # local centimeters = 0.8 mm in world
    bevel.segments = 2

    after = []
    for vertex in mesh.vertices:
        nearest = body_bvh.find_nearest(plate.matrix_world @ vertex.co)
        if nearest:
            after.append(nearest[3] * 1000.0)
    plate["conform_method"] = "Outward face extraction + torso projection + inward solidify"
    plate["outer_offset_mm"] = SHELL_OFFSET * 1000.0
    report[name] = {
        "faces_before": original_face_count,
        "faces_after_surface_cut": len(mesh.polygons),
        "distance_before_mm": {"median": statistics.median(before), "max": max(before)},
        "outer_surface_after_mm": {"min": min(after), "median": statistics.median(after), "max": max(after)},
    }

evaluated_body.to_mesh_clear()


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
    "torso_front": ((0.0, -2.7, 1.34), (0.0, 0.0, 1.34), 0.82, (900, 900)),
    "torso_threequarter": ((1.75, -2.45, 1.34), (0.0, 0.0, 1.34), 0.84, (900, 900)),
    "torso_side": ((2.8, 0.0, 1.34), (0.0, 0.0, 1.34), 0.84, (900, 900)),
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
    "conform_report": report,
}
