# Renders a kitbash part-segmentation pass for one downloaded model.
#
# Produces three things per model, into <out>/<slug>/:
#   beauty.png   - neutral clay render, the thing you actually look at
#   mask.png     - every part flooded with a unique flat colour, no AA, no tonemap
#   parts.json   - [{label, name, rgb, tris}] keyed to those mask colours
#
# The mask is what makes hover work in the viewer: read the pixel under the cursor,
# look the colour up in parts.json, and you know which part is under the mouse. That
# is two images per model regardless of part count, instead of one render per part —
# a 114-part rifle would otherwise need 115 renders and several MB of thumbnails.
#
# Two settings are load-bearing and silently ruin the mask if wrong:
#   * view_transform = 'Standard'  — Filmic/AgX tonemaps the flat colours and the
#     lookup stops matching. This must be set on the SCENE, not the image save.
#   * render_aa = 'OFF'            — any antialiasing blends neighbouring part
#     colours along every edge and invents ids that map to nothing.
#
# Usage (headless):
#   blender -b -P segment_parts.py -- --model <file> --out <dir> --slug <name>

import bpy, sys, json, os, math
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []


def arg(name, default=None):
    return argv[argv.index(name) + 1] if name in argv else default


MODEL = arg("--model")
OUT = arg("--out")
SLUG = arg("--slug", "model")
RES = int(arg("--res", "1000"))
CODE = arg("--code", SLUG[:4].upper())
# Blender is Z-up but the weapon pipeline builds +Z-forward / +Y-up. Rendering a correct
# weapon with a Z-up camera stands it on its tail, which reads as an assembly bug when it
# is only a framing one. --up Y frames in weapon space.
UP = arg("--up", "Z").upper()

os.makedirs(OUT, exist_ok=True)

# ----------------------------------------------------------------- clean slate
bpy.ops.wm.read_factory_settings(use_empty=True)

ext = os.path.splitext(MODEL)[1].lower()
try:
    if ext == ".obj":
        bpy.ops.wm.obj_import(filepath=MODEL)
    elif ext == ".fbx":
        bpy.ops.import_scene.fbx(filepath=MODEL)
    elif ext == ".blend":
        with bpy.data.libraries.load(MODEL) as (src, dst):
            dst.objects = src.objects
        for o in dst.objects:
            if o is not None:
                bpy.context.collection.objects.link(o)
    elif ext == ".dae":
        bpy.ops.wm.collada_import(filepath=MODEL)
    else:
        raise RuntimeError("unsupported extension " + ext)
except Exception as e:
    print("SEGMENT_ERROR import failed: %s" % e)
    sys.exit(1)

meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
if not meshes:
    print("SEGMENT_ERROR no mesh objects after import")
    sys.exit(1)

# A single welded mesh has no parts to harvest as-imported, but loose-part separation
# usually recovers the real component breakdown the author modelled with. Only attempted
# on the degenerate 1-object case, and capped so a 400k-tri blob cannot hang the render.
if len(meshes) == 1 and len(meshes[0].data.polygons) < 250000:
    bpy.ops.object.select_all(action="DESELECT")
    meshes[0].select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    try:
        bpy.ops.mesh.separate(type="LOOSE")
        meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
        print("SEGMENT_INFO loose-split into %d" % len(meshes))
    except Exception as e:
        print("SEGMENT_INFO loose split skipped: %s" % e)

meshes.sort(key=lambda o: -len(o.data.polygons))

# Runaway guard: past a few hundred parts the viewer legend is unusable anyway, and
# the tail is always screws and rivets. Keep the biggest, merge the rest into one row.
MAX_PARTS = 160
overflow = meshes[MAX_PARTS:]
meshes = meshes[:MAX_PARTS]


def idx_to_rgb(i):
    """Index -> exact 8-bit colour. +1 so no part is pure black (the background)."""
    v = i + 1
    return ((v & 0xFF) / 255.0, ((v >> 8) & 0xFF) / 255.0, ((v >> 16) & 0xFF) / 255.0)


parts = []
for i, o in enumerate(meshes):
    r, g, b = idx_to_rgb(i)
    o.color = (r, g, b, 1.0)
    tris = sum(max(0, len(p.vertices) - 2) for p in o.data.polygons)
    dim = o.dimensions
    parts.append({
        "label": "%s-P%02d" % (CODE, i + 1),
        "name": o.name,
        "rgb": [round(r * 255), round(g * 255), round(b * 255)],
        "tris": tris,
        "size": [round(dim.x, 3), round(dim.y, 3), round(dim.z, 3)],
    })

for o in overflow:
    o.color = (0.35, 0.35, 0.35, 1.0)

# --------------------------------------------------------------- frame the shot
lo = Vector((1e18, 1e18, 1e18))
hi = Vector((-1e18, -1e18, -1e18))
for o in meshes + overflow:
    for c in o.bound_box:
        w = o.matrix_world @ Vector(c)
        lo = Vector((min(lo[i], w[i]) for i in range(3)))
        hi = Vector((max(hi[i], w[i]) for i in range(3)))
centre = (lo + hi) / 2.0
radius = max((hi - lo).length / 2.0, 1e-6)

cam_data = bpy.data.cameras.new("cam")
cam_data.type = "ORTHO"
# 2.05 leaves a hair of margin without floating the subject in dead space.
cam_data.ortho_scale = radius * 2.05
cam = bpy.data.objects.new("cam", cam_data)
bpy.context.collection.objects.link(cam)
bpy.context.scene.camera = cam

# Three-quarter view: reads silhouette and depth at once, which a pure side-on
# orthographic does not.
theta, phi = math.radians(52), math.radians(24)
d = radius * 4.0
if UP == "Y":
    offset = Vector((math.cos(phi) * math.cos(theta),
                     math.sin(phi),
                     math.cos(phi) * math.sin(theta)))
else:
    offset = Vector((math.cos(phi) * math.cos(theta),
                     math.cos(phi) * math.sin(theta),
                     math.sin(phi)))
cam.location = centre + offset * d
# Explicit look-at matrix instead of to_track_quat: track_quat's up parameter aims the
# local axis at WORLD +Z regardless, so a +Z-forward weapon always rendered standing on
# its tail no matter where the camera was placed. Build the frame by hand from the
# requested up vector and the roll cannot drift.
from mathutils import Matrix
view = (centre - cam.location).normalized()
up_world = Vector((0, 1, 0)) if UP == "Y" else Vector((0, 0, 1))
right = view.cross(up_world).normalized()
up_cam = right.cross(view)
rot = Matrix((right, up_cam, -view)).transposed().to_4x4()
cam.matrix_world = Matrix.Translation(cam.location) @ rot

# ------------------------------------------------------------------- render cfg
sc = bpy.context.scene
sc.render.engine = "BLENDER_WORKBENCH"
sc.render.resolution_x = RES
sc.render.resolution_y = int(RES * 0.68)
sc.render.resolution_percentage = 100
sc.render.film_transparent = True
sc.render.image_settings.file_format = "PNG"
sc.render.image_settings.color_mode = "RGBA"
# Standard, not AgX: a tonemapped mask no longer matches the ids in parts.json.
sc.view_settings.view_transform = "Standard"
sc.view_settings.look = "None"
sc.view_settings.exposure = 0
sc.view_settings.gamma = 1.0

sh = sc.display.shading

# --- beauty: neutral clay, cavity on so form reads without any material work
sh.light = "STUDIO"
sh.color_type = "SINGLE"
sh.single_color = (0.62, 0.63, 0.65)
sh.show_cavity = True
sh.cavity_type = "BOTH"
sh.curvature_ridge_factor = 1.0
sh.curvature_valley_factor = 1.0
sh.show_object_outline = False
sh.show_specular_highlight = True
sc.display.render_aa = "16"
sc.render.filepath = os.path.join(OUT, "beauty.png")
bpy.ops.render.render(write_still=True)

# --- mask: flat per-object colour, zero AA, zero shading
sh.light = "FLAT"
sh.color_type = "OBJECT"
sh.show_cavity = False
sh.show_specular_highlight = False
sh.show_object_outline = False
sc.display.render_aa = "OFF"
sc.render.filepath = os.path.join(OUT, "mask.png")
bpy.ops.render.render(write_still=True)

json.dump({
    "slug": SLUG,
    "code": CODE,
    "parts": parts,
    "overflow": len(overflow),
    "total_parts": len(meshes) + len(overflow),
}, open(os.path.join(OUT, "parts.json"), "w"), indent=1)

print("SEGMENT_OK %s parts=%d overflow=%d" % (SLUG, len(parts), len(overflow)))
