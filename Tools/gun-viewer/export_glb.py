"""Export the feel-test weapon source meshes to self-contained GLB files.

Run with Blender, not Python:
  blender --background --python Tools/gun-viewer/export_glb.py
"""
import bpy
import os
import inspect
from pathlib import Path
from bpy.props import BoolProperty

ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / "Assets" / "ThirdParty" / "Weapons"
OUT = ROOT / "Tools" / "gun-viewer" / "models"

# Blender 5.1's bundled FBX importer still writes the removed Cycles
# cast_shadow field when an FBX includes a light. Restoring the compatibility
# property lets the mesh import continue; lights are not exported below.
try:
    bpy.types.CyclesLightSettings.cast_shadow = BoolProperty(default=True)
except Exception:
    pass

# Blender 5.1 also ships an FBX add-on that still assigns that removed field.
# Patch only the loaded in-memory function; nothing under Blender.app is edited.
try:
    from io_scene_fbx import import_fbx
    source = inspect.getsource(import_fbx.blen_read_light)
    source = source.replace("lamp.cycles.cast_shadow = lamp.use_shadow", "pass")
    exec(source, import_fbx.__dict__)
except Exception as error:
    print("FBX compatibility patch unavailable:", error)

SLUGS = [
    "amk-48-lazer-gun", "bloodsport-gun", "free-fire-cobra-mp40-gun",
    "futuristic-sub-machine-gun", "glorious-blaze-krm", "gun12",
    "gun-fs-9-cranium", "gun-repulzer", "heavy-assault-rifle",
    "jawbone-scifi-submachine-gun-game-model-study", "launcher-x", "minigun-m-134",
    "nexus-rail-gun", "rail-gun", "renegade-rail-gun", "retro-proj", "rifle-gun",
    "sci-fi-fusion-plasma-gun", "scifi-futuristic-gun-weapon-3d-model", "sci-fi-gun",
    "sci-fi-gun-2", "sci-fi-gun-3", "sci-fi-m254-gun-high-poly", "sci-fi-sniper-rifle",
    "sci-fi-weapon-gameready-gun-rifle", "semi-sci-fi-assault-rifle-free",
    "taitanfall2-gun", "tech-gun", "vesper-burst-fire-machine-gun-marine-edition",
    "viperfang-blaster-gun",
]

def clear():
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)

def source_for(slug):
    folder = SOURCE / slug
    choices = []
    for extension in ("*.fbx", "*.FBX", "*.obj", "*.OBJ", "*.dae", "*.DAE"):
        choices.extend(folder.glob(extension))
    return sorted(choices, key=lambda p: (p.suffix.lower() != ".fbx", len(p.name)))[0] if choices else None

def import_model(path):
    extension = path.suffix.lower()
    if extension == ".fbx": bpy.ops.import_scene.fbx(filepath=str(path))
    elif extension == ".obj": bpy.ops.wm.obj_import(filepath=str(path))
    elif extension == ".dae": bpy.ops.wm.collada_import(filepath=str(path))
    else: raise RuntimeError("Unsupported source " + str(path))

OUT.mkdir(parents=True, exist_ok=True)
for slug in SLUGS:
    path = source_for(slug)
    if not path:
        print("SKIP", slug, "no source")
        continue
    clear()
    try:
        import_model(path)
        # Web previews do not need source-resolution textures. Capping them keeps
        # Safari responsive when several cards are visible at once.
        for image in bpy.data.images:
            if image.size[0] > 1024 or image.size[1] > 1024:
                scale = 1024.0 / max(image.size[0], image.size[1])
                image.scale(max(1, int(image.size[0] * scale)),
                            max(1, int(image.size[1] * scale)))
        # Preserve the authored object transforms and material assignments. GLB embeds
        # its referenced textures, so the viewer remains a single local file per gun.
        bpy.ops.object.select_all(action="SELECT")
        bpy.ops.export_scene.gltf(filepath=str(OUT / f"{slug}.glb"), export_format="GLB",
                                  export_materials="EXPORT", export_image_format="AUTO",
                                  export_yup=True, use_selection=True,
                                  export_draco_mesh_compression_enable=True,
                                  export_draco_mesh_compression_level=6)
        print("OK", slug, path)
    except Exception as error:
        print("FAILED", slug, path, error)
        clear()
