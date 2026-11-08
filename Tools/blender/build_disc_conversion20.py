"""Build twenty complete disc guns from twenty different receiver foundations.

The visible Spinfusor body is deleted before construction. Only DiscProjectile and
DiscTopRailRecoil survive as runtime contract nodes.

Usage:
  blender -b Tools/blender/spinfusor-ingame-rigged.blend \
    -P Tools/blender/build_disc_conversion20.py -- 0
"""

import math
import subprocess
import sys
import tempfile
from pathlib import Path

import bpy
from mathutils import Vector


ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "Tools" / "blender"))
import build_spinfusor_heritage_variants as base


SOURCE_DIR = ROOT / "Tools" / "blender" / "generated" / "disc_conversion20"
MODEL_DIR = ROOT / "Assets" / "Resources" / "Weapons" / "SpinfusorCustomization" / "Models"
PREVIEW_DIR = ROOT / "Artifacts" / "concepts" / "disc-conversion20"

CHAINGUN = "Tools/blender/chaingun-locked.blend"
GRENADE = "Tools/blender/viperfang-grenade-launcher.blend"
MORTAR = "Tools/blender/mortar-locked.blend"
PLASMA = "Tools/blender/plasma-gun-locked.blend"
LASER = "Tools/blender/renegade-laser-rifle-locked.blend"
SNIPER = "Tools/blender/sci-fi-sniper-locked.blend"

ROLES = ["SF_Body", "SF_Secondary", "SF_Metal", "SF_Accent", "SF_Polymer"]

# One visibly different source gun per chassis. The M4 is exported to OBJ through
# Unity because its legacy FBX 6.1 encoding is not readable by current Blender.
# All other FBXs are normalized through Assimp to avoid importer-specific cameras,
# lights and armature baggage before the receiver is joined and puzzle-fit.
EXTERNAL_SOURCES = (
    ("Assets/Content/Weapons/LockedModels/chaingun.fbx", "Chaingun", None),
    ("Assets/Content/Weapons/LockedModels/grenade-launcher.fbx", "Grenade launcher", None),
    ("Assets/Content/Weapons/LockedModels/laser-rifle.fbx", "Laser rifle", None),
    ("Assets/Content/Weapons/LockedModels/mortar.fbx", "Mortar", None),
    ("Assets/Content/Weapons/LockedModels/plasma-gun.fbx", "Plasma gun", None),
    ("Assets/Content/Weapons/LockedModels/Replacements/chaingun-casing.fbx", "Chaingun casing", None),
    ("Assets/Content/Weapons/LockedModels/Replacements/cybertron-cannon.fbx", "Cybertron cannon", None),
    ("Assets/Content/Weapons/LockedModels/Replacements/heavy-assault-rifle.fbx", "Heavy assault rifle", None),
    ("Assets/Content/Weapons/LockedModels/Replacements/milkor-mgl.fbx", "Milkor MGL", None),
    ("Assets/Content/Weapons/LockedModels/Replacements/nemesis-sniper-rifle.fbx", "Nemesis sniper rifle", None),
    ("Assets/Content/Weapons/LockedModels/Swaps/PlasmaRifle/PlasmaRifle/plasma-rifle/source/gun.fbx", "Plasma rifle swap", None),
    ("Tools/blender/generated/source_cache/WFX_Demo_M4.obj", "M4", None),
    ("Assets/ThirdParty/FPSSample/Models/Weapons/Terraformer_Weapon_A_1P.fbx", "Terraformer rifle", None),
    ("Assets/ThirdParty/FPSSample/Models/Weapons/Terraformer_Weapon_A_1P--Sniper.fbx", "Terraformer sniper", None),
    ("Assets/ThirdParty/Weapons/retro-proj/retro-proj.fbx", "Retro projector", None),
    ("Assets/ThirdParty/Weapons/sci-fi-gun/Sci-fi Gun.fbx", "Open-frame sci-fi rifle", None),
    ("Assets/ThirdParty/Weapons/sci-fi-plasma-gun-manny-ruiz/Green_Gun.fbx", "Green plasma rifle", None),
    ("Assets/ThirdParty/Weapons/scifi-futuristic-gun-weapon-3d-model/Scifi-Gun.fbx", "Futuristic sci-fi rifle", None),
    ("Assets/Resources/Structures/Turrets/rocket turret and machine gun turret.fbx", "Rocket turret receiver", ("=rocket launcher 1", "=cap 1", "=rocket 1")),
    ("Assets/Resources/Structures/Turrets/rocket turret and machine gun turret.fbx", "Machine turret receiver", ("=treasury 1", "=trunk 1")),
)

VARIANTS = (
    ("AxialRuptor", "ROTARY", "AXIAL RUPTOR"),
    ("Cagecaster", "ROTARY", "CAGECASTER"),
    ("RotorHalo", "ROTARY", "ROTOR HALO"),
    ("Bristleback", "ROTARY", "BRISTLEBACK"),
    ("ViperDisc", "BREACH", "VIPER DISC"),
    ("Chamberwing", "BREACH", "CHAMBERWING"),
    ("ReboundCarbine", "BREACH", "REBOUND CARBINE"),
    ("Copperhead", "BREACH", "COPPERHEAD"),
    ("RepulsorHowl", "SIEGE", "REPULSOR HOWL"),
    ("CrownMortar", "SIEGE", "CROWN MORTAR"),
    ("BastionArc", "SIEGE", "BASTION ARC"),
    ("FluxCarbine", "FLUX", "FLUX CARBINE"),
    ("TwinSun", "FLUX", "TWIN SUN"),
    ("PhaseLoom", "FLUX", "PHASE LOOM"),
    ("ArcFoundry", "FLUX", "ARC FOUNDRY"),
    ("NeedleDisc", "BEAM", "NEEDLE DISC"),
    ("PrismRail", "BEAM", "PRISM RAIL"),
    ("LatticeBurner", "BEAM", "LATTICE BURNER"),
    ("LongshotHalo", "PRECISION", "LONGSHOT HALO"),
    ("MeridianBreaker", "PRECISION", "MERIDIAN BREAKER"),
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


def strip_spinfusor():
    disc = bpy.data.objects.get("DiscProjectile")
    rail = bpy.data.objects.get("DiscTopRailRecoil")
    if disc is None or rail is None:
        raise RuntimeError("Source contract nodes missing")
    disc_world = disc.matrix_world.copy()
    rail_world = rail.matrix_world.copy()
    disc.parent = None
    rail.parent = None
    disc.matrix_world = disc_world
    rail.matrix_world = rail_world
    for obj in tuple(bpy.context.scene.objects):
        if obj not in {disc, rail}:
            bpy.data.objects.remove(obj, do_unlink=True)
    rail.name = "DiscTopRailRecoil"
    disc.name = "DiscProjectile"
    return disc, rail


def multi_assign(obj, roles):
    authored = [polygon.material_index for polygon in obj.data.polygons]
    obj.data.materials.clear()
    for role in roles:
        obj.data.materials.append(base.MATERIALS[role])
    for polygon, source_index in zip(obj.data.polygons, authored):
        polygon.material_index = source_index % len(roles)


def donor(path, source_name, name, location, dimensions, roles=ROLES,
          rotation=(0, 0, 0), parent=None):
    source_path = ROOT / path
    with bpy.data.libraries.load(str(source_path), link=False) as (source, target):
        target.objects = [source_name] if source_name in source.objects else []
        loaded = target.objects
    if not loaded or loaded[0] is None:
        raise RuntimeError("Missing donor %s in %s" % (source_name, source_path))
    obj = loaded[0]
    bpy.context.scene.collection.objects.link(obj)
    obj.name = name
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
    corners = [obj.matrix_world @ Vector(corner) for corner in obj.bound_box]
    center = sum(corners, Vector()) / len(corners)
    obj.location += Vector(location) - center
    multi_assign(obj, roles)
    base.bevel(obj, min(dimensions) * .04, 2)
    bpy.context.view_layer.update()
    if parent:
        base.parent_preserve(obj, parent)
        bpy.context.view_layer.update()
    obj["kitbash_source"] = path + "::" + source_name
    obj["receiver_foundation"] = name.startswith("FOUNDATION_")
    return obj


def external_foundation(index, name, location, dimensions, roles=ROLES):
    """Import, join and normalize one complete external gun as the receiver datum."""
    source_rel, source_label, selector = EXTERNAL_SOURCES[index]
    source_path = ROOT / source_rel
    if not source_path.exists():
        raise RuntimeError("Missing external gun source: %s" % source_path)

    before = set(bpy.context.scene.objects)
    if source_path.suffix.lower() == ".obj":
        bpy.ops.wm.obj_import(filepath=str(source_path))
    else:
        cache = Path(tempfile.gettempdir()) / ("disc_conversion_%02d.glb" % (index + 31))
        subprocess.run(
            ["assimp", "export", str(source_path), str(cache), "-f", "glb2"],
            check=True,
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
        )
        bpy.ops.import_scene.gltf(filepath=str(cache))

    imported = [obj for obj in bpy.context.scene.objects if obj not in before]
    meshes = [obj for obj in imported if obj.type == "MESH"]
    if selector:
        lowered = tuple(token.casefold() for token in selector)
        meshes = [
            obj for obj in meshes
            if any(
                obj.name.casefold() == token[1:] if token.startswith("=")
                else token in obj.name.casefold()
                for token in lowered
            )
        ]
    if not meshes:
        raise RuntimeError("No receiver meshes imported from %s" % source_path)

    keep = set(meshes)
    for obj in imported:
        if obj not in keep:
            bpy.data.objects.remove(obj, do_unlink=True)
    for obj in meshes:
        if obj.animation_data:
            obj.animation_data_clear()
        obj.constraints.clear()
        for modifier in tuple(obj.modifiers):
            if modifier.type == "ARMATURE":
                obj.modifiers.remove(modifier)
        world = obj.matrix_world.copy()
        obj.parent = None
        obj.matrix_world = world
        obj.select_set(False)
    bpy.ops.object.select_all(action="DESELECT")
    for obj in meshes:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    bpy.ops.object.join()
    obj = bpy.context.object
    obj.name = name
    if obj.animation_data:
        obj.animation_data_clear()
    obj.constraints.clear()
    base.active(obj)
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    bpy.ops.object.origin_set(type="ORIGIN_GEOMETRY", center="BOUNDS")
    obj.location = (0, 0, 0)

    # Put the source's longest dimension on the weapon X datum. Then ensure the
    # thinner cross-section becomes width and the larger becomes height.
    longest = max(range(3), key=lambda axis: obj.dimensions[axis])
    if longest == 1:
        obj.rotation_euler.z = -math.pi / 2
    elif longest == 2:
        obj.rotation_euler.y = math.pi / 2
    base.active(obj)
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=False)
    if obj.dimensions.y > obj.dimensions.z:
        obj.rotation_euler.x = math.pi / 2
        base.active(obj)
        bpy.ops.object.transform_apply(location=False, rotation=True, scale=False)
    obj.dimensions = dimensions
    base.active(obj)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    obj.location = location
    multi_assign(obj, roles)
    obj["kitbash_source"] = source_rel
    obj["receiver_source_label"] = source_label
    obj["receiver_foundation"] = True
    obj["source_receiver_index"] = index
    return obj


def disc_at(disc, location, diameter=2.30, rotation=(0, 0, 0)):
    disc.parent = None
    disc.rotation_mode = "XYZ"
    disc.rotation_euler = rotation
    bpy.context.view_layer.update()
    largest = max(disc.dimensions.x, disc.dimensions.z, .0001)
    factor = diameter / largest
    disc.scale *= factor
    disc.location = location
    base.active(disc)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    base.assign(disc, "SF_Disc", [
        "SF_Polymer", "SF_Disc", "SF_Disc", "SF_Accent", "SF_Metal",
        "SF_Disc", "SF_Glow", "SF_Polymer", "SF_Disc", "SF_Polymer",
    ])


def side_box(name, x, y, z, dimensions, role, parent=None):
    for side in (-1, 1):
        base.box("%s_%s" % (name, "L" if side < 0 else "R"),
                 (x, side*y, z), dimensions, role, parent=parent)


def side_donor(path, source, name, x, y, z, dimensions, roles=ROLES,
               rotation=(0, 0, 0), parent=None):
    for side in (-1, 1):
        donor(path, source, "%s_%s" % (name, "L" if side < 0 else "R"),
              (x, side*y, z), dimensions, roles, rotation, parent)


def ring(name, x, y, z, major, minor, role="SF_Metal", rotation=(math.pi/2, 0, 0), parent=None):
    return base.torus(name, (x, y, z), major, minor, role, rotation, parent)


def collar(name, x, y, z, radius, depth, role="SF_Accent", rotation=(0, math.pi/2, 0), parent=None):
    return base.cylinder(name, (x, y, z), radius, depth, role, rotation, parent=parent)


def bridge(name, x, z, dimensions, role="SF_Secondary", rail=None):
    return base.box(name, (x, 0, z), dimensions, role, parent=rail)


def throat(name, profile, depth, role="SF_Secondary", parent=None):
    return base.prism(name, profile, depth, role, parent=parent)


def common_grip(family, x=-2.25, z=.32):
    profiles = {
        "ROTARY": [(-2.75, .92), (-1.90, .92), (-2.10, -.18), (-2.72, -.34), (-3.02, .12)],
        "BREACH": [(-2.65, .82), (-1.92, .82), (-2.10, -.12), (-2.68, -.28), (-2.90, .16)],
        "SIEGE": [(-2.86, .92), (-1.96, .92), (-2.12, -.25), (-2.82, -.34), (-3.12, .10)],
        "FLUX": [(-2.70, .82), (-2.00, .82), (-2.18, -.18), (-2.72, -.22), (-2.94, .16)],
        "BEAM": [(-2.68, .78), (-2.05, .78), (-2.18, -.12), (-2.66, -.18), (-2.86, .15)],
    }
    base.prism("%s_FITTED_GRIP" % family, profiles.get(family, profiles["BEAM"]), .32,
               "SF_Polymer")
    base.box("%s_GRIP_TANG" % family, (x, 0, z+.68), (.72, .70, .28), "SF_Metal")


def build_legacy_six_family(index, disc, rail):
    slug, family, label = VARIANTS[index]
    source_rel, source_label, _ = EXTERNAL_SOURCES[index]

    # CHAINGUN FOUNDATIONS -------------------------------------------------
    if index == 0:
        external_foundation(index, "FOUNDATION_AXIAL_CHAINGUN",
                            (-.35, 0, 1.35), (7.15, 1.15, 2.15))
        donor(CHAINGUN, "ChaingunStationaryBearing", "AXIAL_NOSE_BEARING",
              (2.65, 0, 1.38), (.48, 1.45, 1.45), ["SF_Metal", "SF_Accent"], (0, math.pi/2, 0))
        disc_at(disc, (1.82, -.78, 2.12), 2.05)
        side_box("AXIAL_DISC_ARM", 1.82, .53, 2.12, (1.45, .18, .32), "SF_Secondary", rail)
        bridge("AXIAL_DATUM", -.15, 2.55, (5.8, .14, .10), "SF_Glow", rail)
    elif index == 1:
        external_foundation(index, "FOUNDATION_CAGECASTER_GRENADE",
                            (-1.05, 0, 1.34), (5.55, 1.30, 2.05))
        donor(CHAINGUN, "ChaingunOuterCage", "CAGECASTER_FORECAGE",
              (2.30, 0, 1.42), (2.45, 1.20, 1.02), ["SF_Metal", "SF_Secondary"], (0, math.pi/2, 0))
        disc_at(disc, (2.25, 0, 1.42), 1.72)
        base.box("CAGECASTER_THROAT", (.92, 0, 1.42), (1.38, 1.12, 1.08), "SF_Secondary")
        bridge("CAGECASTER_CARRY", -.35, 2.48, (4.2, .42, .22), "SF_Accent", rail)
    elif index == 2:
        external_foundation(index, "FOUNDATION_ROTORHALO_LASER",
                            (-1.00, 0, 1.30), (5.85, 1.16, 1.95))
        donor(CHAINGUN, "ChaingunOuterRotor", "ROTORHALO_AXLE",
              (2.35, 0, 1.38), (2.35, 1.15, 1.15), ["SF_Metal", "SF_Secondary"], (0, math.pi/2, 0))
        donor(CHAINGUN, "ChaingunOuterCarrierDisc", "ROTORHALO_CARRIER",
              (1.35, 0, 1.38), (.18, 1.55, 1.55), ["SF_Accent", "SF_Metal"], (0, math.pi/2, 0))
        disc_at(disc, (1.45, -.86, 1.42), 2.20)
        side_box("ROTORHALO_SIDELOCK", .95, .66, 1.42, (1.45, .22, .56), "SF_Secondary")
    elif index == 3:
        external_foundation(index, "FOUNDATION_BRISTLE_MORTAR",
                            (-.55, 0, 1.14), (6.65, 1.26, 1.72))
        donor(SNIPER, "circles_low", "BRISTLEBACK_COMB",
              (-.15, 0, 2.20), (4.20, .42, .30), ["SF_Metal", "SF_Accent"], parent=rail)
        disc_at(disc, (1.25, -.75, .92), 1.78)
        side_box("BRISTLE_MAG_RAIL", .50, .57, .92, (3.45, .18, .34), "SF_Secondary")
        bridge("BRISTLE_RECESS", -.15, 2.08, (4.55, .60, .20), "SF_Polymer", rail)

    # GRENADE FOUNDATIONS --------------------------------------------------
    elif index == 4:
        external_foundation(index, "FOUNDATION_VIPER_PLASMA",
                            (-.55, 0, 1.32), (6.55, 1.22, 1.92))
        donor(GRENADE, "GrenadeChamberTransition", "VIPER_BREECH",
              (2.55, 0, 1.42), (1.55, 1.48, 1.48), ["SF_Metal", "SF_Accent"], (0, math.pi/2, 0))
        disc_at(disc, (2.45, -.10, 1.42), 1.68)
        side_box("VIPER_CHEEK", 1.85, .61, 1.42, (1.55, .18, .86), "SF_Secondary")
    elif index == 5:
        external_foundation(index, "FOUNDATION_CHAMBERWING_CASING",
                            (-.65, 0, 1.25), (6.25, 1.16, 1.82))
        side_donor(PLASMA, "Cube.007", "CHAMBERWING_CELL", -.40, .76, 1.38,
                   (1.55, .42, 1.10), ["SF_Secondary", "SF_Metal", "SF_Accent"])
        disc_at(disc, (1.62, 0, 2.18), 2.05)
        throat("CHAMBERWING_DOCK", [(.35,1.70),(1.05,2.58),(2.55,2.58),(3.05,1.70)], .48, "SF_Body", rail)
        bridge("CHAMBERWING_SEAM", 1.60, 2.68, (2.35,.12,.08), "SF_Glow", rail)
    elif index == 6:
        external_foundation(index, "FOUNDATION_REBOUND_CYBERTRON",
                            (-.45, 0, 1.30), (6.85, 1.18, 1.82))
        donor(GRENADE, "GrenadeBarrel", "REBOUND_AXLE",
              (2.78, 0, 1.35), (1.05, 1.05, .48), ["SF_Metal", "SF_Accent"], (math.pi/2,0,0))
        disc_at(disc, (1.90, -.66, 1.50), 1.86)
        for x in (1.12, 2.68):
            side_box("REBOUND_LATCH_%s" % x, x, .59, 1.50, (.28,.18,.62), "SF_Accent")
        bridge("REBOUND_TOPCAP", -.35, 2.23, (4.8,.68,.22), "SF_Secondary", rail)
    elif index == 7:
        external_foundation(index, "FOUNDATION_COPPERHEAD_ASSAULT",
                            (-.75, 0, 1.28), (6.00, 1.12, 1.74))
        donor(LASER, "LaserBarrel", "COPPERHEAD_DATUM", (-.05,0,2.30),
              (6.55,.13,.13), ["SF_Glow", "SF_Metal"], (0,0,math.pi/2), rail)
        side_donor(LASER, "Body5", "COPPERHEAD_TENDON", -.20,.68,1.42,
                   (4.30,.22,.44), ["SF_Secondary", "SF_Metal"], (0,0,math.pi/2))
        disc_at(disc, (1.62, -.72, 1.52), 1.92)
        side_box("COPPERHEAD_LOCK", 1.62,.60,1.52, (1.35,.22,.72), "SF_Accent")

    # MORTAR FOUNDATIONS ---------------------------------------------------
    elif index == 8:
        external_foundation(index, "FOUNDATION_HOWL_MILKOR",
                            (-.20,0,1.32), (7.20,1.35,2.05))
        for x, source, size in ((2.10,"MortarDonorMechanism.015",1.55),(2.62,"MortarDonorMechanism.022",1.32)):
            donor(MORTAR, source, "HOWL_COLLAR_%s" % source[-3:], (x,0,1.40),
                  (.32,size,size), ["SF_Metal","SF_Accent"], (0,math.pi/2,0))
        disc_at(disc, (2.35,-.08,1.40), 1.62)
        side_box("HOWL_LOADPATH", .45,.70,1.35, (4.35,.18,.46), "SF_Secondary")
    elif index == 9:
        external_foundation(index, "FOUNDATION_CROWN_NEMESIS",
                            (-.45,0,1.18), (6.75,1.30,1.82))
        for x, source, z in ((-.9,"MortarDonorMechanism.004",2.28),(.15,"MortarDonorMechanism.012",2.42),(1.20,"MortarDonorMechanism.018",2.28)):
            donor(MORTAR, source, "CROWN_%s" % source[-3:], (x,0,z),
                  (.36,.86,.86), ["SF_Metal","SF_Accent"], (0,math.pi/2,0), rail)
        disc_at(disc, (1.52,-.62,.76), 1.68)
        side_box("CROWN_MAGWELL", 1.42,.52,.76, (1.62,.20,.54), "SF_Secondary")
    elif index == 10:
        external_foundation(index, "FOUNDATION_BASTION_PLASMARIFLE",
                            (-.65,0,1.30), (6.20,1.40,1.90))
        donor(CHAINGUN, "ChaingunOuterCarrierDisc", "BASTION_SHIELD",
              (2.42,0,1.40), (.28,2.18,2.18), ["SF_Metal","SF_Secondary"], (0,math.pi/2,0))
        disc_at(disc, (1.68,-.36,1.40), 1.86)
        for x in (-1.15,.15):
            side_box("BASTION_DAMPER_%s" % x, x,.73,1.35, (1.02,.20,.38), "SF_Accent")

    # PLASMA FOUNDATIONS ---------------------------------------------------
    elif index == 11:
        external_foundation(index, "FOUNDATION_FLUX_M4",
                            (-.65,0,1.42), (4.55,1.22,1.72))
        donor(PLASMA, "Cube", "FLUX_FITTED_GRIP", (-2.15,0,.42),
              (1.45,.82,1.42), ["SF_Polymer","SF_Metal","SF_Accent"])
        donor(PLASMA, "Cube.003", "FLUX_FOREBODY", (1.55,0,1.46),
              (2.25,1.04,1.28), ["SF_Secondary","SF_Body","SF_Metal"])
        donor(PLASMA, "Cylinder.009", "FLUX_REACTOR", (2.72,0,1.38),
              (1.12,1.20,1.20), ["SF_Metal","SF_Accent"], (0,math.pi/2,0))
        disc_at(disc, (1.65,-.68,2.05), 1.82)
        side_box("FLUX_JAW", 1.65,.56,2.05, (1.45,.20,.36), "SF_Polymer", rail)
    elif index == 12:
        external_foundation(index, "FOUNDATION_TWINSUN_TERRAFORMER",
                            (-.25,0,1.42), (7.10,1.22,1.76))
        side_donor(PLASMA, "Cylinder.013", "TWINSUN_CAPACITOR", -.25,.72,1.25,
                   (4.85,.38,.46), ["SF_Metal","SF_Accent"])
        disc_at(disc, (1.45,-.58,1.92), 1.72)
        ring("TWINSUN_DOCK",1.45,0,1.92,.93,.10,"SF_Accent")
        bridge("TWINSUN_SEAL", -.25,2.30,(5.75,.62,.20),"SF_Secondary",rail)
    elif index == 13:
        external_foundation(index, "FOUNDATION_PHASELOOM_TERRAFORMER_SNIPER",
                            (-.45,0,1.45), (4.85,1.08,1.42))
        donor(PLASMA, "Cube.007", "PHASE_FITTED_GRIP", (-2.05,0,.42),
              (1.20,.76,1.28), ["SF_Polymer","SF_Metal","SF_Accent"])
        side_donor(PLASMA, "Cylinder.002", "PHASE_SERVICE_POD", -.25,.66,1.18,
                   (3.85,.32,.32), ["SF_Metal","SF_Secondary"])
        donor(PLASMA, "Cylinder.015", "PHASE_SPINE", (-.05,0,2.28),
              (6.40,.30,.30), ["SF_Glow","SF_Metal"], parent=rail)
        donor(PLASMA, "Torus.005", "PHASE_DOCK", (2.30,0,1.42),
              (.22,1.82,1.82), ["SF_Metal","SF_Accent"], (0,math.pi/2,0))
        disc_at(disc, (2.28,-.05,1.42), 1.68)
        side_box("PHASE_LOCK", 1.78,.57,1.42, (.42,.18,.68), "SF_Accent")
    elif index == 14:
        external_foundation(index, "FOUNDATION_FOUNDRY_RETRO",
                            (-.95,0,1.38), (4.25,1.28,1.82))
        donor(PLASMA, "Cube.007", "FOUNDRY_FITTED_GRIP", (-2.15,0,.40),
              (1.22,.78,1.30), ["SF_Polymer","SF_Metal","SF_Accent"])
        donor(PLASMA, "Cube.014", "FOUNDRY_TOPARMOR", (.10,0,2.22),
              (4.80,1.04,.56), ["SF_Secondary","SF_Metal"], parent=rail)
        donor(MORTAR, "MortarDonorMechanism.012", "FOUNDRY_CONVERTER", (1.95,0,1.40),
              (.42,1.42,1.42), ["SF_Metal","SF_Accent"], (0,math.pi/2,0))
        disc_at(disc, (1.52,-.70,1.40), 1.88)
        side_box("FOUNDRY_DOCK", 1.12,.58,1.40, (1.55,.20,.78), "SF_Body")

    # LASER FOUNDATIONS ----------------------------------------------------
    elif index == 15:
        external_foundation(index, "FOUNDATION_NEEDLE_OPENFRAME", (-.45,0,1.42),
                            (6.45,1.02,1.42), ["SF_Body","SF_Secondary","SF_Metal"])
        donor(LASER, "LaserBarrel", "NEEDLE_BEAM", (-.10,0,2.28),
              (7.20,.13,.13), ["SF_Glow","SF_Metal"], (0,0,math.pi/2), rail)
        donor(GRENADE, "GrenadeChamberTransition", "NEEDLE_BREECH", (2.35,0,1.42),
              (1.40,1.35,1.35), ["SF_Metal","SF_Accent"], (0,math.pi/2,0))
        disc_at(disc, (2.28,-.05,1.42), 1.58)
    elif index == 16:
        external_foundation(index, "FOUNDATION_PRISM_GREENPLASMA", (-.35,0,1.40),
                            (6.35,1.08,1.38), ["SF_Body","SF_Secondary","SF_Metal"])
        donor(PLASMA, "Cube.007", "PRISM_REAR_CAP", (-2.65,0,1.42),
              (1.05,1.20,1.48), ["SF_Secondary","SF_Metal"])
        donor(PLASMA, "Cube.007", "PRISM_FRONT_CAP", (2.55,0,1.42),
              (1.05,1.20,1.48), ["SF_Accent","SF_Metal"])
        disc_at(disc, (1.20,0,2.02), 1.72)
        bridge("PRISM_CENTER_RAIL", -.10,1.86,(5.65,.16,.13),"SF_Glow",rail)
    elif index == 17:
        external_foundation(index, "FOUNDATION_LATTICE_FUTURISTIC", (-.65,0,1.38),
                            (5.85,1.04,1.40), ["SF_Body","SF_Secondary","SF_Metal"])
        donor(LASER, "LaserBarrel", "LATTICE_BEAM", (-.10,0,2.25),
              (6.80,.13,.13), ["SF_Glow","SF_Metal"], (0,0,math.pi/2), rail)
        donor(CHAINGUN, "AnimationRing", "LATTICE_RING", (2.25,0,1.42),
              (.35,1.68,1.68), ["SF_Metal","SF_Accent"], (0,math.pi/2,0))
        disc_at(disc, (2.22,-.02,1.42), 1.72)
        for side in (-1,1):
            throat("LATTICE_BRACE_%s" % side, [(.45,1.05),(2.15,1.25),(2.15,1.55),(.45,1.95)], .10, "SF_Secondary").location.y=side*.46

    # SNIPER FOUNDATIONS ---------------------------------------------------
    elif index == 18:
        external_foundation(index, "FOUNDATION_LONGSHOT_ROCKET", (-1.55,0,1.34),
                            (3.65,1.08,1.58))
        donor(SNIPER, "pew_low", "LONGSHOT_BARREL", (.75,0,1.66),
              (4.85,.56,.72), ["SF_Metal","SF_Secondary"])
        donor(SNIPER, "scope24_low", "LONGSHOT_SCOPE", (-.65,0,2.35),
              (2.15,.34,.34), ["SF_Accent","SF_Glow"], parent=rail)
        donor(MORTAR, "MortarDonorMechanism.015", "LONGSHOT_HALO", (2.35,0,1.48),
              (.35,1.62,1.62), ["SF_Metal","SF_Accent"], (0,math.pi/2,0))
        disc_at(disc, (2.32,-.05,1.48), 1.62)
        donor(SNIPER, "bigGrip_low", "LONGSHOT_GRIP", (-2.35,0,.35),
              (1.35,.72,1.28), ["SF_Polymer","SF_Metal"])
    else:
        external_foundation(index, "FOUNDATION_MERIDIAN_MACHINE", (-1.30,0,1.45),
                            (4.55,1.12,1.42))
        donor(SNIPER, "piperino3_low", "MERIDIAN_FOREBODY", (1.45,0,1.52),
              (3.25,.78,.82), ["SF_Metal","SF_Secondary"])
        donor(SNIPER, "bigGrip_low", "MERIDIAN_GRIP", (-2.40,0,.32),
              (1.42,.76,1.34), ["SF_Polymer","SF_Metal"])
        donor(PLASMA, "Torus.006", "MERIDIAN_DOCK", (1.62,0,.85),
              (.24,1.64,1.64), ["SF_Metal","SF_Accent"], (0,math.pi/2,0))
        disc_at(disc, (1.60,-.05,.85), 1.62)
        side_donor(SNIPER, "frontDet_low", "MERIDIAN_RANGE", .65,.60,2.08,
                   (1.25,.22,.42), ["SF_Secondary","SF_Accent"], parent=rail)
        bridge("MERIDIAN_DATUM", -.05,2.38,(6.35,.11,.09),"SF_Glow",rail)

    for obj in bpy.context.scene.objects:
        obj["disc_conversion_variant"] = slug
        obj["disc_conversion_family"] = family
        obj["disc_conversion_design"] = label
        obj["disc_conversion_receiver_source"] = source_rel
        obj["disc_conversion_receiver_label"] = source_label
        obj["visible_spinfusor_body"] = False
    return slug, family, label


def build(index, disc, rail):
    """Author one coherent conversion around its unique source receiver."""
    slug, family, label = VARIANTS[index]
    source_rel, source_label, _ = EXTERNAL_SOURCES[index]
    dimensions = (
        (6.80, 1.15, 1.75), (6.20, 1.30, 1.80), (6.50, 0.95, 1.55),
        (6.40, 1.30, 1.85), (6.20, 1.25, 1.75), (5.70, 1.00, 0.95),
        (6.70, 1.25, 1.80), (6.50, 1.05, 1.55), (6.30, 1.35, 1.90),
        (7.00, 1.05, 1.55), (6.40, 1.30, 1.80), (6.50, 1.05, 1.55),
        (6.80, 1.15, 1.70), (7.00, 1.00, 1.50), (5.60, 1.35, 1.85),
        (6.80, 1.05, 1.55), (6.20, 1.20, 1.75), (6.60, 1.10, 1.60),
        (5.80, 1.40, 1.85), (6.20, 1.25, 1.75),
    )[index]
    location = (-0.35, 0.0, 1.30)
    foundation = external_foundation(
        index, "FOUNDATION_%02d_%s" % (index + 31, slug.upper()),
        location, dimensions,
    )
    length, width, height = dimensions
    front = location[0] + length * 0.5
    rear = location[0] - length * 0.5
    top = location[2] + height * 0.5

    # Normalize the gameplay recoil node into a physically seated top rail.
    rail.parent = None
    rail.rotation_mode = "XYZ"
    rail.rotation_euler = (0, 0, 0)
    if rail.type == "MESH":
        rail.dimensions = (length * 0.54, 0.20, 0.12)
        base.active(rail)
        bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
        base.assign(rail, "SF_Metal")
    rail.location = (location[0] - length * 0.06, 0, top + 0.035)

    pattern = index % 5
    diameter = (1.56, 1.68, 1.78, 1.62, 1.72)[pattern]
    if pattern == 0:       # upper-forward saddle
        disc_x, disc_z = front - 1.15, location[2] + 0.38
    elif pattern == 1:     # muzzle fork
        disc_x, disc_z = front - 0.48, location[2]
    elif pattern == 2:     # underslung rotary magazine
        disc_x, disc_z = front - 1.12, location[2] - 0.38
    elif pattern == 3:     # mid-body side cassette
        disc_x, disc_z = location[0] + 0.72, location[2] + 0.10
    else:                  # high nose halo
        disc_x, disc_z = front - 0.82, location[2] + 0.30
    disc_y = -(width * 0.5 + 0.055)
    disc_at(disc, (disc_x, disc_y, disc_z), diameter)

    # A real load path: side axle enters the receiver, dock plate overlaps the
    # receiver skin, and the clamps touch the disc rim. Nothing is free-floating.
    base.cylinder(
        "DOCK_AXLE_%02d" % (index + 31),
        (disc_x, -width * 0.22, disc_z),
        0.22, width * 0.72, "SF_Metal", (math.pi / 2, 0, 0), vertices=32,
    )
    base.box(
        "DOCK_KEY_%02d" % (index + 31),
        (disc_x - diameter * 0.34, -width * 0.47, disc_z),
        (diameter * 0.82, width * 0.28, 0.30), "SF_Secondary",
    )
    anchor_x = location[0] + length * 0.08
    bridge_z = location[2] + (disc_z - location[2]) * 0.42
    base.box(
        "LOAD_BRIDGE_%02d" % (index + 31),
        ((anchor_x + disc_x) * 0.5, -width * 0.28, bridge_z),
        (abs(disc_x - anchor_x) + 0.54, width * 0.54, 0.30), "SF_Metal",
    )
    base.box(
        "DOCK_RISER_%02d" % (index + 31),
        (disc_x - diameter * 0.28, -width * 0.30, (bridge_z + disc_z) * 0.5),
        (0.32, width * 0.50, abs(disc_z - bridge_z) + 0.32), "SF_Accent",
    )
    if pattern == 0:
        for x in (disc_x - diameter * 0.34, disc_x + diameter * 0.34):
            base.box("SADDLE_%02d_%.2f" % (index + 31, x),
                     (x, -width * 0.48, disc_z + diameter * 0.28),
                     (0.20, width * 0.30, diameter * 0.62), "SF_Accent")
    elif pattern == 1:
        for x in (disc_x - diameter * 0.46, disc_x + diameter * 0.46):
            base.box("FORK_%02d_%.2f" % (index + 31, x),
                     (x, -width * 0.47, disc_z),
                     (0.18, width * 0.30, diameter * 0.92), "SF_Metal")
        base.box("FORK_THROAT_%02d" % (index + 31),
                 (front - 0.88, 0, disc_z), (1.20, width, 0.52), "SF_Secondary")
    elif pattern == 2:
        base.box("MAGWELL_%02d" % (index + 31),
                 (disc_x - 0.48, 0, location[2] - height * 0.38),
                 (1.30, width * 0.78, 0.42), "SF_Polymer")
        for x in (disc_x - 0.44, disc_x + 0.44):
            base.box("MAG_LATCH_%02d_%.2f" % (index + 31, x),
                     (x, disc_y - 0.02, disc_z),
                     (0.18, 0.18, diameter * 0.58), "SF_Accent")
    elif pattern == 3:
        base.box("CASSETTE_BACK_%02d" % (index + 31),
                 (disc_x, -width * 0.48, disc_z),
                 (diameter * 1.08, width * 0.28, diameter * 0.72), "SF_Polymer")
        for z in (disc_z - diameter * 0.34, disc_z + diameter * 0.34):
            base.box("CASSETTE_LOCK_%02d_%.2f" % (index + 31, z),
                     (disc_x, disc_y - 0.03, z),
                     (diameter * 0.72, 0.16, 0.16), "SF_Accent")
    else:
        ring("HALO_%02d" % (index + 31), disc_x, disc_y + 0.03, disc_z,
             diameter * 0.56, 0.105, "SF_Metal")
        base.box("HALO_THROAT_%02d" % (index + 31),
                 (disc_x - diameter * 0.44, 0, disc_z),
                 (diameter * 0.92, width * 0.82, 0.40), "SF_Secondary")

    # Four authored, mirrored service languages. These follow receiver edges and
    # keep the body/secondary/metal/accent/polymer breakup mapped to real parts.
    motif = index % 4
    if motif == 0:
        side_box("REAR_CELL_%02d" % (index + 31), rear + length * 0.27,
                 width * 0.14, location[2], (length * 0.22, width * 0.36, height * 0.34),
                 "SF_Polymer")
        side_box("CELL_CLAMP_%02d" % (index + 31), rear + length * 0.27,
                 width * 0.16, location[2] + height * 0.23,
                 (length * 0.13, width * 0.28, 0.13), "SF_Accent")
    elif motif == 1:
        for side in (-1, 1):
            base.cylinder("DAMPER_%02d_%s" % (index + 31, "L" if side < 0 else "R"),
                          (location[0] - length * 0.05, side * width * 0.18,
                           location[2] - height * 0.28),
                          0.14, length * 0.42, "SF_Metal", (0, math.pi / 2, 0), vertices=20)
    elif motif == 2:
        bridge("CARRY_SPINE_%02d" % (index + 31), location[0], location[2] + height * 0.36,
               (length * 0.42, width * 0.34, 0.16), "SF_Secondary", rail)
        for x in (location[0] - length * 0.18, location[0] + length * 0.18):
            base.box("SPINE_FOOT_%02d_%.2f" % (index + 31, x),
                     (x, 0, location[2] + height * 0.29),
                     (0.24, width * 0.46, height * 0.30), "SF_Metal", parent=rail)
    else:
        for step in (-1, 0, 1):
            base.box("VENT_%02d_%s" % (index + 31, step),
                     (location[0] + step * length * 0.14, 0, location[2] + height * 0.32),
                     (length * 0.12, width * 0.44, 0.13),
                     "SF_Accent" if step == 0 else "SF_Metal", parent=rail)

    if index in (5, 18, 19):
        common_grip("BEAM" if index == 5 else "SIEGE")
    if index == 5:
        for side in (-1, 1):
            base.cylinder("CASING_BARREL_%s" % ("L" if side < 0 else "R"),
                          (front - 0.45, side * width * 0.24, location[2] + 0.08),
                          0.12, 2.15, "SF_Metal", (0, math.pi / 2, 0), vertices=24)
        base.box("CASING_SPINE", (location[0] - length * 0.04, 0,
                                  location[2] + height * 0.40),
                 (length * 0.58, width * 0.46, 0.15), "SF_Secondary")
        base.box("CASING_SHOULDER", (rear + 0.55, 0, location[2] - 0.05),
                 (1.15, width * 0.82, height * 0.72), "SF_Polymer")

    for obj in bpy.context.scene.objects:
        obj["disc_conversion_variant"] = slug
        obj["disc_conversion_family"] = family
        obj["disc_conversion_design"] = label
        obj["disc_conversion_receiver_source"] = source_rel
        obj["disc_conversion_receiver_label"] = source_label
        obj["visible_spinfusor_body"] = False
    foundation["foundation_visible_mass_target"] = ">=50%"
    return slug, family, label


def render_preview(path):
    bpy.ops.object.camera_add(location=(-10.4, -14.2, 6.6))
    camera = bpy.context.object
    camera.name = "DISC_CONVERSION_PREVIEW_CAMERA"
    camera.data.lens = 60
    target = Vector((0, 0, 1.25))
    camera.rotation_euler = (target-camera.location).to_track_quat("-Z","Y").to_euler()
    bpy.context.scene.camera = camera
    for location, energy, color, size in (((-3,-5,8),1500,(1,.86,.72),6.5),
                                          ((4,4,5),1100,(.20,.48,1),5.0)):
        bpy.ops.object.light_add(type="AREA", location=location)
        light=bpy.context.object; light.data.energy=energy; light.data.color=color; light.data.size=size
        light.rotation_euler=(target-light.location).to_track_quat("-Z","Y").to_euler()
    scene=bpy.context.scene
    try: scene.render.engine="BLENDER_EEVEE_NEXT"
    except Exception: scene.render.engine="BLENDER_EEVEE"
    scene.render.resolution_x=1200; scene.render.resolution_y=675; scene.render.resolution_percentage=100
    scene.render.image_settings.file_format="PNG"; scene.render.filepath=str(path)
    scene.world.color=(.006,.010,.018)
    bpy.ops.render.render(write_still=True)


def main():
    index=args()
    SOURCE_DIR.mkdir(parents=True,exist_ok=True); MODEL_DIR.mkdir(parents=True,exist_ok=True); PREVIEW_DIR.mkdir(parents=True,exist_ok=True)
    base.MATERIALS={name:base.material(name) for name in base.COLORS}
    base.clean_animation()
    disc,rail=strip_spinfusor()
    slug,family,label=build(index,disc,rail)
    foundations=[obj for obj in bpy.context.scene.objects if obj.get("receiver_foundation")]
    print("FOUNDATION_AUDIT", [(obj.name, tuple(round(v,4) for v in obj.dimensions),
                                tuple(round(v,4) for v in obj.location),
                                tuple(round(v,4) for v in obj.scale)) for obj in foundations])
    bpy.context.scene["disc_conversion_variant"]=slug
    bpy.context.scene["disc_conversion_family"]=family
    bpy.context.scene["disc_conversion_receiver_source"]=EXTERNAL_SOURCES[index][0]
    bpy.context.scene["disc_conversion_receiver_label"]=EXTERNAL_SOURCES[index][1]
    bpy.context.scene["disc_conversion_unique_receiver_index"]=index
    bpy.context.scene["visible_spinfusor_body"]=False
    blend_path=SOURCE_DIR/("SpinfusorModel_%s.blend"%slug)
    fbx_path=MODEL_DIR/("SpinfusorModel_%s.fbx"%slug)
    preview_path=PREVIEW_DIR/("%02d_%s.png"%(index+31,slug))
    bpy.ops.wm.save_as_mainfile(filepath=str(blend_path))
    base.export_fbx(fbx_path)
    render_preview(preview_path)
    print("BUILT",slug,family,blend_path,fbx_path,preview_path)


if __name__=="__main__": main()
