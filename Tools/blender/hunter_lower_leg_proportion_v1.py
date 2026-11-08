"""Create the first authored lower-leg proportion pass for the Hunter/Kite.

Run inside Blender with SK_Hunter_OriginalTarget_TrueHead.blend open.
The source blend is never overwritten.
"""

from pathlib import Path
import math

import bpy
from mathutils import Vector


OUT_BLEND = Path(
    "/Users/koshy/Tarsiege-URP/Tools/blender/generated/hunter/"
    "SK_Hunter_OriginalTarget_TrueHead_LowerLegV2.blend"
)
OUT_DIR = Path(
    "/Users/koshy/Tarsiege-URP/Artifacts/concepts/light-hunter-rescue/"
    "lower-leg-proportion-v2"
)
BODY_NAME = "HunterOriginalHead_Body"


def smoothstep(a, b, value):
    if a == b:
        return 0.0
    t = max(0.0, min(1.0, (value - a) / (b - a)))
    return t * t * (3.0 - 2.0 * t)


def keyed_curve(z, keys):
    if z <= keys[0][0]:
        return keys[0][1]
    if z >= keys[-1][0]:
        return keys[-1][1]
    for (za, va), (zb, vb) in zip(keys, keys[1:]):
        if za <= z <= zb:
            t = smoothstep(za, zb, z)
            return va + (vb - va) * t
    return keys[-1][1]


body = bpy.data.objects[BODY_NAME]

# The rectangular cuffs were an experiment. Keep them in this derivative for audit,
# but remove them from the visible/exportable design.
archived_cuffs = []
for name in ("HunterTarget_Plate_AnkleCuff_L", "HunterTarget_Plate_AnkleCuff_R"):
    obj = bpy.data.objects.get(name)
    if obj:
        obj.hide_render = True
        obj.hide_set(True)
        obj["design_status"] = "archived: replaced by continuous body-mesh ankle"
        archived_cuffs.append(name)

# Ankle: broaden decisively at the former cuff height, then blend into the shin.
# Calf: reduce only the bulging middle third, preserving the knee and ankle anchors.
ankle_x = [
    (0.105, 1.12),
    (0.125, 1.32),
    (0.155, 1.58),
    (0.195, 1.48),
    (0.235, 1.34),
    (0.285, 1.12),
    (0.315, 1.00),
]
ankle_y = [
    (0.105, 1.08),
    (0.135, 1.16),
    (0.170, 1.25),
    (0.220, 1.20),
    (0.275, 1.07),
    (0.315, 1.00),
]
calf_x = [
    (0.275, 1.00),
    (0.335, 0.91),
    (0.410, 0.80),
    (0.490, 0.82),
    (0.570, 0.92),
    (0.650, 1.00),
]
calf_y = [
    (0.275, 1.00),
    (0.345, 0.94),
    (0.430, 0.86),
    (0.510, 0.89),
    (0.650, 1.00),
]

# The original shin curves in depth. Scaling around this centerline preserves that
# authored S-curve instead of pulling the lower leg toward a fixed global axis.
y_center_keys = [
    (0.10, 0.010),
    (0.16, 0.025),
    (0.24, 0.050),
    (0.34, 0.066),
    (0.42, 0.054),
    (0.50, 0.016),
    (0.58, -0.016),
    (0.66, -0.022),
]

world = body.matrix_world.copy()
world_inv = world.inverted()

# The imported body object contains separate foot islands. Use only its largest
# connected component (body + legs) so the foot size remains the visual anchor.
adjacency = [[] for _ in body.data.vertices]
for edge in body.data.edges:
    a, b = edge.vertices
    adjacency[a].append(b)
    adjacency[b].append(a)
unvisited = set(range(len(body.data.vertices)))
components = []
while unvisited:
    seed = unvisited.pop()
    stack = [seed]
    component = {seed}
    while stack:
        current = stack.pop()
        for neighbor in adjacency[current]:
            if neighbor in unvisited:
                unvisited.remove(neighbor)
                component.add(neighbor)
                stack.append(neighbor)
    components.append(component)
main_component = max(components, key=len)

changed = 0
for vert in body.data.vertices:
    p = world @ vert.co
    z = p.z
    # Isolate the two legs; arms and torso never enter this central X corridor.
    if vert.index not in main_component or not (0.105 < z < 0.65 and 0.045 < abs(p.x) < 0.255):
        continue

    side = 1.0 if p.x >= 0.0 else -1.0
    x_center = side * 0.122
    y_center = keyed_curve(z, y_center_keys)

    if z <= 0.315:
        sx = keyed_curve(z, ankle_x)
        sy = keyed_curve(z, ankle_y)
    else:
        sx = keyed_curve(z, calf_x)
        sy = keyed_curve(z, calf_y)

    p.x = x_center + (p.x - x_center) * sx
    p.y = y_center + (p.y - y_center) * sy
    # Seat the shin over the shoe's upper collar. This removes the exposed
    # mechanical-looking gap without adding a new cover object.
    if z < 0.215:
        p.z -= 0.018 * (1.0 - smoothstep(0.135, 0.215, z))
    vert.co = world_inv @ p
    changed += 1

body.data.update()
body["lower_leg_revision"] = "V2: continuous ankle seat + stronger calf taper"
body["lower_leg_vertices_adjusted"] = changed


def look_at(obj, target):
    direction = Vector(target) - obj.location
    obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()


def ensure_camera():
    camera = bpy.data.objects.get("LowerLegReviewCamera")
    if camera is None:
        data = bpy.data.cameras.new("LowerLegReviewCamera")
        camera = bpy.data.objects.new("LowerLegReviewCamera", data)
        bpy.context.scene.collection.objects.link(camera)
    camera.data.type = "ORTHO"
    camera.data.lens = 70
    bpy.context.scene.camera = camera
    return camera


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
    look_at(light, (0.0, 0.0, 0.38))
    return light


camera = ensure_camera()
ensure_light("LowerLegReviewKey", (-1.7, -2.4, 1.8), 700, 2.2)
ensure_light("LowerLegReviewFill", (1.9, -1.2, 1.0), 420, 2.0)
ensure_light("LowerLegReviewRim", (0.0, 1.7, 1.4), 650, 1.5)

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
    "front_close": ((0.0, -2.6, 0.31), (0.0, 0.02, 0.31), 0.72, (820, 900)),
    "threequarter_close": ((1.7, -2.4, 0.33), (0.0, 0.025, 0.33), 0.76, (820, 900)),
    "side_close": ((2.7, 0.0, 0.33), (0.0, 0.025, 0.33), 0.76, (820, 900)),
}

for name, (location, target, ortho, resolution) in views.items():
    camera.location = location
    camera.data.ortho_scale = ortho
    look_at(camera, target)
    scene.render.resolution_x, scene.render.resolution_y = resolution
    scene.render.filepath = str(OUT_DIR / f"{name}.png")
    bpy.ops.render.render(write_still=True)

bpy.ops.wm.save_as_mainfile(filepath=str(OUT_BLEND))

result = {
    "output_blend": str(OUT_BLEND),
    "render_dir": str(OUT_DIR),
    "adjusted_vertices": changed,
    "archived_cuffs": archived_cuffs,
}
