import bpy
from mathutils import Vector, Euler
import math
import os


OUTPUT = "/Users/koshy/Tarsiege-URP/Artifacts/concepts/light-hunter-rescue/pelvis-final-parity"
os.makedirs(OUTPUT, exist_ok=True)


def remove_if_present(name):
    obj = bpy.data.objects.get(name)
    if obj:
        bpy.data.objects.remove(obj, do_unlink=True)


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


for name in ("ParityRenderCamera", "ParityKey", "ParityFill", "ParityRim"):
    remove_if_present(name)

for name in (
    "Hunter_LOD0",
    "Hunter_LOD1",
    "Hunter_LOD2",
    "HunterPelvisParity_PanelOutline",
    "HunterPelvisParity_BackOutline",
):
    obj = bpy.data.objects.get(name)
    if obj:
        obj.hide_render = True

for obj in bpy.data.objects:
    if obj.name.startswith("HunterBelt_LOD"):
        obj.hide_render = True

camera_data = bpy.data.cameras.new("ParityRenderCamera")
camera = bpy.data.objects.new("ParityRenderCamera", camera_data)
bpy.context.collection.objects.link(camera)
camera.data.type = "ORTHO"
camera.data.ortho_scale = 0.58
bpy.context.scene.camera = camera


def area_light(name, location, energy, size, color):
    data = bpy.data.lights.new(name, "AREA")
    data.energy = energy
    data.shape = "DISK"
    data.size = size
    data.color = color
    obj = bpy.data.objects.new(name, data)
    bpy.context.collection.objects.link(obj)
    obj.location = location
    look_at(obj, (0.0, 0.0, 0.95))
    return obj


area_light("ParityKey", (-1.5, -2.4, 2.1), 360.0, 2.2, (0.80, 0.92, 1.0))
area_light("ParityFill", (1.7, -1.7, 1.15), 140.0, 1.8, (0.62, 0.82, 1.0))
area_light("ParityRim", (0.2, 1.9, 1.65), 420.0, 1.6, (0.78, 1.0, 0.92))

scene = bpy.context.scene
scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = 900
scene.render.resolution_y = 900
scene.render.resolution_percentage = 100
scene.render.image_settings.file_format = "PNG"
scene.render.film_transparent = False
scene.render.image_settings.color_mode = "RGBA"
scene.view_settings.look = "AgX - Medium High Contrast"
scene.view_settings.exposure = -1.0
world = scene.world or bpy.data.worlds.new("ParityWorld")
scene.world = world
world.use_nodes = True
background = world.node_tree.nodes.get("Background")
background.inputs["Color"].default_value = (0.008, 0.012, 0.018, 1.0)
background.inputs["Strength"].default_value = 0.22


body = bpy.data.objects.get("Hunter_LOD0_LiveWork")

armature = bpy.data.objects["root"]
for bone in armature.pose.bones:
    bone.rotation_mode = "XYZ"
    bone.rotation_euler = Euler((0.0, 0.0, 0.0), "XYZ")
    bone.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)


def render_view(filename, location, target=(0.0, 0.0, 0.96)):
    camera.location = location
    look_at(camera, target)
    scene.render.filepath = os.path.join(OUTPUT, filename)
    bpy.ops.render.render(write_still=True)


render_view("front.png", (0.0, -3.0, 0.98))
render_view("threequarter.png", (1.75, -2.55, 1.02))
render_view("back.png", (0.0, 3.0, 0.98))

for name in ("thigh_stretch.l", "thigh_stretch.r"):
    armature.pose.bones[name].rotation_euler = Euler((math.radians(-45.0), 0.0, 0.0), "XYZ")
bpy.context.view_layer.update()
render_view("crouch45.png", (1.75, -2.55, 1.02), (0.0, 0.0, 0.94))

for bone in armature.pose.bones:
    bone.rotation_euler = Euler((0.0, 0.0, 0.0), "XYZ")
    bone.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
bpy.context.view_layer.update()
bpy.ops.wm.save_as_mainfile(filepath=bpy.data.filepath)
print({"output": OUTPUT, "views": ["front", "threequarter", "back", "crouch45"]})
