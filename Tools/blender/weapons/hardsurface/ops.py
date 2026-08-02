"""Hard-surface operations.

This module is the whole argument of the pipeline. It replaces "assemble
primitives" with the operations a hard-surface artist actually performs, because
the difference between generated-looking and authored-looking geometry is not
resolution -- it is *what was done to the shape after it was made*.

Every operation here exists to defeat a specific named failure mode:

    panel_cut      -> 1, 6   panel lines are the primary read of manufactured kit
    vent_array     -> 3      non-uniform slot banks
    fastener_field -> 3, 6   bolts where load actually goes
    cable_run      -> 5, 9   enormous readability per triangle; almost never generated
    weld_bead      -> 6      sells "two parts joined" over "one shape extruded"
    greeble_field  -> 5      tier-3 detail that clusters instead of sprinkling
    recess_panel   -> 1, 5   sunken plates break up a flat span

Batching note: booleans are the slowest thing in the build. Cutters are joined
into a single mesh per call and subtracted once, which is roughly an order of
magnitude faster than N separate modifier applications and produces identical
geometry.
"""

from __future__ import annotations

import math

import bmesh
import bpy
from mathutils import Euler, Matrix, Vector

from . import core, proportion
from .core import TIER_SECONDARY, TIER_TERTIARY, BuildContext


def _join_meshes(meshes: list[bpy.types.Mesh], name: str) -> bpy.types.Mesh | None:
    """Merge many meshes into one datablock without touching the scene."""
    meshes = [m for m in meshes if m and len(m.polygons)]
    if not meshes:
        return None
    bm = bmesh.new()
    for me in meshes:
        bm.from_mesh(me)
    out = bpy.data.meshes.new(name)
    bm.to_mesh(out)
    bm.free()
    for me in meshes:
        if me.users == 0:
            bpy.data.meshes.remove(me)
    return out


def _subtract(ctx: BuildContext, target: bpy.types.Object,
              meshes: list[bpy.types.Mesh], stem: str) -> int:
    """Boolean-subtract a batch of cutter meshes in one pass."""
    merged = _join_meshes(meshes, f"{stem}_cut")
    if merged is None:
        return 0
    cutter = ctx.cutter(merged, stem)
    core.boolean(target, cutter, "DIFFERENCE")
    return 1


# ---------------------------------------------------------------------------
# panel lines
# ---------------------------------------------------------------------------

def panel_cut(ctx: BuildContext, target: bpy.types.Object,
              path: list[Vector], gap: float = 0.0018, depth: float = 0.004,
              normal: Vector | None = None) -> None:
    """Cut a panel gap along a polyline lying on (or just outside) the surface.

    The cut is a thin swept box, not a knife projection, so the resulting edges
    are real geometry that the bevel pass can then break -- which is the point.
    A panel line without a beveled lip still reads as a decal.
    """
    if len(path) < 2:
        return
    normal = (normal or Vector((0, 0, 1))).normalized()
    meshes: list[bpy.types.Mesh] = []
    for a, b in zip(path, path[1:]):
        seg = b - a
        length = seg.length
        if length < 1e-6:
            continue
        mid = (a + b) * 0.5
        direction = seg.normalized()
        side = direction.cross(normal).normalized()
        if side.length < 1e-6:
            side = direction.cross(Vector((1, 0, 0))).normalized()
        up = side.cross(direction).normalized()
        rot = Matrix((side, direction, up)).transposed().to_4x4()
        matrix = Matrix.Translation(mid) @ rot
        meshes.append(core.box((gap, length + gap, depth * 2.0), matrix, "pl"))
    if _subtract(ctx, target, meshes, "panel"):
        ctx.record(TIER_SECONDARY, "panel_line", count=max(len(path) - 1, 1))


def panel_ring(ctx: BuildContext, target: bpy.types.Object, centre: Vector,
               radius: float, axis: str = "Y", gap: float = 0.0018,
               depth: float = 0.004, segments: int = 32) -> None:
    """A circumferential panel split around a cylindrical body."""
    ring_axis = {"X": Vector((1, 0, 0)), "Y": Vector((0, 1, 0)),
                 "Z": Vector((0, 0, 1))}[axis]
    outer = core.torus(radius, gap * 0.5, ring_seg=segments, tube_seg=6)
    # orient the torus (built in XY) so its axis matches
    rot = ring_axis.to_track_quat("Z", "Y").to_matrix().to_4x4()
    matrix = Matrix.Translation(centre) @ rot
    bm = bmesh.new()
    bm.from_mesh(outer)
    bmesh.ops.transform(bm, matrix=matrix, verts=bm.verts)
    bm.to_mesh(outer)
    bm.free()
    if _subtract(ctx, target, [outer], "panelring"):
        ctx.record(TIER_SECONDARY, "panel_ring")


def recess_panel(ctx: BuildContext, target: bpy.types.Object, centre: Vector,
                 size: tuple[float, float], depth: float = 0.003,
                 normal: Vector | None = None, corner: float = 0.006) -> None:
    """Sink a rounded-corner plate into a surface.

    Breaks up a flat span with something that has real depth and therefore real
    AO and a real specular break, unlike a texture-only panel.
    """
    normal = (normal or Vector((0, 0, 1))).normalized()
    prof = core.rounded_rect(size[0], size[1], corner, corner_seg=3)
    rot = normal.to_track_quat("Z", "Y").to_matrix().to_4x4()
    matrix = Matrix.Translation(centre) @ rot
    me = core.prism(prof, depth * 2.0, matrix, "recess")
    if _subtract(ctx, target, [me], "recess"):
        ctx.record(TIER_SECONDARY, "recess_panel")


# ---------------------------------------------------------------------------
# vents
# ---------------------------------------------------------------------------

def vent_array(ctx: BuildContext, target: bpy.types.Object, origin: Vector,
               direction: Vector, span: float, count: int,
               slot: tuple[float, float] = (0.006, 0.045), depth: float = 0.02,
               normal: Vector | None = None, rng=None) -> list[float]:
    """Cut a bank of louvre slots with deliberately uneven spacing.

    Returns the spacing positions so the caller can hand them to the manifest;
    AR-2 measures their coefficient of variation and fails a bank that came out
    as an even grid.
    """
    rng = rng or ctx.rng
    direction = direction.normalized()
    normal = (normal or Vector((0, 0, 1))).normalized()
    side = direction.cross(normal).normalized()

    positions = proportion.pick(rng, count, 0.0, 1.0)
    lo, hi = min(positions), max(positions)
    scale = (hi - lo) or 1.0
    positions = [(p - lo) / scale for p in positions]

    meshes: list[bpy.types.Mesh] = []
    for t in positions:
        centre = origin + direction * (t * span)
        rot = Matrix((side, direction, normal)).transposed().to_4x4()
        matrix = Matrix.Translation(centre) @ rot
        # slot runs across `side`, thin along `direction`
        meshes.append(core.box((slot[1], slot[0], depth * 2.0), matrix, "vent"))

    if _subtract(ctx, target, meshes, "vent"):
        ctx.record(TIER_TERTIARY, "vent_slot", count=count,
                   spacings=[p * span for p in positions])
    return [p * span for p in positions]


# ---------------------------------------------------------------------------
# fasteners
# ---------------------------------------------------------------------------

def _hex_profile(radius: float) -> list[tuple[float, float]]:
    return [(math.cos(math.pi / 3 * i) * radius, math.sin(math.pi / 3 * i) * radius)
            for i in range(6)]


def fastener_field(ctx: BuildContext, target: bpy.types.Object,
                   points: list[Vector], normal: Vector, kind: str = "hex_socket",
                   radius: float = 0.0032, depth: float = 0.0035,
                   rng=None) -> None:
    """Recessed fasteners at supplied load-path positions.

    The caller is responsible for placing these where a bracket actually
    transfers load. That is the whole point -- a bolt pattern that follows
    structure reads engineered, and one that follows a grid reads generated.
    """
    if not points:
        return
    rng = rng or ctx.rng
    normal = normal.normalized()
    rot = normal.to_track_quat("Z", "Y").to_matrix().to_4x4()

    meshes: list[bpy.types.Mesh] = []
    for p in points:
        matrix = Matrix.Translation(p) @ rot
        # counterbore
        meshes.append(core.cylinder(radius * 1.55, depth * 1.1, 16, matrix, True, "cb"))
        inner = Matrix.Translation(p + normal * (-depth * 0.25)) @ rot
        if kind == "hex_socket":
            meshes.append(core.prism(_hex_profile(radius * 0.72), depth * 1.6,
                                     inner, "hex"))
        elif kind == "slotted_bolt":
            meshes.append(core.box((radius * 1.5, radius * 0.34, depth * 1.6),
                                   inner, "slot"))
        else:  # torx-ish cross
            meshes.append(core.box((radius * 1.4, radius * 0.32, depth * 1.6),
                                   inner, "t1"))
            meshes.append(core.box((radius * 0.32, radius * 1.4, depth * 1.6),
                                   inner, "t2"))

    if _subtract(ctx, target, meshes, "fastener"):
        ctx.record(TIER_TERTIARY, f"fastener_{kind}", count=len(points))


def bolt_row(ctx: BuildContext, target: bpy.types.Object, start: Vector,
             end: Vector, count: int, normal: Vector, kind: str = "hex_socket",
             radius: float = 0.0032, rng=None) -> None:
    """Fastener run between two points with non-uniform spacing."""
    rng = rng or ctx.rng
    ts = proportion.pick(rng, count, 0.06, 0.94)
    pts = [start.lerp(end, t) for t in ts]
    fastener_field(ctx, target, pts, normal, kind, radius, rng=rng)


# ---------------------------------------------------------------------------
# cables
# ---------------------------------------------------------------------------

def cable_run(ctx: BuildContext, a: Vector, b: Vector, radius: float = 0.005,
              sag: float = 0.02, segments: int = 14, clips: int = 2,
              category: str = "Polymer", rng=None) -> bpy.types.Object:
    """A slack cable between two hardpoints, with retention clips.

    Cables are the highest readability-per-triangle detail available and are
    almost never present in generated hardware, which is exactly why they sell
    the model as authored. The sag is a real catenary rather than a straight
    line -- a taut cable reads like a cylinder, a slack one reads like a cable.
    """
    rng = rng or ctx.rng
    points: list[Vector] = []
    for i in range(segments + 1):
        t = i / segments
        p = a.lerp(b, t)
        # catenary-ish droop plus a little lateral wander so it is not planar
        p.z -= sag * math.sin(math.pi * t)
        p.x += math.sin(math.pi * t * 2.0) * sag * 0.16 * rng.uniform(0.6, 1.4)
        points.append(p)

    mesh = core.tube_along(points, radius, segments=8, name="cable")
    obj = ctx.solid(mesh, category, "cable", tier=TIER_TERTIARY, kind="cable",
                    asymmetric=True)

    for k in range(clips):
        t = (k + 1) / (clips + 1)
        idx = int(t * segments)
        p = points[idx]
        tangent = (points[min(idx + 1, segments)] - points[max(idx - 1, 0)]).normalized()
        rot = tangent.to_track_quat("Z", "Y").to_matrix().to_4x4()
        clip = core.cylinder(radius * 1.9, radius * 1.2, 12,
                             Matrix.Translation(p) @ rot, True, "clip")
        ctx.solid(clip, "Metal", "clip", tier=TIER_TERTIARY, kind="cable_clip")
    return obj


# ---------------------------------------------------------------------------
# welds and joints
# ---------------------------------------------------------------------------

def weld_bead(ctx: BuildContext, path: list[Vector], radius: float = 0.0025,
              category: str = "Metal", wobble: float = 0.28,
              rng=None) -> bpy.types.Object | None:
    """A weld bead swept along a joint, with an uneven radius.

    The uneven radius matters: a perfectly cylindrical bead reads as a pipe. A
    bead that varies +/-28% along its run reads as something a machine laid down.
    """
    if len(path) < 2:
        return None
    rng = rng or ctx.rng
    dense: list[Vector] = []
    for a, b in zip(path, path[1:]):
        steps = max(2, int((b - a).length / 0.012))
        for i in range(steps):
            dense.append(a.lerp(b, i / steps))
    dense.append(path[-1])

    bm = bmesh.new()
    rings: list[list[bmesh.types.BMVert]] = []
    seg = 8
    for i, p in enumerate(dense):
        if i == 0:
            tangent = (dense[1] - dense[0]).normalized()
        elif i == len(dense) - 1:
            tangent = (dense[-1] - dense[-2]).normalized()
        else:
            tangent = (dense[i + 1] - dense[i - 1]).normalized()
        ref = Vector((0, 0, 1)) if abs(tangent.z) < 0.95 else Vector((1, 0, 0))
        side = tangent.cross(ref).normalized()
        up = side.cross(tangent).normalized()
        r = radius * (1.0 + rng.uniform(-wobble, wobble))
        ring = []
        for s in range(seg):
            ang = 2 * math.pi * s / seg
            ring.append(bm.verts.new(p + side * (math.cos(ang) * r)
                                     + up * (math.sin(ang) * r)))
        rings.append(ring)
    for x, y in zip(rings, rings[1:]):
        for i in range(seg):
            j = (i + 1) % seg
            bm.faces.new((x[i], x[j], y[j], y[i]))
    bm.faces.new(list(reversed(rings[0])))
    bm.faces.new(rings[-1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new("weld")
    bm.to_mesh(me)
    bm.free()
    return ctx.solid(me, category, "weld", tier=TIER_TERTIARY, kind="weld_bead")


# ---------------------------------------------------------------------------
# greebling
# ---------------------------------------------------------------------------

_GREEBLE_KIT = ("plate", "boss", "clamp", "pin", "lug", "block")


def greeble_field(ctx: BuildContext, anchors: list[tuple[Vector, Vector]],
                  count: int, scale: float = 1.0, category: str = "Metal",
                  rng=None) -> int:
    """Scatter tier-3 detail at supplied anchors with a size hierarchy.

    `anchors` are (position, normal) pairs the family generator chose because
    something plausibly mounts there. Density is deliberately uneven -- an even
    sprinkle of greeble across a surface is failure mode 5 and AR-2 measures the
    density variance that results.
    """
    if not anchors or count <= 0:
        return 0
    rng = rng or ctx.rng
    placed = 0
    # bias toward a few anchors rather than spreading evenly
    weights = [rng.random() ** 2 for _ in anchors]
    total = sum(weights) or 1.0
    weights = [w / total for w in weights]

    for _ in range(count):
        r = rng.random()
        acc = 0.0
        idx = 0
        for i, w in enumerate(weights):
            acc += w
            if r <= acc:
                idx = i
                break
        pos, nrm = anchors[idx]
        nrm = nrm.normalized()
        jitter = Vector((rng.gauss(0, 0.012), rng.gauss(0, 0.018), rng.gauss(0, 0.012)))
        p = pos + jitter
        rot = nrm.to_track_quat("Z", "Y").to_matrix().to_4x4()
        rot = rot @ Euler((0, 0, rng.uniform(0, math.pi))).to_matrix().to_4x4()
        matrix = Matrix.Translation(p) @ rot
        kind = rng.choice(_GREEBLE_KIT)
        s = scale * rng.uniform(0.6, 1.5)

        if kind == "plate":
            me = core.prism(core.rounded_rect(0.026 * s, 0.016 * s, 0.004 * s, 2),
                            0.004 * s, matrix, "gr")
        elif kind == "boss":
            me = core.cylinder(0.007 * s, 0.006 * s, 12, matrix, True, "gr")
        elif kind == "clamp":
            me = core.prism(core.chamfer_rect(0.020 * s, 0.010 * s, 0.003 * s),
                            0.006 * s, matrix, "gr")
        elif kind == "pin":
            me = core.cylinder(0.0035 * s, 0.012 * s, 10, matrix, True, "gr")
        elif kind == "lug":
            me = core.prism(core.chamfer_rect(0.012 * s, 0.012 * s, 0.004 * s),
                            0.009 * s, matrix, "gr")
        else:
            me = core.box((0.014 * s, 0.010 * s, 0.007 * s), matrix, "gr")

        ctx.solid(me, category, f"greeble_{kind}", tier=TIER_TERTIARY,
                  kind=f"greeble_{kind}")
        placed += 1
    return placed


# ---------------------------------------------------------------------------
# surface sampling
# ---------------------------------------------------------------------------

def surface_anchors(obj: bpy.types.Object, count: int, rng,
                    min_area: float = 1e-5,
                    up_bias: Vector | None = None) -> list[tuple[Vector, Vector]]:
    """Sample (position, normal) from the larger faces of a mesh.

    Greebles belong on flats, not on the middle of a fillet, so faces are
    weighted by area and small ones are dropped entirely.
    """
    me = obj.data
    faces = [p for p in me.polygons if p.area >= min_area]
    if not faces:
        return []
    if up_bias is not None:
        up_bias = up_bias.normalized()
        faces = [p for p in faces if Vector(p.normal).dot(up_bias) > 0.25] or faces
    weights = [p.area for p in faces]
    total = sum(weights) or 1.0
    out: list[tuple[Vector, Vector]] = []
    for _ in range(count):
        r = rng.random() * total
        acc = 0.0
        chosen = faces[0]
        for p, w in zip(faces, weights):
            acc += w
            if r <= acc:
                chosen = p
                break
        centre = obj.matrix_world @ Vector(chosen.center)
        normal = (obj.matrix_world.to_3x3() @ Vector(chosen.normal)).normalized()
        out.append((centre, normal))
    return out
