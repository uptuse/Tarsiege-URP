"""Restore the Hunter/Kite from below the knee to earliest source geometry.

Run inside Blender with WaistBlendV5 open. The approved upper body remains intact.
"""

from pathlib import Path

import bpy
from mathutils import Vector


BODY_NAME = "HunterOriginalHead_Body"
SOURCE_BLEND = Path(
    "/Users/koshy/Tarsiege-URP/Tools/blender/generated/hunter/"
    "SK_Hunter_OriginalTarget_TrueHead.blend"
)
OUT_BLEND = Path(
    "/Users/koshy/Tarsiege-URP/Tools/blender/generated/hunter/"
    "SK_Hunter_OriginalTarget_TrueHead_QuadSmoothV3_WaistBlendV5_LowerLegOriginalRestore.blend"
)
OUT_DIR = Path(
    "/Users/koshy/Tarsiege-URP/Artifacts/concepts/light-hunter-rescue/"
    "lower-leg-original-restore"
)


def smoothstep(a, b, value):
    t = max(0.0, min(1.0, (value - a) / (b - a)))
    return t * t * (3.0 - 2.0 * t)


body = bpy.data.objects[BODY_NAME]

with bpy.data.libraries.load(str(SOURCE_BLEND), link=False) as (source_data, target_data):
    if BODY_NAME not in source_data.objects:
        raise RuntimeError(f"{BODY_NAME} was not found in {SOURCE_BLEND}")
    target_data.objects = [BODY_NAME]

reference = target_data.objects[0]
if reference is None:
    raise RuntimeError("Original Hunter body could not be loaded")
if len(reference.data.vertices) != len(body.data.vertices):
    raise RuntimeError(
        f"Topology mismatch: current={len(body.data.vertices)}, "
        f"original={len(reference.data.vertices)}"
    )

world = body.matrix_world.copy()
restored_exact = 0
blended = 0

for current_vertex, source_vertex in zip(body.data.vertices, reference.data.vertices):
    source_local = source_vertex.co.copy()
    source_world_z = (world @ source_local).z

    if source_world_z <= 0.720:
        current_vertex.co = source_local
        restored_exact += 1
    elif source_world_z < 0.800:
        source_weight = 1.0 - smoothstep(0.720, 0.800, source_world_z)
        current_vertex.co = current_vertex.co.lerp(source_local, source_weight)
        blended += 1

body.data.update()
body["lower_leg_restore"] = "Earliest original geometry through knees; 80 mm lower-thigh blend"
body["lower_leg_vertices_restored_exact"] = restored_exact
body["lower_leg_vertices_blended"] = blended

# The rectangular cuffs were later experiments, not part of the original body.
for name in ("HunterTarget_Plate_AnkleCuff_L", "HunterTarget_Plate_AnkleCuff_R"):
    cuff = bpy.data.objects.get(name)
    if cuff:
        cuff.hide_render = True
        cuff.hide_set(True)
        cuff["design_status"] = "archived; excluded from original lower-leg restore"

# Remove the temporary library object after its vertex data has been copied.
reference_data = reference.data
bpy.data.objects.remove(reference, do_unlink=True)
if reference_data.users == 0:
    bpy.data.meshes.remove(reference_data)


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


camera = bpy.data.objects.get("LowerLegRestoreReviewCamera")
if camera is None:
    camera_data = bpy.data.cameras.new("LowerLegRestoreReviewCamera")
    camera = bpy.data.objects.new("LowerLegRestoreReviewCamera", camera_data)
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
    look_at(light, (0.0, 0.0, 0.37))


ensure_light("LowerLegRestoreKey", (-1.7, -2.4, 1.7), 700, 2.2)
ensure_light("LowerLegRestoreFill", (1.9, -1.1, 1.0), 430, 2.0)
ensure_light("LowerLegRestoreRim", (0.0, 1.8, 1.3), 650, 1.5)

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
    "front_lower": ((0.0, -2.7, 0.34), (0.0, 0.02, 0.34), 0.78, (820, 900)),
    "threequarter_lower": ((1.7, -2.4, 0.36), (0.0, 0.025, 0.36), 0.80, (820, 900)),
    "side_lower": ((2.7, 0.0, 0.36), (0.0, 0.025, 0.36), 0.80, (820, 900)),
    "back_lower": ((0.0, 2.7, 0.36), (0.0, 0.02, 0.36), 0.78, (820, 900)),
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
    "restored_exact": restored_exact,
    "blended": blended,
}
