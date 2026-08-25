"""build_jetpack_mockups.py — ten kitbashed jetpack mockups from the four ship packs.

Every mockup obeys the JET_HARDWARE_DESIGN_BIBLE hardware constitution:
  * Light/Medium own exactly FOUR wing+nozzle assemblies, Heavy exactly TWO;
  * every nozzle owns a real JetEmitter_* empty (UL/UR/LL/LR, Heavy L/R) — no decorative thrusters;
  * the mount sits in the scapular armor at the bible's back-mount origin per class;
  * team identity is material only (rendered here as Gale).
Parts are appended from library/ship_parts_library.blend (built by extract_ship_parts.py),
re-centred, re-oriented by principal axes, rescaled to jetpack size and placed relative to a
JetpackRoot empty.  Output: mockups/JPxx_<Name>.blend + renders/JPxx_<Name>_<view>.png +
mockups/manifest.json.  Nothing is written into the Unity Assets tree.

Run: blender -b --python build_jetpack_mockups.py -- [--only JP03,JP08] [--no-render] [--samples N]
"""
import bpy, bmesh, sys, os, json, math
import numpy as np
from mathutils import Vector, Matrix, Quaternion

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
def arg(name, default):
    return argv[argv.index(name) + 1] if name in argv else default
HERE = os.path.dirname(os.path.abspath(__file__))
ROOTDIR = os.path.abspath(os.path.join(HERE, ".."))
LIB = os.path.join(ROOTDIR, "library", "ship_parts_library.blend")
OUT_BLEND = os.path.join(ROOTDIR, "mockups")
OUT_REND = os.path.join(ROOTDIR, "renders")
ASSETS = arg("--assets", "/Users/koshy/Tarsiege-URP/Assets")
ONLY = arg("--only", "").split(",") if "--only" in argv else None
RENDER = "--no-render" not in argv
SAMPLES = int(arg("--samples", "48"))
os.makedirs(OUT_BLEND, exist_ok=True)
os.makedirs(OUT_REND, exist_ok=True)

ARMOR = {
    "Light": ASSETS + "/Meshes/Character/Approved/Light/SK_Kite_Light_Gale_v1.fbx",
    "Medium": ASSETS + "/Meshes/Character/Approved/Medium/SK_Roamer_Medium_v1.fbx",
    "Heavy": ASSETS + "/Meshes/Character/Approved/Heavy/SK_Breaker_Heavy_v1.fbx",
}
# Bible / export_approved_jet_hardware_v3.py back-mount origins (metres, Blender Z-up, +Y = behind the rider)
MOUNT = {"Light": (0.0, 0.198, 1.345), "Medium": (0.0, 0.260, 1.335), "Heavy": (0.0, 0.325, 1.330)}
NOZZLE_R = {"Light": 0.031, "Medium": 0.045, "Heavy": 0.072}
EMITTERS = {"Light": ("UL", "UR", "LL", "LR"), "Medium": ("UL", "UR", "LL", "LR"), "Heavy": ("L", "R")}

# ---------------------------------------------------------------------------------------------
# materials — V5 substrate bias (cool graphite / burnished ochre / plum-copper) + shared mechanicals
def mat(name, base, metallic=0.0, rough=0.5, emission=None, strength=0.0, alpha=1.0):
    m = bpy.data.materials.get(name)
    if m:
        return m
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*base, 1.0)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = rough
    if emission:
        bsdf.inputs["Emission Color"].default_value = (*emission, 1.0)
        bsdf.inputs["Emission Strength"].default_value = strength
    if alpha < 1.0:
        bsdf.inputs["Alpha"].default_value = alpha
        m.surface_render_method = 'BLENDED'
        m.use_transparency_overlap = True
    m.diffuse_color = (*base, 1.0)
    return m

def palette(cls):
    armor = {"Light": (0.11, 0.16, 0.22), "Medium": (0.17, 0.12, 0.06), "Heavy": (0.145, 0.032, 0.029)}[cls]
    trimc = {"Light": (0.23, 0.40, 0.45), "Medium": (0.28, 0.125, 0.052), "Heavy": (0.30, 0.18, 0.052)}[cls]
    return {
        "Armor": mat(f"JP_{cls}_Armor", armor, 0.52, 0.58),
        "Key": mat(f"JP_{cls}_Key", trimc, 0.60, 0.45),
        "Paint": mat("JP_Gale_Paint", (0.140, 0.290, 0.245), 0.10, 0.62),          # ArtDirection alphaPrimary
        "Mechanical": mat("JP_Mechanical", (0.025, 0.030, 0.040), 0.88, 0.22),
        "Actuator": mat("JP_Actuator", (0.28, 0.31, 0.34), 0.92, 0.18),
        "Dark": mat("JP_Dark", (0.003, 0.005, 0.008), 0.18, 0.32),
        "Throat": mat("JP_NozzleThroat", (0.002, 0.004, 0.006), 0.10, 0.40),
        "Signal": mat("JP_Signal_Gale", (0.02, 0.06, 0.05), 0.2, 0.3, (0.145, 0.85, 0.51), 6.0),  # #25D982
        "HeatCore": mat("JP_FX_HeatCore", (0.9, 0.97, 1.0), 0.0, 1.0, (0.85, 0.97, 1.0), 2.2, 0.40),
        "Wake": mat("JP_FX_Wake", (0.55, 0.62, 1.0), 0.0, 1.0, (0.45, 0.58, 1.0), 0.5, 0.06),
        "Mannequin": mat("JP_Mannequin", (0.05, 0.055, 0.065), 0.25, 0.7),
    }

# ---------------------------------------------------------------------------------------------
# part library access
_cache = {}
def load_part(name):
    if name not in _cache:
        with bpy.data.libraries.load(LIB, link=False) as (src, dst):
            if name not in src.objects:
                raise KeyError(f"part {name} not in library")
            dst.objects = [name]
        ob = dst.objects[0]
        # centre the mesh on its bounds centre, drop ship transform (already applied in library)
        me = ob.data
        xs = [v.co.x for v in me.vertices]; ys = [v.co.y for v in me.vertices]; zs = [v.co.z for v in me.vertices]
        c = Vector(((min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2, (min(zs) + max(zs)) / 2))
        me.transform(Matrix.Translation(-c))
        ob.matrix_world = Matrix.Identity(4)
        for col in list(ob.users_collection):
            col.objects.unlink(ob)
        _cache[name] = ob
    src = _cache[name]
    ob = src.copy()
    ob.data = src.data.copy()
    return ob

def mesh_dims(ob):
    me = ob.data
    xs = [v.co.x for v in me.vertices]; ys = [v.co.y for v in me.vertices]; zs = [v.co.z for v in me.vertices]
    return Vector((max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs)))

def axis_frame(ob):
    """Return (long, mid, short) axis indices sorted by mesh extent."""
    d = mesh_dims(ob)
    order = sorted(range(3), key=lambda i: -d[i])
    return order[0], order[1], order[2], d

def wide_sign(ob, axis):
    """+1 if the +axis end of the mesh has the larger cross-section, else -1."""
    me = ob.data
    cs = np.array([v.co[axis] for v in me.vertices])
    lo, hi = cs.min(), cs.max()
    L = max(hi - lo, 1e-6)
    others = [i for i in range(3) if i != axis]
    P = np.array([[v.co[o] for o in others] for v in me.vertices])
    def spread(mask):
        if mask.sum() < 3:
            return 0.0
        q = P[mask]
        return float((q.max(axis=0) - q.min(axis=0)).max())
    return 1 if spread(cs > hi - 0.22 * L) >= spread(cs < lo + 0.22 * L) else -1

def unit(v):
    v = Vector(v)
    return v.normalized() if v.length > 1e-9 else Vector((0, 0, 1))

def basis(a, b_hint):
    a = unit(a)
    b = Vector(b_hint) - Vector(b_hint).dot(a) * a
    if b.length < 1e-6:
        b = Vector((0, 0, 1)) - Vector((0, 0, 1)).dot(a) * a
        if b.length < 1e-6:
            b = Vector((1, 0, 0)) - Vector((1, 0, 0)).dot(a) * a
    b = b.normalized()
    return a, b, a.cross(b)

def orient_matrix(ob, long_to=None, short_to=None, wide_to=None, spin=0.0, flip_short=False, mid_to=None):
    """Rotation mapping the part's principal axes onto target directions."""
    li, mi, si, d = axis_frame(ob)
    e = [Vector((1, 0, 0)), Vector((0, 1, 0)), Vector((0, 0, 1))]
    s = wide_sign(ob, li) if wide_to is not None else 1
    a_src = s * e[li]
    A = unit(wide_to if wide_to is not None else (long_to if long_to is not None else (0, 1, 0)))
    if mid_to is not None:
        b_src = e[mi]
        B_hint = Vector(mid_to)
    else:
        b_src = -e[si] if flip_short else e[si]
        B_hint = Vector(short_to) if short_to is not None else Vector((0, 1, 0))
    a_src, b_src, c_src = basis(a_src, b_src)
    A, B, C = basis(A, B_hint)
    Msrc = Matrix((a_src, b_src, c_src)).transposed()  # columns
    Mtgt = Matrix((A, B, C)).transposed()
    R = Mtgt @ Msrc.inverted()
    if spin:
        R = Matrix.Rotation(math.radians(spin), 3, A) @ R
    return R.to_4x4()

def fit_scale(ob, fit):
    """fit = ('long'|'mid'|'short'|'x'|'y'|'z', metres) -> uniform scale factor."""
    li, mi, si, d = axis_frame(ob)
    key, val = fit
    idx = {"long": li, "mid": mi, "short": si, "x": 0, "y": 1, "z": 2}[key]
    return val / max(d[idx], 1e-6)

# ---------------------------------------------------------------------------------------------
class Build:
    def __init__(self, jp_id, name, cls, blurb):
        self.id, self.name, self.cls, self.blurb = jp_id, name, cls, blurb
        self.parts = []          # manifest rows
        self.emitters = []
        bpy.ops.wm.read_factory_settings(use_empty=True)
        self.scene = bpy.context.scene
        self.scene.name = f"{jp_id}_{name}"
        self.pal = palette(cls)
        self.col = bpy.data.collections.new(f"{jp_id}_{name}")
        self.scene.collection.children.link(self.col)
        self.fx = bpy.data.collections.new("FX_Proxies")
        self.scene.collection.children.link(self.fx)
        self.root = bpy.data.objects.new(f"JetpackRoot_{cls}", None)
        self.root.empty_display_type = 'ARROWS'
        self.root.empty_display_size = 0.08
        self.root.location = MOUNT[cls]
        self.col.objects.link(self.root)
        self.nozzle_r = NOZZLE_R[cls]

    # -- primitive helpers --------------------------------------------------------------------
    def add(self, part, loc, fit, long_to=None, short_to=None, wide_to=None, spin=0.0, flip_short=False,
            mid_to=None, material="Armor", mirror=False, name=None, stretch=None, role=""):
        """Place one library part relative to the jetpack root. Returns [obj] or [obj, mirrored]."""
        ob = load_part(part)
        ob.name = name or f"{part}_{role or material}"
        s = fit_scale(ob, fit)
        R = orient_matrix(ob, long_to, short_to, wide_to, spin, flip_short, mid_to)
        S = Matrix.Diagonal((s, s, s, 1.0))
        if stretch:  # extra non-uniform stretch in the part's own (long, mid, short) frame
            li, mi, si, _ = axis_frame(ob)
            st = [1.0, 1.0, 1.0]
            st[li], st[mi], st[si] = stretch
            S = S @ Matrix.Diagonal((st[0], st[1], st[2], 1.0))
        M = Matrix.Translation(Vector(loc)) @ R @ S
        ob.matrix_world = self.root.matrix_world @ M
        ob.parent = self.root
        ob.matrix_parent_inverse = self.root.matrix_world.inverted()
        ob.data.materials.clear()
        ob.data.materials.append(self.pal[material])
        self.col.objects.link(ob)
        self._smooth(ob)
        out = [ob]
        rel = M  # root-relative placement (translation @ rotation @ scale)
        self.parts.append({"part": part, "object": ob.name, "role": role or material, "material": material,
                           "loc": [round(v, 4) for v in loc], "uniform_scale": round(s, 5), "fit": list(fit),
                           "mirrored": mirror,
                           "rot_euler_deg": [round(math.degrees(a), 3) for a in rel.to_euler()],
                           "scale": [round(v, 5) for v in rel.to_scale()]})
        if mirror:
            mob = ob.copy(); mob.data = ob.data.copy()
            mob.name = ob.name + "_R" if not name else name.replace("_L", "_R") if "_L" in name else name + "_R"
            mirror_m = Matrix.Diagonal((-1, 1, 1, 1))
            mob.matrix_world = self.root.matrix_world @ mirror_m @ M
            mob.parent = self.root
            mob.matrix_parent_inverse = self.root.matrix_world.inverted()
            self.col.objects.link(mob)
            out.append(mob)
        return out

    def _smooth(self, ob, angle=35.0):
        me = ob.data
        for p in me.polygons:
            p.use_smooth = True
        # Blender 4.1+: smooth by angle via modifier-free attribute
        try:
            bpy.context.view_layer.objects.active = ob
            with bpy.context.temp_override(object=ob, active_object=ob, selected_objects=[ob]):
                bpy.ops.object.shade_smooth_by_angle(angle=math.radians(angle))
        except Exception:
            pass
        bev = ob.modifiers.new("Bevel", 'BEVEL')
        bev.width = 0.0025; bev.segments = 2; bev.limit_method = 'ANGLE'; bev.angle_limit = math.radians(28)

    def slab(self, name, loc, size, material="Signal", rot=(0, 0, 0)):
        """Authored primitive — used ONLY for the single energy seam / small keys (bible allows one seam)."""
        bpy.ops.mesh.primitive_cube_add(size=1.0)
        ob = bpy.context.active_object
        ob.name = name
        from mathutils import Euler
        M = Matrix.Translation(Vector(loc)) @ Euler([math.radians(a) for a in rot]).to_matrix().to_4x4() @ Matrix.Diagonal((*size, 1.0))
        ob.matrix_world = self.root.matrix_world @ M
        ob.parent = self.root
        ob.matrix_parent_inverse = self.root.matrix_world.inverted()
        ob.data.materials.append(self.pal[material])
        for c in list(ob.users_collection):
            c.objects.unlink(ob)
        self.col.objects.link(ob)
        self.parts.append({"part": "primitive_cube", "object": name, "role": "energy seam" if material == "Signal" else material,
                           "material": material, "loc": [round(v, 4) for v in loc], "size": list(size)})
        return ob

    def emitter(self, tag, pos, direction, radius=None):
        """JetEmitter_<tag> empty + heat-core / wake proxy cones (particle-concept visualisation)."""
        r = radius or self.nozzle_r
        d = unit(direction)
        e = bpy.data.objects.new(f"JetEmitter_{tag}", None)
        e.empty_display_type = 'SINGLE_ARROW'
        e.empty_display_size = 0.12
        q = d.to_track_quat('Z', 'Y')
        e.matrix_world = self.root.matrix_world @ (Matrix.Translation(Vector(pos)) @ q.to_matrix().to_4x4())
        e.parent = self.root
        e.matrix_parent_inverse = self.root.matrix_world.inverted()
        self.col.objects.link(e)
        # heat core: short bright cone (project HeatCore: cone 4°, radius 0.025, lifetime .1-.2 s, speed 3.5-6.5)
        for nm, r1, r2, depth, m, off in (("HeatCore", r * 0.80, r * 0.20, 0.28, "HeatCore", 0.14),
                                          ("Wake", r * 0.95, r * 1.9, 0.55, "Wake", 0.29)):
            bpy.ops.mesh.primitive_cone_add(vertices=24, radius1=r1, radius2=r2, depth=depth)
            c = bpy.context.active_object
            c.name = f"FXProxy_{nm}_{tag}"
            c.matrix_world = self.root.matrix_world @ (Matrix.Translation(Vector(pos) + d * off) @ q.to_matrix().to_4x4())
            c.parent = e
            c.matrix_parent_inverse = e.matrix_world.inverted()
            c.data.materials.append(self.pal[m])
            for col in list(c.users_collection):
                col.objects.unlink(c)
            self.fx.objects.link(c)
            for p in c.data.polygons:
                p.use_smooth = True
        self.emitters.append({"name": f"JetEmitter_{tag}", "pos": [round(v, 4) for v in pos],
                              "dir": [round(v, 4) for v in d], "nozzle_radius": r})
        return e

    def assembly(self, tag, base, tip_dir, length, wing, wing_fit, nozzle, nozzle_fit, exhaust,
                 wing_short_to=(0, 1, 0), wing_spin=0.0, wing_material="Armor", nozzle_material="Mechanical",
                 nozzle_back=0.35, socket=None, socket_fit=None, socket_material="Actuator", extras=(),
                 nozzle_wide_reverse=False, wing_flip=False, wing_mid_to=None, throat=True, tip_embed=0.035,
                 wing_stretch=None):
        """One wing + nozzle + emitter assembly (the atomic unit the bible counts: 4/4/2)."""
        base = Vector(base); td = unit(tip_dir); ex = unit(exhaust)
        wing_ob = None
        if wing:
            wing_ob = self.add(wing, base + td * (length / 2), wing_fit, long_to=td, short_to=wing_short_to,
                               spin=wing_spin, material=wing_material, name=f"Wing_{tag}", role="wing",
                               flip_short=wing_flip, mid_to=wing_mid_to, stretch=wing_stretch)[0]
        tip = base + td * length
        noz_ob = None
        if nozzle:
            wide = -ex if nozzle_wide_reverse else ex
            tip = tip - td * tip_embed   # sink the nozzle into the wing tip so it reads as one mechanism
            noz_ob = self.add(nozzle, tip, nozzle_fit, wide_to=wide,
                              short_to=(0, 0, 1), material=nozzle_material, name=f"Nozzle_{tag}", role="nozzle")[0]
            # push the nozzle so that its rear face sits at the tip
            li, mi, si, d = axis_frame(noz_ob)
            L = d[li] * noz_ob.matrix_world.to_scale()[0]
            noz_ob.matrix_world = Matrix.Translation(ex * (L * (0.5 - nozzle_back))) @ noz_ob.matrix_world
            if throat:
                # dark throat disc slightly inside the nozzle mouth
                bpy.ops.mesh.primitive_cylinder_add(vertices=24, radius=self.nozzle_r * 0.92, depth=self.nozzle_r * 0.5)
                t = bpy.context.active_object
                t.name = f"Throat_{tag}"
                q = ex.to_track_quat('Z', 'Y')
                t.matrix_world = self.root.matrix_world @ (Matrix.Translation(tip + ex * (L * (1 - nozzle_back) - self.nozzle_r * 0.35)) @ q.to_matrix().to_4x4())
                t.parent = self.root
                t.matrix_parent_inverse = self.root.matrix_world.inverted()
                t.data.materials.append(self.pal["Throat"])
                for c in list(t.users_collection):
                    c.objects.unlink(t)
                self.col.objects.link(t)
            epos = tip + ex * (L * (1 - nozzle_back) + 0.01)
        else:
            L = 0.0
            epos = tip + ex * 0.01
        if socket:
            self.add(socket, base, socket_fit, wide_to=td, short_to=(0, 1, 0), material=socket_material,
                     name=f"Socket_{tag}", role="socket/actuator")
        for ex_spec in extras:
            self.add(**ex_spec)
        self.emitter(tag, epos, ex)
        return wing_ob, noz_ob, tip

    def four(self, fn, **kw):
        """Apply an assembly-builder fn for the four Light/Medium emitters (UL, UR, LL, LR)."""
        for tag in EMITTERS[self.cls]:
            sx = 1 if tag.endswith("R") else -1
            up = tag.startswith("U")
            fn(tag, sx, up, **kw)

    def two(self, fn, **kw):
        for tag in EMITTERS[self.cls]:
            sx = 1 if tag.endswith("R") else -1
            fn(tag, sx, **kw)

    # -- context + output ---------------------------------------------------------------------
    def mannequin(self):
        before = set(bpy.data.objects)
        bpy.ops.import_scene.fbx(filepath=ARMOR[self.cls])
        new = [o for o in bpy.data.objects if o not in before]
        mcol = bpy.data.collections.new("Mannequin")
        self.scene.collection.children.link(mcol)
        for o in new:
            for c in list(o.users_collection):
                c.objects.unlink(o)
            mcol.objects.link(o)
            if o.type == 'MESH':
                if "LOD1" in o.name or "LOD2" in o.name:
                    o.hide_render = True; o.hide_viewport = True
                    continue
                o.data.materials.clear()
                o.data.materials.append(self.pal["Mannequin"])
            elif o.type == 'ARMATURE':
                o.hide_render = True
        self.man = [o for o in new if o.type == 'MESH' and not o.hide_render]
        # the armor FBX packs its 4K texture set into the file (~60 MB per mockup) — the mannequin is
        # rendered with a flat material here, so drop the images and vendor materials
        for img in list(bpy.data.images):
            if img.name != "Render Result":
                bpy.data.images.remove(img)
        for m in list(bpy.data.materials):
            if m.users == 0:
                bpy.data.materials.remove(m)

    def finalize(self):
        # mirrored copies carry a negative-determinant matrix: bake and flip normals so exports stay sane
        bpy.context.view_layer.update()
        for ob in list(self.col.objects):
            if ob.type == 'MESH' and ob.matrix_world.determinant() < 0:
                local = self.root.matrix_world.inverted() @ ob.matrix_world   # root-relative placement
                ob.data.transform(local)
                ob.matrix_parent_inverse = Matrix.Identity(4)
                ob.matrix_basis = Matrix.Identity(4)                           # world = root @ I
                bm = bmesh.new(); bm.from_mesh(ob.data)
                for f in bm.faces:
                    f.normal_flip()
                bm.to_mesh(ob.data); bm.free()
        bpy.context.view_layer.update()
        # envelope report (hardware only, FX proxies excluded)
        pts = []
        for ob in self.col.objects:
            if ob.type == 'MESH':
                pts += [ob.matrix_world @ Vector(c) for c in ob.bound_box]
        mn = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
        mx = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
        self.envelope = {"width": round(mx.x - mn.x, 3), "depth": round(mx.y - mn.y, 3), "height": round(mx.z - mn.z, 3),
                         "min": [round(v, 3) for v in mn], "max": [round(v, 3) for v in mx]}
        tri = 0
        for ob in self.col.objects:
            if ob.type == 'MESH':
                tri += sum(len(p.vertices) - 2 for p in ob.data.polygons)
        self.tris = tri
        self.scene["mockup"] = self.id
        self.scene["class"] = self.cls
        self.scene["emitters"] = json.dumps(self.emitters)

    def save(self):
        path = os.path.join(OUT_BLEND, f"{self.id}_{self.name}.blend")
        bpy.ops.wm.save_as_mainfile(filepath=path, compress=True)
        return path

    def render(self):
        sc = self.scene
        sc.render.engine = 'BLENDER_EEVEE'
        sc.eevee.taa_render_samples = SAMPLES
        sc.render.resolution_x = sc.render.resolution_y = 1000
        sc.render.resolution_percentage = 100
        sc.view_settings.view_transform = 'AgX'
        sc.view_settings.look = 'AgX - Medium High Contrast'
        w = bpy.data.worlds.new("W"); sc.world = w
        w.use_nodes = True
        w.node_tree.nodes["Background"].inputs[0].default_value = (0.018, 0.025, 0.042, 1)
        w.node_tree.nodes["Background"].inputs[1].default_value = 1.0
        root = Vector(MOUNT[self.cls])
        # review-plate lighting (JetHardwareV3ScreenshotTool): warm key, blue fill, cyan rim
        def light(name, kind, loc, color, energy, size=1.0):
            ld = bpy.data.lights.new(name, kind)
            ld.color = color; ld.energy = energy
            if kind == 'AREA':
                ld.size = size
            lo = bpy.data.objects.new(name, ld)
            lo.location = root + Vector(loc)
            lo.rotation_euler = (root - lo.location).to_track_quat('-Z', 'Y').to_euler()
            sc.collection.objects.link(lo)
        light("Key", 'AREA', (1.6, 2.2, 1.6), (1.0, 0.84, 0.68), 260, 1.6)
        light("Fill", 'AREA', (-2.4, 1.4, 0.4), (0.38, 0.60, 1.0), 120, 2.5)
        light("Rim", 'AREA', (-0.6, -2.4, 1.2), (0.30, 0.88, 1.0), 160, 1.2)
        light("Ground", 'AREA', (0.0, 1.0, -2.0), (0.5, 0.6, 0.8), 40, 3.0)
        cam_d = bpy.data.cameras.new("Cam"); cam_d.lens = 60
        cam = bpy.data.objects.new("Cam", cam_d); sc.collection.objects.link(cam); sc.camera = cam
        views = {
            "rear34": ((1.05, 1.55, 0.55), (0, 0, -0.02), 1.0),
            "rear": ((0.0, 1.9, 0.25), (0, 0, -0.03), 1.0),
            "side": ((1.9, 0.35, 0.15), (0, 0.05, -0.02), 1.0),
            "hero": ((0.75, 1.05, 0.42), (0, 0, -0.02), 0.88),
            "top": ((0.0, 0.7, 2.0), (0, 0.05, 0), 0.9),
        }
        out = {}
        for view, (off, aim, dist) in views.items():
            self.fx.hide_render = view in ("hero", "top")   # hero/top plates show hardware only
            cam.location = root + Vector(off) * dist
            cam.rotation_euler = (root + Vector(aim) - cam.location).to_track_quat('-Z', 'Y').to_euler()
            sc.render.filepath = os.path.join(OUT_REND, f"{self.id}_{self.name}_{view}.png")
            bpy.ops.render.render(write_still=True)
            out[view] = os.path.relpath(sc.render.filepath, ROOTDIR)
        self.fx.hide_render = False
        sheet = os.path.join(OUT_REND, f"{self.id}_{self.name}_sheet.png")
        tile([os.path.join(ROOTDIR, out[v]) for v in ("hero", "rear34", "side", "rear")], 2, sheet)
        out["sheet"] = os.path.relpath(sheet, ROOTDIR)
        return out

def tile(images, cols, out_path):
    tiles = []
    w = h = None
    for p in images:
        img = bpy.data.images.load(p)
        w, h = img.size
        tiles.append(np.array(img.pixels[:], dtype=np.float32).reshape(h, w, 4))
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

# ---------------------------------------------------------------------------------------------
# The ten mockups
def jp01(b):
    """Kite Quill — four SF-Fighter blade wings tipped with Sparrow flared nozzles on an R35 channel spine."""
    b.add("R35_p010", (0, 0.03, 0.02), ("long", 0.30), long_to=(0, 0, 1), short_to=(0, -1, 0), material="Mechanical", role="spine channel")
    b.add("SPW_p041", (0.105, 0.0, 0.10), ("long", 0.17), long_to=(1, 0, 0.35), short_to=(0, 1, 0), material="Armor", mirror=True, name="Scapula_L", role="scapular plate")
    b.slab("Seam", (0, 0.078, 0.02), (0.012, 0.006, 0.30))
    def asm(tag, sx, up):
        base = (sx * 0.055, 0.055, 0.12 if up else -0.05)
        d = (sx * 0.86, 0.10, 0.50 if up else -0.42)
        b.assembly(tag, base, d, 0.25 if up else 0.23, "SFF_p010", ("long", 0.25 if up else 0.23), "SPW_p017", ("mid", 2 * b.nozzle_r * 1.15),
                   exhaust=(sx * 0.22, 1.0, -0.35), wing_short_to=(0, 1, 0), socket="R35_p003", socket_fit=("long", 0.075))
    b.four(asm)

def jp02(b):
    """Kite Needle — four SF-Fighter engine nacelles as blade turbines on Sparrow needle spars; R35 bell pistons as nozzles."""
    b.add("R35_p009", (0, 0.02, 0.03), ("long", 0.26), long_to=(0, 0, 1), short_to=(0, -1, 0), material="Armor", role="back plate (R35 hatch)")
    b.slab("Seam", (0, 0.05, 0.03), (0.010, 0.006, 0.22))
    def asm(tag, sx, up):
        base = (sx * 0.06, 0.05, 0.11 if up else -0.06)
        d = (sx * 0.92, 0.12, 0.38 if up else -0.30)
        ex = (sx * 0.18, 1.0, -0.30)
        b.assembly(tag, base, d, 0.18, "SPW_p015", ("long", 0.18), None, None, exhaust=ex, wing_material="Actuator", socket="SPW_p045", socket_fit=("long", 0.07))
        tip = Vector(base) + unit(d) * 0.18
        b.add("SFF_p005", tip + unit(ex) * 0.02, ("long", 0.24), wide_to=(-ex[0], -ex[1], -ex[2]), short_to=(sx, 0, 0), material="Armor", name=f"Pod_{tag}", role="turbine pod (SFF nacelle)")
        b.add("R35_p041", tip + unit(ex) * 0.14, ("mid", 2 * b.nozzle_r * 1.1), wide_to=ex, short_to=(0, 0, 1), material="Mechanical", name=f"Bell_{tag}", role="nozzle bell")
    b.four(asm)

def jp03(b):
    """Kite Gill — four Sparrow fin blades with R35 tapered square ducts as nozzles; SF-Fighter louvre slats as heat gills on the spine."""
    b.add("SPW_p034", (0, 0.03, 0.03), ("long", 0.22), long_to=(0, 0, 1), short_to=(0, -1, 0), material="Mechanical", role="spine block")
    for i, z in enumerate((0.10, 0.065, 0.03, -0.005, -0.04)):
        b.add("SFF_p032", (0, 0.095, z), ("long", 0.11), long_to=(1, 0, 0), short_to=(0, 0.7, 0.7), material="Key", name=f"Gill_{i}", role="heat gill (SFF louvre)")
    b.slab("Seam", (0, 0.075, 0.13), (0.006, 0.006, 0.10))
    def asm(tag, sx, up):
        base = (sx * 0.05, 0.045, 0.13 if up else -0.04)
        d = (sx * 0.80, 0.08, 0.58 if up else -0.50)
        b.assembly(tag, base, d, 0.24, "SPW_p019", ("long", 0.24), "R35_p035", ("mid", 2 * b.nozzle_r * 1.25),
                   exhaust=(sx * 0.25, 1.0, -0.30), wing_short_to=(0, 1, 0), socket="R35_p022", socket_fit=("long", 0.06), socket_material="Mechanical")
    b.four(asm)

def jp04(b):
    """Roamer Delta — four R35 wing strakes as delta foils with F3 octagonal bells; Sparrow rear blocks as the segmented spine."""
    for i, z in enumerate((0.13, 0.03, -0.07)):
        b.add("SPW_p009", (0, 0.05, z), ("long", 0.095), long_to=(0, 0, 1), short_to=(1, 0, 0), material="Mechanical", name=f"Vertebra_{i}", role="segmented spine")
    b.add("R35_p020", (0.12, 0.02, 0.09), ("long", 0.20), long_to=(1, 0, 0.3), short_to=(0, 1, 0), material="Armor", mirror=True, name="Scapula_L", role="scapular shell")
    b.slab("Seam", (0, 0.095, 0.03), (0.010, 0.006, 0.30))
    def asm(tag, sx, up):
        base = (sx * 0.07, 0.06, 0.12 if up else -0.05)
        d = (sx * 0.88, 0.06, 0.45 if up else -0.40)
        b.assembly(tag, base, d, 0.26, "R35_p005", ("long", 0.26), "F3_p017", ("mid", 2 * b.nozzle_r * 1.2),
                   exhaust=(sx * 0.22, 1.0, -0.32), wing_short_to=(0, 1, 0), socket="R35_p003", socket_fit=("long", 0.09))
    b.four(asm)

def jp05(b):
    """Roamer Nacelle — four Sparrow engine nacelles as foil pods with real intakes; R35 hatch back plate, Sparrow coolant pipes."""
    b.add("R35_p009", (0, 0.025, 0.04), ("long", 0.28), long_to=(0, 0, 1), short_to=(0, -1, 0), material="Armor", role="back plate (R35 hatch)")
    b.add("SPW_p012", (0.06, 0.075, 0.02), ("long", 0.22), long_to=(0, 0, 1), short_to=(0, 1, 0), material="Actuator", mirror=True, name="Pipe_L", role="coolant pipe")
    b.slab("Seam", (0, 0.062, 0.04), (0.010, 0.006, 0.24))
    def asm(tag, sx, up):
        base = (sx * 0.08, 0.06, 0.12 if up else -0.06)
        d = (sx * 0.90, 0.10, 0.42 if up else -0.36)
        ex = (sx * 0.20, 1.0, -0.30)
        b.assembly(tag, base, d, 0.13, "SPW_p016", ("long", 0.13), "SPW_p001", ("long", 0.24), exhaust=ex,
                   wing_material="Actuator", nozzle_material="Armor", nozzle_back=0.55, nozzle_wide_reverse=True,
                   socket="SPW_p028", socket_fit=("long", 0.09))
    b.four(asm)

def jp06(b):
    """Roamer Twin-Stack — F3 corvette wing slabs cut to foils, tiled in two stacks per side; R35 engine rings as throats."""
    b.add("R35_p011", (0, 0.04, 0.03), ("long", 0.20), long_to=(0, 0, 1), short_to=(0, -1, 0), material="Mechanical", role="spine dish")
    b.add("SPW_p046", (0.10, 0.015, 0.11), ("long", 0.12), long_to=(0, 0, 1), short_to=(0, 1, 0), material="Key", mirror=True, name="Socket_L", role="scapular socket pad")
    b.slab("Seam", (0, 0.075, 0.03), (0.010, 0.006, 0.26))
    def asm(tag, sx, up):
        base = (sx * 0.08, 0.05, 0.10 if up else -0.03)
        d = (sx * 0.92, 0.08, 0.30 if up else -0.28)
        b.assembly(tag, base, d, 0.24, "F3_p003", ("long", 0.24), "R35_p022", ("mid", 2 * b.nozzle_r * 1.3),
                   exhaust=(sx * 0.18, 1.0, -0.30), wing_short_to=(0, 0.6, 0.8 if up else -0.8), nozzle_back=0.5,
                   socket="R35_p031", socket_fit=("long", 0.08), wing_stretch=(1.0, 1.5, 1.6))
    b.four(asm)

def jp07(b):
    """Roamer Intake — SF-Fighter intake ducts as foil bodies with slot vents, Sparrow flared nozzles; F3 gussets as actuator triangle."""
    b.add("F3_p026", (0, 0.05, 0.03), ("long", 0.34), long_to=(0, 0, 1), short_to=(0, -1, 0), material="Mechanical", role="spine spar (F3)")
    b.add("F3_p042", (0.09, 0.03, 0.10), ("long", 0.10), long_to=(1, 0, 0), short_to=(0, 0, 1), material="Actuator", mirror=True, name="Gusset_L", role="actuator gusset")
    b.slab("Seam", (0, 0.085, 0.03), (0.010, 0.006, 0.30))
    def asm(tag, sx, up):
        base = (sx * 0.07, 0.055, 0.12 if up else -0.05)
        d = (sx * 0.90, 0.10, 0.40 if up else -0.36)
        b.assembly(tag, base, d, 0.26, "SFF_p014", ("long", 0.26), "SPW_p018", ("mid", 2 * b.nozzle_r * 1.15),
                   exhaust=(sx * 0.22, 1.0, -0.32), wing_short_to=(0, 1, 0), socket="R35_p022", socket_fit=("long", 0.07), socket_material="Mechanical")
    b.four(asm)

def jp08(b):
    """Breaker Broadside — two R35 engine pods as macro-wing bodies, F3 octagonal cups as heavy nozzles, R35 fork yokes as actuators."""
    b.add("R35_p009", (0, 0.05, 0.02), ("long", 0.40), long_to=(0, 0, 1), short_to=(0, -1, 0), material="Armor", role="back plate (R35 hatch)")
    b.add("R35_p003", (0.13, 0.05, 0.05), ("long", 0.16), wide_to=(1, 0, 0), short_to=(0, 1, 0), material="Actuator", mirror=True, name="Yoke_L", role="fork yoke actuator")
    b.slab("Seam", (0, 0.11, 0.02), (0.014, 0.006, 0.34))
    def asm(tag, sx):
        base = (sx * 0.14, 0.06, 0.05)
        d = (sx * 1.0, 0.0, 0.05)
        b.assembly(tag, base, d, 0.20, "R35_p001", ("long", 0.42), "F3_p011", ("mid", 2 * b.nozzle_r * 1.15),
                   exhaust=(sx * 0.12, 1.0, -0.30), wing_short_to=(1, 0, 0), wing_mid_to=(0, 1, 0), nozzle_back=0.45,
                   wing_material="Armor")
    b.two(asm)

def jp09(b):
    """Breaker Slab — two F3 corvette wing slabs as macro wings carrying F3 engine blocks; SF-Fighter louvres as heat gills."""
    b.add("F3_p039", (0, 0.03, 0.02), ("long", 0.24), long_to=(0, 0, 1), short_to=(0, -1, 0), material="Mechanical", role="spine T-block (F3)")
    for i, x in enumerate((0.05, 0.09, 0.13)):
        b.add("SFF_p033", (x, 0.09, 0.12), ("long", 0.10), long_to=(0, 0, 1), short_to=(0.5, 0.8, 0), material="Key", mirror=True, name=f"Gill_{i}_L", role="heat gill (SFF louvre)")
    b.slab("Seam", (0, 0.085, 0.0), (0.014, 0.006, 0.26))
    def asm(tag, sx):
        base = (sx * 0.12, 0.06, 0.04)
        d = (sx * 1.0, 0.05, 0.10)
        b.assembly(tag, base, d, 0.26, "F3_p003", ("long", 0.34), "F3_p009", ("long", 0.20),
                   exhaust=(sx * 0.10, 1.0, -0.28), wing_short_to=(0, 0.7, 0.7), nozzle_back=0.5, nozzle_material="Mechanical",
                   socket="R35_p003", socket_fit=("long", 0.12), wing_stretch=(1.0, 1.7, 2.0))
    b.two(asm)

def jp10(b):
    """Breaker Dropship — two SF-Fighter nacelles scaled up as macro wings with R35 drum tanks and F3 bells; Sparrow canopy shell as the scapular hood."""
    b.add("SPW_p006", (0, 0.03, 0.07), ("long", 0.24), long_to=(0, 0, 1), short_to=(0, -1, 0), material="Armor", role="scapular hood (Sparrow canopy)")
    b.add("R35_p018", (0.07, 0.07, -0.07), ("long", 0.14), long_to=(0, 0, 1), short_to=(0, 1, 0), material="Mechanical", mirror=True, name="Drum_L", role="drum tank")
    b.slab("Seam", (0, 0.085, 0.07), (0.014, 0.006, 0.20))
    def asm(tag, sx):
        base = (sx * 0.12, 0.06, 0.05)
        d = (sx * 1.0, 0.05, 0.08)
        ex = (sx * 0.12, 1.0, -0.30)
        b.assembly(tag, base, d, 0.24, "SFF_p005", ("long", 0.42), "F3_p017", ("mid", 2 * b.nozzle_r * 1.2),
                   exhaust=ex, wing_short_to=(0, 0, 1), wing_mid_to=(0, 1, 0), nozzle_back=0.4,
                   socket="R35_p030", socket_fit=("long", 0.12), wing_stretch=(1.0, 1.4, 1.5))
    b.two(asm)

MOCKUPS = [
    ("JP01", "KiteQuill", "Light", jp01),
    ("JP02", "KiteNeedle", "Light", jp02),
    ("JP03", "KiteGill", "Light", jp03),
    ("JP04", "RoamerDelta", "Medium", jp04),
    ("JP05", "RoamerNacelle", "Medium", jp05),
    ("JP06", "RoamerTwinStack", "Medium", jp06),
    ("JP07", "RoamerIntake", "Medium", jp07),
    ("JP08", "BreakerBroadside", "Heavy", jp08),
    ("JP09", "BreakerSlab", "Heavy", jp09),
    ("JP10", "BreakerDropship", "Heavy", jp10),
]

manifest_path = os.path.join(OUT_BLEND, "manifest.json")
manifest = json.load(open(manifest_path)) if os.path.exists(manifest_path) else {}
for jp_id, name, cls, fn in MOCKUPS:
    if ONLY and jp_id not in ONLY:
        continue
    print("=== building", jp_id, name)
    b = Build(jp_id, name, cls, fn.__doc__)
    _cache.clear()
    fn(b)
    b.mannequin()
    b.finalize()
    renders = b.render() if RENDER else manifest.get(jp_id, {}).get("renders", {})
    path = b.save()
    manifest[jp_id] = {"name": name, "class": cls, "blurb": fn.__doc__, "blend": os.path.relpath(path, ROOTDIR),
                       "renders": renders, "parts": b.parts, "emitters": b.emitters, "envelope": b.envelope,
                       "triangles": b.tris}
    json.dump(manifest, open(manifest_path, "w"), indent=1)
    print("saved", path, "tris", b.tris, "envelope", b.envelope)

# family sheets: all ten in one image (order JP01..JP10, 5 per row)
if RENDER:
    ids = [m[0] for m in MOCKUPS]
    for view in ("hero", "rear34"):
        imgs = [os.path.join(ROOTDIR, manifest[i]["renders"][view]) for i in ids if i in manifest and view in manifest[i]["renders"]]
        if len(imgs) == len(ids):
            tile(imgs, 5, os.path.join(OUT_REND, f"FAMILY_{view}_sheet.png"))
print("ALL DONE")
