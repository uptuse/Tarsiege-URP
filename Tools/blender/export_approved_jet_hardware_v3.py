"""Promote the exact accepted MotionProof V2 hardware into Unity mesh libraries.

This exporter preserves the accepted mechanism and silhouette, then promotes the
armor zones from fit-study primitives into formed production surfaces: class-scaled
scapular wrap, tapered back fit, wing camber, and aerodynamic washout. Sockets,
spars, nozzles, pivots, emitters, topology, and LOD0 density remain authoritative.

Production detail pass (2026-08-24, owner-approved AAA polish):
- Each wing nozzle is promoted from a flat throat disc into a formed engine:
  flared lip, recessed bell interior, petal ring, and a deep emissive throat
  routed into the Signal zone so the runtime glow lights the actual nozzle.
- Wing armor plates taper toward tip and outer edge (blade section, root band
  untouched so hinge/mount fit is preserved for the pole solver and actuators).
- A per-vertex surface-history bake (R=self AO, G=heat scorch, B=edge wear,
  A=emission gain) is exported with every LOD. Self-AO is computed within one
  moving section only, so it stays valid through deploy/stow animation.
- LODs carry real density steps for the appended detail instead of clones; the
  accepted source silhouette itself is still never decimated.

Staging: set TARSIEGE_JET_STAGE_DIR to redirect the FBX + blend outputs away
from Assets/ (used while another agent holds the Unity editor lease).
"""

import math
import os

import bpy
from mathutils import Matrix, Vector, bvhtree


PROJECT = "/Users/koshy/Tarsiege-URP"
SOURCE_BLEND = os.path.join(
    PROJECT, "Tools/blender/generated/jet-hardware/JetHardware_MotionProof_v2.blend"
)
OUTPUT_BLEND = os.path.join(
    PROJECT, "Tools/blender/generated/jet-hardware/JetHardware_ApprovedProduction_v3.blend"
)
OUTPUT_DIR = os.path.join(PROJECT, "Assets/Meshes/JetHardwareV3")

_STAGE = os.environ.get("TARSIEGE_JET_STAGE_DIR", "").strip()
if _STAGE:
    OUTPUT_DIR = os.path.join(_STAGE, "fbx")
    OUTPUT_BLEND = os.path.join(_STAGE, "JetHardware_ApprovedProduction_v3_stage.blend")


SPECS = {
    "Light": {
        "source": "LIGHT_MOTION",
        "cell_x": 2.25,
        "mount_depth": 0.198,
        "mount_height": 1.345,
        "variants": {"Upper": 1, "Lower": 3},
    },
    "Medium": {
        "source": "MEDIUM_MOTION",
        "cell_x": 0.0,
        "mount_depth": 0.260,
        "mount_height": 1.335,
        "variants": {"Upper": 1, "Lower": 3},
    },
    "Heavy": {
        "source": "HEAVY_MOTION",
        "cell_x": -2.25,
        "mount_depth": 0.325,
        "mount_height": 1.330,
        "variants": {"Wing": 1},
    },
}


SHAPING = {
    "Light": {
        "back_curve": 0.022,
        "lower_wrap": 0.008,
        "base_bottom": 0.62,
        "wing_camber": 0.010,
        "wing_bulge": 0.040,
        "wing_washout": 6.0,
        "tip_thin": 0.46,
        "edge_thin": 0.30,
    },
    "Medium": {
        "back_curve": 0.030,
        "lower_wrap": 0.011,
        "base_bottom": 0.66,
        "wing_camber": 0.014,
        "wing_bulge": 0.055,
        "wing_washout": 4.5,
        "tip_thin": 0.42,
        "edge_thin": 0.28,
    },
    "Heavy": {
        "back_curve": 0.043,
        "lower_wrap": 0.016,
        "base_bottom": 0.70,
        "wing_camber": 0.020,
        "wing_bulge": 0.075,
        "wing_washout": 3.0,
        "tip_thin": 0.36,
        "edge_thin": 0.24,
    },
}

# Nozzle promotion + bake constants. Segment counts step down per LOD; the
# petal ring disappears entirely at LOD2 where it would be subpixel anyway.
NOZZLE_SEGMENTS = (16, 12, 8)
NOZZLE_PETALS = (10, 6, 0)
FASTENER_SEGMENTS = (6, 5, 0)
AO_RAY_COUNT = (24, 12, 8)
AO_RAY_DISTANCE = 0.22
AO_STRENGTH = 0.9
SCORCH_INNER = 0.9    # full scorch within this many nozzle radii of the throat
SCORCH_OUTER = 2.3    # fades to zero by this many radii
EDGE_WEAR_MIN_DEG = 38.0
EDGE_WEAR_MAX_DEG = 80.0
EDGE_WEAR_PEAK = 0.75


# FBX preserves these mesh-space coordinates in this Unity importer, so bake the
# project conventions explicitly instead of relying on export axis metadata.
# Source chassis: X=left/right, Y=rear, Z=up.
# Runtime chassis: X=left/right, Y=up, Z=forward (rear is -Z).
BASE_AXIS = Matrix((
    (1.0, 0.0, 0.0, 0.0),
    (0.0, 0.0, 1.0, 0.0),
    (0.0, -1.0, 0.0, 0.0),
    (0.0, 0.0, 0.0, 1.0),
))

# Source wing: X=root -> nozzle, Y=rear, Z=spanwise plate width.
# Runtime wing: -Y=root -> nozzle, -Z=rear, X=spanwise plate width.
WING_AXIS = Matrix((
    (0.0, 0.0, 1.0, 0.0),
    (-1.0, 0.0, 0.0, 0.0),
    (0.0, -1.0, 0.0, 0.0),
    (0.0, 0.0, 0.0, 1.0),
))


def strip_source_scene(source_objects, output_root):
    """Remove the review board only after its approved geometry has been copied."""
    for obj in source_objects:
        if obj.name in bpy.data.objects:
            bpy.data.objects.remove(obj, do_unlink=True)
    for collection in list(bpy.data.collections):
        if collection != output_root and not collection.objects and not collection.children:
            bpy.data.collections.remove(collection)


def frame_from_name(name):
    return name.split("_", 1)[0]


def smoothstep(value):
    value = max(0.0, min(1.0, value))
    return value * value * (3.0 - 2.0 * value)


def connected_components(mesh):
    adjacency = [[] for _ in mesh.vertices]
    for edge in mesh.edges:
        a, b = edge.vertices
        adjacency[a].append(b)
        adjacency[b].append(a)
    unseen = set(range(len(mesh.vertices)))
    groups = []
    while unseen:
        seed = unseen.pop()
        group = [seed]
        stack = [seed]
        while stack:
            current = stack.pop()
            for neighbor in adjacency[current]:
                if neighbor in unseen:
                    unseen.remove(neighbor)
                    group.append(neighbor)
                    stack.append(neighbor)
        groups.append(group)
    return groups


def shape_armor(mesh, name):
    """Form only armor skins; mechanical ownership and pivots stay untouched."""
    frame = frame_from_name(name)
    settings = SHAPING.get(frame)
    if settings is None or not mesh.vertices:
        return

    xs = [vertex.co.x for vertex in mesh.vertices]
    ys = [vertex.co.y for vertex in mesh.vertices]
    min_y, max_y = min(ys), max(ys)
    span_y = max(1e-6, max_y - min_y)
    half_x = max(1e-6, max(abs(value) for value in xs))

    if "BaseArmor" in name:
        for group in connected_components(mesh):
            group_x = [mesh.vertices[index].co.x for index in group]
            center_x = (min(group_x) + max(group_x)) * 0.5
            local_half_x = max(1e-6, (max(group_x) - min(group_x)) * 0.5)
            for index in group:
                vertex = mesh.vertices[index]
                t = smoothstep((vertex.co.y - min_y) / span_y)
                local_x = vertex.co.x - center_x
                # Each armor shell owns its taper. Scaling around the global origin
                # merely moved two rectangular keels closer together; scaling around
                # each shell center creates a real shoulder-to-lumbar silhouette.
                width = settings["base_bottom"] + (
                    1.0 - settings["base_bottom"]
                ) * math.sqrt(t)
                shaped_center = center_x * (0.91 + 0.09 * t)
                vertex.co.x = shaped_center + local_x * width
                global_lateral = min(1.0, abs(vertex.co.x) / half_x)
                local_lateral = min(1.0, abs(local_x) / local_half_x)
                # Compound scapular curvature: the whole pair rolls around the body,
                # and every individual shell crowns instead of remaining a flat plank.
                vertex.co.z += settings["back_curve"] * (
                    global_lateral ** 1.55 + 0.42 * local_lateral ** 1.8
                )
                vertex.co.z += settings["lower_wrap"] * (1.0 - t) ** 2
                side = -1.0 if vertex.co.x < 0.0 else 1.0
                vertex.co.x += side * settings["back_curve"] * 0.13 * math.sin(
                    math.pi * t
                )

    elif "_Wing" in name and "Armor" in name:
        for group in connected_components(mesh):
            group_x = [mesh.vertices[index].co.x for index in group]
            group_z = [mesh.vertices[index].co.z for index in group]
            center_x = (min(group_x) + max(group_x)) * 0.5
            center_z = (min(group_z) + max(group_z)) * 0.5
            local_half_x = max(1e-6, (max(group_x) - min(group_x)) * 0.5)
            for index in group:
                vertex = mesh.vertices[index]
                t = max(0.0, min(1.0, (max_y - vertex.co.y) / span_y))
                local_x = vertex.co.x - center_x
                across = max(-1.0, min(1.0, local_x / local_half_x))
                envelope = math.sin(math.pi * t)
                # Root/tip taper plus a restrained mid-span shoulder turns the armor
                # skin into a formed lifting surface instead of an extruded bar.
                outline = 0.72 + 0.28 * envelope ** 0.58
                vertex.co.x = center_x + local_x * outline * (
                    1.0 + settings["wing_bulge"] * envelope
                )
                # Blade section: thickness collapses toward the tip and the outer
                # edge while the root band keeps the reviewed mount thickness, so
                # the plates stop reading as constant-thickness extruded slabs.
                tip_taper = 1.0 - settings["tip_thin"] * smoothstep(
                    (t - 0.18) / 0.82) ** 1.25
                edge_taper = 1.0 - settings["edge_thin"] * smoothstep(
                    (abs(across) - 0.38) / 0.62)
                local_z = vertex.co.z - center_z
                vertex.co.z = center_z + local_z * tip_taper * edge_taper
                vertex.co.z -= settings["wing_camber"] * envelope * (
                    1.0 - 0.32 * abs(across) ** 1.5
                )
                # Progressive washout rotates around the shell's own camber axis,
                # preserving its reviewed root location and mechanical ownership.
                angle = math.radians(settings["wing_washout"] * t ** 1.35)
                cos_angle, sin_angle = math.cos(angle), math.sin(angle)
                local_x = vertex.co.x - center_x
                local_z = vertex.co.z - center_z
                vertex.co.x = center_x + local_x * cos_angle - local_z * sin_angle
                vertex.co.z = center_z + local_x * sin_angle + local_z * cos_angle

    mesh.update(calc_edges=True)


def box_project_uv(mesh):
    """Stable normalized UVs for the armor-family PBR surface stack."""
    if not mesh.polygons:
        mesh.uv_layers.new(name="UVMap")
        return
    mins = [min(vertex.co[axis] for vertex in mesh.vertices) for axis in range(3)]
    maxs = [max(vertex.co[axis] for vertex in mesh.vertices) for axis in range(3)]
    spans = [max(1e-6, maxs[axis] - mins[axis]) for axis in range(3)]
    uv_layer = mesh.uv_layers.new(name="UVMap")
    for polygon in mesh.polygons:
        normal = polygon.normal
        dominant = max(range(3), key=lambda axis: abs(normal[axis]))
        for loop_index in polygon.loop_indices:
            vertex = mesh.vertices[mesh.loops[loop_index].vertex_index].co
            if dominant == 0:
                u = (vertex.z - mins[2]) / spans[2]
                v = (vertex.y - mins[1]) / spans[1]
            elif dominant == 1:
                u = (vertex.x - mins[0]) / spans[0]
                v = (vertex.z - mins[2]) / spans[2]
            else:
                u = (vertex.x - mins[0]) / spans[0]
                v = (vertex.y - mins[1]) / spans[1]
            uv_layer.data[loop_index].uv = (u, v)


# --------------------------------------------------------------------------
# Detail patch construction. Patches are authored in SOURCE space and pass
# through the same axis matrix as the accepted source objects, so they ride
# the identical pivots/telescoping stages at runtime with no motion changes.
# --------------------------------------------------------------------------

class Patch:
    """Raw appended geometry plus bake overrides for the vertex channels."""

    def __init__(self, smooth=False, scorch=0.0, wear=0.0, emission=None,
                 double_sided=False, slot=0):
        self.vertices = []
        self.faces = []
        self.smooth = smooth
        self.scorch = scorch
        self.wear = wear
        self.emission = emission  # None -> default 1.0, else per-vertex list
        # Material slot inside the zone mesh: 0 graphite structure, 1 dark
        # rubber/utility, 2 machined copper. PrefabForge maps submeshes to the
        # matching V3 materials, breaking the flat single-gray hardware read.
        self.slot = slot
        # Unity culls by winding; interior surfaces viewed through the bore
        # (bell walls, glow throat) are emitted both ways so no camera angle
        # can cull the inside of the engine.
        self.double_sided = double_sided

    def finalize(self):
        if not self.double_sided:
            return self
        # Duplicate vertices for the reversed shell so each side keeps its own
        # (smooth) normals instead of averaging to zero across the two sides.
        offset = len(self.vertices)
        self.vertices.extend(list(self.vertices))
        self.faces.extend([
            tuple(offset + index for index in reversed(face))
            for face in list(self.faces)
        ])
        if self.emission is not None:
            self.emission = list(self.emission) + list(self.emission)
        self.double_sided = False
        return self

    def add_quad(self, a, b, c, d):
        base = len(self.vertices)
        self.vertices.extend((a, b, c, d))
        self.faces.append((base, base + 1, base + 2, base + 3))

    def add_fan(self, center, rim, flip=False):
        base = len(self.vertices)
        self.vertices.append(center)
        self.vertices.extend(rim)
        count = len(rim)
        for i in range(count):
            j = (i + 1) % count
            if flip:
                self.faces.append((base, base + 1 + j, base + 1 + i))
            else:
                self.faces.append((base, base + 1 + i, base + 1 + j))


def ring(center, radius, y, segments):
    cx, _, cz = center
    return [
        (cx + radius * math.cos(2.0 * math.pi * i / segments), y,
         cz + radius * math.sin(2.0 * math.pi * i / segments))
        for i in range(segments)
    ]


def band(patch, ring_a, ring_b, flip=False):
    count = len(ring_a)
    for i in range(count):
        j = (i + 1) % count
        if flip:
            patch.add_quad(ring_a[i], ring_a[j], ring_b[j], ring_b[i])
        else:
            patch.add_quad(ring_a[j], ring_a[i], ring_b[i], ring_b[j])


def build_nozzle_patches(center, radius, half_len, lod):
    """Formed engine detail replacing the flat throat disc.

    Source-space axis: +Y is the exhaust direction (player rear). The lip ring
    extends slightly past the accepted housing; the bell recesses the glow deep
    into the bore so parallax and baked AO carry the read at gameplay range.
    Returns (rest_patches, signal_patches).
    """
    segments = NOZZLE_SEGMENTS[lod]
    petals = NOZZLE_PETALS[lod]
    h = half_len

    lip = Patch(smooth=True, scorch=0.85, wear=0.18, slot=2)
    outer_a = ring(center, radius * 1.000, h * 0.45, segments)
    outer_b = ring(center, radius * 1.075, h * 1.05, segments)
    outer_c = ring(center, radius * 1.045, h * 1.32, segments)
    inner_c = ring(center, radius * 0.945, h * 1.32, segments)
    inner_b = ring(center, radius * 0.960, h * 1.00, segments)
    band(lip, outer_a, outer_b)
    band(lip, outer_b, outer_c)
    band(lip, outer_c, inner_c)          # rolled rim
    band(lip, inner_c, inner_b)          # inner return wall

    bell = Patch(smooth=True, scorch=0.75, wear=0.0, double_sided=True, slot=1)
    bell_a = ring(center, radius * 0.960, h * 1.00, segments)
    bell_b = ring(center, radius * 0.800, h * 0.62, segments)
    bell_c = ring(center, radius * 0.620, h * 0.40, segments)
    bell_d = ring(center, radius * 0.500, h * 0.26, segments)
    band(bell, bell_a, bell_b, flip=True)   # interior faces the viewer
    band(bell, bell_b, bell_c, flip=True)
    band(bell, bell_c, bell_d, flip=True)

    rest_patches = [lip, bell]

    # Industrial warning collar: alternating diagonal copper/dark segments
    # around the housing's forward end — the classic "hot machinery" band.
    if segments >= 8:
        chevron_copper = Patch(smooth=False, wear=0.5, slot=2)
        chevron_dark = Patch(smooth=False, wear=0.1, slot=1)
        cx2, _, cz2 = center
        stripe_count = 12
        band_r = radius * 1.035
        for stripe in range(stripe_count):
            a0 = 2.0 * math.pi * stripe / stripe_count
            a1 = 2.0 * math.pi * (stripe + 1) / stripe_count
            y0 = -h * 0.55
            y1 = -h * 0.30
            shear = h * 0.14
            corners = [
                (cx2 + band_r * math.cos(a0), y0 + shear, cz2 + band_r * math.sin(a0)),
                (cx2 + band_r * math.cos(a1), y0, cz2 + band_r * math.sin(a1)),
                (cx2 + band_r * math.cos(a1), y1, cz2 + band_r * math.sin(a1)),
                (cx2 + band_r * math.cos(a0), y1 + shear, cz2 + band_r * math.sin(a0)),
            ]
            target = chevron_copper if stripe % 2 == 0 else chevron_dark
            target.add_quad(corners[3], corners[2], corners[1], corners[0])
        rest_patches.append(chevron_copper)
        rest_patches.append(chevron_dark)

    if petals > 0:
        petal_patch = Patch(smooth=False, scorch=0.5, wear=0.3, slot=0)
        cx, _, cz = center
        thickness = radius * 0.055
        for p in range(petals):
            a0 = 2.0 * math.pi * (p + 0.10) / petals
            a1 = 2.0 * math.pi * (p + 0.62) / petals
            r_out, y_out = radius * 1.055, h * 0.92
            r_in, y_in = radius * 0.800, h * 1.38
            quad = []
            for r, y in ((r_out, y_out), (r_in, y_in)):
                for a in (a0, a1):
                    quad.append((cx + r * math.cos(a), y,
                                 cz + r * math.sin(a)))
            o0, o1, i0, i1 = quad
            o0l = (o0[0], o0[1] + thickness, o0[2])
            o1l = (o1[0], o1[1] + thickness, o1[2])
            i0l = (i0[0], i0[1] + thickness, i0[2])
            i1l = (i1[0], i1[1] + thickness, i1[2])
            petal_patch.add_quad(o0, o1, i1, i0)
            petal_patch.add_quad(o1l, o0l, i0l, i1l)
            petal_patch.add_quad(i0, i1, i1l, i0l)
            petal_patch.add_quad(o0, i0, i0l, o0l)
            petal_patch.add_quad(i1, o1, o1l, i1l)
        rest_patches.append(petal_patch)

    # Emissive throat: deep glow disc plus an afterburner annulus. Emission gain
    # (vertex alpha) falls off toward the rim so the bore reads hottest at core.
    glow = Patch(smooth=False, scorch=0.0, wear=0.0, double_sided=True)
    disc_r = radius * 0.48
    disc = ring(center, disc_r, h * 0.34, segments)
    glow.add_fan((center[0], h * 0.34, center[2]), disc, flip=True)
    ann_a = ring(center, radius * 0.610, h * 0.58, segments)
    ann_b = ring(center, radius * 0.760, h * 0.74, segments)
    band(glow, ann_a, ann_b, flip=True)
    emission = []
    for vert in glow.vertices:
        dx = vert[0] - center[0]
        dz = vert[2] - center[2]
        radial = math.sqrt(dx * dx + dz * dz) / max(1e-6, radius * 0.70)
        # Hot core with a restrained rim falloff. The floor stays high — the
        # recessed throat competes against zero bounce light inside the bore,
        # so a deep falloff read as unlit instead of as a gradient.
        emission.append(1.0 - 0.30 * min(1.0, radial) ** 1.6)
    glow.emission = emission
    return ([patch.finalize() for patch in rest_patches],
            [glow.finalize()])


def build_stud_patch(positions, radius, height, lod, axis="y"):
    """Hex fastener studs: the mid-frequency manufactured cue on broad faces."""
    segments = FASTENER_SEGMENTS[lod]
    if segments == 0 or not positions:
        return None
    patch = Patch(smooth=False, wear=0.45, slot=2)
    for px, py, pz in positions:
        rim = []
        top = []
        for i in range(segments):
            a = 2.0 * math.pi * (i + 0.5) / segments
            ca, sa = math.cos(a) * radius, math.sin(a) * radius
            if axis == "y":
                rim.append((px + ca, py, pz + sa))
                top.append((px + ca * 0.62, py + height, pz + sa * 0.62))
            else:
                rim.append((px + ca, py + sa, pz))
                top.append((px + ca * 0.62, py + sa * 0.62, pz + height))
        band(patch, rim, top)
        if axis == "y":
            patch.add_fan((px, py + height, pz), top)
        else:
            patch.add_fan((px, py, pz + height), top)
    return patch


def wing_detail_patches(spec, pivot_index, source_objects, lod):
    """Locate this wing's accepted nozzle drum and grow the formed engine on it."""
    prefix = spec["source"]
    housing = next(
        (obj for obj in source_objects
         if obj.name == f"{prefix}_NozzleHousing_{pivot_index:02d}"), None)
    if housing is None:
        return [], []
    center = (housing.matrix_local.translation.x, 0.0,
              housing.matrix_local.translation.z)
    radius = housing.dimensions.x * 0.5
    half_len = housing.dimensions.z * 0.5
    rest, signal = build_nozzle_patches(center, radius, half_len, lod)

    # Wing spar studs were removed 2026-08-26: with the rails locked as ground
    # runners their blades go edge-on behind the player and the studs read as
    # floating debris chips on the energy film.
    return rest, signal


KNURL_TEETH = (10, 6, 0)


def build_knurl_patch(center, radius, height, lod):
    """Machined knurl collar around a socket cap: teeth alternating around the
    rim like a locking ring, the classic close-range 'this was made' cue."""
    teeth = KNURL_TEETH[lod]
    if teeth == 0:
        return None
    patch = Patch(smooth=False, wear=0.55, slot=0)
    cx, cy, cz = center
    for i in range(teeth):
        a0 = 2.0 * math.pi * (i + 0.08) / teeth
        a1 = 2.0 * math.pi * (i + 0.55) / teeth
        r_in = radius * 1.00
        r_out = radius * 1.14
        quad = []
        for r in (r_in, r_out):
            for a in (a0, a1):
                quad.append((cx + r * math.cos(a), cy + r * math.sin(a), 0.0))
        i0, i1, o0, o1 = quad
        lo = cz - height * 0.5
        hi = cz + height * 0.5
        def at(p, z):
            return (p[0], p[1], z)
        patch.add_quad(at(o0, hi), at(o1, hi), at(i1, hi), at(i0, hi))
        patch.add_quad(at(o1, lo), at(o0, lo), at(i0, lo), at(i1, lo))
        patch.add_quad(at(o0, lo), at(o1, lo), at(o1, hi), at(o0, hi))
        patch.add_quad(at(i1, lo), at(i0, lo), at(i0, hi), at(i1, hi))
        patch.add_quad(at(o1, lo), at(i1, lo), at(i1, hi), at(o1, hi))
        patch.add_quad(at(i0, lo), at(o0, lo), at(o0, hi), at(i0, hi))
    return patch


def build_conduit_patch(points, radius, lod):
    """Segmented utility conduit sagging between fixed base hardware points."""
    sides = FASTENER_SEGMENTS[lod]
    if sides == 0 or len(points) < 2:
        return None
    patch = Patch(smooth=True, wear=0.0, slot=1)
    rings = []
    for index, point in enumerate(points):
        px, py, pz = point
        ring = []
        for s in range(sides):
            a = 2.0 * math.pi * s / sides
            ring.append((px + radius * math.cos(a), py + radius * math.sin(a), pz))
        rings.append(ring)
    for a_ring, b_ring in zip(rings, rings[1:]):
        band(patch, a_ring, b_ring)
    return patch


def base_detail_patches(spec, source_objects, lod):
    """Fastener rows, knurled socket collars, and a utility conduit across the
    load vertebrae; the armor keels stay untouched."""
    patches = []
    prefix = spec["source"] + "_LoadVertebra_"
    positions = []
    stud_r = 0.006
    vertebra_locs = []
    for obj in source_objects:
        if not obj.name.startswith(prefix):
            continue
        loc = obj.matrix_world.translation
        half_x = obj.dimensions.x * 0.5
        rear = loc.y + obj.dimensions.y * 0.5
        positions.append((loc.x - half_x * 0.55, rear, loc.z))
        positions.append((loc.x + half_x * 0.55, rear, loc.z))
        vertebra_locs.append((loc.x, rear, loc.z, half_x))
    studs = build_stud_patch(positions, stud_r, stud_r * 0.8, lod)
    if studs is not None:
        patches.append(studs)

    # Knurled collars on every socket cap (the "gray gimbal" cluster).
    cap_prefix = spec["source"] + "_SocketCap_"
    for obj in source_objects:
        if not obj.name.startswith(cap_prefix):
            continue
        loc = obj.matrix_world.translation
        knurl = build_knurl_patch(
            (loc.x, loc.y, loc.z),
            obj.dimensions.x * 0.5,
            obj.dimensions.z * 1.05,
            lod)
        if knurl is not None:
            patches.append(knurl)

    # Utility conduit sagging down the vertebra stack beside the power keys.
    if len(vertebra_locs) >= 2 and FASTENER_SEGMENTS[lod] > 0:
        vertebra_locs.sort(key=lambda v: v[2])
        points = []
        for index, (vx, vy, vz, half_x) in enumerate(vertebra_locs):
            sag = 0.012 if index % 2 == 1 else 0.0
            points.append((vx + half_x * 0.80, vy - sag * 0.4, vz))
            if index < len(vertebra_locs) - 1:
                nz = vertebra_locs[index + 1][2]
                points.append((vx + half_x * 0.92, vy - sag, (vz + nz) * 0.5))
        conduit = build_conduit_patch(points, 0.0045, lod)
        if conduit is not None:
            patches.append(conduit)
    # Story asymmetry: one latched service hatch on the RIGHT keel only.
    # Perfect mirror symmetry reads CAD; a single maintenance panel reads used.
    if FASTENER_SEGMENTS[lod] > 0:
        keel = next(
            (obj for obj in source_objects
             if obj.name == spec["source"] + "_ScapularKeel_R"), None)
        if keel is not None:
            loc = keel.matrix_world.translation
            rear = loc.y + keel.dimensions.y * 0.5
            panel_w = keel.dimensions.x * 0.52
            panel_h = keel.dimensions.z * 0.24
            frame = Patch(smooth=False, wear=0.35, slot=0)
            px, pz = loc.x, loc.z - keel.dimensions.z * 0.12
            lo_x, hi_x = px - panel_w * 0.5, px + panel_w * 0.5
            lo_z, hi_z = pz - panel_h * 0.5, pz + panel_h * 0.5
            y0, y1 = rear, rear + 0.006
            # Raised hatch plate with side walls.
            frame.add_quad(
                (lo_x, y1, lo_z), (hi_x, y1, lo_z),
                (hi_x, y1, hi_z), (lo_x, y1, hi_z))
            frame.add_quad(
                (lo_x, y0, lo_z), (lo_x, y0, hi_z),
                (lo_x, y1, hi_z), (lo_x, y1, lo_z))
            frame.add_quad(
                (hi_x, y0, hi_z), (hi_x, y0, lo_z),
                (hi_x, y1, lo_z), (hi_x, y1, hi_z))
            frame.add_quad(
                (hi_x, y0, lo_z), (lo_x, y0, lo_z),
                (lo_x, y1, lo_z), (hi_x, y1, lo_z))
            frame.add_quad(
                (lo_x, y0, hi_z), (hi_x, y0, hi_z),
                (hi_x, y1, hi_z), (lo_x, y1, hi_z))
            patches.append(frame)
            # Copper latch stud + two dark hinge nubs.
            latch = build_stud_patch(
                [(hi_x - panel_w * 0.14, y1, pz)], 0.005, 0.005, lod)
            if latch is not None:
                patches.append(latch)
            hinges = build_stud_patch(
                [(lo_x + panel_w * 0.10, y1, lo_z + panel_h * 0.22),
                 (lo_x + panel_w * 0.10, y1, hi_z - panel_h * 0.22)],
                0.0035, 0.003, lod)
            if hinges is not None:
                hinges.slot = 1
                hinges.wear = 0.1
                patches.append(hinges)
    return patches, []


# --------------------------------------------------------------------------
# Zone assembly with per-LOD detail and the surface-history vertex bake.
# --------------------------------------------------------------------------

def collect_zone_geometry(sources, matrices):
    vertices = []
    faces = []
    face_slots = []
    depsgraph = bpy.context.evaluated_depsgraph_get()
    for source, matrix in zip(sources, matrices):
        slot = rest_slot(source.name)
        evaluated = source.evaluated_get(depsgraph)
        mesh = evaluated.to_mesh()
        offset = len(vertices)
        vertices.extend(tuple(matrix @ vertex.co) for vertex in mesh.vertices)
        # The accepted housing is a capped solid cylinder whose rear cap sits
        # exactly at the exhaust mouth — it would wall off the formed bell and
        # glow throat grown inside it. Open the tube: drop rear-facing cap and
        # bevel-shoulder faces. The primitive's +90°X pivot rotation maps
        # object-local -Z to the pivot's +Y exhaust direction.
        open_rear = "NozzleHousing" in source.name
        for polygon in mesh.polygons:
            if open_rear and polygon.normal.z < -0.55:
                continue
            faces.append(
                tuple(offset + index for index in polygon.vertices))
            face_slots.append(slot)
        evaluated.to_mesh_clear()
    return vertices, faces, face_slots


def append_patches(vertices, faces, face_slots, patches, matrix):
    """Returns per-patch (face_start, face_end, vert_start, vert_end) ranges."""
    ranges = []
    for patch in patches:
        vert_start = len(vertices)
        face_start = len(faces)
        vertices.extend(tuple(matrix @ Vector(v)) for v in patch.vertices)
        faces.extend(
            tuple(vert_start + i for i in face) for face in patch.faces)
        face_slots.extend(patch.slot for _ in patch.faces)
        ranges.append((patch, face_start, len(faces), vert_start, len(vertices)))
    return ranges


def hemisphere_rays(count):
    rays = []
    golden = math.pi * (3.0 - math.sqrt(5.0))
    for i in range(count):
        z = (i + 0.5) / count            # 0..1 up the hemisphere
        r = math.sqrt(max(0.0, 1.0 - z * z))
        a = golden * i
        rays.append(Vector((math.cos(a) * r, math.sin(a) * r, z)))
    return rays


def bake_section_channels(meshes, lod, scorch_centers):
    """Vertex bake across one rigid section: R=AO, G=scorch, B=edge wear, A=emission.

    The BVH spans only this section's zone meshes, so occlusion never encodes a
    cross-section pose and the bake stays correct through the deploy animation.
    """
    all_verts = []
    all_polys = []
    for mesh, _ in meshes:
        offset = len(all_verts)
        all_verts.extend(tuple(v.co) for v in mesh.vertices)
        all_polys.extend(
            tuple(offset + i for i in poly.vertices) for poly in mesh.polygons)
    if not all_polys:
        return
    bvh = bvhtree.BVHTree.FromPolygons(all_verts, all_polys, epsilon=0.0)
    rays = hemisphere_rays(AO_RAY_COUNT[lod])

    for mesh, overrides in meshes:
        if not mesh.vertices:
            if not mesh.color_attributes:
                mesh.color_attributes.new(
                    name="SurfaceBake", type="BYTE_COLOR", domain="POINT")
            continue
        # Edge wear: vertices whose incident faces disagree hardest in normal.
        incident = [[] for _ in mesh.vertices]
        for poly in mesh.polygons:
            for vi in poly.vertices:
                incident[vi].append(poly.normal.copy())
        colors = []
        for vi, vertex in enumerate(mesh.vertices):
            normal = vertex.normal
            if normal.length < 1e-6:
                normal = Vector((0.0, 0.0, 1.0))
            # Basis for hemisphere orientation.
            up = Vector((0.0, 0.0, 1.0))
            if abs(normal.dot(up)) > 0.94:
                up = Vector((1.0, 0.0, 0.0))
            tangent = normal.cross(up).normalized()
            bitangent = normal.cross(tangent)
            origin = vertex.co + normal * 0.0035
            occluded = 0
            for ray in rays:
                direction = (tangent * ray.x + bitangent * ray.y +
                             normal * ray.z).normalized()
                hit = bvh.ray_cast(origin, direction, AO_RAY_DISTANCE)
                if hit[0] is not None:
                    occluded += 1
            ao = 1.0 - AO_STRENGTH * (occluded / len(rays)) ** 1.15

            scorch = 0.0
            for center, radius in scorch_centers:
                d = (vertex.co - center).length / max(1e-6, radius)
                if d < SCORCH_OUTER:
                    s = 1.0 - max(0.0, d - SCORCH_INNER) / (
                        SCORCH_OUTER - SCORCH_INNER)
                    scorch = max(scorch, min(1.0, s) ** 1.4)

            wear = 0.0
            faces = incident[vi]
            for a in range(len(faces)):
                for b in range(a + 1, len(faces)):
                    dot = max(-1.0, min(1.0, faces[a].dot(faces[b])))
                    angle = math.degrees(math.acos(dot))
                    if angle > EDGE_WEAR_MIN_DEG:
                        w = (angle - EDGE_WEAR_MIN_DEG) / (
                            EDGE_WEAR_MAX_DEG - EDGE_WEAR_MIN_DEG)
                        wear = max(wear, min(1.0, w))
            wear *= EDGE_WEAR_PEAK

            emission = 1.0
            override = overrides.get(vi)
            if override is not None:
                o_scorch, o_wear, o_emission = override
                if o_emission is not None:
                    # Emissive glow geometry: the throat must stay clean —
                    # scorch/wear belong to the metal around it, never the plume.
                    emission = o_emission
                    scorch = 0.0
                    wear = 0.0
                else:
                    scorch = max(scorch, o_scorch)
                    wear = max(wear, o_wear)
            colors.append((ao, scorch, wear, emission))

        layer = mesh.color_attributes.new(
            name="SurfaceBake", type="BYTE_COLOR", domain="POINT")
        # color_srgb writes raw bytes; with colors_type="SRGB" on the FBX export
        # Unity receives these exact mask values with no gamma re-encode.
        for vi, value in enumerate(colors):
            layer.data[vi].color_srgb = value


def build_zone_object(name, vertices, faces, face_slots, patch_ranges, collection):
    if not vertices:
        mesh = bpy.data.meshes.new(name + "_Mesh")
        mesh.from_pydata([(0.0, 0.0, 0.0)], [], [])
        mesh.uv_layers.new(name="UVMap")
        obj = bpy.data.objects.new(name, mesh)
        collection.objects.link(obj)
        return obj, {}
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.validate(clean_customdata=False)
    mesh.update(calc_edges=True)
    shape_armor(mesh, name)
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    # Material slots become Unity submeshes; PrefabForge binds graphite, dark
    # rubber, and machined copper to break the single-tone hardware read.
    # from_pydata preserves face order, so face_slots indexes line up.
    max_slot = max(face_slots) if face_slots else 0
    if max_slot > 0:
        for slot_index in range(max_slot + 1):
            slot_name = "V3Slot" + str(slot_index)
            material = bpy.data.materials.get(slot_name)
            if material is None:
                material = bpy.data.materials.new(slot_name)
            mesh.materials.append(material)
        for face_index, polygon in enumerate(mesh.polygons):
            if face_index < len(face_slots):
                polygon.material_index = face_slots[face_index]
    smooth_armor = "Armor" in name
    for polygon in mesh.polygons:
        polygon.use_smooth = smooth_armor
    overrides = {}
    for patch, face_start, face_end, vert_start, vert_end in patch_ranges:
        for pi in range(face_start, min(face_end, len(mesh.polygons))):
            mesh.polygons[pi].use_smooth = patch.smooth
        for local_index, vi in enumerate(range(vert_start, vert_end)):
            emission = None
            if patch.emission is not None:
                emission = patch.emission[local_index]
            overrides[vi] = (patch.scorch, patch.wear, emission)
    box_project_uv(mesh)
    obj["geometry_authority"] = "JetHardware_MotionProof_v2.blend"
    obj["formed_surface_pass"] = (
        "scapular_wrap+camber+washout+blade_taper+nozzle_engine+surface_bake")
    obj["lod0_decimated"] = False
    return obj, overrides


def base_zone(name):
    if "ScapularKeel" in name:
        return "Armor"
    if "PowerKey" in name:
        return "Signal"
    return "Rest"


def rest_slot(name):
    """Three-tone hardware: copper for machined collars and keys, dark rubber
    for isolators and load blocks, graphite for structure."""
    if "SocketCap" in name or "TorqueKey" in name:
        return 2
    if "TorqueEar" in name or "LoadVertebra" in name:
        return 1
    return 0


def wing_zone(name):
    if "_Wing_" in name and "Plate" in name:
        return "Armor"
    if "SignalKey" in name:
        return "Signal"
    return "Rest"


def build_class(frame, spec, source_objects, root):
    collection = bpy.data.collections.new("JET_HARDWARE_V3_" + frame.upper())
    root.children.link(collection)
    prefix = spec["source"] + "_"
    body_token = spec["source"] + "__"

    base_sources = [
        obj for obj in source_objects
        if obj.type == "MESH" and obj.parent is None
        and obj.name.startswith(prefix)
        and not obj.name.startswith(body_token)
    ]
    origin = Matrix.Translation((
        -spec["cell_x"], -spec["mount_depth"], -spec["mount_height"]
    ))
    base_matrix = BASE_AXIS @ origin
    for lod in range(3):
        section_meshes = []
        rest_detail, signal_detail = base_detail_patches(
            spec, base_sources, lod)
        for zone in ("Armor", "Rest", "Signal"):
            chosen = [obj for obj in base_sources if base_zone(obj.name) == zone]
            vertices, faces, face_slots = collect_zone_geometry(
                chosen, [base_matrix @ obj.matrix_world for obj in chosen])
            patches = rest_detail if zone == "Rest" else (
                signal_detail if zone == "Signal" else [])
            # Base fastener patches are authored in source WORLD space; route
            # them through the same base matrix as their vertebra owners.
            ranges = append_patches(vertices, faces, face_slots, patches, base_matrix)
            obj, overrides = build_zone_object(
                frame + "_Base" + zone + "_LOD" + str(lod),
                vertices, faces, face_slots, ranges, collection)
            obj["lod_level"] = lod
            section_meshes.append((obj.data, overrides))
        bake_section_channels(section_meshes, lod, [])

    for variant, pivot_index in spec["variants"].items():
        section = "Wing" if variant == "Wing" else "Wing" + variant
        pivot = next(
            obj for obj in source_objects
            if obj.name == f"{spec['source']}_RollPivot_{pivot_index:02d}"
        )
        children = [
            obj for obj in source_objects
            if obj.type == "MESH" and obj.parent == pivot
            # The flat fit-study throat disc is superseded by the formed
            # engine below; keeping both would z-fight inside the bore.
            and "NozzleThroat" not in obj.name
        ]
        housing = next(
            (obj for obj in source_objects
             if obj.name == f"{spec['source']}_NozzleHousing_{pivot_index:02d}"),
            None)
        scorch_centers = []
        if housing is not None:
            throat_source = Vector((
                housing.matrix_local.translation.x,
                housing.dimensions.z * 0.5,
                housing.matrix_local.translation.z))
            scorch_centers.append(
                (WING_AXIS @ throat_source, housing.dimensions.x * 0.5))
        for lod in range(3):
            rest_detail, signal_detail = wing_detail_patches(
                spec, pivot_index, source_objects, lod)
            section_meshes = []
            for zone in ("Armor", "Rest", "Signal"):
                chosen = [obj for obj in children if wing_zone(obj.name) == zone]
                vertices, faces, face_slots = collect_zone_geometry(
                    chosen, [WING_AXIS @ obj.matrix_local for obj in chosen])
                patches = rest_detail if zone == "Rest" else (
                    signal_detail if zone == "Signal" else [])
                ranges = append_patches(vertices, faces, face_slots, patches, WING_AXIS)
                obj, overrides = build_zone_object(
                    frame + "_" + section + zone + "_LOD" + str(lod),
                    vertices, faces, face_slots, ranges, collection)
                obj["lod_level"] = lod
                section_meshes.append((obj.data, overrides))
            bake_section_channels(section_meshes, lod, scorch_centers)

    collection["geometry_authority"] = SOURCE_BLEND
    collection["physical_wing_count"] = 2 if frame == "Heavy" else 4
    collection["team_geometry"] = "neutral"
    return collection


def export_collection(collection, path):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in collection.objects:
        if obj.type == "MESH":
            obj.select_set(True)
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_UNITS",
        object_types={"MESH"},
        use_mesh_modifiers=True,
        mesh_smooth_type="FACE",
        colors_type="SRGB",
        use_tspace=True,
        add_leaf_bones=False,
        bake_anim=False,
        axis_forward="-Z",
        axis_up="Y",
    )


os.makedirs(OUTPUT_DIR, exist_ok=True)
bpy.ops.wm.open_mainfile(filepath=SOURCE_BLEND)
bpy.context.scene.frame_set(24)
source_objects = list(bpy.data.objects)

scene = bpy.context.scene
scene.unit_settings.system = "METRIC"
scene.unit_settings.length_unit = "METERS"
root = bpy.data.collections.new("JET_HARDWARE_APPROVED_PRODUCTION_V3")
scene.collection.children.link(root)

collections = {}
for frame, spec in SPECS.items():
    collections[frame] = build_class(frame, spec, source_objects, root)

strip_source_scene(source_objects, root)

scene["production_version"] = "JetHardwareApprovedV3"
scene["geometry_authority"] = SOURCE_BLEND
scene["lod0_decimation"] = "forbidden"
bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)

for frame, collection in collections.items():
    export_collection(collection, os.path.join(OUTPUT_DIR, f"JetHardwareV3_{frame}.fbx"))

print("EXPORTED_APPROVED_V3", OUTPUT_BLEND)
