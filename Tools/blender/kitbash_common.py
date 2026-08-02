# Shared model loading and part ordering for the kitbash pipeline.
#
# This module exists for ONE reason: the part indices the browser bench shows must be the
# same indices the assembler resolves. The bench labels a piece SNPR-P07; the assembler has
# to find the identical mesh in the full-resolution source hours later. If the two used
# separately written import/split/sort code, any divergence — a different loose-split order,
# a different tie-break in the sort — would silently attach the wrong part, and the failure
# would look like a modelling mistake rather than an indexing bug.
#
# So both callers import load_parts() from here. Same code, same order, same labels.

import bpy, os, sys


def patch_fbx_lights():
    """Blender 5.x aborts FBX import on any file containing a light, because the importer
    sets lamp.cycles.cast_shadow and CyclesLightSettings no longer has it. Geometry export
    does not care about lights, so the reader is stubbed."""
    try:
        import importlib
        m = importlib.import_module("io_scene_fbx.import_fbx")
        if hasattr(m, "blen_read_light"):
            m.blen_read_light = lambda *a, **k: None
    except Exception as e:
        print("KB_INFO fbx light patch failed: %s" % e)


def import_model(path):
    """Import any supported model into the current (empty) scene. Raises on failure."""
    ext = os.path.splitext(path)[1].lower()
    if ext == ".obj":
        bpy.ops.wm.obj_import(filepath=path)
    elif ext == ".fbx":
        bpy.ops.import_scene.fbx(filepath=path)
    elif ext == ".dae":
        bpy.ops.wm.collada_import(filepath=path)
    elif ext == ".blend":
        with bpy.data.libraries.load(path) as (src, dst):
            dst.objects = src.objects
        for o in dst.objects:
            if o is not None:
                bpy.context.collection.objects.link(o)
    else:
        raise RuntimeError("unsupported extension " + ext)


def load_parts(path, max_parts=220, allow_split=True):
    """
    Load `path` and return its mesh objects in the canonical kitbash order.

    Canonical means: descending polygon count, which is stable for a given file because it
    is derived from the geometry rather than from import order (importers do not guarantee
    ordering). Ties keep Blender's own ordering, which is itself deterministic per file.

    Returns (objects, notes).
    """
    notes = []
    patch_fbx_lights()
    bpy.ops.wm.read_factory_settings(use_empty=True)
    import_model(path)

    meshes = [o for o in bpy.context.scene.objects
              if o.type == "MESH" and len(o.data.polygons)]

    # Some FBXs import mesh DATA without linking objects; adopt the orphans or the file
    # reads as empty. Seen in the wild: 14 populated meshes, zero scene objects.
    if not meshes and any(len(m.polygons) for m in bpy.data.meshes):
        for me in bpy.data.meshes:
            if not len(me.polygons):
                continue
            bpy.context.collection.objects.link(bpy.data.objects.new(me.name, me))
        meshes = [o for o in bpy.context.scene.objects
                  if o.type == "MESH" and len(o.data.polygons)]
        notes.append("adopted unlinked mesh datablocks")

    if not meshes:
        raise RuntimeError("no meshes")

    # A single welded object exposes nothing to kitbash; loose-part separation recovers the
    # component breakdown the author modelled. Bounded so a 400k blob cannot hang the run.
    if allow_split and len(meshes) == 1 and len(meshes[0].data.polygons) < 200000:
        bpy.ops.object.select_all(action="DESELECT")
        meshes[0].select_set(True)
        bpy.context.view_layer.objects.active = meshes[0]
        try:
            bpy.ops.mesh.separate(type="LOOSE")
            meshes = [o for o in bpy.context.scene.objects
                      if o.type == "MESH" and len(o.data.polygons)]
            notes.append("loose-split into %d" % len(meshes))
        except Exception as e:
            notes.append("no loose split: %s" % e)

    meshes.sort(key=lambda o: -len(o.data.polygons))
    if len(meshes) > max_parts:
        notes.append("capped %d parts to %d" % (len(meshes), max_parts))
        meshes = meshes[:max_parts]

    return meshes, notes


def label_for(code, index):
    """The stable public name of a part: <CODE>-P<nn>, 1-based."""
    return "%s-P%02d" % (code, index + 1)
