"""Tarsiege Kitbash — Blender add-on for snapping ship parts into jetpack layouts.

Install: Edit ▸ Preferences ▸ Add-ons ▸ Install… (this file), enable "Tarsiege Kitbash".
   or:  Text Editor ▸ open this file ▸ Run Script (registers for the session).
Panel:   3D Viewport ▸ sidebar (N) ▸ "Kitbash" tab.

What it gives you on top of Blender's native G/R/S + snapping:
  Frame      load the approved armor mannequin for a class, JetpackRoot at the bible mount origin,
             wire envelope guide (bible deployed band) and throat-radius reference.
  Parts      browse library/ship_parts_library.blend by ship / role / search; one click appends a part,
             re-centres its origin, fits it to a size, parents it to the root and drops it at the cursor.
  Shape      Fit (uniform, by long/mid/short axis) · Orient (long axis → ±X/±Y/±Z, wide end first) ·
             Origin-to-bounds (grab an end to snap it) · Aim at cursor · Live Mirror across the root plane.
  Snap       Snap presets (face-snap + align rotation) · Drop onto surface (raycast along an axis) ·
             Attach to active (move selection so its origin sits on the active's nearest bbox face).
  Emitters   JetEmitter_<tag> at a nozzle's wide end (+ optional HeatCore/Wake proxy) · Validate 4/4/2.
  Materials  V5 palette (Armor/Key/Paint/Mechanical/Actuator/Dark/Throat/Signal).
  Export     manifest.json (root-relative transforms, emitters, envelope, tris) · hardware FBX (Unity axes) ·
             hero snapshot render.
All operations are non-destructive to the library and the Unity project.
"""
bl_info = {
    "name": "Tarsiege Kitbash",
    "author": "Tarsiege / Claude",
    "version": (0, 1, 0),
    "blender": (4, 2, 0),
    "location": "3D Viewport ▸ Sidebar ▸ Kitbash",
    "description": "Snap ship-pack parts into jetpack layouts (library browser, fit/orient/mirror/snap, emitters, export)",
    "category": "Object",
}

import bpy, bmesh, json, math, os
import numpy as np
from mathutils import Vector, Matrix
from bpy.props import (StringProperty, EnumProperty, FloatProperty, BoolProperty, IntProperty,
                       CollectionProperty, PointerProperty)

# ------------------------------------------------------------------------------------------------------
# constants (mirrors build_jetpack_mockups.py / JET_HARDWARE_DESIGN_BIBLE)
CLASSES = [("Light", "Light / Kite", "4 blade turbines"), ("Medium", "Medium / Roamer", "4 delta foils"),
           ("Heavy", "Heavy / Breaker", "2 macro wings")]
MOUNT = {"Light": (0.0, 0.198, 1.345), "Medium": (0.0, 0.260, 1.335), "Heavy": (0.0, 0.325, 1.330)}
NOZZLE_R = {"Light": 0.031, "Medium": 0.045, "Heavy": 0.072}
ENVELOPE = {"Light": (0.52, 0.56), "Medium": (0.58, 0.58), "Heavy": (0.72, 0.52)}   # W × H max (m)
EMITTER_TAGS = {"Light": ("UL", "UR", "LL", "LR"), "Medium": ("UL", "UR", "LL", "LR"), "Heavy": ("L", "R")}
ARMOR_REL = {"Light": "Meshes/Character/Approved/Light/SK_Kite_Light_Gale_v1.fbx",
             "Medium": "Meshes/Character/Approved/Medium/SK_Roamer_Medium_v1.fbx",
             "Heavy": "Meshes/Character/Approved/Heavy/SK_Breaker_Heavy_v1.fbx"}
SHIPS = [("ALL", "All ships", ""), ("R35", "R35 Caravan", ""), ("SPW", "Sparrow Kestrel", ""),
         ("F3", "F3 Havoc", ""), ("SFF", "SF-Fighter Shrike", "")]
ROLES = [("ALL", "All roles", ""), ("nozzle", "Nozzle / throat", ""), ("pod", "Pod / nacelle", ""),
         ("wing", "Wing / foil / fin", ""), ("socket", "Socket / actuator", ""), ("spine", "Spine / plate", ""),
         ("vent", "Vent / gill / key", ""), ("pipe", "Pipe", ""), ("other", "Untagged", "")]
# role tags from INVENTORY.md (part id -> role); untagged parts show under "other"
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
_tag("vent", "SFF", list(range(18, 48))); _tag("vent", "SPW", [23, 24, 33])
_tag("pipe", "SPW", [7, 8, 12, 13, 30, 31])

PALETTE = {  # name: (base, metallic, rough, emission, strength)
    "Armor_Light": ((0.11, 0.16, 0.22), 0.52, 0.58, None, 0), "Armor_Medium": ((0.17, 0.12, 0.06), 0.52, 0.58, None, 0),
    "Armor_Heavy": ((0.145, 0.032, 0.029), 0.52, 0.58, None, 0),
    "Key_Light": ((0.23, 0.40, 0.45), 0.6, 0.45, None, 0), "Key_Medium": ((0.28, 0.125, 0.052), 0.6, 0.45, None, 0),
    "Key_Heavy": ((0.30, 0.18, 0.052), 0.6, 0.45, None, 0),
    "Paint_Gale": ((0.140, 0.290, 0.245), 0.10, 0.62, None, 0), "Mechanical": ((0.025, 0.030, 0.040), 0.88, 0.22, None, 0),
    "Actuator": ((0.28, 0.31, 0.34), 0.92, 0.18, None, 0), "Dark": ((0.003, 0.005, 0.008), 0.18, 0.32, None, 0),
    "Throat": ((0.002, 0.004, 0.006), 0.10, 0.40, None, 0), "Signal_Gale": ((0.02, 0.06, 0.05), 0.2, 0.3, (0.145, 0.85, 0.51), 6.0),
    "FX_HeatCore": ((0.9, 0.97, 1.0), 0.0, 1.0, (0.85, 0.97, 1.0), 2.2), "FX_Wake": ((0.55, 0.62, 1.0), 0.0, 1.0, (0.45, 0.58, 1.0), 0.5),
    "Mannequin": ((0.05, 0.055, 0.065), 0.25, 0.7, None, 0),
}

# ------------------------------------------------------------------------------------------------------
# helpers
def get_mat(name):
    full = "KB_" + name
    m = bpy.data.materials.get(full)
    if m:
        return m
    base, metallic, rough, emission, strength = PALETTE[name]
    m = bpy.data.materials.new(full)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*base, 1)
    b.inputs["Metallic"].default_value = metallic
    b.inputs["Roughness"].default_value = rough
    if emission:
        b.inputs["Emission Color"].default_value = (*emission, 1)
        b.inputs["Emission Strength"].default_value = strength
    if name.startswith("FX_"):
        b.inputs["Alpha"].default_value = 0.4 if name == "FX_HeatCore" else 0.06
        m.surface_render_method = 'BLENDED'
    m.diffuse_color = (*base, 1)
    return m

def settings(context):
    return context.scene.kitbash

def find_root(context):
    for o in context.scene.objects:
        if o.name.startswith("JetpackRoot_"):
            return o
    return None

def mesh_dims(ob):
    me = ob.data
    if not me.vertices:
        return Vector((0, 0, 0))
    co = np.empty(len(me.vertices) * 3, dtype=np.float32)
    me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3)
    return Vector(co.max(axis=0) - co.min(axis=0))

def axis_order(ob):
    d = mesh_dims(ob)
    order = sorted(range(3), key=lambda i: -d[i])
    return order, d

def wide_sign(ob, axis):
    me = ob.data
    co = np.empty(len(me.vertices) * 3, dtype=np.float32)
    me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3)
    cs = co[:, axis]
    lo, hi = cs.min(), cs.max()
    L = max(hi - lo, 1e-6)
    others = [i for i in range(3) if i != axis]
    def spread(mask):
        if mask.sum() < 3:
            return 0.0
        q = co[mask][:, others]
        return float((q.max(axis=0) - q.min(axis=0)).max())
    return 1 if spread(cs > hi - 0.22 * L) >= spread(cs < lo + 0.22 * L) else -1

def recentre(ob):
    me = ob.data
    co = np.empty(len(me.vertices) * 3, dtype=np.float32)
    me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3)
    c = Vector((co.max(axis=0) + co.min(axis=0)) / 2)
    me.transform(Matrix.Translation(-c))
    ob.matrix_world = ob.matrix_world @ Matrix.Translation(c)

def world_bbox(objs):
    pts = [o.matrix_world @ Vector(c) for o in objs for c in o.bound_box]
    if not pts:
        return None, None
    mn = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    mx = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return mn, mx

def hardware_objects(context):
    root = find_root(context)
    if not root:
        return []
    return [o for o in context.scene.objects if o.type == 'MESH' and o.parent == root and not o.name.startswith("FXProxy_")
            and not o.name.startswith("KB_Envelope")]

def axis_vec(token):
    sign = -1 if token.startswith("-") else 1
    i = "XYZ".index(token[-1])
    v = Vector((0, 0, 0)); v[i] = sign
    return v

def parent_keep(ob, root):
    bpy.context.view_layer.update()
    mw = ob.matrix_world.copy()
    ob.parent = root
    ob.matrix_parent_inverse = root.matrix_world.inverted()
    ob.matrix_world = mw

# ------------------------------------------------------------------------------------------------------
# properties
class KB_PartItem(bpy.types.PropertyGroup):
    name: StringProperty()
    ship: StringProperty()
    role: StringProperty()
    verts: IntProperty()
    dims: StringProperty()

class KB_Settings(bpy.types.PropertyGroup):
    library: StringProperty(name="Library .blend", subtype='FILE_PATH',
                            default="//../library/ship_parts_library.blend")
    assets: StringProperty(name="Unity Assets", subtype='DIR_PATH', default="/Users/koshy/Tarsiege-URP/Assets/")
    jet_class: EnumProperty(name="Class", items=CLASSES, default="Medium")
    ship: EnumProperty(name="Ship", items=SHIPS, default="ALL")
    role: EnumProperty(name="Role", items=ROLES, default="ALL")
    search: StringProperty(name="Search", options={'TEXTEDIT_UPDATE'})
    min_verts: IntProperty(name="Min verts", default=8, min=0)
    parts: CollectionProperty(type=KB_PartItem)
    part_index: IntProperty()
    fit_axis: EnumProperty(name="Fit axis", items=[("long", "Long", ""), ("mid", "Mid", ""), ("short", "Short", "")], default="long")
    fit_size: FloatProperty(name="Size (m)", default=0.25, min=0.001, unit='LENGTH')
    orient_axis: EnumProperty(name="Long axis →", items=[(a, a, "") for a in ("+X", "-X", "+Y", "-Y", "+Z", "-Z")], default="+X")
    orient_wide_first: BoolProperty(name="Wide end first", default=True)
    origin_face: EnumProperty(name="Origin →", items=[(a, a, "") for a in ("C", "+X", "-X", "+Y", "-Y", "+Z", "-Z")], default="C")
    drop_axis: EnumProperty(name="Drop along", items=[(a, a, "") for a in ("-Z", "+Z", "-Y", "+Y", "-X", "+X")], default="-Y")
    drop_align: BoolProperty(name="Align to surface", default=True)
    emitter_tag: EnumProperty(name="Tag", items=[(t, t, "") for t in ("UL", "UR", "LL", "LR", "L", "R")], default="UL")
    emitter_fx: BoolProperty(name="Add FX proxies", default=True)
    material: EnumProperty(name="Material", items=[(k, k, "") for k in PALETTE if k != "Mannequin"], default="Mechanical")
    export_dir: StringProperty(name="Export dir", subtype='DIR_PATH', default="//")
    layout_name: StringProperty(name="Layout name", default="JPxx_MyLayout")

# ------------------------------------------------------------------------------------------------------
# operators — frame
class KB_OT_load_frame(bpy.types.Operator):
    """Import the approved armor mannequin for the class, add JetpackRoot at the bible mount origin + envelope guide"""
    bl_idname = "kitbash.load_frame"; bl_label = "Load Frame"; bl_options = {'REGISTER', 'UNDO'}
    with_mannequin: BoolProperty(name="Import mannequin", default=True)

    def execute(self, context):
        s = settings(context); cls = s.jet_class
        root = find_root(context)
        if root is None:
            root = bpy.data.objects.new(f"JetpackRoot_{cls}", None)
            root.empty_display_type = 'ARROWS'; root.empty_display_size = 0.08
            context.scene.collection.objects.link(root)
        root.name = f"JetpackRoot_{cls}"
        root.location = MOUNT[cls]
        root["jet_class"] = cls
        # envelope guide
        guide = bpy.data.objects.get("KB_Envelope")
        if guide is None:
            me = bpy.data.meshes.new("KB_Envelope")
            bm = bmesh.new(); bmesh.ops.create_cube(bm, size=1.0); bm.to_mesh(me); bm.free()
            guide = bpy.data.objects.new("KB_Envelope", me)
            context.scene.collection.objects.link(guide)
            guide.display_type = 'WIRE'; guide.hide_render = True; guide.hide_select = True
        w, h = ENVELOPE[cls]
        guide.parent = root; guide.matrix_parent_inverse = Matrix.Identity(4)
        guide.matrix_basis = Matrix.Translation((0, 0.12, 0)) @ Matrix.Diagonal((w, 0.30, h, 1))
        # throat reference ring
        ring = bpy.data.objects.get("KB_ThroatRef")
        if ring is None:
            me = bpy.data.meshes.new("KB_ThroatRef")
            bm = bmesh.new(); bmesh.ops.create_circle(bm, cap_ends=False, radius=1.0, segments=32); bm.to_mesh(me); bm.free()
            ring = bpy.data.objects.new("KB_ThroatRef", me)
            context.scene.collection.objects.link(ring)
            ring.display_type = 'WIRE'; ring.hide_render = True; ring.hide_select = True
        r = NOZZLE_R[cls]
        ring.parent = root; ring.matrix_parent_inverse = Matrix.Identity(4)
        ring.matrix_basis = Matrix.Translation((0, 0.30, -0.16)) @ Matrix.Rotation(math.radians(90), 4, 'X') @ Matrix.Diagonal((r, r, r, 1))
        if self.with_mannequin:
            for o in list(context.scene.objects):
                if o.get("kb_mannequin"):
                    bpy.data.objects.remove(o)
            path = os.path.join(bpy.path.abspath(s.assets), ARMOR_REL[cls])
            if not os.path.exists(path):
                self.report({'WARNING'}, f"armor FBX not found: {path}")
            else:
                before = set(bpy.data.objects)
                bpy.ops.import_scene.fbx(filepath=path)
                new = [o for o in bpy.data.objects if o not in before]
                col = bpy.data.collections.get("Mannequin") or bpy.data.collections.new("Mannequin")
                if col.name not in context.scene.collection.children:
                    context.scene.collection.children.link(col)
                for o in new:
                    o["kb_mannequin"] = True
                    for c in list(o.users_collection):
                        c.objects.unlink(o)
                    col.objects.link(o)
                    o.hide_select = True
                    if o.type == 'MESH':
                        if "LOD1" in o.name or "LOD2" in o.name:
                            o.hide_render = True; o.hide_viewport = True
                        o.data.materials.clear(); o.data.materials.append(get_mat("Mannequin"))
                    elif o.type == 'ARMATURE':
                        o.hide_render = True; o.hide_viewport = True
                for img in list(bpy.data.images):
                    if img.name != "Render Result" and img.users <= 1:
                        bpy.data.images.remove(img)
                for m in list(bpy.data.materials):
                    if m.users == 0:
                        bpy.data.materials.remove(m)
        context.scene.cursor.location = root.location + Vector((0, 0.06, 0))
        self.report({'INFO'}, f"{cls} frame ready — root at {tuple(round(v, 3) for v in MOUNT[cls])}, throat r={r} m")
        return {'FINISHED'}

# operators — parts
class KB_OT_refresh_parts(bpy.types.Operator):
    """Re-read library/ship_parts_index.json and apply ship/role/search filters"""
    bl_idname = "kitbash.refresh_parts"; bl_label = "Refresh"

    def execute(self, context):
        s = settings(context)
        lib = bpy.path.abspath(s.library)
        idx = os.path.join(os.path.dirname(lib), "ship_parts_index.json")
        if not os.path.exists(idx):
            self.report({'ERROR'}, f"index not found next to library: {idx}")
            return {'CANCELLED'}
        data = json.load(open(idx))
        s.parts.clear()
        q = s.search.lower().strip()
        for ship, info in data.items():
            if s.ship != "ALL" and ship != s.ship:
                continue
            for r in info.get("part_rows", []):
                role = ROLE_TAGS.get(r["name"], "other")
                if s.role != "ALL" and role != s.role:
                    continue
                if r["verts"] < s.min_verts:
                    continue
                label = f"{r['name']} {role} {r['src']}".lower()
                if q and q not in label:
                    continue
                it = s.parts.add()
                it.name = r["name"]; it.ship = ship; it.role = role; it.verts = r["verts"]
                it.dims = "×".join(f"{v:.2f}" for v in r["dims"])
        s.part_index = min(s.part_index, max(len(s.parts) - 1, 0))
        return {'FINISHED'}

class KB_OT_add_part(bpy.types.Operator):
    """Append the highlighted library part: recentre, fit to size, parent to root, place at the 3D cursor"""
    bl_idname = "kitbash.add_part"; bl_label = "Add Part"; bl_options = {'REGISTER', 'UNDO'}
    part_name: StringProperty()

    def execute(self, context):
        s = settings(context)
        name = self.part_name or (s.parts[s.part_index].name if s.parts else "")
        if not name:
            self.report({'ERROR'}, "no part selected"); return {'CANCELLED'}
        lib = bpy.path.abspath(s.library)
        if not os.path.exists(lib):
            self.report({'ERROR'}, f"library not found: {lib}"); return {'CANCELLED'}
        with bpy.data.libraries.load(lib, link=False) as (src, dst):
            if name not in src.objects:
                self.report({'ERROR'}, f"{name} not in library"); return {'CANCELLED'}
            dst.objects = [name]
        ob = dst.objects[0]
        ob.name = f"{name}_{ROLE_TAGS.get(name, 'part')}"
        ob.matrix_world = Matrix.Identity(4)
        col = bpy.data.collections.get("Kitbash") or bpy.data.collections.new("Kitbash")
        if col.name not in context.scene.collection.children:
            context.scene.collection.children.link(col)
        col.objects.link(ob)
        recentre(ob)
        ob.matrix_world = Matrix.Translation(context.scene.cursor.location)
        ob["kb_part"] = name
        order, d = axis_order(ob)
        idx = {"long": order[0], "mid": order[1], "short": order[2]}[s.fit_axis]
        sc = s.fit_size / max(d[idx], 1e-6)
        ob.scale = (sc, sc, sc)
        for p in ob.data.polygons:
            p.use_smooth = True
        bev = ob.modifiers.new("Bevel", 'BEVEL'); bev.width = 0.0025; bev.segments = 2
        bev.limit_method = 'ANGLE'; bev.angle_limit = math.radians(28)
        ob.data.materials.clear()
        mat_name = {"nozzle": "Mechanical", "pod": "Armor_" + s.jet_class, "wing": "Armor_" + s.jet_class,
                    "socket": "Actuator", "spine": "Mechanical", "vent": "Key_" + s.jet_class, "pipe": "Actuator"}.get(ROLE_TAGS.get(name, ""), "Mechanical")
        ob.data.materials.append(get_mat(mat_name))
        root = find_root(context)
        if root:
            parent_keep(ob, root)
        for o in context.selected_objects:
            o.select_set(False)
        ob.select_set(True); context.view_layer.objects.active = ob
        self.report({'INFO'}, f"added {name} ({ob.dimensions.x:.3f}×{ob.dimensions.y:.3f}×{ob.dimensions.z:.3f} m)")
        return {'FINISHED'}

# operators — shape
class KB_OT_fit(bpy.types.Operator):
    """Uniformly scale selected parts so the chosen principal axis equals Size"""
    bl_idname = "kitbash.fit"; bl_label = "Fit"; bl_options = {'REGISTER', 'UNDO'}

    def execute(self, context):
        s = settings(context)
        n = 0
        for ob in context.selected_objects:
            if ob.type != 'MESH':
                continue
            order, d = axis_order(ob)
            idx = {"long": order[0], "mid": order[1], "short": order[2]}[s.fit_axis]
            sc = s.fit_size / max(d[idx], 1e-6)
            ob.scale = (sc, sc, sc); n += 1
        self.report({'INFO'}, f"fitted {n} object(s)")
        return {'FINISHED'}

class KB_OT_orient(bpy.types.Operator):
    """Rotate selected parts so their long axis points along the chosen world axis (wide end first if enabled)"""
    bl_idname = "kitbash.orient"; bl_label = "Orient"; bl_options = {'REGISTER', 'UNDO'}

    def execute(self, context):
        context.view_layer.update()
        s = settings(context)
        target = axis_vec(s.orient_axis)
        for ob in context.selected_objects:
            if ob.type != 'MESH':
                continue
            order, d = axis_order(ob)
            sign = wide_sign(ob, order[0]) if s.orient_wide_first else 1
            src = Vector((0, 0, 0)); src[order[0]] = sign
            loc = ob.matrix_world.translation.copy()
            scale = ob.matrix_world.to_scale()
            q = src.rotation_difference(target)
            ob.matrix_world = Matrix.Translation(loc) @ q.to_matrix().to_4x4() @ Matrix.Diagonal((*scale, 1))
        return {'FINISHED'}

class KB_OT_origin(bpy.types.Operator):
    """Move the origin of selected parts to a bounding-box face centre (or centre) — then grab that point with snapping"""
    bl_idname = "kitbash.origin"; bl_label = "Set Origin"; bl_options = {'REGISTER', 'UNDO'}

    def execute(self, context):
        context.view_layer.update()
        s = settings(context)
        for ob in context.selected_objects:
            if ob.type != 'MESH':
                continue
            me = ob.data
            co = np.empty(len(me.vertices) * 3, dtype=np.float32); me.vertices.foreach_get("co", co); co = co.reshape(-1, 3)
            mn, mx = co.min(axis=0), co.max(axis=0)
            c = (mn + mx) / 2
            if s.origin_face != "C":
                i = "XYZ".index(s.origin_face[-1])
                c[i] = mx[i] if s.origin_face[0] == "+" else mn[i]
            c = Vector(c)
            me.transform(Matrix.Translation(-c))
            ob.matrix_world = ob.matrix_world @ Matrix.Translation(c)
        return {'FINISHED'}

class KB_OT_aim(bpy.types.Operator):
    """Point the selected parts' chosen axis at the 3D cursor (keeps scale)"""
    bl_idname = "kitbash.aim"; bl_label = "Aim at Cursor"; bl_options = {'REGISTER', 'UNDO'}

    def execute(self, context):
        context.view_layer.update()
        s = settings(context)
        tgt = context.scene.cursor.location
        for ob in context.selected_objects:
            loc = ob.matrix_world.translation.copy()
            scale = ob.matrix_world.to_scale()
            d = (tgt - loc)
            if d.length < 1e-6:
                continue
            axis = s.orient_axis
            track = ("X" if axis[-1] == "X" else axis[-1]) if axis[0] == "+" else "-" + axis[-1]
            up = "Z" if axis[-1] != "Z" else "Y"
            q = d.to_track_quat(track, up)
            ob.matrix_world = Matrix.Translation(loc) @ q.to_matrix().to_4x4() @ Matrix.Diagonal((*scale, 1))
        return {'FINISHED'}

class KB_OT_mirror(bpy.types.Operator):
    """Add a live Mirror modifier across the JetpackRoot X plane (edit one side, both update)"""
    bl_idname = "kitbash.mirror"; bl_label = "Live Mirror"; bl_options = {'REGISTER', 'UNDO'}
    remove: BoolProperty(name="Remove", default=False)

    def execute(self, context):
        root = find_root(context)
        if not root:
            self.report({'ERROR'}, "Load a frame first"); return {'CANCELLED'}
        for ob in context.selected_objects:
            if ob.type != 'MESH':
                continue
            m = ob.modifiers.get("KB_Mirror")
            if self.remove:
                if m: ob.modifiers.remove(m)
                continue
            if m is None:
                m = ob.modifiers.new("KB_Mirror", 'MIRROR')
            m.mirror_object = root; m.use_axis = (True, False, False); m.use_clip = False
            ob.modifiers.move(ob.modifiers.find("KB_Mirror"), 0)
        return {'FINISHED'}

class KB_OT_bake_mirror(bpy.types.Operator):
    """Turn live mirrors into real separate objects (needed for per-side emitters/materials and clean export)"""
    bl_idname = "kitbash.bake_mirror"; bl_label = "Bake Mirrors"; bl_options = {'REGISTER', 'UNDO'}

    def execute(self, context):
        context.view_layer.update()
        root = find_root(context)
        n = 0
        for ob in list(context.selected_objects):
            m = ob.modifiers.get("KB_Mirror") if ob.type == 'MESH' else None
            if not m:
                continue
            ob.modifiers.remove(m)
            twin = ob.copy(); twin.data = ob.data.copy()
            twin.name = ob.name + "_R" if not ob.name.endswith("_L") else ob.name[:-2] + "_R"
            for c in ob.users_collection:
                c.objects.link(twin)
            mir = Matrix.Diagonal((-1, 1, 1, 1))
            twin.matrix_world = root.matrix_world @ mir @ root.matrix_world.inverted() @ ob.matrix_world
            bm = bmesh.new(); bm.from_mesh(twin.data)
            for f in bm.faces:
                f.normal_flip()
            bm.to_mesh(twin.data); bm.free()
            # bake the negative determinant into the mesh so the object keeps a positive scale
            local = twin.matrix_world
            twin.data.transform(Matrix.Diagonal((-1, 1, 1, 1)))
            twin.matrix_world = local @ Matrix.Diagonal((-1, 1, 1, 1))
            if root:
                parent_keep(twin, root)
            n += 1
        self.report({'INFO'}, f"baked {n} mirror(s)")
        return {'FINISHED'}

# operators — snap
class KB_OT_snap_preset(bpy.types.Operator):
    """Toggle Blender snapping to face-project with rotation alignment (kitbash mode) or back to increment"""
    bl_idname = "kitbash.snap_preset"; bl_label = "Face Snap"; bl_options = {'REGISTER', 'UNDO'}
    mode: EnumProperty(items=[("FACE", "Face + align", ""), ("VERTEX", "Vertex", ""), ("OFF", "Off", "")], default="FACE")

    def execute(self, context):
        ts = context.scene.tool_settings
        if self.mode == "OFF":
            ts.use_snap = False
            return {'FINISHED'}
        ts.use_snap = True
        ts.snap_elements = {self.mode}
        ts.use_snap_align_rotation = self.mode == "FACE"
        ts.snap_target = 'ACTIVE'
        ts.use_snap_self = False
        ts.use_snap_translate = True; ts.use_snap_rotate = False; ts.use_snap_scale = False
        return {'FINISHED'}

class KB_OT_drop(bpy.types.Operator):
    """Raycast from each selected object's origin along an axis and move it onto the first surface hit (optionally aligning that axis to the surface normal)"""
    bl_idname = "kitbash.drop"; bl_label = "Drop onto Surface"; bl_options = {'REGISTER', 'UNDO'}

    def execute(self, context):
        context.view_layer.update()
        s = settings(context)
        dg = context.evaluated_depsgraph_get()
        d = axis_vec(s.drop_axis)
        moved = 0
        for ob in context.selected_objects:
            if ob.type != 'MESH':
                continue
            dirw = (ob.matrix_world.to_3x3() @ d).normalized()
            # start beyond our own extent so we do not hit ourselves
            ext = max(ob.dimensions) * 0.6 + 0.002
            origin = ob.matrix_world.translation
            ob.hide_set(True)
            hit, loc, nrm, idx, hob, mat = context.scene.ray_cast(dg, origin + dirw * ext, dirw, distance=5.0)
            if not hit:
                hit, loc, nrm, idx, hob, mat = context.scene.ray_cast(dg, origin - dirw * ext, dirw, distance=5.0)
            ob.hide_set(False)
            if not hit:
                continue
            # move so the origin sits on the surface, pulled back by the object's own half-extent along dir
            half = 0.0
            for c in ob.bound_box:
                v = ob.matrix_world @ Vector(c) - origin
                half = max(half, v.dot(dirw))
            newloc = loc - dirw * half
            if s.drop_align:
                q = (-nrm).rotation_difference(dirw)   # rotate so our drop axis is anti-parallel to the normal
                rot = q.inverted().to_matrix().to_4x4()
                scale = ob.matrix_world.to_scale()
                R = ob.matrix_world.to_3x3().normalized().to_4x4()
                ob.matrix_world = Matrix.Translation(newloc) @ rot @ R @ Matrix.Diagonal((*scale, 1))
            else:
                ob.matrix_world.translation = newloc
            moved += 1
        self.report({'INFO'}, f"dropped {moved} object(s)")
        return {'FINISHED'}

class KB_OT_attach(bpy.types.Operator):
    """Move each selected object so its origin sits on the ACTIVE object's nearest bounding-box face centre"""
    bl_idname = "kitbash.attach"; bl_label = "Attach to Active"; bl_options = {'REGISTER', 'UNDO'}

    def execute(self, context):
        context.view_layer.update()
        act = context.active_object
        if not act:
            return {'CANCELLED'}
        mn, mx = world_bbox([act])
        c = (mn + mx) / 2
        faces = [Vector((mx.x, c.y, c.z)), Vector((mn.x, c.y, c.z)), Vector((c.x, mx.y, c.z)),
                 Vector((c.x, mn.y, c.z)), Vector((c.x, c.y, mx.z)), Vector((c.x, c.y, mn.z))]
        for ob in context.selected_objects:
            if ob is act:
                continue
            o = ob.matrix_world.translation
            target = min(faces, key=lambda f: (f - o).length)
            ob.matrix_world.translation = target
        return {'FINISHED'}

# operators — emitters
def nozzle_mouth(ob):
    """World position + direction of the wide end of a nozzle-like part."""
    bpy.context.view_layer.update()
    order, d = axis_order(ob)
    ax = order[0]
    sgn = wide_sign(ob, ax)
    v = Vector((0, 0, 0)); v[ax] = sgn
    me = ob.data
    co = np.empty(len(me.vertices) * 3, dtype=np.float32); me.vertices.foreach_get("co", co); co = co.reshape(-1, 3)
    end = co[:, ax].max() if sgn > 0 else co[:, ax].min()
    p = Vector((0, 0, 0)); p[ax] = end
    return ob.matrix_world @ p, (ob.matrix_world.to_3x3() @ v).normalized()

class KB_OT_add_emitter(bpy.types.Operator):
    """Add JetEmitter_<tag> at the active nozzle's wide end, pointing outward, with optional HeatCore/Wake proxies"""
    bl_idname = "kitbash.add_emitter"; bl_label = "Add Emitter"; bl_options = {'REGISTER', 'UNDO'}

    def execute(self, context):
        s = settings(context)
        root = find_root(context)
        if not root:
            self.report({'ERROR'}, "Load a frame first"); return {'CANCELLED'}
        cls = root.get("jet_class", s.jet_class)
        act = context.active_object
        if act and act.type == 'MESH':
            pos, dirw = nozzle_mouth(act)
        else:
            pos, dirw = context.scene.cursor.location.copy(), Vector((0, 1, -0.3)).normalized()
        name = f"JetEmitter_{s.emitter_tag}"
        old = bpy.data.objects.get(name)
        if old:
            bpy.data.objects.remove(old)
        e = bpy.data.objects.new(name, None)
        e.empty_display_type = 'SINGLE_ARROW'; e.empty_display_size = 0.12
        q = dirw.to_track_quat('Z', 'Y')
        e.matrix_world = Matrix.Translation(pos + dirw * 0.01) @ q.to_matrix().to_4x4()
        col = bpy.data.collections.get("Kitbash") or bpy.data.collections.new("Kitbash")
        if col.name not in context.scene.collection.children:
            context.scene.collection.children.link(col)
        col.objects.link(e)
        parent_keep(e, root)
        e["nozzle_radius"] = NOZZLE_R[cls]
        if s.emitter_fx:
            r = NOZZLE_R[cls]
            fxcol = bpy.data.collections.get("FX_Proxies") or bpy.data.collections.new("FX_Proxies")
            if fxcol.name not in context.scene.collection.children:
                context.scene.collection.children.link(fxcol)
            for nm, r1, r2, depth, m, off in (("HeatCore", r * 0.8, r * 0.2, 0.28, "FX_HeatCore", 0.14),
                                              ("Wake", r * 0.95, r * 1.9, 0.55, "FX_Wake", 0.29)):
                me = bpy.data.meshes.new(f"FXProxy_{nm}_{s.emitter_tag}")
                bm = bmesh.new()
                bmesh.ops.create_cone(bm, cap_ends=True, segments=24, radius1=r1, radius2=r2, depth=depth)
                bm.to_mesh(me); bm.free()
                c = bpy.data.objects.new(me.name, me)
                fxcol.objects.link(c)
                c.matrix_world = e.matrix_world @ Matrix.Translation((0, 0, off))
                c.parent = e; c.matrix_parent_inverse = e.matrix_world.inverted()
                c.data.materials.append(get_mat(m))
                for p in c.data.polygons:
                    p.use_smooth = True
        self.report({'INFO'}, f"{name} at {tuple(round(v, 3) for v in (root.matrix_world.inverted() @ e.matrix_world.translation))} (root-relative)")
        return {'FINISHED'}

class KB_OT_validate(bpy.types.Operator):
    """Check the layout against the hardware constitution: emitter count/names, parenting, envelope vs bible band, triangle count"""
    bl_idname = "kitbash.validate"; bl_label = "Validate 4/4/2"

    def execute(self, context):
        context.view_layer.update()
        root = find_root(context)
        if not root:
            self.report({'ERROR'}, "no JetpackRoot"); return {'CANCELLED'}
        cls = root.get("jet_class", "Medium")
        want = EMITTER_TAGS[cls]
        emitters = [o for o in context.scene.objects if o.name.startswith("JetEmitter_")]
        problems = []
        names = {e.name for e in emitters}
        for t in want:
            if f"JetEmitter_{t}" not in names:
                problems.append(f"missing JetEmitter_{t}")
        for e in emitters:
            if e.name.split("_", 1)[1] not in want:
                problems.append(f"{e.name} is not a {cls} tag {want}")
            if e.parent != root:
                problems.append(f"{e.name} not parented to root")
        hw = hardware_objects(context)
        for o in context.scene.objects:
            if o.type == 'MESH' and o.get("kb_part") and o.parent != root:
                problems.append(f"{o.name} not parented to root")
        mn, mx = world_bbox(hw)
        tri = sum(len(p.vertices) - 2 for o in hw for p in o.data.polygons)
        env_txt = "no hardware"
        if mn:
            w, h = (mx.x - mn.x), (mx.z - mn.z)
            W, H = ENVELOPE[cls]
            env_txt = f"envelope {w:.2f}×{h:.2f} m (bible max {W}×{H})"
            if w > W * 1.05: problems.append(f"too wide: {w:.2f} > {W}")
            if h > H * 1.05: problems.append(f"too tall: {h:.2f} > {H}")
        msg = f"{cls}: {len(emitters)}/{len(want)} emitters, {len(hw)} parts, {tri:,} tris, {env_txt}"
        if problems:
            self.report({'WARNING'}, msg + " — " + "; ".join(problems))
        else:
            self.report({'INFO'}, msg + " — PASS")
        return {'FINISHED'}

# operators — materials
class KB_OT_assign_material(bpy.types.Operator):
    """Assign the chosen palette material to all selected parts"""
    bl_idname = "kitbash.assign_material"; bl_label = "Assign"; bl_options = {'REGISTER', 'UNDO'}

    def execute(self, context):
        m = get_mat(settings(context).material)
        for ob in context.selected_objects:
            if ob.type == 'MESH':
                ob.data.materials.clear(); ob.data.materials.append(m)
        return {'FINISHED'}

# operators — export
class KB_OT_export_manifest(bpy.types.Operator):
    """Write <layout>.manifest.json: parts with root-relative matrices, emitters, envelope, tris"""
    bl_idname = "kitbash.export_manifest"; bl_label = "Export Manifest"

    def execute(self, context):
        context.view_layer.update()
        s = settings(context)
        root = find_root(context)
        if not root:
            self.report({'ERROR'}, "no JetpackRoot"); return {'CANCELLED'}
        inv = root.matrix_world.inverted()
        hw = hardware_objects(context)
        rows = []
        for o in hw:
            M = inv @ o.matrix_world
            rows.append({"object": o.name, "part": o.get("kb_part", ""), "material": o.data.materials[0].name if o.data.materials else "",
                         "loc": [round(v, 4) for v in M.translation], "rot_euler_deg": [round(math.degrees(a), 2) for a in M.to_euler()],
                         "scale": [round(v, 5) for v in M.to_scale()], "mirrored": "KB_Mirror" in o.modifiers})
        ems = []
        for e in context.scene.objects:
            if e.name.startswith("JetEmitter_"):
                M = inv @ e.matrix_world
                ems.append({"name": e.name, "pos": [round(v, 4) for v in M.translation],
                            "dir": [round(v, 4) for v in (M.to_3x3() @ Vector((0, 0, 1))).normalized()],
                            "nozzle_radius": e.get("nozzle_radius", NOZZLE_R[root.get("jet_class", "Medium")])})
        mn, mx = world_bbox(hw)
        env = {"width": round(mx.x - mn.x, 3), "depth": round(mx.y - mn.y, 3), "height": round(mx.z - mn.z, 3)} if mn else {}
        out = {"layout": s.layout_name, "class": root.get("jet_class", ""), "mount": list(root.location), "parts": rows, "emitters": ems,
               "envelope": env, "triangles": sum(len(p.vertices) - 2 for o in hw for p in o.data.polygons)}
        d = bpy.path.abspath(s.export_dir); os.makedirs(d, exist_ok=True)
        path = os.path.join(d, f"{s.layout_name}.manifest.json")
        json.dump(out, open(path, "w"), indent=1)
        self.report({'INFO'}, f"wrote {path}")
        return {'FINISHED'}

class KB_OT_export_fbx(bpy.types.Operator):
    """Export hardware + emitters as FBX with Unity axes (root at origin), ready for MCP import_model_file"""
    bl_idname = "kitbash.export_fbx"; bl_label = "Export FBX"

    def execute(self, context):
        context.view_layer.update()
        s = settings(context)
        root = find_root(context)
        if not root:
            self.report({'ERROR'}, "no JetpackRoot"); return {'CANCELLED'}
        d = bpy.path.abspath(s.export_dir); os.makedirs(d, exist_ok=True)
        path = os.path.join(d, f"{s.layout_name}.fbx")
        sel = hardware_objects(context) + [o for o in context.scene.objects if o.name.startswith("JetEmitter_")] + [root]
        for o in context.scene.objects:
            o.select_set(False)
        for o in sel:
            o.select_set(True)
        saved = root.matrix_world.copy()
        root.matrix_world = Matrix.Identity(4)   # export root-relative
        context.view_layer.update()
        try:
            bpy.ops.export_scene.fbx(filepath=path, use_selection=True, apply_unit_scale=True, apply_scale_options='FBX_SCALE_ALL',
                                     axis_forward='-Z', axis_up='Y', bake_space_transform=True, use_mesh_modifiers=True,
                                     mesh_smooth_type='FACE', add_leaf_bones=False, path_mode='COPY', embed_textures=False)
        finally:
            root.matrix_world = saved
        self.report({'INFO'}, f"wrote {path}")
        return {'FINISHED'}

class KB_OT_snapshot(bpy.types.Operator):
    """Quick EEVEE hero render from the standard review angle into the export dir"""
    bl_idname = "kitbash.snapshot"; bl_label = "Snapshot"

    def execute(self, context):
        s = settings(context)
        root = find_root(context)
        if not root:
            return {'CANCELLED'}
        sc = context.scene
        cam = bpy.data.objects.get("KB_Cam")
        if cam is None:
            cd = bpy.data.cameras.new("KB_Cam"); cd.lens = 60
            cam = bpy.data.objects.new("KB_Cam", cd); sc.collection.objects.link(cam)
        r = root.matrix_world.translation
        cam.location = r + Vector((0.75, 1.05, 0.42)) * 0.88
        cam.rotation_euler = (r + Vector((0, 0, -0.02)) - cam.location).to_track_quat('-Z', 'Y').to_euler()
        if not any(o.type == 'LIGHT' for o in sc.objects):
            for name, loc, color, energy in (("KB_Key", (1.6, 2.2, 1.6), (1.0, 0.84, 0.68), 260), ("KB_Fill", (-2.4, 1.4, 0.4), (0.38, 0.60, 1.0), 120),
                                             ("KB_Rim", (-0.6, -2.4, 1.2), (0.30, 0.88, 1.0), 160)):
                ld = bpy.data.lights.new(name, 'AREA'); ld.color = color; ld.energy = energy; ld.size = 1.6
                lo = bpy.data.objects.new(name, ld); lo.location = r + Vector(loc)
                lo.rotation_euler = (r - lo.location).to_track_quat('-Z', 'Y').to_euler(); sc.collection.objects.link(lo)
        prev = (sc.camera, sc.render.filepath, sc.render.engine, sc.render.resolution_x, sc.render.resolution_y)
        sc.camera = cam; sc.render.engine = 'BLENDER_EEVEE'; sc.render.resolution_x = sc.render.resolution_y = 1000
        d = bpy.path.abspath(s.export_dir); os.makedirs(d, exist_ok=True)
        sc.render.filepath = os.path.join(d, f"{s.layout_name}_hero.png")
        bpy.ops.render.render(write_still=True)
        out = sc.render.filepath
        sc.camera, sc.render.filepath, sc.render.engine, sc.render.resolution_x, sc.render.resolution_y = prev
        self.report({'INFO'}, f"wrote {out}")
        return {'FINISHED'}

class KB_OT_open_sheet(bpy.types.Operator):
    """Open the current ship's labelled parts sheet in an Image Editor"""
    bl_idname = "kitbash.open_sheet"; bl_label = "Parts Sheet"

    def execute(self, context):
        s = settings(context)
        ship = s.ship if s.ship != "ALL" else (s.parts[s.part_index].ship if s.parts else "R35")
        path = os.path.join(os.path.dirname(bpy.path.abspath(s.library)), f"{ship}_parts_sheet.png")
        if not os.path.exists(path):
            self.report({'ERROR'}, f"missing {path}"); return {'CANCELLED'}
        img = bpy.data.images.load(path, check_existing=True)
        for area in context.screen.areas:
            if area.type == 'IMAGE_EDITOR':
                area.spaces.active.image = img
                return {'FINISHED'}
        bpy.ops.render.view_show('INVOKE_DEFAULT')
        for area in context.screen.areas:
            if area.type == 'IMAGE_EDITOR':
                area.spaces.active.image = img
        return {'FINISHED'}

# ------------------------------------------------------------------------------------------------------
# UI
class KB_UL_parts(bpy.types.UIList):
    def draw_item(self, context, layout, data, item, icon, active_data, active_propname, index):
        row = layout.row(align=True)
        row.label(text=item.name, icon='MESH_DATA')
        row.label(text=item.role)
        row.label(text=f"v{item.verts}  {item.dims}")

class KB_PT_main(bpy.types.Panel):
    bl_label = "Tarsiege Kitbash"; bl_space_type = 'VIEW_3D'; bl_region_type = 'UI'; bl_category = "Kitbash"

    def draw(self, context):
        s = settings(context); L = self.layout
        root = find_root(context)
        box = L.box(); box.label(text="Frame", icon='ARMATURE_DATA')
        box.prop(s, "jet_class")
        row = box.row(align=True)
        row.operator("kitbash.load_frame", icon='IMPORT')
        row.operator("kitbash.load_frame", text="Root only").with_mannequin = False
        box.label(text=(f"root: {root.name}" if root else "no JetpackRoot yet"), icon='EMPTY_ARROWS')
        box.prop(s, "assets"); box.prop(s, "library")

        box = L.box(); box.label(text="Parts", icon='OUTLINER_COLLECTION')
        row = box.row(align=True); row.prop(s, "ship", text=""); row.prop(s, "role", text="")
        row = box.row(align=True); row.prop(s, "search", text="", icon='VIEWZOOM'); row.prop(s, "min_verts", text="≥v")
        row = box.row(align=True); row.operator("kitbash.refresh_parts", icon='FILE_REFRESH'); row.operator("kitbash.open_sheet", icon='IMAGE_DATA')
        box.template_list("KB_UL_parts", "", s, "parts", s, "part_index", rows=6)
        row = box.row(align=True); row.prop(s, "fit_axis", text=""); row.prop(s, "fit_size")
        box.operator("kitbash.add_part", icon='ADD')

        box = L.box(); box.label(text="Shape", icon='MOD_SIMPLEDEFORM')
        row = box.row(align=True); row.operator("kitbash.fit", icon='FULLSCREEN_ENTER')
        row = box.row(align=True); row.prop(s, "orient_axis", text=""); row.prop(s, "orient_wide_first", text="wide first")
        row = box.row(align=True); row.operator("kitbash.orient", icon='ORIENTATION_GLOBAL'); row.operator("kitbash.aim", icon='PIVOT_CURSOR')
        row = box.row(align=True); row.prop(s, "origin_face", text=""); row.operator("kitbash.origin", icon='OBJECT_ORIGIN')
        row = box.row(align=True); row.operator("kitbash.mirror", icon='MOD_MIRROR'); row.operator("kitbash.mirror", text="Unmirror").remove = True
        box.operator("kitbash.bake_mirror", icon='CHECKMARK')

        box = L.box(); box.label(text="Snap", icon='SNAP_ON')
        row = box.row(align=True)
        row.operator("kitbash.snap_preset", text="Face+align").mode = "FACE"
        row.operator("kitbash.snap_preset", text="Vertex").mode = "VERTEX"
        row.operator("kitbash.snap_preset", text="Off").mode = "OFF"
        row = box.row(align=True); row.prop(s, "drop_axis", text=""); row.prop(s, "drop_align", text="align")
        row = box.row(align=True); row.operator("kitbash.drop", icon='TRIA_DOWN_BAR'); row.operator("kitbash.attach", icon='LINKED')

        box = L.box(); box.label(text="Emitters", icon='FORCE_WIND')
        row = box.row(align=True); row.prop(s, "emitter_tag", text=""); row.prop(s, "emitter_fx", text="FX")
        row = box.row(align=True); row.operator("kitbash.add_emitter", icon='EMPTY_SINGLE_ARROW'); row.operator("kitbash.validate", icon='CHECKMARK')

        box = L.box(); box.label(text="Material", icon='MATERIAL')
        row = box.row(align=True); row.prop(s, "material", text=""); row.operator("kitbash.assign_material")

        box = L.box(); box.label(text="Export", icon='EXPORT')
        box.prop(s, "layout_name", text=""); box.prop(s, "export_dir", text="")
        row = box.row(align=True)
        row.operator("kitbash.export_manifest", icon='FILE_TEXT'); row.operator("kitbash.export_fbx", icon='FILE_3D'); row.operator("kitbash.snapshot", icon='RENDER_STILL')

CLASSES_TO_REGISTER = [KB_PartItem, KB_Settings, KB_OT_load_frame, KB_OT_refresh_parts, KB_OT_add_part, KB_OT_fit, KB_OT_orient,
                       KB_OT_origin, KB_OT_aim, KB_OT_mirror, KB_OT_bake_mirror, KB_OT_snap_preset, KB_OT_drop, KB_OT_attach,
                       KB_OT_add_emitter, KB_OT_validate, KB_OT_assign_material, KB_OT_export_manifest, KB_OT_export_fbx,
                       KB_OT_snapshot, KB_OT_open_sheet, KB_UL_parts, KB_PT_main]

def register():
    for c in CLASSES_TO_REGISTER:
        bpy.utils.register_class(c)
    bpy.types.Scene.kitbash = PointerProperty(type=KB_Settings)

def unregister():
    del bpy.types.Scene.kitbash
    for c in reversed(CLASSES_TO_REGISTER):
        bpy.utils.unregister_class(c)

if __name__ == "__main__":
    try:
        unregister()
    except Exception:
        pass
    register()
