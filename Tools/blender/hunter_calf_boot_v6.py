"""Smooth the Hunter/Kite calf and build a continuous, chunky boot ankle.

Run inside Blender with WaistBlendV5 open. Saves a new V10 derivative.
"""

from pathlib import Path

import bpy
from mathutils import Vector


BODY_NAME = "HunterOriginalHead_Body"
OUT_BLEND = Path(
    "/Users/koshy/Tarsiege-URP/Tools/blender/generated/hunter/"
    "SK_Hunter_OriginalTarget_TrueHead_LowerLegV2_QuadSmoothV3_WaistBlendV5_CalfBootV10.blend"
)
OUT_DIR = Path(
    "/Users/koshy/Tarsiege-URP/Artifacts/concepts/light-hunter-rescue/"
    "calf-boot-v10"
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

# Restrict edits to the largest connected component (body + legs). The shoe
# islands stay fixed and act as the boot-width reference.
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

boot_center_x = [
    (0.105, 0.150),
    (0.155, 0.150),
    (0.205, 0.145),
    (0.255, 0.136),
    (0.305, 0.125),
]
boot_center_y = [
    (0.105, 0.036),
    (0.165, 0.040),
    (0.235, 0.050),
    (0.305, 0.050),
]
boot_scale_x = [
    (0.105, 1.40),
    (0.145, 1.50),
    (0.195, 1.40),
    (0.245, 1.22),
    (0.305, 1.00),
]
boot_scale_y = [
    (0.105, 1.80),
    (0.145, 2.10),
    (0.190, 1.82),
    (0.245, 1.35),
    (0.305, 1.00),
]

# Smooth volumetric reduction. Scaling the whole cross-section around a flowing
# centerline avoids the folded fins produced by hard clipping individual vertices.
calf_center_x = [
    (0.295, 0.125),
    (0.360, 0.112),
    (0.430, 0.104),
    (0.500, 0.110),
    (0.580, 0.113),
    (0.655, 0.115),
]
calf_center_y = [
    (0.295, 0.050),
    (0.360, 0.055),
    (0.430, 0.052),
    (0.500, 0.022),
    (0.580, -0.014),
    (0.655, -0.020),
]
calf_scale_x = [
    (0.295, 1.00),
    (0.340, 0.78),
    (0.390, 0.50),
    (0.430, 0.45),
    (0.470, 0.50),
    (0.520, 0.65),
    (0.575, 0.84),
    (0.625, 0.97),
    (0.655, 1.00),
]
calf_scale_y = [
    (0.295, 1.00),
    (0.350, 0.88),
    (0.410, 0.74),
    (0.455, 0.73),
    (0.510, 0.82),
    (0.570, 0.92),
    (0.625, 0.98),
    (0.655, 1.00),
]

boot_changed = 0
calf_changed = 0
for vertex in body.data.vertices:
    if vertex.index not in main_component:
        continue
    point = world @ vertex.co
    if not (0.105 < point.z < 0.655 and 0.005 < abs(point.x) < 0.280):
        continue

    side = 1.0 if point.x >= 0.0 else -1.0
    z = point.z

    if z <= 0.305:
        center_x = side * keyed_curve(z, boot_center_x)
        center_y = keyed_curve(z, boot_center_y)
        point.x = center_x + (point.x - center_x) * keyed_curve(z, boot_scale_x)
        point.y = center_y + (point.y - center_y) * keyed_curve(z, boot_scale_y)
        # Push the lowest ankle shell into the shoe collar to remove daylight.
        if z < 0.205:
            point.z -= 0.032 * (1.0 - smoothstep(0.120, 0.205, z))
        boot_changed += 1
    else:
        center_x = side * keyed_curve(z, calf_center_x)
        center_y = keyed_curve(z, calf_center_y)
        point.x = center_x + (point.x - center_x) * keyed_curve(z, calf_scale_x)
        point.y = center_y + (point.y - center_y) * keyed_curve(z, calf_scale_y)
        calf_changed += 1

    vertex.co = inverse @ point

body.data.update()
body["calf_boot_revision"] = "V10: smooth calf reduction + lowered chunky boot ankle"
body["calf_vertices_adjusted"] = calf_changed
body["boot_vertices_adjusted"] = boot_changed


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


camera = bpy.data.objects.get("CalfBootReviewCamera")
if camera is None:
    camera_data = bpy.data.cameras.new("CalfBootReviewCamera")
    camera = bpy.data.objects.new("CalfBootReviewCamera", camera_data)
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
    look_at(light, (0.0, 0.0, 0.34))


ensure_light("CalfBootReviewKey", (-1.7, -2.4, 1.7), 700, 2.2)
ensure_light("CalfBootReviewFill", (1.9, -1.1, 1.0), 430, 2.0)
ensure_light("CalfBootReviewRim", (0.0, 1.8, 1.3), 650, 1.5)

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
    "front_close": ((0.0, -2.7, 0.33), (0.0, 0.02, 0.33), 0.72, (820, 900)),
    "threequarter_close": ((1.7, -2.4, 0.35), (0.0, 0.025, 0.35), 0.76, (820, 900)),
    "side_close": ((2.7, 0.0, 0.35), (0.0, 0.025, 0.35), 0.76, (820, 900)),
    "back_close": ((0.0, 2.7, 0.35), (0.0, 0.02, 0.35), 0.72, (820, 900)),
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
    "boot_vertices_adjusted": boot_changed,
    "calf_vertices_adjusted": calf_changed,
}
