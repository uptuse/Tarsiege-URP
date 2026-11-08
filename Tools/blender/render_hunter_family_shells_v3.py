import bpy
import math
import os
from mathutils import Vector


ROOT = "/Users/koshy/Tarsiege-URP"
OUTPUT = os.path.join(ROOT, "Artifacts/reviews/light-family-shells-v3")
os.makedirs(OUTPUT, exist_ok=True)


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


scene = bpy.context.scene
try:
    scene.render.engine = "BLENDER_EEVEE_NEXT"
except Exception:
    scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = 820
scene.render.resolution_y = 1000
scene.render.resolution_percentage = 100
scene.render.image_settings.file_format = "PNG"
scene.render.film_transparent = False
scene.view_settings.look = "AgX - Medium High Contrast"

for obj in scene.objects:
    if obj.type == "MESH":
        obj.hide_render = not (
            obj.name == "Hunter_LOD0_BackWaistV1" or obj.name.startswith("FAMILYV3_"))

world = bpy.data.worlds.new("FamilyShellProofWorld")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.004, 0.008, 0.012, 1)
world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.25
scene.world = world

bpy.ops.mesh.primitive_plane_add(size=12, location=(0, 0, -0.014))
floor = bpy.context.object
floor.name = "FamilyShellProofFloor"
floor_mat = bpy.data.materials.new("FamilyShellProofFloor")
floor_mat.use_nodes = True
floor_bsdf = floor_mat.node_tree.nodes.get("Principled BSDF")
floor_bsdf.inputs["Base Color"].default_value = (0.018, 0.027, 0.033, 1)
floor_bsdf.inputs["Roughness"].default_value = 0.72
floor.data.materials.append(floor_mat)


def area(name, energy, size, color, location, target=(0, 0, 1.0)):
    data = bpy.data.lights.new(name, "AREA")
    data.energy = energy
    data.shape = "DISK"
    data.size = size
    data.color = color
    obj = bpy.data.objects.new(name, data)
    scene.collection.objects.link(obj)
    obj.location = location
    look_at(obj, target)


area("Shell_Key", 650, 3.0, (1.0, 0.90, 0.78), (-2.5, -3.2, 3.8))
area("Shell_Fill", 320, 3.7, (0.42, 0.70, 1.0), (2.7, -1.0, 2.6))
area("Shell_Rim", 760, 2.6, (0.34, 0.92, 0.84), (0.8, 2.8, 3.1))

camera_data = bpy.data.cameras.new("FamilyShellProofCamera")
camera_data.lens = 68
camera = bpy.data.objects.new("FamilyShellProofCamera", camera_data)
scene.collection.objects.link(camera)
scene.camera = camera

views = {
    "front": ((0.0, -3.65, 1.18), (0.0, 0.0, 0.88)),
    "threequarter": ((2.65, -2.9, 1.28), (0.0, 0.0, 0.90)),
    "side": ((3.75, 0.0, 1.22), (0.0, 0.0, 0.90)),
    "back": ((-2.5, 3.05, 1.30), (0.0, 0.0, 0.92)),
    "neck_close": ((0.0, -2.15, 1.48), (0.0, 0.0, 1.38)),
}

for name, (position, target) in views.items():
    if name == "neck_close":
        scene.render.resolution_x = 1000
        scene.render.resolution_y = 820
    else:
        scene.render.resolution_x = 820
        scene.render.resolution_y = 1000
    camera.location = position
    look_at(camera, target)
    scene.render.filepath = os.path.join(OUTPUT, name + ".png")
    bpy.ops.render.render(write_still=True)

result = {"output": OUTPUT, "views": list(views.keys())}
