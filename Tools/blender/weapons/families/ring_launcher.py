"""Ring launcher family -- the spinfusor.

DESIGN, AND WHY IT CHANGED
--------------------------
This started from the Tribes 1/2 reading in the arsenal artifact -- boxy
receiver, stubby shroud, accelerator hoop bolted on the muzzle, disc chambered
inside the hoop. Checked against the actual Tribes: Ascend line-up, most of that
turned out to be wrong for the look this project wants:

  NO MUZZLE HOOP        Not one of the Ascend light/medium/heavy spinfusors has
                        a ring. It is a Tribes 1/2 signature Hi-Rez dropped. The
                        whole front-end assembly built around it -- fairing,
                        bore, crown collar, struts -- went with it.
  DISC ON TOP, MID-BODY A lit plate lying flat and proud of the deck, roughly a
                        third back from the muzzle. Corroborated by the project's
                        own data: DiscPivot sits at Unity (0, 0.165, 0.065) and
                        ViewmodelController spins it about local Y, i.e. the
                        vertical axis, so the disc lies flat. It is the thing the
                        eye lands on and the thing the player sees from behind.
  LAUNCH RAILS          What replaces the hoop, and what the reference actually
                        shows: a tapering vane pair running from the disc cradle
                        out to the muzzle. They explain where the round goes.
                        They converge with the barrel taper -- run straight over
                        a tapering body they read as a carry handle instead.
  LAYERED PLATES        Ascend bodies are stacks of offset plates with visible
                        undercuts, not single extruded volumes. Overlapping flank
                        plates on different runs per side plus a swept dorsal
                        spine are the counter to a slab-sided read.

Kept from the earlier reading: the manufactured receiver with panel seams and an
inspection window, the visible disc carrier, the stubby forward shroud with
cooling slots, and the origin at the grip per the project's weapon contract.

THE TWO TAKES
-------------
They must differ in silhouette, not only surface, or AR-1 rejects the pair.

  A "Machined"  flush plates, hex sockets, tight 0.8x bevels, tighter chamfers.
  B "Braced"    proud strap-over plates, slotted bolts, heavy 1.4x bevels.
"""

from __future__ import annotations

import math

import bpy
from mathutils import Euler, Matrix, Vector

from hardsurface import asymmetry, core, junction, ops, proportion
from hardsurface.core import TIER_PRIMARY, TIER_SECONDARY, TIER_TERTIARY, BuildContext

FAMILY = "ring_launcher"


# ---------------------------------------------------------------------------
# primary masses
# ---------------------------------------------------------------------------

def _receiver(ctx: BuildContext, spec: dict, take: dict) -> bpy.types.Object:
    """The lower body -- one continuous run from butt to muzzle.

    BUILT around the launch channel, not cut out of a solid. Subtracting a slot
    from a closed body hollowed out the whole forward section and left the rails
    hanging as detached scaffolding; constructing the lower body, the rear deck
    and the channel walls as separate masses gives the same opening with none of
    that damage, and every surface is deliberate.

    Its top face IS the channel floor. The disc rides on it.
    """
    b = spec["body"]
    bias = take.get("chamfer_bias", 1.0)
    n = 32
    sections = []
    for t, w, h, roof, tumble in b["stations"]:
        y = b["back"] + (b["front"] - b["back"]) * t
        prof = core.wedge_profile(w, h, roof=roof, tumble=tumble * bias, floor=0.82)
        sections.append((core.along_y((0.0, y, b["z"] - b.get("drop", 0.0) * t)),
                         core.resample(prof, n)))
    me = core.loft(sections, cap=True, name="lowerbody")
    obj = ctx.solid(me, "Secondary", "lower_body", tier=TIER_PRIMARY,
                    kind="lower_body")

    # stepped prow capping the muzzle
    pz = b["z"] - b.get("drop", 0.0)
    last_w, last_h = b["stations"][-1][1], b["stations"][-1][2]
    for k, (ext, ws, hs) in enumerate(((0.022, 0.80, 0.82), (0.030, 0.54, 0.60))):
        prof = core.wedge_profile(last_w * ws, last_h * hs, roof=0.20, tumble=0.26,
                                  floor=0.74)
        m = core.along_y((0.0, b["front"] + 0.011 + ext * k, pz))
        ctx.solid(core.prism(core.resample(prof, 24), ext, m, "prow"),
                  "Metal" if k else "Paint", "prow", tier=TIER_SECONDARY,
                  kind="prow")
    return obj


def _shroud(ctx: BuildContext, spec: dict, take: dict) -> bpy.types.Object:
    """The upper rear deck plus the channel walls.

    Two masses, both sitting ON the lower body rather than being carved from it:

      deck   covers the breech and everything behind the disc bay. It stops
             short of the disc so the bay is open to the sky and to both flanks.
      walls  run from the bay forward to the muzzle, forming the trough the disc
             flies down. Their inner faces are the guide surfaces.

    The gap between the deck's front edge and the walls is the bay, and it is
    open on three sides -- which is what finally makes the round readable from
    the shallow rear angle the player actually occupies.
    """
    dk = spec["deck"]
    wl = spec["walls"]
    flank = asymmetry.CAMERA_FLANK

    n = 26
    sections = []
    for t, ws, hs in ((0.0, 0.74, 0.62), (0.26, 1.00, 1.00),
                      (0.74, 0.96, 0.92), (1.0, 0.70, 0.58)):
        y = dk["back"] + (dk["front"] - dk["back"]) * t
        prof = core.wedge_profile(dk["w"] * ws, dk["h"] * hs, roof=0.44,
                                  tumble=0.20, floor=0.84)
        sections.append((core.along_y((0.0, y, dk["z"])), core.resample(prof, n)))
    deck = core.loft(sections, cap=True, name="upperdeck")
    obj = ctx.solid(deck, "Paint", "upper_deck", tier=TIER_PRIMARY,
                    kind="upper_deck")
    ops.vent_array(ctx, obj,
                   Vector((flank * dk["w"] * 0.46, dk["back"] + 0.040, dk["z"])),
                   Vector((0, 1, 0)), (dk["front"] - dk["back"]) * 0.46, 5,
                   slot=(0.005, 0.022), depth=0.018,
                   normal=Vector((flank, 0, 0)), rng=ctx.rng)

    # channel walls: bay mouth -> muzzle, tapering and converging
    for side in (1.0, -1.0):
        n = 20
        sections = []
        for t, gs, hs, ts in ((0.0, 1.00, 1.00, 1.00), (0.34, 0.96, 0.90, 0.94),
                              (0.72, 0.86, 0.70, 0.84), (1.0, 0.74, 0.48, 0.72)):
            y = wl["back"] + (wl["front"] - wl["back"]) * t
            prof = core.chamfer_rect(wl["thickness"] * ts, wl["height"] * hs,
                                     wl["thickness"] * ts * 0.34)
            # The wall base tracks the lower body's top face, which DROPS toward
            # the muzzle. Running the walls level left their base floating up to
            # 16 mm clear of the body -- they read as scaffolding rather than as
            # walls standing on a barrel.
            zb = wl["z"] + (wl.get("z_front", wl["z"]) - wl["z"]) * t
            sections.append((core.at((side * wl["gauge"] * gs, y,
                                      zb + wl["height"] * 0.5 * hs),
                                     (math.radians(-90.0), 0.0,
                                      math.radians(side * 3.0))),
                             core.resample(prof, n)))
        me = core.loft(sections, cap=True, name="channelwall")
        ctx.solid(me, "Paint", "channel_wall", tier=TIER_PRIMARY,
                  kind="channel_wall")

        # accelerator segments down the outer face
        for t in proportion.pick(ctx.rng, wl.get("segments", 7), 0.10, 0.92):
            y = wl["back"] + (wl["front"] - wl["back"]) * t
            g = wl["gauge"] * (1.0 - 0.26 * t)
            zb = wl["z"] + (wl.get("z_front", wl["z"]) - wl["z"]) * t
            m = Matrix.Translation(Vector((side * g, y,
                                           zb + wl["height"] * 0.42)))
            ctx.solid(core.prism(core.chamfer_rect(wl["thickness"] * 1.9,
                                                   wl["height"] * 0.34,
                                                   wl["thickness"] * 0.3),
                                 (wl["front"] - wl["back"]) * 0.038, m, "wallseg"),
                      "Accent", "wall_segment", tier=TIER_TERTIARY,
                      kind="wall_segment")

    junction.collar(ctx, Vector((0.0, dk["front"] - 0.012, dk["z"])),
                    Vector((0, 1, 0)), dk["w"] * 0.42, thickness=0.009,
                    width=0.018, category="Metal", flange=True)
    return obj


def _disc_and_carrier(ctx: BuildContext, spec: dict, take: dict) -> Vector:
    """The chambered disc plus the carrier that lifts it.

    Returns the pivot position. The disc is split into its own material
    categories (DiscPaint/DiscMetal/DiscGlow) because Unity spins it on a
    separate node -- see the DiscPivot contract.
    """
    r = spec["receiver"]
    d = spec["disc"]

    # THE DISC IS A FRISBEE LYING FLAT IN THE MIDDLE OF THE WEAPON.
    #
    # It is not a plate standing in the muzzle hoop. The project's own data is
    # unambiguous: MeshForge.SpinfusorDiscPos is (0, 0.163, 0.055) and the
    # prefab's DiscPivot sits at Unity (0, 0.165, 0.065) -- z = 0.065, back near
    # the grip -- while MuzzleVisual is way forward at z = 0.77. And
    # ViewmodelController spins DiscPivot about local Y, which in Unity is the
    # vertical axis, so the disc's face normal is vertical and it lies flat.
    #
    # Converting that pivot into Blender space (bx = -ux, by = uz, bz = uy) puts
    # it at roughly (0, 0.065, 0.165): seated in the top of the receiver, well
    # behind the ring, edges proud of the body so you can see the round you are
    # about to throw. That visible round is the whole identity of the weapon.
    pivot = Vector((0.0, d["y"], d["z"]))
    disc_r = d.get("radius", 0.084)
    thick = spec.get("disc_thickness", 0.021)

    # face normal = Blender +Z, i.e. the disc lies in the XY plane
    m = Matrix.Translation(pivot)

    # rim: thicker at the hub, tapering to the edge -- a lens, not a coin
    sections = []
    for t, r_, z_ in ((0.0, disc_r * 0.16, -thick * 0.22),
                      (0.35, disc_r * 0.62, -thick * 0.5),
                      (1.0, disc_r, -thick * 0.12)):
        prof = core.circle_profile(r_, 40)
        sections.append((m @ Matrix.Translation(Vector((0, 0, z_))), prof))
    for t, r_, z_ in ((1.0, disc_r, thick * 0.12), (0.35, disc_r * 0.62, thick * 0.5),
                      (0.0, disc_r * 0.16, thick * 0.22)):
        prof = core.circle_profile(r_, 40)
        sections.append((m @ Matrix.Translation(Vector((0, 0, z_))), prof))
    disc = core.loft(sections, cap=True, name="disc")
    ctx.solid(disc, "DiscPaint", "disc", tier=TIER_SECONDARY, kind="disc")

    hub = core.cylinder(disc_r * 0.22, thick * 1.25, 24, m, True, "hub")
    ctx.solid(hub, "DiscMetal", "disc_hub", tier=TIER_TERTIARY, kind="disc_hub")

    glow = core.torus(disc_r * 0.74, thick * 0.16, 40, 8, m, "discglow")
    ctx.solid(glow, "DiscGlow", "disc_glow", tier=TIER_TERTIARY, kind="disc_glow")

    # Radial vanes across the face. Without them the disc reads as a smooth
    # flying saucer from the one angle that matters -- the player's -- because a
    # lofted lens has no surface break for a highlight to catch. Uneven spacing
    # so the round does not look machine-divided.
    for t in proportion.pick(ctx.rng, 7, 0.0, 1.0):
        a = 2.0 * math.pi * t
        vm = (Matrix.Translation(pivot + Vector((math.cos(a) * disc_r * 0.56,
                                                 math.sin(a) * disc_r * 0.56,
                                                 thick * 0.30)))
              @ Euler((0.0, 0.0, a)).to_matrix().to_4x4())
        vane = core.prism(core.chamfer_rect(disc_r * 0.52, disc_r * 0.11,
                                            disc_r * 0.03),
                          thick * 0.40, vm, "discvane")
        ctx.solid(vane, "DiscMetal", "disc_vane", tier=TIER_TERTIARY,
                  kind="disc_vane")

    return pivot


def _overlapping(ctx: BuildContext, centre: Vector, radius: float
                 ) -> list[bpy.types.Object]:
    """Shipping parts whose bounds sit within `radius` of `centre` in plan.

    Used to aim an opening at every part that actually obstructs it. Disc
    categories are excluded -- the round must not be cut by its own port.
    """
    out = []
    for cat, objs in ctx.parts.items():
        if cat.startswith("Disc"):
            continue
        for obj in objs:
            if obj.name not in bpy.data.objects or not obj.data.polygons:
                continue
            lo, hi = core.bbox(obj)
            if (lo.x - radius <= centre.x <= hi.x + radius
                    and lo.y - radius <= centre.y <= hi.y + radius):
                out.append(obj)
    return out


def _disc_housing(ctx: BuildContext, spec: dict, take: dict,
                  receiver: bpy.types.Object, shroud: bpy.types.Object) -> None:
    """Bay furniture: cradle rollers, breech face, retaining arms.

    No large boolean here any more. The bay is a GAP between constructed masses,
    so the only cutting left is a shallow seat in the lower body's top face for
    the disc to sit in.
    """
    d = spec["disc"]
    b = spec["body"]
    pivot = Vector((0.0, d["y"], d["z"]))
    disc_r = d.get("radius", 0.092)
    thick = spec.get("disc_thickness", 0.024)

    seat = core.cylinder(disc_r * 0.94, thick * 1.1, 40,
                         Matrix.Translation(pivot + Vector((0.0, 0.0, -thick * 0.62))),
                         True, "seat")
    core.boolean(receiver, ctx.cutter(seat, "seat"), "DIFFERENCE")
    ctx.record(TIER_SECONDARY, "disc_seat")

    # drive rollers gripping the rim, offset so the pair is not mirrored
    for side, off in ((1.0, -0.34), (-1.0, 0.22)):
        p = pivot + Vector((side * disc_r * 0.99, disc_r * off, 0.0))
        rot = Vector((0, 0, 1)).to_track_quat("Z", "Y").to_matrix().to_4x4()
        ctx.solid(core.cylinder(thick * 0.80, thick * 1.5, 20,
                                Matrix.Translation(p) @ rot, True, "roller"),
                  "Metal", "drive_roller", tier=TIER_SECONDARY,
                  kind="drive_roller", asymmetric=True)

    # breech face closing the back of the bay
    bm = core.along_y((0.0, pivot.y - disc_r - 0.016, d["z"]))
    ctx.solid(core.prism(core.chamfer_rect(disc_r * 1.9, thick * 2.6, thick * 0.4),
                         0.014, bm, "breech"),
              "Metal", "breech_face", tier=TIER_SECONDARY, kind="breech_face")

    # retaining arm arcing over the back of the rim
    arm = core.torus(disc_r * 1.06, thick * 0.34, 32, 8,
                     Matrix.Translation(pivot + Vector((0.0, 0.0, thick * 0.55))),
                     "retarm")
    arm_obj = ctx.solid(arm, "Metal", "retainer", tier=TIER_SECONDARY,
                        kind="disc_retainer")
    core.boolean(arm_obj,
                 ctx.cutter(core.box((disc_r * 3.0, disc_r * 1.7, thick * 3.0),
                                     Matrix.Translation(pivot + Vector((0.0, disc_r * 1.1, 0.0))),
                                     "armopen"), "armopen"),
                 "DIFFERENCE")


def _launch_rails(ctx: BuildContext, spec: dict, take: dict) -> None:
    """The guide rails the disc rides forward along when fired.

    This is what the reference actually shows in place of a hoop: a pair of
    raised vanes running from the disc cradle out to the muzzle, with the disc
    sitting between them at the back of the run. It does the job the ring used
    to do -- it tells you which way the round leaves and makes the weapon read
    as a launcher -- but it does it the way the Ascend-era guns do.

    The rails rise slightly toward the muzzle so the disc leaves on a shallow
    climb, and they are cross-tied at uneven intervals so the pair reads as a
    structure rather than two extrusions.
    """
    rails = spec["rails"]
    d = spec["disc"]
    back, front = rails["back"], rails["front"]
    z0 = rails["z"]
    rise = rails.get("rise", 0.0)
    gauge = rails.get("gauge", d.get("radius", 0.084) * 0.86)
    height = rails.get("height", 0.030)
    thick = rails.get("thickness", 0.013)

    # The rails HUG the barrel. Run straight over a tapering body they stand off
    # further and further toward the muzzle and read as a carry handle bolted
    # across the top; converging with the taper, they read as vanes that belong
    # to the barrel.
    gauge_f = rails.get("gauge_front", gauge * 0.58)
    z_f = rails.get("z_front", z0)

    def _at(t: float) -> tuple[float, float]:
        return (gauge + (gauge_f - gauge) * t,
                z0 + (z_f - z0) * t + rise * (t ** 1.4))

    for side in (1.0, -1.0):
        n = 18
        sections = []
        for t, hs, ws in ((0.0, 1.00, 1.00), (0.42, 0.92, 0.94),
                          (0.78, 0.70, 0.84), (1.0, 0.44, 0.74)):
            g, z = _at(t)
            y = back + (front - back) * t
            prof = core.chamfer_rect(thick * ws, height * hs,
                                     min(thick * ws, height * hs) * 0.30)
            sections.append((core.at((side * g, y, z),
                                     (math.radians(-90.0), 0.0, 0.0)),
                             core.resample(prof, n)))
        me = core.loft(sections, cap=True, name="rail")
        ctx.solid(me, "Metal", "launch_rail", tier=TIER_PRIMARY, kind="launch_rail")

        # accelerator segments down the outer face, unevenly spaced
        for t in proportion.pick(ctx.rng, rails.get("segments", 6), 0.08, 0.92):
            g, z = _at(t)
            y = back + (front - back) * t
            m = Matrix.Translation(Vector((side * g, y, z)))
            seg = core.prism(core.chamfer_rect(thick * 1.7, height * 0.40,
                                               thick * 0.26),
                             (front - back) * 0.040, m, "railseg")
            ctx.solid(seg, "Accent", "rail_segment", tier=TIER_TERTIARY,
                      kind="rail_segment")

    # A single low tie near the muzzle. More than that and the pair reads as a
    # ladder rather than as two vanes.
    for t in proportion.pick(ctx.rng, max(rails.get("ties", 1), 1), 0.66, 0.92):
        g, z = _at(t)
        y = back + (front - back) * t
        junction.bracket(ctx, Vector((-g, y, z - height * 0.30)),
                         Vector((g, y, z - height * 0.30)),
                         width=0.010, thickness=0.005, category="Metal",
                         gusset=False)

    # muzzle block: where the rails terminate and the round departs
    g_end, z_end = _at(1.0)
    tip = Vector((0.0, front + 0.006, z_end))
    blk = core.prism(core.chamfer_rect(g_end * 2.3, 0.028, 0.006), 0.024,
                     core.along_y(tip), "muzzleblk")
    ctx.solid(blk, "Metal", "muzzle_block", tier=TIER_SECONDARY,
              kind="muzzle_block")
    ctx.record(TIER_SECONDARY, "launch_rail_pair", count=2)


def _layered_plates(ctx: BuildContext, spec: dict, take: dict) -> None:
    """White armour plates laid over the dark chassis, with diagonal ends.

    This is the reference's dominant read and the real fix for "a bit boxy": the
    Ascend bodies are a dark structural frame with painted plates over it, each
    plate swept and cut off on a diagonal, sitting slightly proud of its
    neighbour so there are visible undercuts and a two-tone break everywhere.

    Plates are lofted with their end sections sheared along Y, which is what
    produces the angled cut-off rather than a square end.
    """
    p = spec.get("plates")
    if not p:
        return
    r = spec["receiver"]
    rz = r.get("z", 0.0)
    flank = asymmetry.CAMERA_FLANK
    proud = p["thickness"] * take.get("plate_proud", 1.0)

    # (side, y0, y1, z-fraction, shear at each end, category)
    runs = (
        (flank, p["back_a"], p["front_a"], 0.16, (0.055, -0.045), "Paint"),
        (flank, p["back_b"], p["front_b"], -0.30, (-0.040, 0.060), "Paint"),
        (-flank, p["back_a"] + 0.05, p["front_a"] - 0.07, 0.22, (-0.050, 0.040), "Paint"),
        (-flank, p["back_b"] - 0.03, p["front_b"] - 0.02, -0.24, (0.045, -0.055), "Paint"),
    )
    for i, (side, y0, y1, zoff, shear, cat) in enumerate(runs):
        n = 18
        yaw = math.radians(4.0 + i * 2.0) * side
        sections = []
        for t, hs, so in ((0.0, 0.82, 0.35), (0.5, 1.00, 1.00), (1.0, 0.76, 0.60)):
            # shear the ends along Y so the plate is cut off on a diagonal
            y = y0 + (y1 - y0) * t + (shear[0] * (1.0 - t) + shear[1] * t) * (1.0 - abs(2 * t - 1))
            y += shear[0] if t == 0.0 else (shear[1] if t == 1.0 else 0.0)
            prof = core.chamfer_rect(proud, p["height"] * hs, proud * 0.40)
            standoff = r["w1"] * 0.5 + proud * (0.10 + 0.40 * so)
            sections.append((core.at((side * standoff, y,
                                      rz + r["h1"] * zoff + p["height"] * 0.05 * t),
                                     (math.radians(-90.0), 0.0, yaw)),
                             core.resample(prof, n)))
        me = core.loft(sections, cap=True, name="plate")
        ctx.solid(me, cat, "armour_plate", tier=TIER_SECONDARY, kind="armour_plate",
                  asymmetric=True)

    # roof plates -- two, offset, so the deck is not one flat lid
    for k, (y0, y1, xs) in enumerate(((p["spine_back"], p["spine_front"] * 0.55, 0.62),
                                      (p["spine_back"] + 0.14, p["spine_front"], 0.44))):
        n = 20
        sections = []
        for t, ws in ((0.0, 0.80), (0.5, 1.00), (1.0, 0.70)):
            y = y0 + (y1 - y0) * t
            prof = core.chamfer_rect(r["w1"] * xs * ws, p["spine_height"],
                                     p["spine_height"] * 0.34)
            sections.append((core.at((flank * r["w1"] * 0.06 * (1 if k else -1), y,
                                      rz + r["h1"] * 0.42 + p["spine_height"] * 0.4 * k),
                                     (math.radians(-90.0),
                                      math.radians(5.0 * (t - 0.4)), 0.0)),
                             core.resample(prof, n)))
        me = core.loft(sections, cap=True, name="roofplate")
        ctx.solid(me, "Paint" if k == 0 else "Secondary", "roof_plate",
                  tier=TIER_SECONDARY, kind="roof_plate", asymmetric=True)


def _cable_loom(ctx: BuildContext, spec: dict, take: dict) -> None:
    """Exposed cable loom over the rear deck.

    The light spinfusor in the reference has a bundle of hoses looping over the
    top-rear in plain sight, and it is one of the most recognisable things about
    the silhouette. Three cables of different gauge on different arcs, so the
    bundle reads as a loom rather than as one duplicated tube.
    """
    c = spec.get("cables")
    if not c:
        return
    flank = asymmetry.CAMERA_FLANK
    runs = ((0.0066, 0.052, -0.30), (0.0050, 0.038, 0.10), (0.0042, 0.028, 0.46))
    for i, (rad, sag, lat) in enumerate(runs):
        a = Vector((flank * c["x"] * (0.6 + 0.5 * lat), c["back"], c["z"]))
        b = Vector((flank * c["x"] * (0.2 + 0.4 * lat), c["front"] - i * 0.03,
                    c["z"] + 0.012))
        ops.cable_run(ctx, a, b, radius=rad, sag=sag, segments=16,
                      clips=2 if i == 0 else 1, rng=ctx.rng)


def _rear_mass(ctx: BuildContext, spec: dict, take: dict) -> None:
    """The rear housing, the butt block and the side display.

    This is the part of the weapon the player looks at for the entire match, and
    it was the weakest thing in the model: from the 1P camera the back end simply
    vanished to a wedge. The in-game reference has real structure there -- a
    raised housing sitting ABOVE the rear deck, a broad squared butt behind the
    grip, and an angled readout panel on the near flank.
    """
    m = spec.get("rear")
    if not m:
        return
    r = spec["receiver"]
    rz = r.get("z", 0.0)
    flank = asymmetry.CAMERA_FLANK

    # raised dorsal housing above the rear deck
    n = 24
    sections = []
    for t, ws, hs in ((0.0, 0.72, 0.60), (0.30, 1.00, 1.00),
                      (0.78, 0.92, 0.86), (1.0, 0.58, 0.48)):
        y = m["back"] + (m["front"] - m["back"]) * t
        prof = core.wedge_profile(m["w"] * ws, m["h"] * hs, roof=0.40,
                                  tumble=0.20, floor=0.82)
        sections.append((core.along_y((0.0, y, rz + r["h1"] * 0.46 + m["h"] * 0.42)),
                         core.resample(prof, n)))
    me = core.loft(sections, cap=True, name="rearhousing")
    house = ctx.solid(me, "Paint", "rear_housing", tier=TIER_PRIMARY,
                      kind="rear_housing")
    ops.vent_array(ctx, house,
                   Vector((flank * m["w"] * 0.48, m["back"] + 0.030,
                           rz + r["h1"] * 0.46 + m["h"] * 0.46)),
                   Vector((0, 1, 0)), (m["front"] - m["back"]) * 0.52, 5,
                   slot=(0.005, 0.020), depth=0.016,
                   normal=Vector((flank, 0, 0)), rng=ctx.rng)

    # squared butt block behind the grip
    n = 22
    sections = []
    for t, ws, hs in ((0.0, 0.92, 0.94), (0.55, 1.00, 1.00), (1.0, 0.86, 0.90)):
        y = m["butt_back"] + (m["butt_front"] - m["butt_back"]) * t
        prof = core.wedge_profile(m["butt_w"] * ws, m["butt_h"] * hs, roof=0.52,
                                  tumble=0.12, floor=0.86)
        sections.append((core.along_y((0.0, y, rz - r["h1"] * 0.06)),
                         core.resample(prof, n)))
    me = core.loft(sections, cap=True, name="butt")
    butt = ctx.solid(me, "Secondary", "butt_block", tier=TIER_PRIMARY,
                     kind="butt_block")
    ops.recess_panel(ctx, butt,
                     Vector((flank * m["butt_w"] * 0.5,
                             (m["butt_back"] + m["butt_front"]) * 0.5,
                             rz - r["h1"] * 0.06)),
                     (0.052, 0.058), 0.004, Vector((flank, 0, 0)))

    # angled ammo readout on the near flank -- unmistakable in the reference
    panel_m = core.at((flank * (r["w1"] * 0.5 + 0.012), m["panel_y"],
                       rz + r["h1"] * 0.10),
                      (math.radians(-90.0), 0.0, math.radians(flank * 16.0)))
    body = core.prism(core.chamfer_rect(0.012, 0.062, 0.004), 0.078, panel_m,
                      "panelbody")
    ctx.solid(body, "Secondary", "display_body", tier=TIER_SECONDARY,
              kind="display_body", asymmetric=True)
    screen_m = core.at((flank * (r["w1"] * 0.5 + 0.019), m["panel_y"],
                        rz + r["h1"] * 0.10),
                       (math.radians(-90.0), 0.0, math.radians(flank * 16.0)))
    screen = core.prism(core.chamfer_rect(0.003, 0.048, 0.002), 0.062, screen_m,
                        "panelscreen")
    ctx.solid(screen, "Glow", "display_screen", tier=TIER_SECONDARY,
              kind="display_screen", asymmetric=True)


def _rear_ridges(ctx: BuildContext, spec: dict, take: dict) -> None:
    """Ribs, steps and strakes across the rear.

    The back was a pair of clean lofted lumps, which is the one place the eye
    rests longest. Real hardware has stiffening ribs where a shell spans, step
    changes where two pressings meet, and a strake or two breaking up the long
    surfaces. All non-uniformly spaced, all cheap.
    """
    m = spec.get("rear")
    dk = spec.get("deck")
    if not m or not dk:
        return
    flank = asymmetry.CAMERA_FLANK

    # transverse stiffening ribs over the rear deck
    for t in proportion.pick(ctx.rng, 6, 0.10, 0.86):
        y = dk["back"] + (dk["front"] - dk["back"]) * t
        w = dk["w"] * (0.94 - 0.18 * t)
        rm = core.along_y((0.0, y, dk["z"] + dk["h"] * 0.30))
        ctx.solid(core.prism(core.chamfer_rect(w, 0.010, 0.003), 0.009, rm, "rib"),
                  "Metal", "deck_rib", tier=TIER_TERTIARY, kind="deck_rib")

    # longitudinal strakes down each flank, different runs per side
    for side, y0, y1, zf in ((flank, 0.10, 0.82, 0.02), (-flank, 0.24, 0.68, -0.16)):
        a = Vector((side * dk["w"] * 0.46,
                    dk["back"] + (dk["front"] - dk["back"]) * y0,
                    dk["z"] + dk["h"] * zf))
        b = Vector((side * dk["w"] * 0.42,
                    dk["back"] + (dk["front"] - dk["back"]) * y1,
                    dk["z"] + dk["h"] * (zf + 0.06)))
        junction.bracket(ctx, a, b, width=0.013, thickness=0.005,
                         category="Paint", gusset=False)

    # stepped plates down the butt block, each proud of the last
    for k, (t0, t1, ws) in enumerate(((0.06, 0.52, 0.92), (0.44, 0.94, 0.74))):
        y = m["butt_back"] + (m["butt_front"] - m["butt_back"]) * (t0 + t1) * 0.5
        pm = core.along_y((0.0, y, m["butt_h"] * (-0.06 + 0.16 * k)))
        ctx.solid(core.prism(core.chamfer_rect(m["butt_w"] * ws,
                                               m["butt_h"] * (0.42 - 0.10 * k),
                                               0.005),
                             (m["butt_front"] - m["butt_back"]) * (t1 - t0),
                             pm, "buttstep"),
                  "Paint" if k == 0 else "Secondary", "butt_step",
                  tier=TIER_SECONDARY, kind="butt_step")

    # capped end plate with a bolt ring
    em = core.along_y((0.0, m["butt_back"] - 0.008, 0.0))
    ctx.solid(core.prism(core.chamfer_rect(m["butt_w"] * 0.86,
                                           m["butt_h"] * 0.86, 0.010),
                         0.014, em, "endcap"),
              "Metal", "end_cap", tier=TIER_SECONDARY, kind="end_cap")


def _grip_and_pad(ctx: BuildContext, spec: dict, take: dict) -> None:
    """Grip at the origin, plus the recoil pad behind it.

    The project contract puts the weapon origin in the palm, so the grip is
    modelled around (0,0,0) and everything else is positioned relative to it.
    """
    g = spec["grip"]
    lean = math.radians(g.get("lean_deg", 14.0))
    # `top_z` is where the grip meets the underside of the receiver. The receiver
    # sits above the grip rather than concentric with it -- when both were centred
    # on z=0 the top two thirds of the grip lived inside the receiver and only a
    # stub showed, which read as a missing grip rather than a short one.
    top_z = g.get("top_z", 0.0)
    n = 20
    sections = []
    for t, w, d in ((0.0, g["w0"], g["d0"]), (0.5, g["w1"], g["d1"]),
                    (1.0, g["w2"], g["d2"])):
        drop = top_z - g["length"] * t
        prof = core.rounded_rect(w, d, min(w, d) * 0.36, corner_seg=5)
        # Lean the butt of the grip BACKWARD (-Y, toward the shooter). A pistol
        # grip that leans forward is a foregrip, and it makes the whole weapon
        # read as though it is being held the wrong way round.
        m = (Matrix.Translation(Vector((0.0, -math.sin(lean) * (top_z - drop), drop)))
             @ Euler((0.0, 0.0, 0.0)).to_matrix().to_4x4())
        sections.append((m, core.resample(prof, n)))
    me = core.loft(sections, cap=True, name="grip")
    grip = ctx.solid(me, "Polymer", "grip", tier=TIER_PRIMARY, kind="grip")

    # finger grooves: real geometry, so they catch AO and a specular break
    cuts = []
    for t in proportion.golden(3, 0.22, 0.82):
        z = top_z - g["length"] * t
        y = -math.sin(lean) * (top_z - z) + g["d1"] * 0.5
        cm = core.along_y((0.0, y, z))
        cuts.append(core.torus(g["w1"] * 0.62, 0.0075, 20, 8, cm, "groove"))
    merged = ops._join_meshes(cuts, "groove_cut")
    if merged is not None:
        core.boolean(grip, ctx.cutter(merged, "grooves"), "DIFFERENCE")
        ctx.record(TIER_TERTIARY, "finger_groove", count=3)

    # trigger + guard
    tg = spec["trigger"]
    guard = core.torus(tg["r"], 0.0062, 24, 8,
                       core.along_x((0.0, tg["y"], tg["z"])), "guard")
    gobj = ctx.solid(guard, "Metal", "trigger_guard", tier=TIER_SECONDARY,
                     kind="trigger_guard")
    clip = core.box((0.06, tg["r"] * 2.6, tg["r"] * 1.5),
                    Matrix.Translation(Vector((0.0, tg["y"], tg["z"] + tg["r"] * 0.95))),
                    "guardclip")
    core.boolean(gobj, ctx.cutter(clip, "guardclip"), "DIFFERENCE")

    trig = core.prism(core.rounded_rect(0.011, 0.030, 0.004, 3), 0.009,
                      core.along_x((0.0, tg["y"], tg["z"] - 0.004)), "trigger")
    ctx.solid(trig, "Metal", "trigger", tier=TIER_TERTIARY, kind="trigger")

    # recoil pad
    p = spec["pad"]
    n = 18
    sections = []
    for t, w, h in ((0.0, p["w0"], p["h0"]), (1.0, p["w1"], p["h1"])):
        y = p["back"] + (p["front"] - p["back"]) * t
        prof = core.rounded_rect(w, h, min(w, h) * 0.34, corner_seg=5)
        sections.append((core.along_y((0.0, y, p.get("z", 0.0))),
                         core.resample(prof, n)))
    pad = core.loft(sections, cap=True, name="pad")
    ctx.solid(pad, "Polymer", "recoil_pad", tier=TIER_SECONDARY, kind="recoil_pad")


# ---------------------------------------------------------------------------
# detailing
# ---------------------------------------------------------------------------

def _detail(ctx: BuildContext, spec: dict, take: dict,
            receiver: bpy.types.Object, shroud: bpy.types.Object) -> None:
    rng = ctx.rng
    r = spec["receiver"]
    s = spec["shroud"]
    # Bore-axis heights. Every z below is expressed relative to these, not to the
    # world origin -- the origin is the palm, which is well below the body.
    rz = r.get("z", 0.0)
    sz = s.get("z", 0.0)
    flank = asymmetry.CAMERA_FLANK
    gap = take.get("panel_gap", 0.0018)
    fastener = take.get("fastener", "hex_socket")

    # longitudinal panel split down both flanks, at different heights so the two
    # sides are not mirror images
    for side, zoff in ((1.0, 0.18), (-1.0, -0.10)):
        x = side * r["w1"] * 0.5
        z = rz + r["h1"] * zoff
        ops.panel_cut(ctx, receiver,
                      [Vector((x, r["back"] + 0.02, z)),
                       Vector((x, r["back"] + r["length"] * 0.62, z)),
                       Vector((x, r["back"] + r["length"] * 0.94, z + r["h1"] * 0.10))],
                      gap=gap, depth=0.005, normal=Vector((side, 0, 0)))

    # transverse splits, golden-spaced
    for t in proportion.golden(3, 0.18, 0.86):
        y = r["back"] + r["length"] * t
        ops.panel_cut(ctx, receiver,
                      [Vector((-r["w1"] * 0.5, y, rz + r["h1"] * 0.5)),
                       Vector((r["w1"] * 0.5, y, rz + r["h1"] * 0.5))],
                      gap=gap, depth=0.005, normal=Vector((0, 0, 1)))

    # inspection window on the camera flank -- T2's best idea
    ops.recess_panel(ctx, receiver,
                     Vector((flank * r["w1"] * 0.5, r["back"] + r["length"] * 0.46,
                             rz + r["h1"] * 0.08)),
                     (0.052, 0.030), 0.0032, Vector((flank, 0, 0)))

    # cooling slots on the shroud, both flanks, different counts
    ops.vent_array(ctx, shroud,
                   Vector((flank * s["w1"] * 0.5, s["back"] + 0.02, sz + s["h1"] * 0.10)),
                   Vector((0, 1, 0)), (s["front"] - s["back"]) * 0.72, 7,
                   slot=(0.0055, 0.030), depth=0.02,
                   normal=Vector((flank, 0, 0)), rng=rng)
    ops.vent_array(ctx, shroud,
                   Vector((-flank * s["w1"] * 0.5, s["back"] + 0.03, sz + s["h1"] * 0.02)),
                   Vector((0, 1, 0)), (s["front"] - s["back"]) * 0.60, 5,
                   slot=(0.0055, 0.026), depth=0.02,
                   normal=Vector((-flank, 0, 0)), rng=rng)

    # fasteners along the structural seam, clustered at the ends where the load is
    ops.bolt_row(ctx, receiver,
                 Vector((-flank * r["w1"] * 0.5, r["back"] + 0.03, rz - r["h1"] * 0.30)),
                 Vector((-flank * r["w1"] * 0.5, r["back"] + r["length"] * 0.90,
                         rz - r["h1"] * 0.30)),
                 6, Vector((-flank, 0, 0)), fastener, radius=0.0030, rng=rng)
    ops.bolt_row(ctx, receiver,
                 Vector((0.0, r["back"] + 0.05, rz + r["h1"] * 0.5)),
                 Vector((0.0, r["back"] + r["length"] * 0.80, rz + r["h1"] * 0.5)),
                 4, Vector((0, 0, 1)), fastener, radius=0.0028, rng=rng)

    # Sight rail rides the SHROUD, forward of the disc. It used to run along the
    # receiver deck at exactly the height the disc now occupies, which put a
    # Picatinny rail straight through the chambered round.
    rail_z = sz + s["h1"] * 0.52
    junction.rail(ctx, Vector((0.0, s["back"] + 0.018, rail_z)),
                  Vector((0.0, s["front"] - 0.022, rail_z)),
                  width=0.019, height=0.0080, teeth=6)

    # low sight block at the front of the rail
    sight_m = core.along_y((0.0, s["front"] - 0.010, rail_z + 0.004))
    sight = core.prism(core.chamfer_rect(0.017, 0.013, 0.004), 0.024, sight_m, "sight")
    ctx.solid(sight, "Metal", "sight", tier=TIER_SECONDARY, kind="sight_block")

    # asymmetric control set on the camera flank
    asymmetry.selector(ctx, Vector((flank * r["w1"] * 0.5,
                                    r["back"] + r["length"] * 0.16, rz - r["h1"] * 0.14)),
                       side=flank)
    asymmetry.data_plate(ctx, Vector((flank * r["w1"] * 0.52,
                                      r["back"] + r["length"] * 0.30, rz - r["h1"] * 0.34)),
                         side=flank)
    asymmetry.sling_lug(ctx, Vector((-flank * r["w1"] * 0.5,
                                     r["back"] + r["length"] * 0.06, rz - r["h1"] * 0.40)),
                        side=-flank)

    # power cable from the receiver to the ring collar, on the far flank so it
    # does not clutter the camera-facing side
    ops.cable_run(ctx,
                  Vector((-flank * r["w1"] * 0.42, r["back"] + r["length"] * 0.66,
                          rz - r["h1"] * 0.22)),
                  Vector((-flank * s["w2"] * 0.30, s["front"] - 0.02,
                          sz - s["h2"] * 0.10)),
                  radius=0.0052, sag=0.016, clips=2, rng=rng)

    # weld bead where the shroud meets the receiver
    seam_y = s["back"]
    ops.weld_bead(ctx, [Vector((-s["w0"] * 0.42, seam_y, sz + s["h0"] * 0.40)),
                        Vector((0.0, seam_y, sz + s["h0"] * 0.50)),
                        Vector((s["w0"] * 0.42, seam_y, sz + s["h0"] * 0.40))],
                  radius=0.0026, rng=rng)

    # tier-3 top-up, clustered rather than sprinkled
    anchors = ops.surface_anchors(receiver, 10, rng, up_bias=Vector((0, 0, 1)))
    anchors += ops.surface_anchors(shroud, 6, rng)
    ops.greeble_field(ctx, anchors, spec.get("greeble", 14), scale=0.9, rng=rng)


# ---------------------------------------------------------------------------
# entry point
# ---------------------------------------------------------------------------

def build(ctx: BuildContext, spec: dict, take: dict) -> dict:
    """Build one ring-launcher model. Returns metadata for the manifest."""
    # Compatibility shim. The primary masses were rebuilt as body/deck/walls, but
    # the detailing, plate and rear-mass passes are all written against the old
    # `receiver` block's w1/h1/z/back/length. Deriving that view from the widest
    # body station keeps those passes working unchanged rather than rewriting
    # four more functions for a rename.
    b = spec["body"]
    mid = max(b["stations"], key=lambda st: st[1])
    spec = dict(spec)
    spec["receiver"] = {
        "back": b["back"], "length": b["front"] - b["back"], "z": b["z"],
        "w0": b["stations"][0][1], "h0": b["stations"][0][2],
        "w1": mid[1], "h1": mid[2],
        "w2": b["stations"][-1][1], "h2": b["stations"][-1][2],
    }
    spec["shroud"] = {
        "back": b["back"] + (b["front"] - b["back"]) * 0.55,
        "front": b["front"], "z": b["z"], "rise": 0.0,
        "w0": b["stations"][-2][1], "h0": b["stations"][-2][2],
        "w1": b["stations"][-1][1], "h1": b["stations"][-1][2],
        "w2": b["stations"][-1][1] * 0.8, "h2": b["stations"][-1][2] * 0.8,
    }
    receiver = _receiver(ctx, spec, take)
    shroud = _shroud(ctx, spec, take)
    _grip_and_pad(ctx, spec, take)
    _layered_plates(ctx, spec, take)
    _cable_loom(ctx, spec, take)
    _rear_mass(ctx, spec, take)
    _rear_ridges(ctx, spec, take)

    # NO MUZZLE RING.
    #
    # Reference check against the Tribes: Ascend line-up: not one of the light,
    # medium or heavy spinfusors carries a hoop at the muzzle. The ring is a
    # Tribes 1/2 signature that Hi-Rez dropped, and the whole front-end assembly
    # built around it here -- fairing, bore, crown collar, struts -- went with it.
    # What replaces it is the launch rail pair, which is what the reference
    # actually shows and which explains where the disc goes when you fire.
    pivot = _disc_and_carrier(ctx, spec, take)
    _disc_housing(ctx, spec, take, receiver, shroud)
    _detail(ctx, spec, take, receiver, shroud)

    asymmetry.apply_minimum(ctx, receiver,
                            Vector((0.0, spec["receiver"]["back"]
                                    + spec["receiver"]["length"] * 0.5, 0.0)),
                            Vector((0, 1, 0)),
                            minimum=spec.get("asymmetric_min", 3), rng=ctx.rng)

    # named locators, authored in Blender space and converted on export
    wl = spec["walls"]
    ctx.empty("MuzzleVisual", Vector((0.0, wl["front"] + 0.018,
                                      wl["z"] + wl["height"] * 0.4)))
    ctx.empty("DiscPivot", pivot)
    ctx.empty("Foregrip", Vector(spec.get("foregrip_blender", (0.0, 0.32, 0.04))))

    core.cleanup_cutters(ctx)
    return {"family": FAMILY, "ring_mount": take.get("ring_mount", "faired")}
