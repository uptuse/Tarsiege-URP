"""Export the currently opened locked gun blend as a Unity-ready FBX.

Usage:
  blender -b weapon.blend -P export_locked_gun_fbx.py -- output.fbx
"""

import bpy
import sys
from pathlib import Path


def argument_after_separator():
    if "--" not in sys.argv:
        raise RuntimeError("Expected an output FBX path after --")
    args = sys.argv[sys.argv.index("--") + 1:]
    if len(args) != 1:
        raise RuntimeError("Expected exactly one output FBX path")
    return Path(args[0]).resolve()


output = argument_after_separator()
output.parent.mkdir(parents=True, exist_ok=True)

if bpy.context.object and bpy.context.object.mode != "OBJECT":
    bpy.ops.object.mode_set(mode="OBJECT")
bpy.ops.object.select_all(action="DESELECT")
for obj in bpy.context.scene.objects:
    if obj.type in {"MESH", "EMPTY", "ARMATURE"} and not obj.hide_render:
        obj.hide_set(False)
        obj.select_set(True)

bpy.context.scene.frame_set(bpy.context.scene.frame_start)
bpy.ops.export_scene.fbx(
    filepath=str(output),
    use_selection=True,
    object_types={"EMPTY", "MESH", "ARMATURE"},
    use_mesh_modifiers=True,
    use_triangles=True,
    mesh_smooth_type="FACE",
    add_leaf_bones=False,
    bake_anim=True,
    bake_anim_use_all_actions=True,
    bake_anim_use_nla_strips=True,
    bake_anim_force_startend_keying=True,
    bake_anim_simplify_factor=0.0,
    axis_forward="-Z",
    axis_up="Y",
    apply_unit_scale=True,
    apply_scale_options="FBX_SCALE_UNITS",
    path_mode="COPY",
    embed_textures=True,
)
print(f"Exported locked gun: {output}")
