"""Build twenty deterministic Armory Salvage Program Disc Launcher chassis.

The authored design contract lives in:
  docs/art/SPINFUSOR_KITBASH_20_DESIGN_MATRIX.md

Usage:
  blender -b Tools/blender/spinfusor-ingame-rigged.blend \
    -P Tools/blender/build_spinfusor_kitbash20.py -- 0
"""

import math
import sys
from pathlib import Path

import bpy
from mathutils import Vector


ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "Tools" / "blender"))
import build_spinfusor_heritage_variants as base


SOURCE_DIR = ROOT / "Tools" / "blender" / "generated" / "spinfusor_kitbash20"
MODEL_DIR = ROOT / "Assets" / "Resources" / "Weapons" / "SpinfusorCustomization" / "Models"
PREVIEW_DIR = ROOT / "Artifacts" / "concepts" / "spinfusor-kitbash20"

CHAINGUN = "Tools/blender/chaingun-locked.blend"
MORTAR = "Tools/blender/mortar-locked.blend"
GRENADE = "Tools/blender/viperfang-grenade-launcher.blend"
LASER = "Tools/blender/renegade-laser-rifle-locked.blend"
SNIPER = "Tools/blender/sci-fi-sniper-locked.blend"
PLASMA = "Tools/blender/plasma-gun-locked.blend"


VARIANTS = (
    ("Rotorjack", "ROTOR", "ROTORJACK"),
    ("CycloneRelay", "ROTOR", "CYCLONE RELAY"),
    ("SixfoldCradle", "ROTOR", "SIXFOLD CRADLE"),
    ("GyreSentinel", "ROTOR", "GYRE SENTINEL"),
    ("BreachBell", "SIEGE", "BREACH BELL"),
    ("BombardCrown", "SIEGE", "BOMBARD CROWN"),
    ("SiegeLantern", "SIEGE", "SIEGE LANTERN"),
    ("RepulsorYoke", "SIEGE", "REPULSOR YOKE"),
    ("Longwatch", "PRECISION", "LONGWATCH"),
    ("Needlepoint", "PRECISION", "NEEDLEPOINT"),
    ("Rangefinder", "PRECISION", "RANGEFINDER"),
    ("TwinDatum", "PRECISION", "TWIN DATUM"),
    ("IonLoom", "FLUX", "ION LOOM"),
    ("PlasmaMantle", "FLUX", "PLASMA MANTLE"),
    ("ArcCasket", "FLUX", "ARC CASKET"),
    ("HelixBridge", "FLUX", "HELIX BRIDGE"),
    ("ArsenalZero", "FLAGSHIP", "ARSENAL ZERO"),
    ("Sunhammer", "FLAGSHIP", "SUNHAMMER"),
    ("TalonCircuit", "FLAGSHIP", "TALON CIRCUIT"),
    ("ConcordForge", "FLAGSHIP", "CONCORD FORGE"),
)


def args():
    if "--" not in sys.argv:
        raise RuntimeError("Expected a variant index after --")
    values = sys.argv[sys.argv.index("--") + 1:]
    if len(values) != 1:
        raise RuntimeError("Expected exactly one variant index")
    index = int(values[0])
    if index < 0 or index >= len(VARIANTS):
        raise RuntimeError("Variant index out of range: %s" % index)
    return index


def donor(path, source, name, location, dimensions, category, rotation=(0, 0, 0), parent=None):
    # Imported weapon pieces can carry stale dependency-graph transforms from their
    # source scene. Normalize them in world space before attaching them to the moving
    # top rail; otherwise Blender may preserve the source matrix rather than the
    # authored socket position.
    obj = base.append_donor(path, source, name, location, dimensions, category,
                            rotation, None)
    if obj.animation_data:
        obj.animation_data_clear()
    obj.constraints.clear()
    obj.parent = None
    obj.rotation_mode = "XYZ"
    obj.rotation_euler = rotation
    obj.location = location
    bpy.context.view_layer.update()
    current = obj.dimensions.copy()
    obj.scale.x *= dimensions[0] / max(current.x, .0001)
    obj.scale.y *= dimensions[1] / max(current.y, .0001)
    obj.scale.z *= dimensions[2] / max(current.z, .0001)
    bpy.context.view_layer.update()
    base.active(obj)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    obj.location = location
    bpy.context.view_layer.update()
    # Several legacy gun meshes use a modeling origin far outside the visible part.
    # Center the actual evaluated bounds on the hardpoint, not the inherited origin.
    corners = [obj.matrix_world @ Vector(corner) for corner in obj.bound_box]
    bounds_center = sum(corners, Vector()) / len(corners)
    obj.location += Vector(location) - bounds_center
    bpy.context.view_layer.update()
    if parent:
        base.parent_preserve(obj, parent)
        bpy.context.view_layer.update()
    return obj


def cap(name, x, y, z, radius, depth=0.12, category="SF_Accent", parent=None):
    return base.cylinder(name, (x, y, z), radius, depth, category, parent=parent)


def side_box(name, location, dimensions, category, parent=None, edge=0.045):
    for side in (-1, 1):
        base.box("%s_%s" % (name, "L" if side < 0 else "R"),
                 (location[0], side * location[1], location[2]), dimensions,
                 category, parent=parent, edge=edge)


def side_donor(path, source, name, location, dimensions, category,
               rotation=(0, 0, 0), parent=None):
    for side in (-1, 1):
        donor(path, source, "%s_%s" % (name, "L" if side < 0 else "R"),
              (location[0], side * location[1], location[2]), dimensions,
              category, rotation, parent)


def side_cylinder(name, location, radius, depth, category, parent=None):
    for side in (-1, 1):
        base.cylinder("%s_%s" % (name, "L" if side < 0 else "R"),
                      (location[0], side * location[1], location[2]), radius,
                      depth, category, parent=parent)


def bridge(name, x, z, length, width=0.42, height=0.20, category="SF_Secondary"):
    return base.box(name, (x, 0, z), (length, width, height), category,
                    parent=base.top_root())


def wedge(name, profile, half_depth, category, parent=None):
    return base.prism(name, profile, half_depth, category, parent=parent)


def world_y(obj, value):
    matrix = obj.matrix_world.copy()
    matrix.translation.y = value
    obj.matrix_world = matrix
    bpy.context.view_layer.update()
    return obj


def ring(name, x, major, minor, category, parent=None):
    return base.torus(name, (x, 0, 1.40), major, minor, category, parent=parent)


def tag_all(slug, family, label):
    for obj in bpy.context.scene.objects:
        obj["spinfusor_variant"] = slug
        obj["spinfusor_family"] = family
        obj["spinfusor_design"] = label
        obj["attachment_grammar"] = "A_RECEIVER|B_BRIDGE|C_FORK|D_SIDE_RAILS|E_DISC_COLLAR"
    bpy.context.scene["spinfusor_variant"] = slug
    bpy.context.scene["spinfusor_family"] = family
    bpy.context.scene["spinfusor_design"] = label


def build(index):
    slug, family, label = VARIANTS[index]
    rail = base.top_root()

    # ROTOR FAMILY ---------------------------------------------------------
    if index == 0:  # Rotorjack: stepped bearing tunnel and captured cheeks.
        donor(CHAINGUN, "ChaingunStationaryBearing", "KB_ROTORJACK_BEARING",
              (0.75, 0, 1.40), (0.32, 1.50, 1.50), "SF_Metal", (0, math.pi / 2, 0))
        donor(CHAINGUN, "AnimationRing", "KB_ROTORJACK_RELAY",
              (-0.05, 0, 1.40), (0.30, 1.28, 1.28), "SF_Accent", (0, math.pi / 2, 0))
        base.cylinder("KB_ROTORJACK_SOCKET", (-0.82, 0, 1.40), .72, 1.55, "SF_Secondary")
        side_box("KB_ROTORJACK_CHEEK", (-0.20, .72, 1.40), (2.75, .18, 1.05), "SF_Body")
        bridge("KB_ROTORJACK_KEY", -.15, 2.31, 3.10, .34, .18, "SF_Glow")

    elif index == 1:  # Cyclone Relay: bookended carrier discs and keyed nose.
        donor(CHAINGUN, "ChaingunOuterCarrierDisc", "KB_CYCLONE_REAR_DISC",
              (0.42, 0, 1.40), (.16, 1.63, 1.63), "SF_Accent", (0, math.pi / 2, 0))
        donor(CHAINGUN, "ChaingunOuterCarrierDisc", "KB_CYCLONE_FRONT_DISC",
              (2.72, 0, 1.40), (.16, 1.63, 1.63), "SF_Accent", (0, math.pi / 2, 0))
        donor(CHAINGUN, "ChaingunOuterRotor", "KB_CYCLONE_DRUM",
              (1.57, 0, 1.40), (2.35, 1.20, 1.20), "SF_Metal", (0, math.pi / 2, 0))
        wedge("KB_CYCLONE_NOSE_KEY", [(2.66, .82), (3.86, .65), (4.68, 1.40),
              (3.86, 2.15), (2.66, 1.98)], .34, "SF_Secondary")
        bridge("KB_CYCLONE_SPINE", -.55, 2.37, 4.30, .36, .18, "SF_Glow")

    elif index == 2:  # Sixfold Cradle: open cage pinned by side collars.
        donor(CHAINGUN, "ChaingunOuterCage", "KB_SIXFOLD_CAGE",
              (.20, 0, 2.22), (4.45, .72, .68), "SF_Metal", parent=rail)
        side_donor(MORTAR, "MortarDonorMechanism.018", "KB_SIXFOLD_PIN",
                   (-.15, .70, 1.55), (.50, .24, .50), "SF_Accent", (0, math.pi / 2, 0))
        for side in (-1, 1):
            for x in (-1.65, 1.35):
                world_y(wedge("KB_SIXFOLD_GUSSET_%s_%s" % (side, x),
                        [(x-.38, 1.62), (x+.38, 1.62), (x+.58, 2.18), (x-.58, 2.18)],
                        .10, "SF_Secondary", rail), side * .48)
        ring("KB_SIXFOLD_LOCKRING", 1.74, 1.57, .08, "SF_Glow")

    elif index == 3:  # Gyre Sentinel: armored receiver and broad disc guard.
        donor(CHAINGUN, "Cube.003", "KB_GYRE_RECEIVER",
              (-2.35, 0, 1.45), (3.55, 1.12, 1.70), "SF_Body")
        donor(CHAINGUN, "ChaingunOuterCarrierDisc", "KB_GYRE_GUARD",
              (1.82, 0, 1.40), (.22, 2.10, 2.10), "SF_Metal", (0, math.pi / 2, 0))
        wedge("KB_GYRE_STEP", [(-3.95, 1.88), (-3.20, 2.46), (.55, 2.46),
              (1.36, 2.04), (-.20, 1.84)], .39, "SF_Secondary", rail)
        side_box("KB_GYRE_CAPTURE", (.55, .73, 1.46), (2.20, .18, .54), "SF_Accent")

    # SIEGE FAMILY ---------------------------------------------------------
    elif index == 4:  # Breach Bell: chamber cup and paired pressure bottles.
        donor(GRENADE, "GrenadeChamberTransition", "KB_BREACH_CHAMBER",
              (3.12, 0, 1.40), (1.55, 1.38, 1.38), "SF_Metal", (0, math.pi / 2, 0))
        side_donor(GRENADE, "GrenadeBarrel", "KB_BREACH_BOTTLE",
                   (-.65, .72, 1.05), (3.35, .42, .42), "SF_Secondary", (0, math.pi / 2, 0))
        for side in (-1, 1):
            for x in (-2.25, .95):
                cap("KB_BREACH_CAP_%s_%s" % (side, x), x, side*.72, 1.05, .28, .13, "SF_Accent")
        base.box("KB_BREACH_UPPER_SOCKET", (3.18, 0, 2.04),
                 (1.70, .90, .34), "SF_Body")
        base.box("KB_BREACH_LOWER_SOCKET", (3.18, 0, .76),
                 (1.70, .90, .30), "SF_Secondary")

    elif index == 5:  # Bombard Crown: concentric stepped recoil collars.
        for x, source, size, role in ((-.85, "MortarDonorMechanism.015", 1.18, "SF_Metal"),
                                      (.18, "MortarDonorMechanism.022", 1.40, "SF_Accent"),
                                      (1.20, "MortarDonorMechanism.004", 1.62, "SF_Metal")):
            donor(MORTAR, source, "KB_BOMBARD_%s" % source.split('.')[-1],
                  (x, 0, 1.40), (.30, size, size), role, (0, math.pi / 2, 0))
        for side in (-1, 1):
            world_y(wedge("KB_BOMBARD_CROWN_%s" % side,
                    [(-1.45, 1.80), (-.80, 2.62), (1.80, 2.62), (2.42, 1.86)],
                    .11, "SF_Body", rail), side * .40)
        bridge("KB_BOMBARD_RIDGE", .42, 2.72, 3.0, .20, .12, "SF_Glow")

    elif index == 6:  # Siege Lantern: box-protected luminous collar.
        donor(GRENADE, "GrenadeLauncherBody", "KB_LANTERN_HOOD",
              (-.10, 0, 2.30), (4.00, .98, .70), "SF_Body", parent=rail)
        donor(MORTAR, "MortarDonorMechanism.012", "KB_LANTERN_CORE",
              (.58, 0, 1.40), (.52, 1.34, 1.34), "SF_Glow", (0, math.pi / 2, 0))
        side_box("KB_LANTERN_POST", (.25, .59, 1.82), (.42, .18, 1.25), "SF_Accent", rail)
        bridge("KB_LANTERN_LID", -.10, 2.68, 4.25, 1.10, .14, "SF_Metal")
        base.cylinder("KB_LANTERN_REAR_SOCKET", (-1.75, 0, 1.40), .67, 1.16, "SF_Secondary")

    elif index == 7:  # Repulsor Yoke: broad load-bearing side arms.
        side_donor(MORTAR, "RepulzerShot:RepulzerShot:Gun", "KB_REPULSOR_ARM",
                   (.15, .62, 1.42), (6.80, .30, .62), "SF_Body")
        donor(MORTAR, "MortarDonorMechanism.014", "KB_REPULSOR_COLLAR",
              (1.62, 0, 1.40), (.35, 1.58, 1.58), "SF_Metal", (0, math.pi / 2, 0))
        side_box("KB_REPULSOR_REAR_SOCKET", (-2.85, .62, 1.42), (1.10, .46, .86), "SF_Secondary")
        side_box("KB_REPULSOR_FRONT_KEY", (2.60, .62, 1.42), (.95, .46, .76), "SF_Accent")
        bridge("KB_REPULSOR_CROSSBAR", -.15, 2.35, 4.80, .34, .20, "SF_Metal")

    # PRECISION FAMILY -----------------------------------------------------
    elif index == 8:  # Longwatch: disciplined layered receiver/barrel/scope.
        donor(SNIPER, "bodyMain_low", "KB_LONGWATCH_RECEIVER",
              (-2.45, 0, 1.36), (2.95, .86, .92), "SF_Body")
        donor(SNIPER, "pew_low", "KB_LONGWATCH_BARREL_SHELL",
              (.65, 0, 2.23), (5.15, .46, .46), "SF_Metal", parent=rail)
        donor(SNIPER, "scope24_low", "KB_LONGWATCH_SCOPE",
              (-.15, 0, 2.66), (2.20, .32, .32), "SF_Accent", parent=rail)
        for x in (-1.25, .95):
            base.box("KB_LONGWATCH_SADDLE_%s" % x, (x, 0, 2.36), (.34, .58, .42), "SF_Secondary", parent=rail)
        bridge("KB_LONGWATCH_DATUM", .55, 2.56, 5.35, .10, .08, "SF_Glow")

    elif index == 9:  # Needlepoint: thin laser datum and captured stabilizers.
        donor(LASER, "LaserBarrel", "KB_NEEDLE_DATUM",
              (.25, 0, 2.52), (7.30, .12, .12), "SF_Metal", (0, 0, math.pi/2), rail)
        side_donor(LASER, "Body5", "KB_NEEDLE_STABILIZER",
                   (-.15, .63, 1.46), (4.15, .22, .52), "SF_Secondary", (0, 0, math.pi/2))
        side_box("KB_NEEDLE_REAR_SOCKET", (-2.05, .63, 1.46), (.72, .34, .70), "SF_Body")
        side_box("KB_NEEDLE_FRONT_SOCKET", (1.78, .63, 1.46), (.72, .34, .70), "SF_Accent")
        for x in (-2.35, 2.65):
            base.box("KB_NEEDLE_SIGHT_CLAMP_%s" % x, (x, 0, 2.46), (.24, .40, .34), "SF_Accent", parent=rail)

    elif index == 10:  # Rangefinder: sensor-forward housing and recessed optic.
        donor(SNIPER, "piperino3_low", "KB_RANGE_HOUSING",
              (2.25, 0, 1.65), (3.50, .72, .86), "SF_Secondary")
        donor(SNIPER, "scope9_low", "KB_RANGE_SCOPE",
              (-.45, 0, 2.54), (2.35, .36, .36), "SF_Glow", (0, math.pi/2, 0), rail)
        side_donor(SNIPER, "frontDet_low", "KB_RANGE_CLAMP",
                   (.20, .47, 2.42), (.54, .16, .48), "SF_Accent", parent=rail)
        wedge("KB_RANGE_TRAY", [(-2.35, 2.24), (-1.85, 2.74), (1.40, 2.74),
              (2.10, 2.24)], .34, "SF_Body", rail)
        side_box("KB_RANGE_NOSE_KEY", (3.44, .48, 1.60), (.65, .22, .72), "SF_Metal")

    elif index == 11:  # Twin Datum: parallel beams locked to a center spine.
        side_donor(LASER, "Body5", "KB_TWIN_BEAM",
                   (-.25, .67, 1.58), (4.25, .24, .46), "SF_Secondary", (0, 0, math.pi/2))
        donor(SNIPER, "piperino2_low", "KB_TWIN_SPINE",
              (.10, 0, 2.38), (6.55, .34, .30), "SF_Metal", parent=rail)
        for x in (-2.15, 1.95):
            side_box("KB_TWIN_BRIDGE_%s" % x, (x, .43, 1.96), (.38, .68, .72), "SF_Accent", rail)
        bridge("KB_TWIN_GLOW_DATUM", .10, 2.58, 5.55, .08, .07, "SF_Glow")

    # FLUX FAMILY ----------------------------------------------------------
    elif index == 12:  # Ion Loom: long energy spine through winding housings.
        donor(PLASMA, "Cylinder.015", "KB_ION_SPINE",
              (.10, 0, 2.34), (6.50, .30, .30), "SF_Glow", parent=rail)
        side_donor(PLASMA, "Cube.007", "KB_ION_WINDER",
                   (-.25, .64, 1.45), (1.35, .42, 1.02), "SF_Secondary")
        for side in (-1, 1):
            for x in (-1.00, .50):
                cap("KB_ION_COLLAR_%s_%s" % (side, x), x, side*.64, 1.45, .34, .15, "SF_Accent")
        bridge("KB_ION_LOOM_CASE", .10, 2.49, 6.85, .58, .16, "SF_Metal")

    elif index == 13:  # Plasma Mantle: faceted rear shell feeding a round reactor.
        donor(PLASMA, "Cube.002", "KB_MANTLE_SHELL",
              (-2.30, 0, 1.54), (3.25, 1.18, 1.72), "SF_Body")
        donor(PLASMA, "Cylinder.009", "KB_MANTLE_REACTOR",
              (.55, 0, 1.40), (1.85, 1.35, 1.35), "SF_Metal", (0, math.pi/2, 0))
        wedge("KB_MANTLE_THROAT", [(-1.20, .70), (-.35, .90), (.55, 1.10),
              (.55, 1.70), (-.35, 1.98), (-1.20, 2.12)], .48, "SF_Secondary")
        ring("KB_MANTLE_REACTOR_LOCK", 1.05, .75, .10, "SF_Accent")
        bridge("KB_MANTLE_CONDUIT", -.65, 2.50, 4.30, .12, .09, "SF_Glow")

    elif index == 14:  # Arc Casket: sealed service lid and dual ring clamps.
        donor(PLASMA, "Cube.014", "KB_ARC_CASKET",
              (-.20, 0, 2.24), (5.25, .92, .82), "SF_Body", parent=rail)
        donor(PLASMA, "Torus.005", "KB_ARC_REAR_CLAMP",
              (.85, 0, 1.40), (.20, 1.72, 1.72), "SF_Metal", (0, math.pi/2, 0))
        donor(PLASMA, "Torus.006", "KB_ARC_FRONT_CLAMP",
              (2.45, 0, 1.40), (.20, 1.72, 1.72), "SF_Accent", (0, math.pi/2, 0))
        for x in (-2.10, 1.75):
            side_box("KB_ARC_LATCH_%s" % x, (x, .48, 2.20), (.34, .18, .42), "SF_Accent", rail)
        bridge("KB_ARC_SEAM", -.20, 2.68, 4.65, .09, .06, "SF_Glow")

    elif index == 15:  # Helix Bridge: paired capacitors and explicit circuit.
        side_donor(PLASMA, "Cylinder.013", "KB_HELIX_CAPACITOR",
                   (-.10, .70, 1.34), (4.85, .42, .52), "SF_Metal")
        donor(PLASMA, "Cube.019", "KB_HELIX_BRIDGE",
              (-.10, 0, 2.28), (5.45, .70, .54), "SF_Secondary", parent=rail)
        for side in (-1, 1):
            for x in (-2.15, 1.95):
                cap("KB_HELIX_COLLAR_%s_%s" % (side, x), x, side*.70, 1.34, .34, .14, "SF_Accent")
            base.box("KB_HELIX_RISER_%s" % side, (1.72, side*.48, 1.82),
                     (.34, .30, 1.14), "SF_Body", parent=rail)
        bridge("KB_HELIX_CIRCUIT", -.10, 2.55, 4.85, .08, .08, "SF_Glow")

    # FLAGSHIP FAMILY ------------------------------------------------------
    elif index == 16:  # Arsenal Zero: rotary cradle under precision armor.
        donor(CHAINGUN, "ChaingunOuterCage", "KB_ARSENAL_CRADLE",
              (1.15, 0, 1.40), (2.20, 1.12, .88), "SF_Metal", (0, math.pi/2, 0))
        donor(SNIPER, "bodyBig_low", "KB_ARSENAL_ARMOR",
              (-1.65, 0, 2.22), (4.05, .90, .70), "SF_Body", parent=rail)
        donor(SNIPER, "scope24_low", "KB_ARSENAL_OPTIC",
              (-.80, 0, 2.45), (1.85, .34, .30), "SF_Glow", parent=rail)
        side_box("KB_ARSENAL_CAPTURE", (.45, .70, 1.48), (2.70, .18, .62), "SF_Secondary")
        bridge("KB_ARSENAL_LOCK", -1.65, 2.58, 3.60, .18, .12, "SF_Accent")

    elif index == 17:  # Sunhammer: collar-captured reactor and side reservoirs.
        donor(MORTAR, "MortarDonorMechanism.015", "KB_SUNHAMMER_COLLAR",
              (1.25, 0, 1.40), (.34, 1.72, 1.72), "SF_Accent", (0, math.pi/2, 0))
        side_donor(PLASMA, "Cylinder.009", "KB_SUNHAMMER_RESERVOIR",
                   (-.65, .73, 1.32), (3.55, .46, .60), "SF_Metal")
        donor(PLASMA, "Cube.003", "KB_SUNHAMMER_POWERBLOCK",
              (-2.75, 0, 1.54), (2.25, 1.16, 1.48), "SF_Body")
        wedge("KB_SUNHAMMER_THROAT", [(-1.75, .78), (-.80, .92), (.85, 1.02),
              (1.42, 1.40), (.85, 1.82), (-.80, 2.08), (-1.75, 2.20)], .48, "SF_Secondary")
        bridge("KB_SUNHAMMER_HEATLINE", -.45, 2.44, 4.75, .12, .08, "SF_Glow")

    elif index == 18:  # Talon Circuit: forked chamber around a precision datum.
        donor(GRENADE, "GrenadeChamberTransition", "KB_TALON_CHAMBER",
              (2.95, 0, 1.40), (1.65, 1.52, 1.52), "SF_Metal", (0, math.pi/2, 0))
        donor(LASER, "LaserBarrel", "KB_TALON_DATUM",
              (.20, 0, 2.48), (7.25, .12, .12), "SF_Glow", (0, 0, math.pi/2), rail)
        side_donor(LASER, "Body5", "KB_TALON_RAIL",
                   (-.20, .68, 1.62), (4.20, .22, .46), "SF_Secondary", (0, 0, math.pi/2))
        for side in (-1, 1):
            wedge("KB_TALON_FORK_%s" % side,
                  [(2.15, 1.04), (3.35, .92), (4.10, 1.38), (3.35, 1.88), (2.15, 1.78)],
                  .13, "SF_Body").location.y = side * .43
        side_box("KB_TALON_REAR_KEY", (-2.70, .68, 1.62), (.78, .34, .76), "SF_Accent")

    else:  # Concord Forge: three systems nested around one axis.
        donor(CHAINGUN, "AnimationRing", "KB_CONCORD_OUTER_RING",
              (1.38, 0, 1.40), (.28, 1.82, 1.82), "SF_Metal", (0, math.pi/2, 0))
        donor(MORTAR, "MortarDonorMechanism.012", "KB_CONCORD_INNER_RING",
              (.88, 0, 1.40), (.34, 1.42, 1.42), "SF_Accent", (0, math.pi/2, 0))
        donor(SNIPER, "piperino_low", "KB_CONCORD_SPINE",
              (-.10, 0, 2.40), (6.75, .34, .30), "SF_Metal", parent=rail)
        for side in (-1, 1):
            for x in (-2.15, .05, 2.25):
                world_y(wedge("KB_CONCORD_GUSSET_%s_%s" % (side, x),
                        [(x-.34, 1.68), (x+.34, 1.68), (x+.52, 2.34), (x-.52, 2.34)],
                        .10, "SF_Secondary", rail), side * .44)
        wedge("KB_CONCORD_RECEIVER", [(-3.85, 1.20), (-3.35, 2.18), (-1.70, 2.24),
              (-1.22, 1.45), (-1.80, 1.02)], .36, "SF_Body")
        bridge("KB_CONCORD_CREASE", -.10, 2.62, 5.85, .10, .07, "SF_Glow")

    tag_all(slug, family, label)
    return slug, family, label


def render_preview(path):
    base.render_preview(path)


def main():
    index = args()
    SOURCE_DIR.mkdir(parents=True, exist_ok=True)
    MODEL_DIR.mkdir(parents=True, exist_ok=True)
    PREVIEW_DIR.mkdir(parents=True, exist_ok=True)
    base.MATERIALS = {name: base.material(name) for name in base.COLORS}
    base.clean_animation()
    base.classify_base()
    slug, family, label = build(index)
    bpy.context.scene.frame_set(0)
    blend_path = SOURCE_DIR / ("SpinfusorModel_%s.blend" % slug)
    fbx_path = MODEL_DIR / ("SpinfusorModel_%s.fbx" % slug)
    preview_path = PREVIEW_DIR / ("%02d_%s.png" % (index + 11, slug))
    bpy.ops.wm.save_as_mainfile(filepath=str(blend_path))
    base.export_fbx(fbx_path)
    render_preview(preview_path)
    print("BUILT", slug, family, blend_path, fbx_path, preview_path)


if __name__ == "__main__":
    main()
