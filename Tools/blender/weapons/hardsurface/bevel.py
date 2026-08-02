"""The bevel pass.

Counter-measure for failure mode 2, and roughly half the perceived quality of
the whole pipeline.

The project already diagnosed this in docs/JETPACK_REWORK.md:

    Every lofted surface is also fully smooth ... so there are no hard edges and
    therefore no specular highlight lines.

Real manufactured hardware has a 0.5-3 mm chamfer or break on every edge. That
chamfer is what catches a moving specular highlight, and that highlight is what
the eye reads as "solid object made of metal" rather than "shape". A model with
raw 90 degree edges cannot look photoreal under any lighting or texture work.

Edges are classified into width classes rather than given one global bevel,
because a uniform bevel is itself a procedural tell -- real parts have a wide
break on a structural corner and a fine break on a panel edge.

    structural  2.5 mm   silhouette-defining corners, mass boundaries
    panel       1.2 mm   panel edges, covers, brackets
    detail      0.6 mm   fastener recesses, vent lips, small greebles

Implementation note: Blender 4.3+ moved bevel weight onto a generic float
attribute named `bevel_weight_edge`, and the Bevel modifier reads it via
`limit_method='WEIGHT'` with `edge_weight` naming the attribute. Final width is
`width * weight`, so the class widths above are expressed as weights against a
2.5 mm base.
"""

from __future__ import annotations

import math

import bmesh
import bpy

from . import core

BEVEL_ATTR = "bevel_weight_edge"

STRUCTURAL = 2.5e-3
PANEL = 1.2e-3
DETAIL = 0.6e-3
BASE_WIDTH = STRUCTURAL

W_STRUCTURAL = 1.0
W_PANEL = PANEL / STRUCTURAL
W_DETAIL = DETAIL / STRUCTURAL

# Edges flatter than this are not hard edges and must not be beveled.
#
# The threshold is set above the facet angle of a low-poly curved surface, which
# is the trap here: a 14-segment torus has 25.7 degree facets and a 16-segment
# cylinder has 22.5 degree facets. At a 22 degree threshold every one of those
# facet edges is misread as a hard corner and beveled, which exploded the ring
# coils from 1.5k to 22k triangles for no visual gain whatsoever.
#
# 30 degrees keeps genuine chamfers (a 45 degree break) and rejects the facets of
# any curve tessellated at 12 segments or more. Curved primitives in this pipeline
# therefore use >= 16 segments so their facets stay under it.
HARD_ANGLE_MIN = math.radians(30.0)
SHARP_ANGLE = math.radians(35.0)


def _edge_length_scale(bm: bmesh.types.BMesh) -> float:
    """Median edge length, used to scale the class thresholds to part size.

    A 6 mm fastener boss and a 400 mm receiver should not get the same class
    assignment from the same absolute rule.
    """
    lengths = sorted(e.calc_length() for e in bm.edges if e.calc_length() > 1e-9)
    if not lengths:
        return 1.0
    return lengths[len(lengths) // 2]


def classify(obj: bpy.types.Object) -> dict[str, int]:
    """Assign a bevel-weight class to every hard edge on the mesh.

    Classification is by dihedral angle and relative edge length: long edges
    between large faces are structural, short edges bounding small faces are
    detail. Returns a histogram for the manifest.
    """
    me = obj.data
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.edges.ensure_lookup_table()

    median = _edge_length_scale(bm)
    layer = bm.edges.layers.float.get(BEVEL_ATTR) or bm.edges.layers.float.new(BEVEL_ATTR)

    hist = {"structural": 0, "panel": 0, "detail": 0, "soft": 0, "boundary": 0}

    for edge in bm.edges:
        if len(edge.link_faces) != 2:
            # Open boundary. Bevelling these produces spikes; leave them and let
            # the solidify/cap pass upstream be responsible for closing the mesh.
            edge[layer] = 0.0
            hist["boundary"] += 1
            continue
        angle = edge.calc_face_angle(0.0)
        if angle < HARD_ANGLE_MIN:
            edge[layer] = 0.0
            hist["soft"] += 1
            continue

        length = edge.calc_length()
        face_area = sum(f.calc_area() for f in edge.link_faces) * 0.5

        if length > median * 1.6 and face_area > (median ** 2) * 0.8:
            edge[layer] = W_STRUCTURAL
            hist["structural"] += 1
        elif length > median * 0.45:
            edge[layer] = W_PANEL
            hist["panel"] += 1
        else:
            edge[layer] = W_DETAIL
            hist["detail"] += 1

        edge.smooth = angle < SHARP_ANGLE

    bm.to_mesh(me)
    bm.free()
    me.update()
    return hist


def apply_bevel(obj: bpy.types.Object, scale: float = 1.0, segments: int = 2,
                harden: bool = True) -> None:
    """Run the weighted bevel and bake it into geometry.

    `scale` comes from the design take -- a 'machined' take runs tighter breaks
    (0.8) and a 'field-serviceable' take runs heavier ones (1.4), which is a real
    silhouette difference at the edges, not just a surface treatment.
    """
    mod = obj.modifiers.new(name="hs_bevel", type="BEVEL")
    mod.affect = "EDGES"
    mod.limit_method = "WEIGHT"
    if hasattr(mod, "edge_weight"):
        mod.edge_weight = BEVEL_ATTR
    # OFFSET, in metres. PERCENT was tried and is worse here: at 6% scaled by the
    # detail class weight (0.24) a short edge asks for ~1.4% of its own length,
    # which rounds to nothing and leaves the corner RAW -- the exact failure
    # right_angle_ratio exists to catch.
    #
    # The real constraint is physical, not a modifier setting: a 3.5 mm chamfer
    # does not fit on an 11 mm armour plate, in this pipeline or in a machine
    # shop. Design takes therefore have to request a break their own geometry can
    # absorb, which is why take B runs 1.15x rather than 1.4x.
    mod.offset_type = "OFFSET"
    mod.width = BASE_WIDTH * scale
    mod.segments = max(1, segments)
    mod.profile = 0.5
    mod.use_clamp_overlap = True
    mod.loop_slide = True
    mod.miter_outer = "MITER_ARC"
    mod.harden_normals = bool(harden)
    mod.mark_sharp = False

    # harden_normals requires smooth shading on the object or Blender warns and
    # silently drops it, so shade first.
    core.shade_hard(obj, math.degrees(SHARP_ANGLE))
    core.apply_modifiers(obj)


def pass_over(obj: bpy.types.Object, scale: float = 1.0, segments: int = 2
              ) -> dict[str, int]:
    """Classify + bevel + shade. The one call a family generator makes."""
    hist = classify(obj)
    apply_bevel(obj, scale=scale, segments=segments)
    core.shade_hard(obj, math.degrees(SHARP_ANGLE))
    return hist


def audit(obj: bpy.types.Object) -> dict[str, float]:
    """Post-bevel forensics. AR-2 consumes this.

    `unbeveled_hard_edges` is the hard gate: any edge still sitting at a near
    perfect dihedral with no chamfer means the bevel pass did not fire on it,
    and the model is a build failure rather than a review failure.
    """
    me = obj.data
    bm = bmesh.new()
    bm.from_mesh(me)

    hard = 0
    right_angle = 0
    unbeveled = 0
    angles: list[float] = []

    for edge in bm.edges:
        if len(edge.link_faces) != 2:
            continue
        angle = edge.calc_face_angle(0.0)
        if angle < HARD_ANGLE_MIN:
            continue
        hard += 1
        angles.append(angle)
        # A right angle that survived the bevel is an unbeveled corner. After a
        # 2-segment bevel a former 90 deg corner becomes two ~30 deg creases, so
        # anything still within half a degree of 90 was never touched.
        if abs(angle - math.pi * 0.5) < math.radians(0.5):
            right_angle += 1
            unbeveled += 1

    bm.free()
    return {
        "hard_edges": hard,
        "right_angle_edges": right_angle,
        "right_angle_ratio": (right_angle / hard) if hard else 0.0,
        "unbeveled_hard_edges": unbeveled,
        "mean_hard_angle_deg": (math.degrees(sum(angles) / len(angles))
                                if angles else 0.0),
    }
