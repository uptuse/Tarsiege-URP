import bpy
from mathutils import Euler


OUTPUT = "/Users/koshy/Tarsiege-URP/Assets/Meshes/Character/SK_Hunter_PelvisParity.fbx"

armature = bpy.data.objects["root"]
for bone in armature.pose.bones:
    bone.rotation_mode = "XYZ"
    bone.rotation_euler = Euler((0.0, 0.0, 0.0), "XYZ")
    bone.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
bpy.context.view_layer.update()

export_names = {
    "root",
    "Hunter_LOD0_LiveWork",
    "HunterPelvisParity_FittedYoke",
    "HunterPelvisParity_Belt",
    "HunterPelvisParity_Buckle",
    "HunterPelvisParity_BuckleInset",
    "HunterPelvisParity_FrontInsetFrame",
    "HunterPelvisParity_FrontInsetCore",
    "HunterPelvisParity_BackInsetFrame",
    "HunterPelvisParity_BackInsetCore",
}
bpy.ops.object.select_all(action="DESELECT")
for name in export_names:
    obj = bpy.data.objects.get(name)
    if obj:
        obj.hide_viewport = False
        obj.hide_render = False
        obj.select_set(True)
bpy.context.view_layer.objects.active = armature

bpy.ops.export_scene.fbx(
    filepath=OUTPUT,
    use_selection=True,
    apply_scale_options="FBX_SCALE_ALL",
    bake_space_transform=False,
    object_types={"ARMATURE", "MESH"},
    use_mesh_modifiers=True,
    mesh_smooth_type="FACE",
    add_leaf_bones=False,
    primary_bone_axis="Y",
    secondary_bone_axis="X",
    armature_nodetype="NULL",
    bake_anim=False,
    path_mode="STRIP",
)

for obj in bpy.data.objects:
    if obj.name.startswith("HunterBelt_LOD"):
        obj.hide_viewport = True
        obj.hide_render = True
bpy.ops.wm.save_as_mainfile(filepath=bpy.data.filepath)
print({"exported": OUTPUT, "objects": sorted(export_names)})
