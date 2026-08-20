"""Convert one donor weapon model to a Unity-ready FBX with embedded textures.

Usage:
  blender -b --python import_weapon_replacement.py -- input.glb output.fbx
"""

import json
import re
import sys
from pathlib import Path

import bpy


def args_after_separator():
    if "--" not in sys.argv:
        raise RuntimeError("Expected input and output paths after --")
    args = sys.argv[sys.argv.index("--") + 1 :]
    if len(args) != 2:
        raise RuntimeError("Expected exactly one input and one output path")
    return Path(args[0]).resolve(), Path(args[1]).resolve()


source, output = args_after_separator()
output.parent.mkdir(parents=True, exist_ok=True)

bpy.ops.wm.read_factory_settings(use_empty=True)
suffix = source.suffix.lower()
if suffix in {".glb", ".gltf"}:
    bpy.ops.import_scene.gltf(filepath=str(source))
elif suffix == ".fbx":
    bpy.ops.import_scene.fbx(filepath=str(source), use_anim=True)
else:
    raise RuntimeError(f"Unsupported donor format: {suffix}")

objects = [
    obj for obj in bpy.context.scene.objects
    if obj.type in {"MESH", "EMPTY", "ARMATURE"} and not obj.hide_render
]
if not any(obj.type == "MESH" for obj in objects):
    raise RuntimeError(f"No renderable meshes found in {source}")

texture_root = output.parent / "Textures" / output.stem
texture_root.mkdir(parents=True, exist_ok=True)
image_paths = {}
for image in bpy.data.images:
    if image.type != "IMAGE" or image.size[0] == 0 or image.size[1] == 0:
        continue
    clean_name = re.sub(r"[^A-Za-z0-9_.-]+", "_", image.name).strip("._") or "Image"
    image_path = texture_root / f"{clean_name}.png"
    image.filepath_raw = str(image_path)
    image.file_format = "PNG"
    image.save()
    image_paths[image.name] = str(image_path)

material_maps = {}
for material in bpy.data.materials:
    maps = []
    if material.use_nodes and material.node_tree:
        for link in material.node_tree.links:
            node = link.from_node
            if node.type != "TEX_IMAGE" or node.image is None:
                continue
            maps.append({
                "image": node.image.name,
                "socket": link.to_socket.name,
                "node": link.to_node.type,
            })
    material_maps[material.name] = maps

bpy.ops.object.select_all(action="DESELECT")
for obj in objects:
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

summary = {
    "source": str(source),
    "output": str(output),
    "objects": len(objects),
    "meshes": [obj.name for obj in objects if obj.type == "MESH"],
    "materials": sorted({
        slot.material.name
        for obj in objects if obj.type == "MESH"
        for slot in obj.material_slots if slot.material is not None
    }),
    "images": image_paths,
    "material_maps": material_maps,
    "actions": sorted(action.name for action in bpy.data.actions),
}
print("WEAPON_IMPORT_SUMMARY=" + json.dumps(summary, ensure_ascii=True))
