"""Mass-to-mass junctions.

Counter-measure for failure mode 7 (raw primitive intersections).

When two primitives simply interpenetrate, the union leaves a mathematically
perfect intersection curve with no transition. Nothing manufactured looks like
that -- where a barrel enters a receiver there is a collar, a flange, a weld, or
a bracket, because the two parts were made separately and had to be joined.

Adding that transition piece is cheap and it is one of the fastest ways to move
a shape from "two shapes overlapping" to "an assembly".
"""

from __future__ import annotations

import math

import bpy
from mathutils import Matrix, Vector

from . import core
from .core import TIER_SECONDARY, BuildContext


def collar(ctx: BuildContext, centre: Vector, axis: Vector, inner_r: float,
           thickness: float = 0.012, width: float = 0.02, sides: int = 24,
           category: str = "Metal", flange: bool = True) -> bpy.types.Object:
    """A ring flange around a shaft where it enters another mass."""
    axis = axis.normalized()
    rot = axis.to_track_quat("Z", "Y").to_matrix().to_4x4()
    matrix = Matrix.Translation(centre) @ rot

    outer = core.cylinder(inner_r + thickness, width, sides, matrix, True, "collar")
    obj = ctx.solid(outer, category, "collar", tier=TIER_SECONDARY, kind="collar")

    bore = core.cylinder(inner_r, width * 2.2, sides, matrix, True, "bore")
    core.boolean(obj, ctx.cutter(bore, "collarbore"), "DIFFERENCE")

    if flange:
        fm = Matrix.Translation(centre - axis * (width * 0.42)) @ rot
        plate = core.cylinder(inner_r + thickness * 1.9, width * 0.28, sides,
                              fm, True, "flange")
        fobj = ctx.solid(plate, category, "flange", tier=TIER_SECONDARY,
                         kind="collar_flange")
        fbore = core.cylinder(inner_r, width, sides, fm, True, "fbore")
        core.boolean(fobj, ctx.cutter(fbore, "flangebore"), "DIFFERENCE")
    return obj


def bracket(ctx: BuildContext, a: Vector, b: Vector, width: float = 0.018,
            thickness: float = 0.006, category: str = "Metal",
            gusset: bool = True) -> bpy.types.Object:
    """A strap bracket spanning two masses, optionally with a triangular gusset.

    Gussets are pure structural-logic signalling -- they appear exactly where a
    real part would need stiffening, which is why they read as engineered rather
    than decorative.
    """
    seg = b - a
    length = seg.length
    if length < 1e-6:
        raise ValueError("bracket needs distinct endpoints")
    direction = seg.normalized()
    ref = Vector((0, 0, 1)) if abs(direction.z) < 0.95 else Vector((1, 0, 0))
    side = direction.cross(ref).normalized()
    up = side.cross(direction).normalized()
    rot = Matrix((side, direction, up)).transposed().to_4x4()
    matrix = Matrix.Translation((a + b) * 0.5) @ rot

    prof = core.chamfer_rect(width, length, min(width, length) * 0.16)
    me = core.prism(prof, thickness, matrix, "bracket")
    obj = ctx.solid(me, category, "bracket", tier=TIER_SECONDARY, kind="bracket")

    if gusset and length > width * 1.6:
        gm = Matrix.Translation(a + direction * (length * 0.22)) @ rot
        tri = [(0.0, 0.0), (width * 0.5, 0.0), (0.0, length * 0.28)]
        gme = core.prism(tri, thickness * 0.7, gm, "gusset")
        ctx.solid(gme, category, "gusset", tier=TIER_SECONDARY, kind="gusset")
    return obj


def fillet_sleeve(ctx: BuildContext, centre: Vector, axis: Vector,
                  r_small: float, r_large: float, length: float,
                  sides: int = 24, category: str = "Metal") -> bpy.types.Object:
    """A conical transition sleeve between two different diameters.

    Use where a barrel steps down or a receiver necks into a collar. A raw step
    reads as two cylinders; a sleeve reads as a turned part.
    """
    axis = axis.normalized()
    rot = axis.to_track_quat("Z", "Y").to_matrix().to_4x4()
    matrix = Matrix.Translation(centre) @ rot
    me = core.cone(r_large, r_small, length, sides, matrix, "sleeve")
    return ctx.solid(me, category, "sleeve", tier=TIER_SECONDARY, kind="fillet_sleeve")


def strap(ctx: BuildContext, centre: Vector, axis: Vector, radius: float,
          width: float = 0.014, thickness: float = 0.004, sides: int = 24,
          category: str = "Metal", tab: bool = True) -> bpy.types.Object:
    """A band clamped around a tube, with an optional bolt tab.

    The tab is what makes it read as a clamp rather than a raised ring.
    """
    axis = axis.normalized()
    rot = axis.to_track_quat("Z", "Y").to_matrix().to_4x4()
    matrix = Matrix.Translation(centre) @ rot

    outer = core.cylinder(radius + thickness, width, sides, matrix, True, "strap")
    obj = ctx.solid(outer, category, "strap", tier=TIER_SECONDARY, kind="strap")
    bore = core.cylinder(radius, width * 2.4, sides, matrix, True, "sbore")
    core.boolean(obj, ctx.cutter(bore, "strapbore"), "DIFFERENCE")

    if tab:
        ref = Vector((0, 0, 1)) if abs(axis.z) < 0.95 else Vector((1, 0, 0))
        out_dir = axis.cross(ref).normalized()
        tm = Matrix.Translation(centre + out_dir * (radius + thickness * 2.2)) @ rot
        tme = core.prism(core.chamfer_rect(thickness * 3.0, width * 0.9,
                                           thickness * 0.6),
                         width * 0.9, tm, "tab")
        ctx.solid(tme, category, "strap_tab", tier=TIER_SECONDARY, kind="strap_tab")
    return obj


def rail(ctx: BuildContext, start: Vector, end: Vector, width: float = 0.021,
         height: float = 0.009, teeth: int = 9, category: str = "Metal"
         ) -> bpy.types.Object:
    """A dovetail accessory rail with cross-slots.

    Recognisable, cheap, and it reads as a standard interface -- which implies a
    manufacturer, a spec, and other parts that attach. That implication is worth
    more than the geometry costs.
    """
    seg = end - start
    length = seg.length
    direction = seg.normalized()

    # `prism` extrudes its XY profile along LOCAL Z, so the run direction must be
    # local Z -- not the (side, direction, up) basis used elsewhere in this file.
    # Getting this wrong extrudes the rail's cross-section sideways and produces
    # a blade standing perpendicular to the weapon.
    rot = direction.to_track_quat("Z", "Y").to_matrix().to_4x4()
    matrix = Matrix.Translation((start + end) * 0.5) @ rot
    side = (rot.to_3x3() @ Vector((1, 0, 0))).normalized()

    # dovetail cross-section, wider at the base than the top
    prof = [(-width * 0.5, -height * 0.5), (width * 0.5, -height * 0.5),
            (width * 0.5, height * 0.12), (width * 0.36, height * 0.5),
            (-width * 0.36, height * 0.5), (-width * 0.5, height * 0.12)]
    me = core.prism(prof, length, matrix, "rail")
    obj = ctx.solid(me, category, "rail", tier=TIER_SECONDARY, kind="rail")

    # Cross-slots: thin along the run (local Z), wide across it (local X), and
    # lifted in local Y so they bite the top of the rail rather than hollowing
    # out its middle and severing it.
    cuts = []
    for i in range(teeth):
        t = (i + 0.5) / teeth
        p = start.lerp(end, t)
        cm = (Matrix.Translation(p) @ rot
              @ Matrix.Translation(Vector((0.0, height * 0.5, 0.0))))
        cuts.append(core.box((width * 1.4, height * 0.9, length / teeth * 0.34),
                             cm, "rt"))
    merged = None
    if cuts:
        from .ops import _join_meshes  # local import: ops imports junction-free
        merged = _join_meshes(cuts, "rail_cut")
    if merged is not None:
        core.boolean(obj, ctx.cutter(merged, "railcut"), "DIFFERENCE")
    return obj
