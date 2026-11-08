"""Create the non-production Hunter full-body parity review scene.

Run inside the connected Blender editor while the approved pelvis review file is
open.  The script preserves the approved pelvis assembly verbatim and restores
the separately-authored torso/shoulder panel topology from the humanized Hunter
source.  It does not export or overwrite the Unity production FBX.
"""

import bpy
import os
from mathutils import Matrix


REPO = "/Users/koshy/Tarsiege-URP"
SOURCE_BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter", "SK_Hunter_Human.blend")
REVIEW_BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter",
    "SK_Hunter_FullBodyParityReview.blend")

SOURCE_OBJECTS = {
    "HunterPanels_LOD0": "HunterParity_TorsoPanels",
    "HunterShoulderPanels_LOD0": "HunterParity_ShoulderPanels",
}


def remove_object(name):
    obj = bpy.data.objects.get(name)
    if obj is not None:
        bpy.data.objects.remove(obj, do_unlink=True)


def append_object(source_name, destination_name, armature):
    with bpy.data.libraries.load(SOURCE_BLEND, link=False) as (available, loaded):
        if source_name not in available.objects:
            raise RuntimeError("Missing authored source object: " + source_name)
        loaded.objects = [source_name]

    obj = loaded.objects[0]
    if obj is None:
        raise RuntimeError("Could not append authored source object: " + source_name)

    bpy.context.scene.collection.objects.link(obj)
    obj.name = destination_name
    obj.data = obj.data.copy()
    obj.data.name = destination_name + "_Mesh"
    obj.parent = armature
    obj.matrix_parent_inverse = Matrix.Identity(4)
    obj.location = (0.0, 0.0, 0.0)
    obj.rotation_euler = (0.0, 0.0, 0.0)
    obj.scale = (1.0, 1.0, 1.0)
    obj.hide_viewport = False
    obj.hide_render = False

    for modifier in list(obj.modifiers):
        if modifier.type == "ARMATURE":
            obj.modifiers.remove(modifier)
    rig = obj.modifiers.new("Hunter parity rig", "ARMATURE")
    rig.object = armature
    return obj


def main():
    if not os.path.isfile(SOURCE_BLEND):
        raise FileNotFoundError(SOURCE_BLEND)

    armature = bpy.data.objects.get("root")
    if armature is None or armature.type != "ARMATURE":
        raise RuntimeError("Approved Hunter armature 'root' is not loaded")

    # Review-only derivatives are disposable; the approved pelvis source remains
    # untouched on disk and all production assets remain unchanged.
    for destination_name in SOURCE_OBJECTS.values():
        remove_object(destination_name)

    restored = [
        append_object(source, destination, armature)
        for source, destination in SOURCE_OBJECTS.items()
    ]

    # Old utility belt and non-review LODs must never reappear in the proof.
    for obj in bpy.data.objects:
        if obj.name.startswith("HunterBelt_LOD"):
            obj.hide_viewport = True
            obj.hide_render = True
        if obj.name in {"Hunter_LOD0", "Hunter_LOD1", "Hunter_LOD2"}:
            obj.hide_viewport = True
            obj.hide_render = True

    os.makedirs(os.path.dirname(REVIEW_BLEND), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=REVIEW_BLEND)
    return {
        "review_blend": REVIEW_BLEND,
        "restored": [obj.name for obj in restored],
        "pelvis_locked": [
            obj.name for obj in bpy.data.objects
            if obj.name.startswith("HunterPelvisParity_") and obj.type == "MESH"
        ],
    }


if __name__ == "__main__":
    print(main())
