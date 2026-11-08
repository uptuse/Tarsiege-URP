"""Cut down and conform the marked outer chest/rib plates to the Kite torso."""

from pathlib import Path
import statistics

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree


REPO = Path("/Users/koshy/Tarsiege-URP")
OUT_BLEND = REPO / "Tools/blender/generated/hunter/SK_Kite_Roamer80_UpperUnified_ConformalTorsoV2.blend"
OUT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/roamer80-conformal-torso-v2"
BODY_NAME = "HunterOriginalHead_Body"
TARGETS = (
    "HunterParity_Plate_Chest_L",
    "HunterParity_Plate_Chest_R",
    "HunterParity_Plate_Rib_L",
    "HunterParity_Plate_Rib_R",
)
INNER_OFFSET = 0.0020
OUTER_OFFSET = 0.0050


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


def percentile(values, fraction):
    ordered = sorted(values)
    position = (len(ordered) - 1) * fraction
    lo = int(position)
    hi = min(lo + 1, len(ordered) - 1)
    blend = position - lo
    return ordered[lo] * (1.0 - blend) + ordered[hi] * blend


def smoothstep(value):
    value = max(0.0, min(1.0, value))
    return value * value * (3.0 - 2.0 * value)


def archive_object(source):
    backup = source.copy()
    backup.data = source.data.copy()
    backup.name = f"{source.name}_PreConformArchive"
    archive.objects.link(backup)
    backup.hide_render = True
    backup.hide_viewport = True
    backup["archive_role"] = "Pre-conform outer torso plate"
    return backup


report = {}
for name in TARGETS:
    plate = bpy.data.objects[name]
    archive_object(plate)
    inverse = plate.matrix_world.inverted()

    samples = []
    for vertex in plate.data.vertices:
        world = plate.matrix_world @ vertex.co
        nearest = body_bvh.find_nearest(world)
        if nearest is None:
            raise RuntimeError(f"No torso surface found for {name} vertex {vertex.index}")
        point, normal, _face, distance = nearest
        # BVH normals follow mesh winding. Force them away from the torso axis so
        # the armor offset never gets accidentally driven inside the body.
        radial = Vector((point.x, point.y, 0.0))
        if radial.length_squared > 1e-10 and normal.dot(radial) < 0.0:
            normal = -normal
        samples.append((point, normal.normalized(), distance))

    original_distances = [sample[2] for sample in samples]
    low = percentile(original_distances, 0.10)
    high = percentile(original_distances, 0.90)
    spread = max(high - low, 1e-7)

    for vertex, (point, normal, distance) in zip(plate.data.vertices, samples):
        depth_rank = smoothstep((distance - low) / spread)
        offset = INNER_OFFSET + (OUTER_OFFSET - INNER_OFFSET) * depth_rank
        vertex.co = inverse @ (point + normal * offset)
    plate.data.update()
    for polygon in plate.data.polygons:
        polygon.use_smooth = True
    plate["conform_target"] = BODY_NAME
    plate["conform_offset_mm"] = (INNER_OFFSET * 1000.0, OUTER_OFFSET * 1000.0)
    plate["conform_method"] = "Nearest torso surface, percentile-preserved thin shell"

    # Deterministic post-fit distance audit.
    fitted = []
    for vertex in plate.data.vertices:
        world = plate.matrix_world @ vertex.co
        nearest = body_bvh.find_nearest(world)
        if nearest:
            fitted.append(nearest[3] * 1000.0)
    report[name] = {
        "before_mm": {
            "median": statistics.median(original_distances) * 1000.0,
            "max": max(original_distances) * 1000.0,
        },
        "after_mm": {
            "min": min(fitted),
            "median": statistics.median(fitted),
            "max": max(fitted),
        },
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
    "archived_originals": [f"{name}_PreConformArchive" for name in TARGETS],
}
