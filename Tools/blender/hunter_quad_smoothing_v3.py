"""Soften the Hunter/Kite lateral quadriceps silhouette.

Run inside Blender with the LowerLegV2 derivative open. Saves a new V3 blend.
"""

from pathlib import Path

import bpy
from mathutils import Vector


BODY_NAME = "HunterOriginalHead_Body"
OUT_BLEND = Path(
    "/Users/koshy/Tarsiege-URP/Tools/blender/generated/hunter/"
    "SK_Hunter_OriginalTarget_TrueHead_LowerLegV2_QuadSmoothV3.blend"
)
OUT_DIR = Path(
    "/Users/koshy/Tarsiege-URP/Artifacts/concepts/light-hunter-rescue/"
    "quad-smoothing-v3"
)


def smoothstep(a, b, value):
    t = max(0.0, min(1.0, (value - a) / (b - a)))
    return t * t * (3.0 - 2.0 * t)


def keyed_curve(value, keys):
    if value <= keys[0][0]:
        return keys[0][1]
    if value >= keys[-1][0]:
        return keys[-1][1]
    for (a, va), (b, vb) in zip(keys, keys[1:]):
        if a <= value <= b:
            t = smoothstep(a, b, value)
            return va + (vb - va) * t
    return keys[-1][1]


body = bpy.data.objects[BODY_NAME]
matrix = body.matrix_world.copy()
inverse = matrix.inverted()

# Only the outer half of each quadriceps moves. The curve removes the lateral
# corner at mid-thigh while keeping the hip attachment and knee width anchored.
x_scale_by_height = [
    (0.685, 1.00),
    (0.725, 0.97),
    (0.765, 0.91),
    (0.815, 0.84),
    (0.855, 0.84),
    (0.895, 0.93),
    (0.935, 1.00),
]
y_scale_by_height = [
    (0.695, 1.00),
    (0.760, 0.98),
    (0.825, 0.945),
    (0.875, 0.96),
    (0.930, 1.00),
]

changed = 0
for vertex in body.data.vertices:
    point = matrix @ vertex.co
    z = point.z
    if not (0.685 < z < 0.935 and 0.095 < abs(point.x) < 0.245):
        continue

    side = 1.0 if point.x >= 0.0 else -1.0
    x_center = side * 0.112
    outer_weight = smoothstep(0.100, 0.145, abs(point.x))
    height_scale = keyed_curve(z, x_scale_by_height)
    x_scale = 1.0 + (height_scale - 1.0) * outer_weight
    point.x = x_center + (point.x - x_center) * x_scale

    # A restrained depth adjustment rounds the front/side transition without
    # flattening the plate design or changing the inner thigh clearance.
    y_center = -0.030
    y_scale = keyed_curve(z, y_scale_by_height)
    point.y = y_center + (point.y - y_center) * (1.0 + (y_scale - 1.0) * outer_weight)

    vertex.co = inverse @ point
    changed += 1

body.data.update()
body["quad_revision"] = "V3: softened lateral quadriceps corner"
body["quad_vertices_adjusted"] = changed


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


camera = bpy.data.objects.get("QuadReviewCamera")
if camera is None:
    camera_data = bpy.data.cameras.new("QuadReviewCamera")
    camera = bpy.data.objects.new("QuadReviewCamera", camera_data)
    bpy.context.scene.collection.objects.link(camera)
camera.data.type = "ORTHO"
bpy.context.scene.camera = camera


def ensure_light(name, location, energy, size, target):
    light = bpy.data.objects.get(name)
    if light is None:
        data = bpy.data.lights.new(name, "AREA")
        light = bpy.data.objects.new(name, data)
        bpy.context.scene.collection.objects.link(light)
    light.location = location
    light.data.energy = energy
    light.data.shape = "DISK"
    light.data.size = size
    look_at(light, target)


ensure_light("QuadReviewKey", (-1.8, -2.5, 1.8), 700, 2.2, (0.0, 0.0, 0.82))
ensure_light("QuadReviewFill", (1.8, -1.0, 1.2), 430, 2.0, (0.0, 0.0, 0.82))
ensure_light("QuadReviewRim", (0.0, 1.8, 1.5), 650, 1.5, (0.0, 0.0, 0.82))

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
    "front_quad": ((0.0, -2.7, 0.82), (0.0, 0.0, 0.82), 0.56, (900, 760)),
    "threequarter_quad": ((1.7, -2.5, 0.82), (0.0, 0.0, 0.82), 0.58, (900, 760)),
    "side_quad": ((2.8, 0.0, 0.82), (0.0, -0.01, 0.82), 0.58, (900, 760)),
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
