"""Smooth the Hunter/Kite's underlying dark-to-green waist silhouette.

Run inside Blender with WaistBlendV4 open. Saves a new V5 derivative.
"""

from pathlib import Path

import bpy
from mathutils import Vector


BODY_NAME = "HunterOriginalHead_Body"
OUT_BLEND = Path(
    "/Users/koshy/Tarsiege-URP/Tools/blender/generated/hunter/"
    "SK_Hunter_OriginalTarget_TrueHead_LowerLegV2_QuadSmoothV3_WaistBlendV5.blend"
)
OUT_DIR = Path(
    "/Users/koshy/Tarsiege-URP/Artifacts/concepts/light-hunter-rescue/"
    "waist-body-blend-v5"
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
world = body.matrix_world.copy()
inverse = world.inverted()

# Desired outer contour: narrow dark waist flows continuously into the lower
# green hip surface. The former profile jumped from 120 mm to 152 mm in 20 mm.
outer_cap_by_height = [
    (1.005, 0.1490),
    (1.025, 0.1465),
    (1.045, 0.1430),
    (1.065, 0.1370),
    (1.085, 0.1295),
    (1.105, 0.1225),
    (1.120, 0.1200),
]

changed = 0
for vertex in body.data.vertices:
    point = world @ vertex.co
    if not (1.005 < point.z < 1.120 and 0.105 < abs(point.x) < 0.225):
        continue
    cap = keyed_curve(point.z, outer_cap_by_height)
    if abs(point.x) <= cap:
        continue
    side = 1.0 if point.x >= 0.0 else -1.0
    # Retain a small amount of the original relief while eliminating the shelf.
    point.x = side * (cap + (abs(point.x) - cap) * 0.10)
    vertex.co = inverse @ point
    changed += 1

body.data.update()
body["waist_body_revision"] = "V5: continuous dark-to-green side contour"
body["waist_body_vertices_adjusted"] = changed


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


camera = bpy.data.objects.get("WaistBodyReviewCamera")
if camera is None:
    camera_data = bpy.data.cameras.new("WaistBodyReviewCamera")
    camera = bpy.data.objects.new("WaistBodyReviewCamera", camera_data)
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
    look_at(light, (0.0, 0.0, 1.04))


ensure_light("WaistBodyReviewKey", (-1.8, -2.5, 1.8), 700, 2.2)
ensure_light("WaistBodyReviewFill", (1.8, -1.0, 1.2), 430, 2.0)
ensure_light("WaistBodyReviewRim", (0.0, 1.8, 1.5), 650, 1.5)

scene = bpy.context.scene
scene.render.engine = "BLENDER_EEVEE"
scene.render.image_settings.file_format = "PNG"
scene.render.film_transparent = False
scene.render.resolution_percentage = 100
scene.world.color = (0.002, 0.003, 0.004)

OUT_DIR.mkdir(parents=True, exist_ok=True)
OUT_BLEND.parent.mkdir(parents=True, exist_ok=True)


def render(name, location, target, ortho_scale, resolution):
    camera.location = location
    camera.data.ortho_scale = ortho_scale
    look_at(camera, target)
    scene.render.resolution_x, scene.render.resolution_y = resolution
    scene.render.filepath = str(OUT_DIR / f"{name}.png")
    bpy.ops.render.render(write_still=True)


render("front_full", (0.0, -3.2, 0.79), (0.0, 0.0, 0.79), 1.78, (700, 900))
render("front_waist", (0.0, -2.8, 1.04), (0.0, 0.0, 1.04), 0.46, (900, 760))
render("threequarter_waist", (1.75, -2.45, 1.04), (0.0, 0.0, 1.04), 0.48, (900, 760))

# A temporary unobstructed audit proves the underlying body contour is continuous.
audit_names = [
    "HunterPelvisParity_FittedYoke",
    "HunterPelvisParity_Belt",
    "HunterPelvisParity_Buckle",
    "HunterPelvisParity_BuckleInset",
    "HunterPelvisParity_FrontInsetCore",
    "HunterPelvisParity_FrontInsetFrame",
    "HunterPelvisParity_BackInsetCore",
    "HunterPelvisParity_BackInsetFrame",
]
visibility = {}
for object_name in audit_names:
    obj = bpy.data.objects.get(object_name)
    if obj:
        visibility[object_name] = obj.hide_render
        obj.hide_render = True
render("body_continuity_audit", (0.0, -2.8, 1.04), (0.0, 0.0, 1.04), 0.46, (900, 760))
for object_name, hidden in visibility.items():
    bpy.data.objects[object_name].hide_render = hidden

bpy.ops.wm.save_as_mainfile(filepath=str(OUT_BLEND))

result = {
    "output_blend": str(OUT_BLEND),
    "render_dir": str(OUT_DIR),
    "adjusted_vertices": changed,
}
