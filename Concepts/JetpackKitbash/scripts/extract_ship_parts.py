"""extract_ship_parts.py — build the reusable ship-part library for jetpack kitbashing.

Reads the four ship packs (read-only, from the primary Tarsiege tree), separates each ship into
loose parts, names them stably (<Ship>_p### sorted by vertex count then position), saves one
library .blend, and renders labelled contact sheets so parts can be identified by eye.

Run:  blender -b --python extract_ship_parts.py -- [--out DIR] [--assets DIR] [--sf-obj PATH]

SF_Fighter ships as FBX 6100 (2006 binary) which Blender cannot read; it is fed in as an OBJ
exported from Unity's imported mesh (see README.md, "SF_Fighter path").
Non-destructive: never writes into the Unity Assets tree.
"""
import bpy, sys, os, json, math
import numpy as np
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
def arg(name, default):
    return argv[argv.index(name) + 1] if name in argv else default

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.abspath(arg("--out", os.path.join(HERE, "..", "library")))
ASSETS = arg("--assets", "/Users/koshy/Tarsiege-URP/Assets")
SF_OBJ = arg("--sf-obj", os.path.join(OUT, "SF_Fighter_unity_export.obj"))
TOPN = int(arg("--top", "48"))
os.makedirs(OUT, exist_ok=True)

SHIPS = [
    ("F3", ASSETS + "/F3_Corvette/Meshes/F3_Grey.FBX", "fbx"),
    ("R35", ASSETS + "/R35/Meshes/Dropship_R35.FBX", "fbx"),
    ("SPW", ASSETS + "/Sparrow_Fighter/Meshes/Sparrow_grey.FBX", "fbx"),
    ("SFF", SF_OBJ, "obj"),
]

def bounds(objs):
    pts = [o.matrix_world @ Vector(c) for o in objs for c in o.bound_box]
    mn = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    mx = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return mn, mx

def setup_render(scene, res=320):
    scene.render.engine = 'BLENDER_WORKBENCH'
    scene.display.shading.light = 'STUDIO'
    scene.display.shading.color_type = 'OBJECT'
    scene.display.shading.show_cavity = True
    scene.display.shading.show_object_outline = True
    scene.display.shading.show_specular_highlight = True
    scene.render.resolution_x = res
    scene.render.resolution_y = res
    scene.render.resolution_percentage = 100
    scene.render.film_transparent = False
    scene.view_settings.view_transform = 'Standard'
    scene.world = scene.world or bpy.data.worlds.new("W")
    scene.world.color = (0.12, 0.13, 0.15)

def make_camera(scene, name="Cam"):
    cam_data = bpy.data.cameras.new(name)
    cam_data.lens_unit = 'FOV'
    cam_data.angle = math.radians(38)
    cam = bpy.data.objects.new(name, cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    return cam

def frame(cam, objs, direction=(1.0, -1.0, 0.75), pad=1.25):
    mn, mx = bounds(objs)
    c = (mn + mx) / 2
    r = max((mx - mn).length / 2, 1e-3)
    d = Vector(direction).normalized()
    dist = r * pad / math.sin(cam.data.angle / 2)
    cam.location = c + d * dist
    cam.rotation_euler = (c - cam.location).to_track_quat('-Z', 'Y').to_euler()
    cam.data.clip_end = dist * 10
    cam.data.clip_start = min(dist * 0.01, 0.5)
    return c, r

def add_label(scene, cam, text, size=0.06):
    cu = bpy.data.curves.new("lbl", 'FONT')
    cu.body = text
    cu.size = size
    cu.align_x = 'LEFT'
    ob = bpy.data.objects.new("lbl", cu)
    scene.collection.objects.link(ob)
    ob.parent = cam
    h = math.tan(cam.data.angle / 2)
    ob.location = (-h * 0.95, -h * 0.92, -1.0)
    ob.color = (1, 1, 1, 1)
    return ob

def tile(images, cols, out_path):
    tiles = []
    w = h = None
    for p in images:
        img = bpy.data.images.load(p)
        w, h = img.size
        arr = np.array(img.pixels[:], dtype=np.float32).reshape(h, w, 4)
        tiles.append(arr)
        bpy.data.images.remove(img)
    rows = math.ceil(len(tiles) / cols)
    blank = np.zeros((h, w, 4), dtype=np.float32)
    while len(tiles) < rows * cols:
        tiles.append(blank)
    row_blocks = [np.concatenate(tiles[r * cols:(r + 1) * cols], axis=1) for r in range(rows)]
    sheet = np.concatenate(row_blocks[::-1], axis=0)
    out = bpy.data.images.new("sheet", sheet.shape[1], sheet.shape[0], alpha=True)
    out.pixels = sheet.ravel().tolist()
    out.filepath_raw = out_path
    out.file_format = 'PNG'
    out.save()
    bpy.data.images.remove(out)

def palette(i):
    import colorsys
    h = (i * 0.61803398875) % 1.0
    r, g, b = colorsys.hsv_to_rgb(h, 0.55, 0.9)
    return (r, g, b, 1.0)

# ---------------------------------------------------------------------------------------------
bpy.ops.wm.read_factory_settings(use_empty=True)
lib_scene = bpy.context.scene
lib_scene.name = "ShipPartsLibrary"
index = {}
sheet_jobs = []

for ship, path, kind in SHIPS:
    if not os.path.exists(path):
        print("MISSING", ship, path)
        index[ship] = {"error": "missing " + path}
        continue
    before = set(bpy.data.objects)
    if kind == "fbx":
        bpy.ops.import_scene.fbx(filepath=path)
    else:
        bpy.ops.wm.obj_import(filepath=path, forward_axis='NEGATIVE_Z', up_axis='Y')
    new = [o for o in bpy.data.objects if o not in before]
    meshes = [o for o in new if o.type == 'MESH']
    bpy.ops.object.select_all(action='DESELECT')
    for o in meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    if kind == "obj":
        # Unity-exported OBJ carries split (hard-normal) vertices: weld before splitting into parts
        for o in meshes:
            bpy.context.view_layer.objects.active = o
            bpy.ops.object.mode_set(mode='EDIT')
            bpy.ops.mesh.select_all(action='SELECT')
            bpy.ops.mesh.remove_doubles(threshold=0.0005)
            bpy.ops.object.mode_set(mode='OBJECT')
    parts = []
    for o in meshes:
        bpy.ops.object.select_all(action='DESELECT')
        o.select_set(True)
        bpy.context.view_layer.objects.active = o
        src = o.name
        bpy.ops.object.mode_set(mode='EDIT')
        bpy.ops.mesh.select_all(action='SELECT')
        bpy.ops.mesh.separate(type='LOOSE')
        bpy.ops.object.mode_set(mode='OBJECT')
        for p in bpy.context.selected_objects:
            if p.type == 'MESH':
                p["src_object"] = src
                parts.append(p)
    for o in new:
        if o.type != 'MESH' and o.name in bpy.data.objects:
            bpy.data.objects.remove(o)
    def key(p):
        mn, mx = bounds([p])
        c = (mn + mx) / 2
        return (-len(p.data.vertices), round(c.x, 2), round(c.y, 2), round(c.z, 2))
    parts.sort(key=key)
    col = bpy.data.collections.new(ship)
    lib_scene.collection.children.link(col)
    rows = []
    for i, p in enumerate(parts):
        name = f"{ship}_p{i:03d}"
        p.name = name
        p.data.name = name
        for c in list(p.users_collection):
            c.objects.unlink(p)
        col.objects.link(p)
        p.color = palette(i)
        mn, mx = bounds([p])
        c = (mn + mx) / 2
        rows.append({"name": name, "src": p["src_object"], "verts": len(p.data.vertices),
                     "dims": [round(v, 3) for v in (mx - mn)], "center": [round(v, 3) for v in c]})
    shipmn, shipmx = bounds(parts)
    index[ship] = {"source": path, "parts": len(parts), "ship_dims": [round(v, 3) for v in (shipmx - shipmn)],
                   "ship_center": [round(v, 3) for v in ((shipmn + shipmx) / 2)], "part_rows": rows}
    sheet_jobs.append((ship, parts))
    print(ship, len(parts), "parts; dims", index[ship]["ship_dims"])

bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT, "ship_parts_library.blend"))
json.dump(index, open(os.path.join(OUT, "ship_parts_index.json"), "w"), indent=1)

# ---------------------------------------------------------------------------------------------
setup_render(lib_scene, 320)
cam = make_camera(lib_scene)
lbl = None
for ship, parts in sheet_jobs:
    for o in bpy.data.objects:
        if o.type == 'MESH':
            o.hide_render = (o.name.split("_p")[0] != ship)
    lib_scene.render.resolution_x = lib_scene.render.resolution_y = 1100
    for view, d in (("iso", (1, -1, 0.75)), ("top", (0.001, -0.001, 1)), ("side", (1, 0.001, 0.001)), ("rear", (0.001, -1, 0.3)), ("front", (0.001, 1, 0.3))):
        frame(cam, parts, d, pad=1.05)
        if lbl: bpy.data.objects.remove(lbl)
        lbl = add_label(lib_scene, cam, f"{ship}  {view}  dims={index[ship]['ship_dims']}", 0.045)
        lib_scene.render.filepath = os.path.join(OUT, f"{ship}_overview_{view}.png")
        bpy.ops.render.render(write_still=True)
    lib_scene.render.resolution_x = lib_scene.render.resolution_y = 320
    thumbs = []
    for p in parts[:TOPN]:
        for o in parts:
            o.hide_render = (o is not p)
        frame(cam, [p], (1, -1, 0.75), pad=1.15)
        if lbl: bpy.data.objects.remove(lbl)
        dims = index[ship]["part_rows"][parts.index(p)]["dims"]
        lbl = add_label(lib_scene, cam, f"{p.name} v{len(p.data.vertices)}\n{dims[0]:.2f}x{dims[1]:.2f}x{dims[2]:.2f}", 0.05)
        fp = os.path.join(OUT, f"_thumb_{p.name}.png")
        lib_scene.render.filepath = fp
        bpy.ops.render.render(write_still=True)
        thumbs.append(fp)
    tile(thumbs, 8, os.path.join(OUT, f"{ship}_parts_sheet.png"))
    for fp in thumbs:
        os.remove(fp)
print("DONE", OUT)
