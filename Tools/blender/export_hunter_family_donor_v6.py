#!/usr/bin/env -S blender --background --python
from pathlib import Path
import bpy

ROOT=Path("/Users/koshy/Tarsiege-URP")
OUTPUT=ROOT/"Assets/Meshes/Character/Candidates/SK_Hunter_Light_FamilyDonorV6.fbx"
OUTPUT.parent.mkdir(parents=True,exist_ok=True)
bpy.ops.object.select_all(action="DESELECT")
selected=[]
for obj in bpy.context.scene.objects:
    include=(obj.name=="root" or obj.name=="Hunter_LOD0_BackWaistV1" or
             (obj.name.startswith("FAMILYV3_") and not obj.hide_render) or
             obj.name.startswith("DONORV6_"))
    if include and obj.type in {"MESH","ARMATURE"}:
        obj.hide_viewport=False; obj.hide_set(False); obj.select_set(True); selected.append(obj.name)
bpy.context.view_layer.objects.active=bpy.data.objects["root"]
bpy.ops.export_scene.fbx(filepath=str(OUTPUT),use_selection=True,apply_unit_scale=True,apply_scale_options="FBX_SCALE_ALL",bake_space_transform=False,object_types={"ARMATURE","MESH"},use_mesh_modifiers=True,mesh_smooth_type="FACE",add_leaf_bones=False,bake_anim=False,path_mode="AUTO",embed_textures=False)
print("HUNTER_FAMILY_EXPORT",str(OUTPUT),selected)
