"""Remove the four marked add-on torso plates from the 80%-width hybrid."""

from pathlib import Path

import bpy
from mathutils import Vector


REPO = Path("/Users/koshy/Tarsiege-URP")
OUT_BLEND = REPO / "Tools/blender/generated/hunter/SK_Kite_Roamer80_OuterTorsoPlatesRemovedV5.blend"
OUT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/roamer80-outer-plates-removed-v5"
REMOVE = (
    "HunterParity_Plate_Chest_L",
    "HunterParity_Plate_Chest_R",
    "HunterParity_Plate_Rib_L",
    "HunterParity_Plate_Rib_R",
)

archive = bpy.data.collections.get("Hunter_Removed_Plates_Archive")
if archive is None:
    archive = bpy.data.collections.new("Hunter_Removed_Plates_Archive")
    bpy.context.scene.collection.children.link(archive)

removed = []
for name in REMOVE:
    obj = bpy.data.objects.get(name)
    if obj is None:
        continue
    for collection in list(obj.users_collection):
        collection.objects.unlink(obj)
    archive.objects.link(obj)
    obj.hide_render = True
    obj.hide_viewport = True
    obj["archive_role"] = "User-requested removed outer torso add-on plate"
    removed.append(name)


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


scene = bpy.context.scene
camera = bpy.data.objects["HybridReviewCamera"]
scene.camera = camera
scene.render.engine = "BLENDER_EEVEE"
scene.render.image_settings.file_format = "PNG"
scene.render.resolution_percentage = 100
OUT_DIR.mkdir(parents=True, exist_ok=True)
OUT_BLEND.parent.mkdir(parents=True, exist_ok=True)

views = {
    "front": ((0.0, -3.4, 0.82), (0.0, 0.0, 0.82), 1.86, (760, 980)),
    "threequarter": ((2.1, -3.0, 0.83), (0.0, 0.0, 0.83), 1.88, (760, 980)),
    "side": ((3.6, 0.0, 0.83), (0.0, 0.0, 0.83), 1.88, (760, 980)),
    "back": ((0.0, 3.4, 0.82), (0.0, 0.0, 0.82), 1.86, (760, 980)),
    "torso_front": ((0.0, -2.7, 1.34), (0.0, 0.0, 1.34), 0.82, (900, 900)),
    "torso_threequarter": ((1.75, -2.45, 1.34), (0.0, 0.0, 1.34), 0.84, (900, 900)),
}
for name, (location, target, scale, resolution) in views.items():
    camera.location = location
    camera.data.ortho_scale = scale
    look_at(camera, target)
    scene.render.resolution_x, scene.render.resolution_y = resolution
    scene.render.filepath = str(OUT_DIR / f"{name}.png")
    bpy.ops.render.render(write_still=True)

bpy.ops.wm.save_as_mainfile(filepath=str(OUT_BLEND))
result = {
    "output_blend": str(OUT_BLEND),
    "render_dir": str(OUT_DIR),
    "removed_to_archive": removed,
}
