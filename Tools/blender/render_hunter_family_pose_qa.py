#!/usr/bin/env -S blender --background --python
from pathlib import Path
import math
import bpy
from mathutils import Vector

ROOT=Path("/Users/koshy/Tarsiege-URP")
OUTPUT=ROOT/"Artifacts/reviews/light-family-donor-v6/poses"; OUTPUT.mkdir(parents=True,exist_ok=True)
scene=bpy.context.scene
try: scene.render.engine="BLENDER_EEVEE_NEXT"
except TypeError: scene.render.engine="BLENDER_EEVEE"
scene.render.resolution_x=820; scene.render.resolution_y=1000; scene.render.resolution_percentage=100
scene.render.image_settings.file_format="PNG"; scene.view_settings.look="AgX - Medium High Contrast"
for obj in scene.objects:
    if obj.type=="MESH": obj.hide_render=not (obj.name=="Hunter_LOD0_BackWaistV1" or obj.name.startswith("FAMILYV3_") or obj.name.startswith("DONORV6_"))
world=bpy.data.worlds.new("PoseQAWorld"); world.use_nodes=True
world.node_tree.nodes["Background"].inputs["Color"].default_value=(.004,.008,.012,1); world.node_tree.nodes["Background"].inputs["Strength"].default_value=.24; scene.world=world
bpy.ops.mesh.primitive_plane_add(size=12,location=(0,0,-.014)); floor=bpy.context.object
mat=bpy.data.materials.new("PoseQAFloor"); mat.use_nodes=True; mat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value=(.018,.027,.033,1); mat.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value=.72; floor.data.materials.append(mat)
def look_at(obj,target): obj.rotation_euler=(Vector(target)-obj.location).to_track_quat("-Z","Y").to_euler()
def area(name,energy,size,color,loc):
    data=bpy.data.lights.new(name,"AREA"); data.energy=energy; data.shape="DISK"; data.size=size; data.color=color
    obj=bpy.data.objects.new(name,data); scene.collection.objects.link(obj); obj.location=loc; look_at(obj,(0,0,1))
area("Key",650,3,(1,.9,.78),(-2.5,-3.2,3.8)); area("Fill",320,3.7,(.42,.7,1),(2.7,-1,2.6)); area("Rim",760,2.6,(.34,.92,.84),(.8,2.8,3.1))
data=bpy.data.cameras.new("PoseQACamera"); data.lens=68; camera=bpy.data.objects.new("PoseQACamera",data); scene.collection.objects.link(camera); scene.camera=camera
rig=bpy.data.objects["root"]
def reset_pose():
    for bone in rig.pose.bones:
        bone.rotation_mode="XYZ"; bone.rotation_euler=(0,0,0); bone.location=(0,0,0); bone.scale=(1,1,1)
def rotate(name,x=0,y=0,z=0):
    bone=rig.pose.bones.get(name)
    if bone: bone.rotation_euler=(math.radians(x),math.radians(y),math.radians(z))
poses={
 "ski": {"spine_01.x":(12,0,0),"spine_03.x":(8,0,0),"thigh_stretch.l":(-28,0,-5),"thigh_stretch.r":(-20,0,5),"leg_stretch.l":(38,0,0),"leg_stretch.r":(30,0,0),"arm_stretch.l":(-24,0,-7),"arm_stretch.r":(-24,0,7),"forearm_stretch.l":(-25,0,0),"forearm_stretch.r":(-25,0,0)},
 "fly": {"spine_02.x":(-10,0,0),"thigh_stretch.l":(14,0,-6),"thigh_stretch.r":(10,0,6),"leg_stretch.l":(-10,0,0),"leg_stretch.r":(-8,0,0),"arm_stretch.l":(-40,0,-12),"arm_stretch.r":(-40,0,12),"forearm_stretch.l":(-18,0,0),"forearm_stretch.r":(-18,0,0)},
}
views={"front":((0,-3.7,1.2),(0,0,.9)),"side":((3.8,0,1.25),(0,0,.9)),"back":((-2.55,3.1,1.3),(0,0,.92))}
for pose_name,rotations in poses.items():
    reset_pose()
    for bone_name,angles in rotations.items(): rotate(bone_name,*angles)
    bpy.context.view_layer.update()
    for view_name in (("front","side") if pose_name=="ski" else ("front","back")):
        camera.location=views[view_name][0]; look_at(camera,views[view_name][1]); scene.render.filepath=str(OUTPUT/f"{pose_name}_{view_name}.png"); bpy.ops.render.render(write_still=True)
reset_pose()
