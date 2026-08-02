"""Core build context and mesh utilities for the hard-surface weapon generator.

COORDINATE CONTRACT
-------------------
Everything is authored in Blender space with **+Y = muzzle direction, +Z = up**,
origin at the grip/palm. This matches `Spinfusor_Source.blend`, which is why the
Unity side applies `Quaternion.Euler(-90, 180, 0)` to imported mesh nodes to reach
the project's weapon contract (+Z muzzle, +Y up, -X flank toward the 1P camera).

Do not "fix" the orientation here. The proven path is: author Blender-native,
export FBX with default axes, rotate on import. Changing one end without the other
silently produces a weapon pointing into the player's chest.

UNITS
-----
Metres, 1:1 with Unity. A spinfusor is ~1.0 m long. The FBX is written with
Blender's default centimetre declaration, which is why the Unity importer needs
`globalScale = 100`.
"""

from __future__ import annotations

import math
import random
from dataclasses import dataclass, field

import bmesh
import bpy
from mathutils import Matrix, Vector

# Detail tiers. AR-2 counts these and fails a model that is all primary mass and
# no supporting structure -- the single loudest "this was generated" tell.
TIER_PRIMARY = 1  # the 3-6 big masses that own the silhouette
TIER_SECONDARY = 2  # panels, covers, brackets, guards, rails
TIER_TERTIARY = 3  # fasteners, vents, cables, stencil bosses, latches

# The project's seven-material weapon family, from SpinfusorVisualForge.CreateMaterial().
# Do not add to this list without adding the matching material to the Unity forge --
# a part in an unknown category exports with no material and renders magenta.
MATERIAL_CATEGORIES = (
    "Paint",
    "Secondary",
    "Accent",
    "Metal",
    "Polymer",
    "Glow",
    "Glass",
)

# Extra categories for weapons with a separately-animated chambered round. These
# ride on the DiscPivot node in Unity rather than the static LOD nodes.
DISC_CATEGORIES = ("DiscPaint", "DiscMetal", "DiscGlow")

ALL_CATEGORIES = MATERIAL_CATEGORIES + DISC_CATEGORIES


@dataclass
class FeatureRecord:
    """One recorded construction event, for the manifest and for AR-2."""

    tier: int
    kind: str
    count: int = 1
    asymmetric: bool = False
    spacings: list[float] = field(default_factory=list)


class BuildContext:
    """Owns the scene, the RNG, the material assignment and the feature ledger.

    A family generator receives one of these and never touches bpy.data directly
    for object creation -- everything goes through `solid()` so the ledger stays
    honest. AR-2 reads the ledger back out of the exported manifest.
    """

    def __init__(self, name: str, seed: int):
        self.name = name
        self.seed = seed
        self.rng = random.Random(seed)
        self.features: list[FeatureRecord] = []
        self.parts: dict[str, list[bpy.types.Object]] = {c: [] for c in ALL_CATEGORIES}
        self.cutters: list[bpy.types.Object] = []
        self.empties: dict[str, Vector] = {}
        self._n = 0

    # ---- ledger -------------------------------------------------------------
    def record(self, tier: int, kind: str, count: int = 1, asymmetric: bool = False,
               spacings: list[float] | None = None) -> None:
        self.features.append(
            FeatureRecord(tier=tier, kind=kind, count=count, asymmetric=asymmetric,
                          spacings=list(spacings or []))
        )

    def tier_count(self, tier: int) -> int:
        return sum(f.count for f in self.features if f.tier == tier)

    def asymmetric_count(self) -> int:
        return sum(1 for f in self.features if f.asymmetric)

    # ---- object creation ----------------------------------------------------
    def _uid(self, stem: str) -> str:
        self._n += 1
        return f"{self.name}_{stem}_{self._n:03d}"

    def solid(self, mesh: bpy.types.Mesh, category: str, stem: str = "part",
              tier: int = TIER_PRIMARY, kind: str | None = None,
              asymmetric: bool = False) -> bpy.types.Object:
        """Register a mesh as a shipping part in a material category."""
        if category not in self.parts:
            raise ValueError(f"unknown material category {category!r}")
        obj = bpy.data.objects.new(self._uid(stem), mesh)
        bpy.context.collection.objects.link(obj)
        self.parts[category].append(obj)
        self.record(tier, kind or stem, asymmetric=asymmetric)
        return obj

    def cutter(self, mesh: bpy.types.Mesh, stem: str = "cut") -> bpy.types.Object:
        """A boolean-subtract volume. Never ships; removed after the boolean pass."""
        obj = bpy.data.objects.new(self._uid(stem), mesh)
        bpy.context.collection.objects.link(obj)
        obj.display_type = "WIRE"
        self.cutters.append(obj)
        return obj

    def empty(self, name: str, location) -> None:
        """Named locator the Unity forge reads back (MuzzleVisual, Foregrip, DiscPivot)."""
        self.empties[name] = Vector(location)

    def all_parts(self) -> list[bpy.types.Object]:
        out: list[bpy.types.Object] = []
        for cat in ALL_CATEGORIES:
            out.extend(self.parts[cat])
        return out

    def category_of(self, obj: bpy.types.Object) -> str | None:
        for cat, objs in self.parts.items():
            if obj in objs:
                return cat
        return None


# ---------------------------------------------------------------------------
# scene helpers
# ---------------------------------------------------------------------------

def reset_scene() -> None:
    """Factory-clean scene. Called once per model build so runs are deterministic."""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    for block in (bpy.data.meshes, bpy.data.objects, bpy.data.materials,
                  bpy.data.curves, bpy.data.images):
        for item in list(block):
            block.remove(item, do_unlink=True)


def apply_modifiers(obj: bpy.types.Object) -> None:
    """Evaluate the modifier stack into real geometry.

    Uses the depsgraph rather than `ops.object.modifier_apply` so it works
    headless without relying on the active object / context override dance.
    """
    if not obj.modifiers:
        return
    depsgraph = bpy.context.evaluated_depsgraph_get()
    eval_obj = obj.evaluated_get(depsgraph)
    new_mesh = bpy.data.meshes.new_from_object(eval_obj)
    old = obj.data
    obj.data = new_mesh
    obj.modifiers.clear()
    if old.users == 0:
        bpy.data.meshes.remove(old)


def boolean(target: bpy.types.Object, cutter: bpy.types.Object,
            operation: str = "DIFFERENCE") -> None:
    """Exact-solver boolean, applied immediately.

    EXACT is required: FAST produces non-manifold garbage on the thin panel-gap
    cutters this pipeline leans on, and non-manifold geometry destroys the bevel
    pass downstream.

    `use_self` is required too, and it is not optional. Cutters are batched --
    a panel line along a 3-point path is two boxes that deliberately overlap at
    the joint so the corner is filled. Merging them produces a self-intersecting
    cutter, and without `use_self` the EXACT solver does not error on that: it
    silently returns an empty mesh and the part vanishes. That failure mode cost
    a whole receiver before the post-condition below was added, so the assert
    stays.
    """
    before = len(target.data.polygons)
    mod = target.modifiers.new(name="bool", type="BOOLEAN")
    mod.object = cutter
    mod.operation = operation
    try:
        mod.solver = "EXACT"
    except (AttributeError, TypeError):
        pass
    if hasattr(mod, "use_self"):
        mod.use_self = True
    if hasattr(mod, "use_hole_tolerant"):
        mod.use_hole_tolerant = True
    apply_modifiers(target)

    after = len(target.data.polygons)
    if before > 0 and after == 0:
        raise RuntimeError(
            f"boolean {operation} on {target.name!r} with cutter {cutter.name!r} "
            f"annihilated the mesh ({before} faces -> 0). The cutter is almost "
            "certainly self-intersecting or fully enclosing the target."
        )


def cleanup_cutters(ctx: BuildContext) -> None:
    for obj in ctx.cutters:
        mesh = obj.data
        bpy.data.objects.remove(obj, do_unlink=True)
        if mesh and mesh.users == 0:
            bpy.data.meshes.remove(mesh)
    ctx.cutters.clear()


def join(objs: list[bpy.types.Object], name: str) -> bpy.types.Object | None:
    """Merge objects into one. Returns the survivor."""
    objs = [o for o in objs if o and o.name in bpy.data.objects]
    if not objs:
        return None
    if len(objs) == 1:
        objs[0].name = name
        return objs[0]
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.join()
    survivor = bpy.context.view_layer.objects.active
    survivor.name = name
    return survivor


def shade_hard(obj: bpy.types.Object, angle_deg: float = 35.0) -> None:
    """Smooth-by-angle shading.

    Blender 4.1 removed `mesh.use_auto_smooth`; 5.x uses the operator, which adds
    a 'Smooth by Angle' node group modifier. This is the counter-measure to the
    project's own diagnosis -- bare `RecalculateNormals()` smooths everything and
    kills every specular edge line.
    """
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.shade_smooth()
    try:
        bpy.ops.object.shade_smooth_by_angle(angle=math.radians(angle_deg))
    except (AttributeError, RuntimeError):
        try:
            bpy.ops.object.shade_auto_smooth(angle=math.radians(angle_deg))
        except (AttributeError, RuntimeError):
            pass


# ---------------------------------------------------------------------------
# bmesh primitives -> these are only ever *inputs*. Nothing reaches the export
# without going through booleans, junctions and the bevel pass.
# ---------------------------------------------------------------------------

def _finish(bm: bmesh.types.BMesh, name: str) -> bpy.types.Mesh:
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    return me


def box(size, matrix: Matrix | None = None, name: str = "box") -> bpy.types.Mesh:
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    sx, sy, sz = size
    bmesh.ops.scale(bm, vec=Vector((sx, sy, sz)), verts=bm.verts)
    if matrix is not None:
        bmesh.ops.transform(bm, matrix=matrix, verts=bm.verts)
    return _finish(bm, name)


def cylinder(radius: float, depth: float, segments: int = 32,
             matrix: Matrix | None = None, cap: bool = True,
             name: str = "cyl") -> bpy.types.Mesh:
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=cap, cap_tris=False, segments=segments,
                          radius1=radius, radius2=radius, depth=depth)
    if matrix is not None:
        bmesh.ops.transform(bm, matrix=matrix, verts=bm.verts)
    return _finish(bm, name)


def cone(r1: float, r2: float, depth: float, segments: int = 32,
         matrix: Matrix | None = None, name: str = "cone") -> bpy.types.Mesh:
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=segments,
                          radius1=r1, radius2=r2, depth=depth)
    if matrix is not None:
        bmesh.ops.transform(bm, matrix=matrix, verts=bm.verts)
    return _finish(bm, name)


def torus(ring_r: float, tube_r: float, ring_seg: int = 48, tube_seg: int = 12,
          matrix: Matrix | None = None, name: str = "torus") -> bpy.types.Mesh:
    """Torus built by hand so the tube can be non-circular later if needed."""
    bm = bmesh.new()
    verts: list[list[bmesh.types.BMVert]] = []
    for i in range(ring_seg):
        a = 2 * math.pi * i / ring_seg
        centre = Vector((math.cos(a) * ring_r, math.sin(a) * ring_r, 0.0))
        radial = Vector((math.cos(a), math.sin(a), 0.0))
        ring: list[bmesh.types.BMVert] = []
        for j in range(tube_seg):
            b = 2 * math.pi * j / tube_seg
            offset = radial * (math.cos(b) * tube_r) + Vector((0, 0, math.sin(b) * tube_r))
            ring.append(bm.verts.new(centre + offset))
        verts.append(ring)
    for i in range(ring_seg):
        nxt = (i + 1) % ring_seg
        for j in range(tube_seg):
            jn = (j + 1) % tube_seg
            bm.faces.new((verts[i][j], verts[nxt][j], verts[nxt][jn], verts[i][jn]))
    bm.normal_update()
    if matrix is not None:
        bmesh.ops.transform(bm, matrix=matrix, verts=bm.verts)
    return _finish(bm, name)


def prism(profile: list[tuple[float, float]], depth: float,
          matrix: Matrix | None = None, name: str = "prism") -> bpy.types.Mesh:
    """Extrude a 2D XY profile along Z. The workhorse for non-boxy cross-sections.

    Using real profiles instead of `create_cube` is the first line of defence
    against failure mode 1 (primitive-recognisable): a hexagonal or chamfered
    receiver section never reads as a box no matter what you do to it.
    """
    bm = bmesh.new()
    half = depth * 0.5
    bottom = [bm.verts.new((x, y, -half)) for x, y in profile]
    face = bm.faces.new(bottom)
    res = bmesh.ops.extrude_face_region(bm, geom=[face])
    moved = [e for e in res["geom"] if isinstance(e, bmesh.types.BMVert)]
    bmesh.ops.translate(bm, vec=Vector((0, 0, depth)), verts=moved)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    if matrix is not None:
        bmesh.ops.transform(bm, matrix=matrix, verts=bm.verts)
    return _finish(bm, name)


def loft(sections: list[tuple[Matrix, list[tuple[float, float]]]],
         cap: bool = True, name: str = "loft") -> bpy.types.Mesh:
    """Bridge a run of transformed 2D profiles.

    Sections may have different profiles as long as the point count matches --
    that is what lets a receiver taper from a squared section into a round
    collar without an intersection seam.
    """
    if len(sections) < 2:
        raise ValueError("loft needs >= 2 sections")
    n = len(sections[0][1])
    if any(len(p) != n for _, p in sections):
        raise ValueError("all loft sections need the same point count")

    bm = bmesh.new()
    rings: list[list[bmesh.types.BMVert]] = []
    for matrix, profile in sections:
        rings.append([bm.verts.new(matrix @ Vector((x, y, 0.0))) for x, y in profile])
    for a, b in zip(rings, rings[1:]):
        for i in range(n):
            j = (i + 1) % n
            bm.faces.new((a[i], a[j], b[j], b[i]))
    if cap:
        bm.faces.new(list(reversed(rings[0])))
        bm.faces.new(rings[-1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return _finish(bm, name)


def tube_along(points: list[Vector], radius: float, segments: int = 10,
               cap: bool = True, name: str = "tube") -> bpy.types.Mesh:
    """Sweep a circle along a polyline. Used for cables, hoses and coil windings."""
    if len(points) < 2:
        raise ValueError("tube needs >= 2 points")
    bm = bmesh.new()
    rings: list[list[bmesh.types.BMVert]] = []
    up_ref = Vector((0, 0, 1))
    for i, p in enumerate(points):
        if i == 0:
            tangent = (points[1] - points[0]).normalized()
        elif i == len(points) - 1:
            tangent = (points[-1] - points[-2]).normalized()
        else:
            tangent = (points[i + 1] - points[i - 1]).normalized()
        ref = up_ref if abs(tangent.dot(up_ref)) < 0.95 else Vector((1, 0, 0))
        side = tangent.cross(ref).normalized()
        up = side.cross(tangent).normalized()
        ring = []
        for s in range(segments):
            a = 2 * math.pi * s / segments
            ring.append(bm.verts.new(p + side * (math.cos(a) * radius)
                                     + up * (math.sin(a) * radius)))
        rings.append(ring)
    for a, b in zip(rings, rings[1:]):
        for i in range(segments):
            j = (i + 1) % segments
            bm.faces.new((a[i], a[j], b[j], b[i]))
    if cap:
        bm.faces.new(list(reversed(rings[0])))
        bm.faces.new(rings[-1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return _finish(bm, name)


# ---------------------------------------------------------------------------
# profile generators -- deliberately never plain rectangles
# ---------------------------------------------------------------------------

def rounded_rect(w: float, h: float, radius: float, corner_seg: int = 4
                 ) -> list[tuple[float, float]]:
    """Rectangle with filleted corners. The default receiver section."""
    radius = min(radius, w * 0.5 - 1e-4, h * 0.5 - 1e-4)
    hw, hh = w * 0.5 - radius, h * 0.5 - radius
    pts: list[tuple[float, float]] = []
    for cx, cy, start in ((hw, hh, 0.0), (-hw, hh, math.pi * 0.5),
                          (-hw, -hh, math.pi), (hw, -hh, math.pi * 1.5)):
        for k in range(corner_seg + 1):
            a = start + (math.pi * 0.5) * k / corner_seg
            pts.append((cx + math.cos(a) * radius, cy + math.sin(a) * radius))
    return pts


def chamfer_rect(w: float, h: float, chamfer: float) -> list[tuple[float, float]]:
    """Octagonal section -- reads machined rather than extruded."""
    hw, hh, c = w * 0.5, h * 0.5, chamfer
    return [(hw - c, hh), (-hw + c, hh), (-hw, hh - c), (-hw, -hh + c),
            (-hw + c, -hh), (hw - c, -hh), (hw, -hh + c), (hw, hh - c)]


def wedge_profile(w: float, h: float, roof: float = 0.42,
                  tumble: float = 0.14, floor: float = 0.78,
                  keel: float = 0.0) -> list[tuple[float, float]]:
    """Faceted sci-fi weapon section: flat floor, tumbled sides, angled roof.

    This is the section the Tribes: Ascend bodies actually use, and it replaces
    `chamfer_rect` for anything structural. Two reasons it matters:

    * It reads as a machined wedge rather than a rounded box, which is most of
      the difference between "slab" and the reference silhouette.
    * `chamfer_rect` puts FOUR faces flat against world axes. This puts two (the
      floor and the roof crown), and AR-2's axis_aligned_face_ratio is measured
      on exactly that.

    roof   width of the flat roof crown, as a fraction of w
    tumble how far the upper sides lean inboard (tumblehome)
    floor  width of the flat underside, as a fraction of w
    keel   drops the centre of the floor to give a shallow vee
    """
    hw, hh = w * 0.5, h * 0.5
    fw, rw = hw * floor, hw * roof
    shoulder = hh * (1.0 - 2.0 * tumble)
    pts = [
        (-fw, -hh + keel * hh),
        (0.0, -hh) if keel > 0.0 else None,
        (fw, -hh + keel * hh),
        (hw, -hh * 0.25),
        (hw * (1.0 - tumble), shoulder),
        (rw, hh),
        (-rw, hh),
        (-hw * (1.0 - tumble), shoulder),
        (-hw, -hh * 0.25),
    ]
    return [p for p in pts if p is not None]


def circle_profile(radius: float, segments: int = 24, phase: float = 0.0
                   ) -> list[tuple[float, float]]:
    return [(math.cos(2 * math.pi * i / segments + phase) * radius,
             math.sin(2 * math.pi * i / segments + phase) * radius)
            for i in range(segments)]


def resample(profile: list[tuple[float, float]], n: int) -> list[tuple[float, float]]:
    """Resample a closed profile to exactly n points so it can be lofted against
    a profile of a different native resolution."""
    pts = [Vector((x, y, 0.0)) for x, y in profile]
    segs = [(pts[i], pts[(i + 1) % len(pts)]) for i in range(len(pts))]
    lengths = [(b - a).length for a, b in segs]
    total = sum(lengths)
    out: list[tuple[float, float]] = []
    for k in range(n):
        target = total * k / n
        run = 0.0
        for (a, b), ln in zip(segs, lengths):
            if run + ln >= target or (a, b) is segs[-1]:
                t = 0.0 if ln < 1e-12 else (target - run) / ln
                p = a.lerp(b, min(max(t, 0.0), 1.0))
                out.append((p.x, p.y))
                break
            run += ln
    while len(out) < n:
        out.append(out[-1])
    return out[:n]


# ---------------------------------------------------------------------------
# transforms
# ---------------------------------------------------------------------------

def at(location, rotation=(0.0, 0.0, 0.0), scale=(1.0, 1.0, 1.0)) -> Matrix:
    return Matrix.LocRotScale(Vector(location),
                              __import__("mathutils").Euler(rotation, "XYZ"),
                              Vector(scale))


def along_y(location, roll: float = 0.0) -> Matrix:
    """Local +Z mapped onto world +Y -- i.e. pointing down the barrel."""
    return at(location, (math.radians(-90.0), 0.0, roll))


def along_x(location, roll: float = 0.0) -> Matrix:
    return at(location, (0.0, math.radians(90.0), roll))


def blender_to_unity(v) -> tuple[float, float, float]:
    """Convert an authored Blender position into the project's weapon space.

    The Unity forge rotates every imported mesh node by `Quaternion.Euler(-90, 180, 0)`.
    Working that rotation out (Unity applies Z, then X, then Y):

        Blender +X  ->  Unity -X      (so Blender +X is the camera-facing flank)
        Blender +Y  ->  Unity +Z      (muzzle)
        Blender +Z  ->  Unity +Y      (up)

    Named empties (MuzzleVisual, Foregrip, DiscPivot) are written into the
    manifest already converted, because the forge places them as Unity-space
    children of the prefab root -- they are siblings of the rotated mesh nodes,
    not children, so they do not inherit the correction.
    """
    v = Vector(v)
    return (-v.x, v.z, v.y)


def bbox(obj: bpy.types.Object) -> tuple[Vector, Vector]:
    pts = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


def tri_count(obj: bpy.types.Object) -> int:
    me = obj.data
    return sum(max(len(p.vertices) - 2, 0) for p in me.polygons)
