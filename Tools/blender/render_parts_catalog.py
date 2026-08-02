# Renders every part of a donor model as an isolated tile, so a human (or I) can pick
# kitbash pieces by SHAPE instead of guessing from mesh names. bodyMain_low is obvious;
# "SpaceStationParts_6" is not, and the one wrong guess you make from a name costs a full
# assemble/render round trip.
#
# Uses kitbash_common.load_parts — the same import/split/sort as the bench and the
# assembler — so tile N here IS part label <CODE>-P<N+1> everywhere else. That identity is
# the entire value of the catalog; a private loader here would eventually disagree.
#
# Output: <out>/<slug>/part_###.png  +  parts.json  (label, name, tris, dims)
# A driver stitches the tiles into a labelled contact sheet.
#
# Usage:
#   blender -b -P render_parts_catalog.py -- --model <file> --out <dir> --slug <s> --code XXXX

import bpy, sys, os, json, math
from mathutils import Vector

sys.path.append(os.path.dirname(os.path.abspath(__file__)))
import kitbash_common as kb

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []


def arg(n, d=None):
    return argv[argv.index(n) + 1] if n in argv else d


MODEL = arg("--model")
OUT = arg("--out")
SLUG = arg("--slug", "model")
CODE = arg("--code", SLUG[:4].upper())
TILE_W = int(arg("--tilew", "220"))
TILE_H = int(arg("--tileh", "170"))

dest = os.path.join(OUT, SLUG)
os.makedirs(dest, exist_ok=True)

try:
    parts, notes = kb.load_parts(MODEL)
except Exception as e:
    print("CATALOG_ERROR %s" % e)
    sys.exit(1)
for n in notes:
    print("CATALOG_INFO %s" % n)

# ------------------------------------------------------------------- render setup
sc = bpy.context.scene
sc.render.engine = "BLENDER_WORKBENCH"
sc.render.resolution_x = TILE_W
sc.render.resolution_y = TILE_H
sc.render.resolution_percentage = 100
sc.render.film_transparent = False
sc.render.image_settings.file_format = "PNG"
# Standard, not AgX: tiles are for shape recognition, tonemapping just dims them.
sc.view_settings.view_transform = "Standard"
sh = sc.display.shading
sh.light = "STUDIO"
sh.color_type = "SINGLE"
sh.single_color = (0.62, 0.63, 0.65)
sh.show_cavity = True
sh.cavity_type = "BOTH"
sc.display.render_aa = "8"
try:
    sc.world = bpy.data.worlds.new("w")
    sc.world.color = (0.09, 0.10, 0.12)
except Exception:
    pass

cam_data = bpy.data.cameras.new("cam")
cam_data.type = "ORTHO"
cam = bpy.data.objects.new("cam", cam_data)
bpy.context.collection.objects.link(cam)
sc.camera = cam

theta, phi = math.radians(52), math.radians(24)
view_dir = Vector((math.cos(phi) * math.cos(theta),
                   math.cos(phi) * math.sin(theta),
                   math.sin(phi)))

meta = []
for i, o in enumerate(parts):
    # Isolate: render flags only — reparenting or deleting would change indices.
    for other in parts:
        other.hide_render = (other is not o)

    bb = [o.matrix_world @ Vector(c) for c in o.bound_box]
    lo = Vector((min(v[k] for v in bb) for k in range(3)))
    hi = Vector((max(v[k] for v in bb) for k in range(3)))
    centre = (lo + hi) / 2.0
    radius = max((hi - lo).length / 2.0, 1e-6)

    cam_data.ortho_scale = radius * 2.4
    cam.location = centre + view_dir * radius * 4.0
    direction = centre - cam.location
    cam.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()

    sc.render.filepath = os.path.join(dest, "part_%03d.png" % i)
    bpy.ops.render.render(write_still=True)

    d = o.dimensions
    meta.append({
        "label": kb.label_for(CODE, i),
        "name": o.name[:48],
        "tris": sum(max(0, len(p.vertices) - 2) for p in o.data.polygons),
        "dims": [round(d.x, 3), round(d.y, 3), round(d.z, 3)],
    })

json.dump({"slug": SLUG, "code": CODE, "parts": meta},
          open(os.path.join(dest, "parts.json"), "w"), indent=1)
print("CATALOG_OK %s tiles=%d" % (SLUG, len(meta)))
