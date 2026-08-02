"""Mandated asymmetry.

Counter-measure for failure mode 4.

Generated hardware is almost always bilaterally symmetric, because mirroring is
free and symmetry is the default output of parametric construction. Real weapons
are never symmetric: the charging handle is on one side, the ejection port on
the other, the cable runs down whichever flank has clearance, the sling lug is
wherever it did not foul anything.

The project's own weapon contract makes this matter more than usual -- the -X
flank faces the 1P camera, so the asymmetric features the player actually sees
are the ones on that side, and they should be the interesting ones.

AR-2 requires at least `asymmetric_min` recorded features. These helpers are the
supply.
"""

from __future__ import annotations

import math

import bpy
from mathutils import Euler, Matrix, Vector

from . import core, junction, ops
from .core import TIER_SECONDARY, TIER_TERTIARY, BuildContext

# The flank the first-person camera looks at, expressed in BLENDER space.
#
# Unity applies Euler(-90, 180, 0) to imported mesh nodes, which maps
# Blender +X -> Unity -X. The project contract says the Unity -X flank faces the
# 1P camera, therefore the camera-facing flank while authoring in Blender is +X.
# Getting this backwards puts every readable control on the side the player
# never sees. See core.blender_to_unity().
CAMERA_FLANK = 1.0


def charging_handle(ctx: BuildContext, at_point: Vector, axis: Vector,
                    side: float = CAMERA_FLANK, length: float = 0.052,
                    category: str = "Metal") -> bpy.types.Object:
    """A reciprocating handle projecting from one flank only."""
    axis = axis.normalized()
    out = Vector((side, 0.0, 0.0))
    stem_end = at_point + out * length
    stem = core.tube_along([at_point, stem_end], 0.0055, 10, True, "chg")
    obj = ctx.solid(stem, category, "charging_handle", tier=TIER_SECONDARY,
                    kind="charging_handle", asymmetric=True)

    knob_m = Matrix.Translation(stem_end) @ out.to_track_quat("Z", "Y").to_matrix().to_4x4()
    knob = core.prism(core.rounded_rect(0.020, 0.011, 0.004, 3), 0.010, knob_m, "knob")
    ctx.solid(knob, category, "charging_knob", tier=TIER_TERTIARY,
              kind="charging_knob", asymmetric=True)
    return obj


def ejection_port(ctx: BuildContext, target: bpy.types.Object, centre: Vector,
                  side: float = -CAMERA_FLANK, size: tuple[float, float] = (0.055, 0.026),
                  depth: float = 0.02) -> None:
    """A cut-out on the flank opposite the charging handle, with a deflector lip.

    Cut on the far side by default: brass should eject away from the camera, and
    that choice is itself a piece of design logic a viewer reads unconsciously.
    """
    out = Vector((side, 0.0, 0.0))
    rot = out.to_track_quat("Z", "Y").to_matrix().to_4x4()
    matrix = Matrix.Translation(centre) @ rot
    cut = core.prism(core.rounded_rect(size[0], size[1], 0.005, 3), depth * 2.0,
                     matrix, "port")
    cutter = ctx.cutter(cut, "ejport")
    core.boolean(target, cutter, "DIFFERENCE")
    ctx.record(TIER_SECONDARY, "ejection_port", asymmetric=True)

    lip_m = Matrix.Translation(centre + out * (depth * 0.35)
                               + Vector((0, size[0] * 0.42, 0))) @ rot
    lip = core.prism(core.chamfer_rect(0.022, 0.030, 0.004), 0.006, lip_m, "lip")
    ctx.solid(lip, "Metal", "deflector", tier=TIER_TERTIARY, kind="deflector",
              asymmetric=True)


def sling_lug(ctx: BuildContext, at_point: Vector, side: float = -CAMERA_FLANK,
              category: str = "Metal") -> bpy.types.Object:
    """A single-sided sling attachment loop."""
    out = Vector((side, 0.0, 0.0))
    rot = out.to_track_quat("Z", "Y").to_matrix().to_4x4()
    base_m = Matrix.Translation(at_point) @ rot
    base = core.prism(core.chamfer_rect(0.020, 0.014, 0.003), 0.008, base_m, "lug")
    obj = ctx.solid(base, category, "sling_lug", tier=TIER_TERTIARY,
                    kind="sling_lug", asymmetric=True)

    loop_m = Matrix.Translation(at_point + out * 0.008) @ rot
    loop = core.torus(0.0075, 0.0022, 16, 8, loop_m, "loop")
    ctx.solid(loop, category, "sling_loop", tier=TIER_TERTIARY, kind="sling_loop",
              asymmetric=True)
    return obj


def selector(ctx: BuildContext, at_point: Vector, side: float = CAMERA_FLANK,
             category: str = "Polymer") -> bpy.types.Object:
    """A rotary selector switch -- small, but it is a control, and controls imply
    a user and a manual."""
    out = Vector((side, 0.0, 0.0))
    rot = out.to_track_quat("Z", "Y").to_matrix().to_4x4()
    m = Matrix.Translation(at_point) @ rot
    disc = core.cylinder(0.011, 0.005, 16, m, True, "sel")
    obj = ctx.solid(disc, category, "selector", tier=TIER_TERTIARY,
                    kind="selector", asymmetric=True)
    lever_m = (Matrix.Translation(at_point + out * 0.004)
               @ rot @ Euler((0, 0, math.radians(38))).to_matrix().to_4x4())
    lever = core.prism(core.chamfer_rect(0.020, 0.006, 0.002), 0.004, lever_m, "lev")
    ctx.solid(lever, category, "selector_lever", tier=TIER_TERTIARY,
              kind="selector_lever", asymmetric=True)
    return obj


def data_plate(ctx: BuildContext, at_point: Vector, side: float = CAMERA_FLANK,
               category: str = "Accent") -> bpy.types.Object:
    """A raised stencil/serial plate on the visible flank.

    Reads as a manufacturer's mark and gives the texture stage an obvious place
    to put type, which is one of the strongest authored-object signals there is.
    """
    out = Vector((side, 0.0, 0.0))
    rot = out.to_track_quat("Z", "Y").to_matrix().to_4x4()
    m = Matrix.Translation(at_point) @ rot
    plate = core.prism(core.rounded_rect(0.048, 0.017, 0.003, 3), 0.0016, m, "plate")
    return ctx.solid(plate, category, "data_plate", tier=TIER_TERTIARY,
                     kind="data_plate", asymmetric=True)


def apply_minimum(ctx: BuildContext, body: bpy.types.Object, anchor: Vector,
                  axis: Vector, minimum: int = 3, rng=None) -> int:
    """Guarantee the spec's asymmetric-feature floor is met.

    Family generators place the asymmetric features that make sense for that
    weapon; this tops up from a generic pool if they came up short, so no model
    can leave Stage B bilaterally symmetric.
    """
    rng = rng or ctx.rng
    have = ctx.asymmetric_count()
    if have >= minimum:
        return have

    pool = [
        lambda: charging_handle(ctx, anchor + Vector((0, 0.02, 0.03)), axis),
        lambda: sling_lug(ctx, anchor + Vector((0, -0.05, -0.01))),
        lambda: selector(ctx, anchor + Vector((0, -0.02, -0.02))),
        lambda: data_plate(ctx, anchor + Vector((0, 0.06, 0.0))),
    ]
    rng.shuffle(pool)
    i = 0
    while ctx.asymmetric_count() < minimum and i < len(pool):
        try:
            pool[i]()
        except Exception:  # a top-up must never fail the whole build
            pass
        i += 1
    return ctx.asymmetric_count()
