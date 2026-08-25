"""export_web_parts.py — pack the curated ship parts + decimated armor mannequins into one compact JSON for the
phone kitbash app.  Geometry: quantized int16 positions (per-part scale), uint16/uint32 triangle indices, flat
normals computed in the app.  Run: blender -b --python export_web_parts.py -- --out parts.json
"""
import bpy, bmesh, sys, os, json, base64, struct
import numpy as np
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
def arg(n, d): return argv[argv.index(n) + 1] if n in argv else d
LIB = arg("--lib", "/Users/koshy/Tarsiege-URP/.claude/worktrees/jetpack-kitbash/Concepts/JetpackKitbash/library/ship_parts_library.blend")
OUT = arg("--out", "/Users/koshy/.claude/jobs/d8d61edc/tmp/parts.json")
ASSETS = arg("--assets", "/Users/koshy/Tarsiege-URP/Assets")
ARMOR = {"Light": ASSETS + "/Meshes/Character/Approved/Light/SK_Kite_Light_Gale_v1.fbx",
         "Medium": ASSETS + "/Meshes/Character/Approved/Medium/SK_Roamer_Medium_v1.fbx",
         "Heavy": ASSETS + "/Meshes/Character/Approved/Heavy/SK_Breaker_Heavy_v1.fbx"}

ROLE_TAGS = {}
def _tag(role, ship, ids):
    for i in ids:
        ROLE_TAGS[f"{ship}_p{i:03d}"] = role
_tag("nozzle", "R35", list(range(35, 47)) + [22, 23, 24, 25, 18, 19])
_tag("nozzle", "SPW", [17, 18])
_tag("nozzle", "F3", [17, 35, 11, 14, 12, 13, 9, 10])
_tag("pod", "SPW", [1, 2, 3, 4]); _tag("pod", "SFF", [5, 6, 7, 8]); _tag("pod", "R35", [1, 2]); _tag("pod", "F3", [1, 2])
_tag("wing", "SFF", [9, 10, 11, 12, 14, 17]); _tag("wing", "SPW", [19, 20, 36, 37, 38, 47, 25, 27])
_tag("wing", "R35", [5, 6]); _tag("wing", "F3", [3, 4, 5, 6, 36, 37, 7, 8])
_tag("socket", "R35", [3, 4, 28, 29, 30, 31]); _tag("socket", "SPW", [28, 29, 45, 46, 10, 21, 15, 16, 20])
_tag("socket", "F3", [42, 43, 44, 45, 46, 47])
_tag("spine", "R35", [9, 10, 11, 7, 8, 20, 21, 12, 13, 14, 15, 16]); _tag("spine", "SPW", [9, 11, 34, 6, 41, 42, 39, 40])
_tag("spine", "F3", [26, 39, 40] + list(range(19, 26)) + list(range(28, 34)))
_tag("vent", "SFF", [18, 19, 20, 21, 28, 29, 30, 31, 32, 33]); _tag("vent", "SPW", [23, 24, 33])
_tag("pipe", "SPW", [7, 8, 12, 13, 30, 31])

def pack_mesh(ob, weld=False, decimate_ratio=None):
    me = ob.data
    bm = bmesh.new(); bm.from_mesh(me)
    if weld:
        bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=0.0005)
    bmesh.ops.triangulate(bm, faces=bm.faces)
    bm.to_mesh(me); bm.free()
    if decimate_ratio:
        mod = ob.modifiers.new("Dec", 'DECIMATE'); mod.ratio = decimate_ratio
        dg = bpy.context.evaluated_depsgraph_get()
        me = ob.evaluated_get(dg).to_mesh()
    co = np.empty(len(me.vertices) * 3, dtype=np.float32); me.vertices.foreach_get("co", co); co = co.reshape(-1, 3)
    # apply world matrix (parts already have identity; mannequin may not)
    M = np.array(ob.matrix_world)
    co = co @ M[:3, :3].T + M[:3, 3]
    mn, mx = co.min(axis=0), co.max(axis=0)
    c = (mn + mx) / 2
    ext = float(max((mx - mn).max() / 2, 1e-6))
    q = np.clip(np.round((co - c) / ext * 32767), -32767, 32767).astype(np.int16)
    idx = np.empty(len(me.polygons) * 3, dtype=np.uint32); me.polygons.foreach_get("vertices", idx)
    use16 = len(me.vertices) < 65535
    ib = idx.astype(np.uint16 if use16 else np.uint32)
    return {"n": int(len(me.vertices)), "t": int(len(me.polygons)), "c": [round(float(v), 4) for v in c], "s": round(ext, 5),
            "dims": [round(float(v), 4) for v in (mx - mn)],
            "p": base64.b64encode(q.tobytes()).decode(), "i": base64.b64encode(ib.tobytes()).decode(), "i16": use16}

out = {"parts": {}, "mannequins": {}, "roles": {}}
bpy.ops.wm.read_factory_settings(use_empty=True)
names = sorted(ROLE_TAGS)
with bpy.data.libraries.load(LIB, link=False) as (src, dst):
    dst.objects = [n for n in names if n in src.objects]
for ob in dst.objects:
    bpy.context.scene.collection.objects.link(ob)
    d = pack_mesh(ob, weld=ob.name.startswith("SFF"))
    d["ship"] = ob.name.split("_")[0]; d["role"] = ROLE_TAGS[ob.name]
    out["parts"][ob.name] = d
print("parts", len(out["parts"]))
for cls, path in ARMOR.items():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path)
    meshes = [o for o in bpy.data.objects if o.type == 'MESH' and "LOD1" not in o.name and "LOD2" not in o.name]
    packed = []
    total = sum(len(o.data.polygons) for o in meshes)
    ratio = min(1.0, 6000 / max(total, 1))
    for o in meshes:
        bpy.context.view_layer.objects.active = o
        packed.append(pack_mesh(o, decimate_ratio=ratio))
    out["mannequins"][cls] = packed
    print(cls, "meshes", len(meshes), "tris before", total, "ratio", round(ratio, 3))
out["roles"] = ROLE_TAGS
json.dump(out, open(OUT, "w"), separators=(",", ":"))
print("wrote", OUT, os.path.getsize(OUT) // 1024, "KB")
