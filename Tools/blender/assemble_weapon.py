# Builds a real weapon from a kitbash recipe, at FULL source resolution, with materials.
#
# The browser bench shows decimated 8k proxies so it can hold fifteen models at once. This
# script never touches those proxies. A recipe records only donor + part index + transform,
# so the same numbers replay against the untouched source files — you art-direct on the
# proxy and the asset is built from the original geometry and the original 4K textures.
#
# Recipe format (Tools/weapons/recipes/<name>.json):
# {
#   "name": "Spinfusor_Mk2",
#   "code": "SPIN",
#   "target_length_m": 0.95,        # final size along the muzzle axis
#   "base":  {"donor": "sci-fi-sniper-rifle", "parts": ["SNPR-P07"]},
#   "parts": [
#     {"donor": "sci-fi-space-station-rotor-nexus", "part": "ROTR-P01",
#      "pos": [0.0, 0.02, 0.42], "rot": [0, 90, 0], "scale": 0.6,
#      "category": "Metal"}
#   ]
# }
#
# `category` maps into the material split WeaponVisualForge already understands
# (Metal / Paint / Polymer / Accent / Secondary / Glass / Glow), so an assembled weapon
# lands in the existing pipeline rather than beside it.
#
# Output: Tools/weapons/build/<name>/<name>.fbx  + manifest.json  + textures/
# which is exactly what WeaponVisualForge.Forge() already consumes.
#
# Usage:
#   blender -b -P assemble_weapon.py -- --recipe <file.json> --staging <dir> --out <dir>

import bpy, sys, os, json, math, shutil
from mathutils import Vector

sys.path.append(os.path.dirname(os.path.abspath(__file__)))
import kitbash_common as kb

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []


def arg(n, d=None):
    return argv[argv.index(n) + 1] if n in argv else d


RECIPE = arg("--recipe")
STAGING = arg("--staging")
OUT = arg("--out")

recipe = json.load(open(RECIPE))
NAME = recipe.get("name", "Assembled")
CODE = recipe.get("code", NAME[:4].upper())
TARGET_LEN = float(recipe.get("target_length_m", 0.95))

MODEL_EXT = (".blend", ".fbx", ".obj", ".dae")


def find_source(slug):
    """The same format ranking the triage uses: author's original beats autoconverted."""
    root = os.path.join(STAGING, slug)
    if not os.path.isdir(root):
        raise RuntimeError("donor not staged: " + root)
    for ext in MODEL_EXT:
        hits = []
        for dirpath, _, files in os.walk(root):
            if "__MACOSX" in dirpath:
                continue
            for f in files:
                if f.lower().endswith(ext):
                    hits.append(os.path.join(dirpath, f))
        if hits:
            return sorted(hits, key=len)[0]
    raise RuntimeError("no model file under " + root)


def part_index(label):
    """'SNPR-P07' -> 6. The label is the contract between bench and assembler."""
    return int(label.rsplit("P", 1)[1]) - 1


# Each donor is opened once and its wanted parts copied out, because re-importing a 400k-tri
# source per part would dominate the runtime of a ten-part weapon.
wanted = {}
for spec in [dict(recipe["base"], _base=True)] + list(recipe.get("parts", [])):
    donor = spec["donor"]
    labels = spec.get("parts") or [spec["part"]]
    for lab in labels:
        wanted.setdefault(donor, []).append((lab, spec))

def snapshot(o):
    """
    Copy a part out as plain Python data rather than as a datablock.

    Blender invalidates every datablock when the next donor calls
    read_factory_settings(), and even mesh.copy() does not survive it — the copy dies with
    the file and any later access raises "StructRNA of type Mesh has been removed". Plain
    lists have no such lifetime, so vertices are baked to world space here and the mesh is
    rebuilt from scratch in the assembly pass.

    UVs come along because they are what makes the donor's own textures still line up; a
    part re-added without its UV layer is untexturable no matter what material it gets.
    """
    me = o.data
    me.calc_loop_triangles()
    mw = o.matrix_world
    verts = [tuple(mw @ v.co) for v in me.vertices]
    faces = [tuple(p.vertices) for p in me.polygons]
    uvs = None
    if me.uv_layers:
        src_uv = me.uv_layers[0].data
        uvs = [(tuple(src_uv[li].uv), me.loops[li].vertex_index)
               for p in me.polygons for li in p.loop_indices]
    return {"verts": verts, "faces": faces, "uvs": uvs}


collected = []   # (label, snapshot, spec)

for donor, entries in wanted.items():
    src = find_source(donor)
    parts, notes = kb.load_parts(src)
    for n in notes:
        print("ASM_INFO %s: %s" % (donor, n))

    for lab, spec in entries:
        i = part_index(lab)
        if i < 0 or i >= len(parts):
            print("ASM_ERROR %s out of range (%d parts)" % (lab, len(parts)))
            continue
        o = parts[i]
        collected.append((lab, snapshot(o), spec))
        print("ASM_INFO took %s = %s (%d tris)" % (lab, o.name, len(o.data.polygons)))

# ------------------------------------------------------------------- rebuild in one scene
bpy.ops.wm.read_factory_settings(use_empty=True)

built = []
for lab, snap, spec in collected:
    mesh = bpy.data.meshes.new(lab)
    mesh.from_pydata(snap["verts"], [], snap["faces"])
    mesh.validate(verbose=False)
    mesh.update()

    if snap["uvs"]:
        uv = mesh.uv_layers.new(name="UVMap")
        for li, (co, _vi) in enumerate(snap["uvs"]):
            if li < len(uv.data):
                uv.data[li].uv = co

    o = bpy.data.objects.new(lab, mesh)
    bpy.context.collection.objects.link(o)

    # Recentre each part on its own bounds, so recipe positions mean "where this piece sits
    # on the weapon" rather than "wherever the donor author happened to leave its origin".
    # Without this every number in every recipe would be donor-specific noise.
    if len(mesh.vertices):
        xs = [v.co for v in mesh.vertices]
        lo_p = Vector((min(v.x for v in xs), min(v.y for v in xs), min(v.z for v in xs)))
        hi_p = Vector((max(v.x for v in xs), max(v.y for v in xs), max(v.z for v in xs)))
        centre = (lo_p + hi_p) / 2.0
        for v in mesh.vertices:
            v.co = v.co - centre

    # Scalar or [x,y,z]. Non-uniform matters for kitbashing: a launch rail is a brace
    # stretched thin along one axis, and no amount of uniform scaling gets you there.
    s = spec.get("scale", 1.0)
    if isinstance(s, (int, float)):
        o.scale = (float(s),) * 3
    else:
        o.scale = tuple(float(a) for a in s)
    r = spec.get("rot", [0, 0, 0])
    o.rotation_euler = tuple(math.radians(float(a)) for a in r)
    p = spec.get("pos", [0, 0, 0])
    o.location = tuple(float(a) for a in p)

    o["category"] = spec.get("category", "Metal")
    built.append(o)

if not built:
    print("ASM_ERROR nothing assembled")
    sys.exit(1)

bpy.context.view_layer.update()

# ------------------------------------------------------------------------ normalise scale
lo = Vector((1e18,) * 3)
hi = Vector((-1e18,) * 3)
for o in built:
    for c in o.bound_box:
        w = o.matrix_world @ Vector(c)
        lo = Vector(tuple(min(lo[i], w[i]) for i in range(3)))
        hi = Vector(tuple(max(hi[i], w[i]) for i in range(3)))

size = hi - lo
longest = max(size)
if longest > 1e-6:
    k = TARGET_LEN / longest
    for o in built:
        o.scale = tuple(a * k for a in o.scale)
        o.location = tuple(a * k for a in o.location)
    print("ASM_INFO scaled by %.4f to reach %.2f m" % (k, TARGET_LEN))

bpy.context.view_layer.update()

# Re-centre the whole weapon on the world origin so the muzzle axis and pivots are
# predictable downstream; WeaponVisualForge positions from the origin.
lo = Vector((1e18,) * 3); hi = Vector((-1e18,) * 3)
for o in built:
    for c in o.bound_box:
        w = o.matrix_world @ Vector(c)
        lo = Vector(tuple(min(lo[i], w[i]) for i in range(3)))
        hi = Vector(tuple(max(hi[i], w[i]) for i in range(3)))
mid = (lo + hi) / 2.0
for o in built:
    o.location = tuple(o.location[i] - mid[i] for i in range(3))

# --------------------------------------------------------------------------- name for LOD
# WeaponVisualForge matches geometry to materials ONLY via {Variant}_{Category}_LOD{n}.
# Getting this wrong does not error — it silently renders untextured.
#
# Parts are JOINED per category first. Two Metal parts would otherwise both claim
# _Metal_LOD0 and Blender would silently rename the second to "..._LOD0.001", which the
# forge's LOD parser no longer matches. One mesh per category is also exactly the shape the
# hand-built Spinfusor ships in, so downstream code sees nothing novel.
from collections import defaultdict
groups = defaultdict(list)
for o in built:
    groups[o.get("category", "Metal")].append(o)

joined = []
for cat, objs in groups.items():
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    # Bake transforms first: join keeps only the active object's matrix, and these carry
    # per-part scale/rotation that must survive.
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    if len(objs) > 1:
        bpy.ops.object.join()
    j = bpy.context.view_layer.objects.active
    j.name = "%s_%s_LOD0" % (NAME, cat)
    joined.append(j)
built = joined

# ------------------------------------------------------------------------------- textures
dest = os.path.join(OUT, NAME)
os.makedirs(os.path.join(dest, "textures"), exist_ok=True)

copied = set()
for donor in wanted:
    tex = os.path.join(STAGING, donor, "textures")
    if not os.path.isdir(tex):
        continue
    for f in os.listdir(tex):
        if not f.lower().endswith((".png", ".jpg", ".jpeg", ".tga")):
            continue
        # Donor-prefixed: two donors both shipping "BaseColor.png" would otherwise clobber.
        out_name = "%s__%s" % (donor, f)
        if out_name in copied:
            continue
        shutil.copy2(os.path.join(tex, f), os.path.join(dest, "textures", out_name))
        copied.add(out_name)

# ------------------------------------------------------------------------------ export
for o in bpy.context.scene.objects:
    o.select_set(o in built)
bpy.context.view_layer.objects.active = built[0]

fbx = os.path.join(dest, NAME + ".fbx")
bpy.ops.export_scene.fbx(
    filepath=fbx,
    use_selection=True,
    apply_scale_options="FBX_SCALE_ALL",   # matches the importer's globalScale 100 contract
    object_types={"MESH"},
    mesh_smooth_type="FACE",
    add_leaf_bones=False,
    bake_space_transform=False,
)

manifest = {
    "model_id": NAME,
    "variant": NAME,
    "weapon_id": recipe.get("weapon_id", ""),
    "viewmodel_id": recipe.get("viewmodel_id", ""),
    "parts": [{"label": lab, "category": spec.get("category", "Metal"),
               "donor": spec["donor"]} for lab, _, spec in collected],
    "empties_unity": recipe.get("empties_unity", {}),
    "textures": sorted(copied),
}
json.dump(manifest, open(os.path.join(dest, "manifest.json"), "w"), indent=1)

print("ASM_OK %s parts=%d textures=%d -> %s" % (NAME, len(built), len(copied), fbx))
