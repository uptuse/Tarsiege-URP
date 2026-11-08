"""Blend the green fitted yoke into the Hunter/Kite dark waist contour.

Run inside Blender with QuadSmoothV3 open. Saves a new V4 derivative.
"""

from pathlib import Path

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree


BODY_NAME = "HunterOriginalHead_Body"
YOKE_NAME = "HunterPelvisParity_FittedYoke"
OUT_BLEND = Path(
    "/Users/koshy/Tarsiege-URP/Tools/blender/generated/hunter/"
    "SK_Hunter_OriginalTarget_TrueHead_LowerLegV2_QuadSmoothV3_WaistBlendV4.blend"
)
OUT_DIR = Path(
    "/Users/koshy/Tarsiege-URP/Artifacts/concepts/light-hunter-rescue/"
    "waist-yoke-blend-v4"
)


def smoothstep(a, b, value):
    t = max(0.0, min(1.0, (value - a) / (b - a)))
    return t * t * (3.0 - 2.0 * t)


body = bpy.data.objects[BODY_NAME]
yoke = bpy.data.objects[YOKE_NAME]
depsgraph = bpy.context.evaluated_depsgraph_get()
evaluated_body = body.evaluated_get(depsgraph)
body_mesh = evaluated_body.to_mesh()
body_vertices = [body.matrix_world @ vertex.co for vertex in body_mesh.vertices]
body_polygons = [polygon.vertices[:] for polygon in body_mesh.polygons]
body_bvh = BVHTree.FromPolygons(body_vertices, body_polygons, all_triangles=False)

yoke_world = yoke.matrix_world.copy()
yoke_inverse = yoke_world.inverted()
changed = 0

for vertex in yoke.data.vertices:
    point = yoke_world @ vertex.co
    side_weight = smoothstep(0.105, 0.148, abs(point.x))
    if side_weight <= 0.0:
        continue

    nearest = body_bvh.find_nearest(point)
    if nearest is None:
        continue
    surface_point, _surface_normal, _index, _distance = nearest
    separation = point - surface_point
    if separation.length < 1.0e-6:
        separation = Vector((1.0 if point.x >= 0.0 else -1.0, 0.0, 0.0))
    target = surface_point + separation.normalized() * 0.0038

    # Conform strongly at the side termination while retaining the authored front.
    blend = 0.88 * side_weight
    point = point.lerp(target, blend)

    # The former yoke projected 10–22 mm beyond the waist. Keep only a subtle
    # 1–3 mm armor lip so green and dark read as one continuous shell.
    cap = 0.1545
    if abs(point.x) > cap:
        point.x = (1.0 if point.x >= 0.0 else -1.0) * (
            cap + (abs(point.x) - cap) * 0.12
        )

    vertex.co = yoke_inverse @ point
    changed += 1

evaluated_body.to_mesh_clear()
yoke.data.update()
yoke["waist_revision"] = "V4: side-conformed fitted yoke"
yoke["waist_vertices_adjusted"] = changed


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


camera = bpy.data.objects.get("WaistReviewCamera")
if camera is None:
    camera_data = bpy.data.cameras.new("WaistReviewCamera")
    camera = bpy.data.objects.new("WaistReviewCamera", camera_data)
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
    look_at(light, (0.0, 0.0, 1.0))


ensure_light("WaistReviewKey", (-1.8, -2.5, 1.8), 700, 2.2)
ensure_light("WaistReviewFill", (1.8, -1.0, 1.2), 430, 2.0)
ensure_light("WaistReviewRim", (0.0, 1.8, 1.5), 650, 1.5)

scene = bpy.context.scene
scene.render.engine = "BLENDER_EEVEE"
scene.render.image_settings.file_format = "PNG"
scene.render.film_transparent = False
scene.render.resolution_percentage = 100
scene.world.color = (0.002, 0.003, 0.004)

OUT_DIR.mkdir(parents=True, exist_ok=True)
OUT_BLEND.parent.mkdir(parents=True, exist_ok=True)

views = {
    "front_full": ((0.0, -3.2, 0.79), (0.0, 0.0, 0.79), 1.78, (700, 900)),
    "front_waist": ((0.0, -2.8, 1.01), (0.0, 0.0, 1.01), 0.48, (900, 760)),
    "threequarter_waist": ((1.75, -2.45, 1.01), (0.0, 0.0, 1.01), 0.50, (900, 760)),
    "side_waist": ((2.8, 0.0, 1.01), (0.0, -0.01, 1.01), 0.50, (900, 760)),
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
    "adjusted_vertices": changed,
}
