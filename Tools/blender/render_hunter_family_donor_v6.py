#!/usr/bin/env -S blender --background --python
from pathlib import Path
import math
import bpy
from mathutils import Vector

ROOT = Path("/Users/koshy/Tarsiege-URP")
OUTPUT = ROOT / "Artifacts/reviews/light-family-donor-v6"
OUTPUT.mkdir(parents=True, exist_ok=True)

def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()

scene = bpy.context.scene
try:
    scene.render.engine = "BLENDER_EEVEE_NEXT"
except TypeError:
    scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_percentage = 100
scene.render.image_settings.file_format = "PNG"
scene.view_settings.look = "AgX - Medium High Contrast"
for obj in scene.objects:
    if obj.type == "MESH":
        obj.hide_render = not (obj.name == "Hunter_LOD0_BackWaistV1" or obj.name.startswith("FAMILYV3_") or obj.name.startswith("DONORV6_"))

world = bpy.data.worlds.new("DonorV6World")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.004, 0.008, 0.012, 1)
world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.24
scene.world = world

bpy.ops.mesh.primitive_plane_add(size=12, location=(0, 0, -0.014))
floor = bpy.context.object
mat = bpy.data.materials.new("DonorV6Floor")
mat.use_nodes = True
mat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (.018,.027,.033,1)
mat.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = .72
floor.data.materials.append(mat)

def area(name, energy, size, color, location, target=(0,0,1)):
    data=bpy.data.lights.new(name,"AREA"); data.energy=energy; data.shape="DISK"; data.size=size; data.color=color
    obj=bpy.data.objects.new(name,data); scene.collection.objects.link(obj); obj.location=location; look_at(obj,target)
area("Key",650,3.0,(1,.90,.78),(-2.5,-3.2,3.8))
area("Fill",320,3.7,(.42,.70,1),(2.7,-1,2.6))
area("Rim",760,2.6,(.34,.92,.84),(.8,2.8,3.1))

data=bpy.data.cameras.new("DonorV6Camera"); data.lens=68
camera=bpy.data.objects.new("DonorV6Camera",data); scene.collection.objects.link(camera); scene.camera=camera
views={
 "front":((0,-3.65,1.18),(0,0,.88)),
 "threequarter":((2.65,-2.9,1.28),(0,0,.90)),
 "side":((3.75,0,1.22),(0,0,.90)),
 "back":((-2.5,3.05,1.30),(0,0,.92)),
 "neck_close":((0,-2.15,1.48),(0,0,1.38)),
}
for name,(position,target) in views.items():
    scene.render.resolution_x=1000 if name=="neck_close" else 820
    scene.render.resolution_y=820 if name=="neck_close" else 1000
    camera.location=position; look_at(camera,target)
    scene.render.filepath=str(OUTPUT/(name+".png")); bpy.ops.render.render(write_still=True)
