# Exports one downloaded model as compact, part-segmented geometry for the kitbash viewer.
#
# Why geometry and not renders: the viewer has to rotate freely and identify the part under
# the cursor. A turntable image sequence would need ~12 angles x 2 passes (beauty + id mask)
# per model — around 6 MB across the library, and still only 12 fixed angles with no real
# picking. Decimated geometry is roughly a tenth of that, rotates continuously, and picks
# exactly. So: decimate hard, quantise to 16-bit, ship the buffers.
#
# Output <out>/<slug>.json:
#   { slug, code, bbox:{min,max}, parts:[{label,name,tris,size}],
#     pos:  base64 Int16   — vertex positions, normalised into the bbox
#     pid:  base64 Uint8   — part index per vertex, indexes `parts`
#     idx:  base64 Uint16 | Uint32 — triangle indices ("i32": true when 32-bit) }
#
# Decimation is per-object with a floor, never global: a single global ratio annihilates
# the small parts (sights, catches, pins) that are precisely what you kitbash with, while
# barely touching the one big receiver that dominates the budget.
#
# Usage:
#   blender -b -P export_kitbash.py -- --model <file> --out <dir> --slug <name> --code XXXX

import bpy, sys, json, os, base64, struct
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []


def arg(n, d=None):
    return argv[argv.index(n) + 1] if n in argv else d


MODEL = arg("--model")
OUT = arg("--out")
SLUG = arg("--slug", "model")
CODE = arg("--code", SLUG[:4].upper())
BUDGET = int(arg("--budget", "8000"))    # target triangles for the whole model
MAX_PARTS = int(arg("--maxparts", "220"))

os.makedirs(OUT, exist_ok=True)

# Blender 5.x's FBX importer sets lamp.cycles.cast_shadow, an attribute CyclesLightSettings
# no longer has, and the whole import aborts on any file containing a light. Lights are
# irrelevant to a geometry export, so the reader is stubbed out rather than worked around.
try:
    import importlib
    _fbx = importlib.import_module("io_scene_fbx.import_fbx")
    if hasattr(_fbx, "blen_read_light"):
        _fbx.blen_read_light = lambda *a, **k: None
except Exception as _e:
    print("EXPORT_INFO could not patch fbx light reader: %s" % _e)

bpy.ops.wm.read_factory_settings(use_empty=True)

ext = os.path.splitext(MODEL)[1].lower()
try:
    if ext == ".obj":
        bpy.ops.wm.obj_import(filepath=MODEL)
    elif ext == ".fbx":
        bpy.ops.import_scene.fbx(filepath=MODEL)
    elif ext == ".dae":
        bpy.ops.wm.collada_import(filepath=MODEL)
    elif ext == ".blend":
        with bpy.data.libraries.load(MODEL) as (src, dst):
            dst.objects = src.objects
        for o in dst.objects:
            if o is not None:
                bpy.context.collection.objects.link(o)
    else:
        raise RuntimeError("unsupported " + ext)
except Exception as e:
    print("EXPORT_ERROR import: %s" % e)
    sys.exit(1)

meshes = [o for o in bpy.context.scene.objects if o.type == "MESH" and len(o.data.polygons)]

# Some FBXs import their mesh DATA but never link an object to the scene — one real file
# arrived with 14 populated meshes and zero objects, which reads identically to "empty
# download" unless you look past the scene graph. Adopt the orphans rather than lose them.
if not meshes and any(len(m.polygons) for m in bpy.data.meshes):
    adopted = 0
    for me in bpy.data.meshes:
        if not len(me.polygons):
            continue
        o = bpy.data.objects.new(me.name, me)
        bpy.context.collection.objects.link(o)
        adopted += 1
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH" and len(o.data.polygons)]
    print("EXPORT_INFO adopted %d unlinked mesh datablocks" % adopted)

if not meshes:
    print("EXPORT_ERROR no meshes")
    sys.exit(1)

# A single welded object exposes nothing to harvest. Loose-part separation recovers the
# component breakdown the author actually modelled; skipped on huge meshes where it would
# take longer than the whole rest of the export.
if len(meshes) == 1 and len(meshes[0].data.polygons) < 200000:
    bpy.ops.object.select_all(action="DESELECT")
    meshes[0].select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    try:
        bpy.ops.mesh.separate(type="LOOSE")
        meshes = [o for o in bpy.context.scene.objects
                  if o.type == "MESH" and len(o.data.polygons)]
        print("EXPORT_INFO loose-split -> %d" % len(meshes))
    except Exception as e:
        print("EXPORT_INFO no loose split: %s" % e)

meshes.sort(key=lambda o: -len(o.data.polygons))
if len(meshes) > MAX_PARTS:
    print("EXPORT_INFO capping %d parts to %d" % (len(meshes), MAX_PARTS))
    for o in meshes[MAX_PARTS:]:
        bpy.data.objects.remove(o, do_unlink=True)
    meshes = meshes[:MAX_PARTS]

# ------------------------------------------------------------------- triangulate
for o in meshes:
    bpy.context.view_layer.objects.active = o
    m = o.modifiers.new("tri", "TRIANGULATE")
    m.min_vertices = 4
    try:
        bpy.ops.object.modifier_apply(modifier=m.name)
    except Exception:
        pass

total = sum(len(o.data.polygons) for o in meshes)
ratio = min(1.0, BUDGET / float(total)) if total else 1.0
print("EXPORT_INFO %d tris across %d parts, ratio %.3f" % (total, len(meshes), ratio))

if ratio < 0.999:
    for o in meshes:
        n = len(o.data.polygons)
        # Floor of 40 tris keeps a small part recognisable; below ~200 leave it alone
        # entirely, since that is where decimation turns a scope ring into a blob.
        if n <= 200:
            continue
        r = max(ratio, 40.0 / n)
        if r >= 0.999:
            continue
        bpy.context.view_layer.objects.active = o
        d = o.modifiers.new("dec", "DECIMATE")
        d.ratio = r
        try:
            bpy.ops.object.modifier_apply(modifier=d.name)
        except Exception:
            pass

# ------------------------------------------------------------------------ bounds
lo = Vector((1e18,) * 3)
hi = Vector((-1e18,) * 3)
for o in meshes:
    for c in o.bound_box:
        w = o.matrix_world @ Vector(c)
        lo = Vector(tuple(min(lo[i], w[i]) for i in range(3)))
        hi = Vector(tuple(max(hi[i], w[i]) for i in range(3)))
centre = (lo + hi) / 2.0
extent = max(max(hi - lo), 1e-9)

pos, pid, idx = bytearray(), bytearray(), []
parts, base = [], 0

for i, o in enumerate(meshes):
    me = o.data
    me.calc_loop_triangles()
    mw = o.matrix_world

    # Only vertices the triangles actually reference. Decimating leaves orphans behind, and
    # importers routinely carry loose verts of their own — one real model came through with
    # 48,836 vertices backing 9,252 triangles, five times more than the geometry needs.
    used = {}
    for t in me.loop_triangles:
        for v in t.vertices:
            if v not in used:
                used[v] = len(used)

    for v in sorted(used, key=used.get):
        w = mw @ me.vertices[v].co
        # Normalise into the bbox then map to full Int16 range; 1/32767 of the model's
        # longest axis is far finer than anything visible at viewer scale.
        for k in range(3):
            q = int(round(((w[k] - centre[k]) / extent) * 32767.0))
            pos += struct.pack("<h", max(-32767, min(32767, q)))
    pid += bytes([i]) * len(used)

    tris = 0
    for t in me.loop_triangles:
        idx.extend(base + used[v] for v in t.vertices)
        tris += 1
    base += len(used)

    d = o.dimensions
    parts.append({
        "label": "%s-P%02d" % (CODE, i + 1),
        "name": o.name[:48],
        "tris": tris,
        "size": [round(d.x, 3), round(d.y, 3), round(d.z, 3)],
    })

big = base > 65535
idx_buf = bytearray()
for v in idx:
    idx_buf += struct.pack("<I" if big else "<H", v)


def b64(b):
    import gzip
    return base64.b64encode(gzip.compress(bytes(b), 9)).decode()


doc = {
    "slug": SLUG, "code": CODE,
    "centre": [centre.x, centre.y, centre.z], "extent": extent,
    "verts": base, "tris": len(idx) // 3,
    "parts": parts,
    "i32": big, "gz": True,
    "pos": b64(pos), "pid": b64(pid), "idx": b64(idx_buf),
}
p = os.path.join(OUT, SLUG + ".json")
json.dump(doc, open(p, "w"))
print("EXPORT_OK %s parts=%d verts=%d tris=%d kb=%d"
      % (SLUG, len(parts), base, len(idx) // 3, os.path.getsize(p) // 1024))
