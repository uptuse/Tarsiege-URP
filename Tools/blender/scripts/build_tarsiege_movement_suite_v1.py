import bpy
import math
import os
from mathutils import Vector


PROJECT_ROOT = "/Users/koshy/Tarsiege-URP"
SOURCE_OUT = os.path.join(
    PROJECT_ROOT,
    "Tools/blender/generated/animation-suite-v1/TARSIEGE_MOVEMENT_SUITE_V1.blend",
)
UNITY_OUT = os.path.join(PROJECT_ROOT, "Assets/Animations/TarsiegeMovementSuite")
PREVIEW_OUT = os.path.join(UNITY_OUT, "Previews")
RIG_NAME = "LFM_V5_Infiltrator_Rig"
MESH_NAME = "LFM_V5_Infiltrator_LOD0"
EXPORT_ROOT_NAME = "TS_EXPORT_CONTAINER"
FPS = 30


def deg(values):
    return tuple(math.radians(v) for v in values)


def pose(frame, **bones):
    return {"frame": frame, "bones": bones}


# Euler channels use each bone's local XYZ basis. The root's local Y is character-up,
# making it the authored spin channel; X/Z provide bank and pitch. Values are kept
# in-place so gameplay owns trajectory, contact and SkiGlue surface adhesion.
CLIPS = [
    {
        "name": "TS_SKI_CarveFlow_L",
        "display": "Ski / Glue — Carve Flow Left",
        "frames": 48,
        "loop": True,
        "hero": 25,
        "tags": "ski,skiglue,carve,left,loop,in-place",
        "poses": [
            pose(1, root=(0, 0, 0), spine_01=(0, 0, -3), spine_03=(0, 0, 4), spine_05=(0, 0, -2),
                 arm_l=(4, -4, -6), arm_r=(-3, 3, 7), forearm_l=(0, 0, -8), forearm_r=(0, 0, 6),
                 thigh_l=(3, 0, -3), thigh_r=(5, 0, 3), leg_l=(-7, 0, 0), leg_r=(-9, 0, 0)),
            pose(13, root=(-11, 0, -7), spine_01=(5, -2, 7), spine_03=(5, 2, 8), spine_05=(-3, 0, -6),
                 head=(4, 3, -2), shoulder_l=(0, 0, -4), shoulder_r=(0, 0, 4),
                 arm_l=(14, -5, -15), arm_r=(-8, 5, 14), forearm_l=(3, 0, -16), forearm_r=(-2, 0, 13),
                 thigh_l=(13, -2, -6), thigh_r=(5, 2, 4), leg_l=(-24, 0, 3), leg_r=(-15, 0, -2),
                 foot_l=(6, 0, -3), foot_r=(-3, 0, 2), root_loc=(-2.5, -4.0, 0)),
            pose(25, root=(-19, 0, -10), spine_01=(8, -4, 10), spine_03=(7, 4, 12), spine_05=(-5, 0, -8),
                 neck=(3, 0, -3), head=(7, 5, -3), shoulder_l=(0, 0, -7), shoulder_r=(0, 0, 6),
                 arm_l=(22, -8, -22), arm_r=(-13, 8, 20), forearm_l=(7, 0, -23), forearm_r=(-4, 0, 18),
                 hand_l=(0, -8, -5), hand_r=(0, 7, 4), thigh_l=(19, -3, -9), thigh_r=(9, 3, 5),
                 leg_l=(-33, 0, 5), leg_r=(-22, 0, -4), foot_l=(10, 0, -5), foot_r=(-5, 0, 3),
                 root_loc=(-4.0, -7.0, 0)),
            pose(37, root=(-9, 0, -5), spine_01=(4, -2, 6), spine_03=(4, 2, 7), spine_05=(-3, 0, -5),
                 head=(3, 2, -2), arm_l=(12, -4, -13), arm_r=(-7, 4, 12), forearm_l=(3, 0, -14), forearm_r=(-2, 0, 11),
                 thigh_l=(11, -2, -5), thigh_r=(6, 2, 3), leg_l=(-22, 0, 3), leg_r=(-14, 0, -2),
                 root_loc=(-2.0, -3.0, 0)),
            pose(49, root=(0, 0, 0), spine_01=(0, 0, -3), spine_03=(0, 0, 4), spine_05=(0, 0, -2),
                 arm_l=(4, -4, -6), arm_r=(-3, 3, 7), forearm_l=(0, 0, -8), forearm_r=(0, 0, 6),
                 thigh_l=(3, 0, -3), thigh_r=(5, 0, 3), leg_l=(-7, 0, 0), leg_r=(-9, 0, 0)),
        ],
    },
    {
        "name": "TS_SKI_CarveFlow_R",
        "display": "Ski / Glue — Carve Flow Right",
        "frames": 48,
        "loop": True,
        "hero": 25,
        "tags": "ski,skiglue,carve,right,loop,in-place",
        "mirror_of": "TS_SKI_CarveFlow_L",
    },
    {
        "name": "TS_SKI_ButterPirouette_360",
        "display": "Ski / Glue — Butter Pirouette 360",
        "frames": 64,
        "loop": False,
        "hero": 35,
        "tags": "ski,skiglue,butter,pirouette,360,in-place",
        "poses": [
            pose(1, root=(0, -18, -5), spine_01=(4, 8, 5), spine_03=(-3, 10, -4), arm_l=(6, 5, -9), arm_r=(-6, -6, 9),
                 thigh_l=(12, 0, -5), thigh_r=(16, 0, 5), leg_l=(-25, 0, 4), leg_r=(-31, 0, -3), root_loc=(0, -5, 0)),
            pose(9, root=(-3, -32, -9), spine_01=(7, 15, 8), spine_03=(-5, 18, -7), arm_l=(18, 10, -20), arm_r=(-16, -12, 18),
                 forearm_l=(5, 0, -12), forearm_r=(-4, 0, 11), thigh_l=(18, 0, -7), thigh_r=(25, 0, 7),
                 leg_l=(-33, 0, 5), leg_r=(-43, 0, -4), foot_l=(11, 0, -3), foot_r=(-7, 0, 3), root_loc=(0, -10, 0)),
            pose(18, root=(1, 25, 2), spine_01=(-2, -9, -2), spine_03=(2, -12, 3), arm_l=(-8, -18, 20), arm_r=(9, 20, -18),
                 forearm_l=(-5, 0, 20), forearm_r=(5, 0, -18), thigh_l=(5, 0, -4), thigh_r=(22, 0, 6),
                 leg_l=(-8, 0, 2), leg_r=(-38, 0, -3), root_loc=(0, 1, 0)),
            pose(31, root=(-3, 145, 1), spine_01=(1, -6, -2), spine_03=(-2, -9, 3), arm_l=(-15, -4, 26), arm_r=(15, 5, -24),
                 forearm_l=(-7, 0, 23), forearm_r=(6, 0, -21), thigh_l=(3, 0, -3), thigh_r=(27, 0, 7),
                 leg_l=(-5, 0, 1), leg_r=(-46, 0, -4), root_loc=(0, 2, 0)),
            pose(44, root=(2, 275, 3), spine_01=(-1, 5, 2), spine_03=(2, 8, -3), arm_l=(13, 17, -22), arm_r=(-14, -18, 21),
                 forearm_l=(5, 0, -19), forearm_r=(-5, 0, 18), thigh_l=(7, 0, -4), thigh_r=(20, 0, 5),
                 leg_l=(-11, 0, 2), leg_r=(-35, 0, -3), root_loc=(0, 1, 0)),
            pose(56, root=(0, 352, -6), spine_01=(5, 2, 5), spine_03=(-3, 3, -4), arm_l=(8, 5, -12), arm_r=(-8, -6, 12),
                 thigh_l=(15, 0, -5), thigh_r=(20, 0, 5), leg_l=(-30, 0, 4), leg_r=(-36, 0, -3), root_loc=(0, -7, 0)),
            pose(65, root=(0, 360, 0), spine_01=(0, 0, 0), spine_03=(0, 0, 0), arm_l=(2, 0, -3), arm_r=(-2, 0, 3),
                 thigh_l=(4, 0, -2), thigh_r=(6, 0, 2), leg_l=(-9, 0, 1), leg_r=(-11, 0, -1)),
        ],
    },
    {
        "name": "TS_SKI_IndyGrab_360",
        "display": "Ski / Glue — Indy Grab 360",
        "frames": 72,
        "loop": False,
        "hero": 38,
        "tags": "ski,skiglue,indy,grab,360,air,in-place",
        "poses": [
            pose(1, root=(0, -12, -7), spine_01=(4, 6, 6), spine_03=(-2, 7, -5), arm_l=(8, 4, -10), arm_r=(-8, -4, 10),
                 thigh_l=(16, 0, -6), thigh_r=(17, 0, 6), leg_l=(-32, 0, 4), leg_r=(-34, 0, -4), root_loc=(0, -8, 0)),
            pose(12, root=(-2, 18, 6), spine_01=(-4, -8, -4), spine_03=(3, -10, 5), arm_l=(-12, -8, 15), arm_r=(14, 9, -15),
                 thigh_l=(8, 0, -4), thigh_r=(9, 0, 4), leg_l=(-15, 0, 2), leg_r=(-17, 0, -2), root_loc=(0, 3, 0)),
            pose(27, root=(8, 118, 15), spine_01=(15, -14, -10), spine_03=(-12, -18, 13), neck=(-6, 4, 2), head=(-8, 8, 4),
                 arm_l=(-25, -15, 35), arm_r=(34, 12, -46), forearm_l=(-25, 0, 35), forearm_r=(58, -12, -52), hand_r=(12, 20, -25),
                 thigh_l=(35, 6, -14), thigh_r=(41, -8, 16), leg_l=(-64, 0, 8), leg_r=(-72, 0, -9),
                 foot_l=(18, 0, -7), foot_r=(-20, 0, 8), root_loc=(0, 8, 0)),
            pose(40, root=(10, 215, 18), spine_01=(17, -10, -12), spine_03=(-14, -15, 15), head=(-6, 8, 4),
                 arm_l=(-22, -10, 32), arm_r=(38, 15, -52), forearm_l=(-20, 0, 31), forearm_r=(65, -14, -58), hand_r=(15, 23, -28),
                 thigh_l=(38, 8, -16), thigh_r=(44, -10, 18), leg_l=(-68, 0, 9), leg_r=(-76, 0, -10), root_loc=(0, 10, 0)),
            pose(55, root=(2, 324, 5), spine_01=(2, 7, 3), spine_03=(-1, 9, -4), arm_l=(14, 10, -17), arm_r=(-15, -11, 18),
                 thigh_l=(13, 0, -5), thigh_r=(15, 0, 5), leg_l=(-27, 0, 4), leg_r=(-30, 0, -4), root_loc=(0, 3, 0)),
            pose(66, root=(0, 360, -8), spine_01=(5, 2, 6), spine_03=(-3, 3, -5), arm_l=(7, 3, -9), arm_r=(-7, -3, 9),
                 thigh_l=(18, 0, -6), thigh_r=(19, 0, 6), leg_l=(-35, 0, 4), leg_r=(-37, 0, -4), root_loc=(0, -9, 0)),
            pose(73, root=(0, 360, 0), spine_01=(0, 0, 0), spine_03=(0, 0, 0), thigh_l=(4, 0, -2), thigh_r=(5, 0, 2), leg_l=(-8, 0, 1), leg_r=(-9, 0, -1)),
        ],
    },
    {
        "name": "TS_SKI_Cork_540_Recover",
        "display": "Ski / Glue — Cork 540 Recover",
        "frames": 84,
        "loop": False,
        "hero": 46,
        "tags": "ski,skiglue,cork,540,off-axis,recovery,in-place",
        "poses": [
            pose(1, root=(0, -22, -10), spine_01=(6, 12, 8), spine_03=(-4, 15, -7), arm_l=(14, 9, -16), arm_r=(-14, -9, 16),
                 thigh_l=(20, 0, -7), thigh_r=(22, 0, 7), leg_l=(-39, 0, 5), leg_r=(-43, 0, -5), root_loc=(0, -10, 0)),
            pose(12, root=(-6, 24, 10), spine_01=(-5, -12, -6), spine_03=(4, -15, 7), arm_l=(-18, -10, 22), arm_r=(20, 11, -22),
                 thigh_l=(9, 0, -4), thigh_r=(11, 0, 4), leg_l=(-16, 0, 2), leg_r=(-20, 0, -2), root_loc=(0, 4, 0)),
            pose(27, root=(34, 145, 32), spine_01=(14, -13, -11), spine_03=(-12, -17, 13), head=(-8, 8, 5),
                 arm_l=(-34, -12, 42), arm_r=(30, 14, -38), forearm_l=(-28, 0, 38), forearm_r=(25, 0, -34),
                 thigh_l=(30, 8, -12), thigh_r=(36, -8, 14), leg_l=(-55, 0, 7), leg_r=(-64, 0, -8), root_loc=(0, 10, 0)),
            pose(44, root=(62, 286, 48), spine_01=(19, -8, -15), spine_03=(-16, -11, 18), head=(-10, 10, 6),
                 arm_l=(-42, -7, 48), arm_r=(36, 10, -44), forearm_l=(-36, 0, 44), forearm_r=(32, 0, -40),
                 thigh_l=(40, 10, -16), thigh_r=(46, -10, 18), leg_l=(-70, 0, 9), leg_r=(-79, 0, -10), root_loc=(0, 12, 0)),
            pose(60, root=(25, 430, 24), spine_01=(10, 6, -8), spine_03=(-8, 8, 10), arm_l=(25, 12, -30), arm_r=(-26, -13, 31),
                 thigh_l=(24, 4, -9), thigh_r=(28, -4, 11), leg_l=(-44, 0, 5), leg_r=(-51, 0, -6), root_loc=(0, 7, 0)),
            pose(75, root=(2, 526, -9), spine_01=(6, 3, 7), spine_03=(-4, 4, -6), arm_l=(11, 5, -13), arm_r=(-12, -6, 14),
                 thigh_l=(18, 0, -6), thigh_r=(20, 0, 6), leg_l=(-35, 0, 4), leg_r=(-39, 0, -4), root_loc=(0, -8, 0)),
            pose(85, root=(0, 540, 0), spine_01=(0, 0, 0), spine_03=(0, 0, 0), thigh_l=(4, 0, -2), thigh_r=(5, 0, 2), leg_l=(-8, 0, 1), leg_r=(-9, 0, -1)),
        ],
    },
    {
        "name": "TS_JET_HoverPirouette_360",
        "display": "Jetpack — Hover Pirouette 360",
        "frames": 72,
        "loop": False,
        "hero": 39,
        "tags": "jetpack,flight,hover,pirouette,360,upright,in-place",
        "poses": [
            pose(1, root=(0, 0, 0), spine_01=(-2, 0, 2), spine_05=(2, 0, -2), arm_l=(18, -5, -16), arm_r=(-18, 5, 16),
                 forearm_l=(8, 0, -18), forearm_r=(-8, 0, 18), thigh_l=(6, 0, -3), thigh_r=(6, 0, 3), leg_l=(-13, 0, 2), leg_r=(-13, 0, -2), root_loc=(0, 4, 0)),
            pose(12, root=(2, 35, 1), spine_01=(-2, -6, 2), spine_03=(1, -8, -2), arm_l=(12, -18, -10), arm_r=(-22, 16, 21),
                 forearm_l=(5, 0, -13), forearm_r=(-10, 0, 22), thigh_l=(5, 0, -3), thigh_r=(8, 0, 4), leg_l=(-11, 0, 2), leg_r=(-17, 0, -2), root_loc=(0, 5, 0)),
            pose(28, root=(-2, 145, -1), spine_01=(2, -5, -2), spine_03=(-1, -7, 2), arm_l=(24, 12, -22), arm_r=(-12, -14, 10),
                 forearm_l=(11, 0, -23), forearm_r=(-5, 0, 12), thigh_l=(8, 0, -4), thigh_r=(5, 0, 3), leg_l=(-17, 0, 2), leg_r=(-11, 0, -2), root_loc=(0, 6, 0)),
            pose(45, root=(2, 255, 1), spine_01=(-2, 5, 2), spine_03=(1, 7, -2), arm_l=(11, -15, -9), arm_r=(-23, 13, 22),
                 forearm_l=(5, 0, -12), forearm_r=(-11, 0, 23), thigh_l=(5, 0, -3), thigh_r=(8, 0, 4), leg_l=(-11, 0, 2), leg_r=(-17, 0, -2), root_loc=(0, 6, 0)),
            pose(61, root=(-1, 342, 0), spine_01=(1, 4, -1), spine_03=(-1, 5, 1), arm_l=(21, 4, -19), arm_r=(-16, -5, 14),
                 forearm_l=(10, 0, -20), forearm_r=(-7, 0, 16), thigh_l=(7, 0, -3), thigh_r=(5, 0, 3), leg_l=(-15, 0, 2), leg_r=(-11, 0, -2), root_loc=(0, 5, 0)),
            pose(73, root=(0, 360, 0), spine_01=(-2, 0, 2), spine_05=(2, 0, -2), arm_l=(18, -5, -16), arm_r=(-18, 5, 16),
                 forearm_l=(8, 0, -18), forearm_r=(-8, 0, 18), thigh_l=(6, 0, -3), thigh_r=(6, 0, 3), leg_l=(-13, 0, 2), leg_r=(-13, 0, -2), root_loc=(0, 4, 0)),
        ],
    },
    {
        "name": "TS_JET_BankGlide_L",
        "display": "Jetpack — Bank Glide Left",
        "frames": 48,
        "loop": True,
        "hero": 25,
        "tags": "jetpack,flight,bank,left,glide,loop,upright,in-place",
        "poses": [
            pose(1, root=(-5, 0, -2), spine_01=(2, 0, 2), spine_03=(2, 0, 3), arm_l=(15, -4, -13), arm_r=(-17, 4, 15),
                 forearm_l=(7, 0, -15), forearm_r=(-8, 0, 17), thigh_l=(6, 0, -3), thigh_r=(7, 0, 3), leg_l=(-13, 0, 2), leg_r=(-15, 0, -2), root_loc=(-1, 5, 0)),
            pose(13, root=(-13, -4, -5), spine_01=(5, 2, 6), spine_03=(4, 2, 7), spine_05=(-3, 0, -5), head=(5, 5, -2),
                 arm_l=(25, -10, -24), arm_r=(-12, 8, 10), forearm_l=(13, 0, -27), forearm_r=(-5, 0, 12),
                 thigh_l=(10, -2, -5), thigh_r=(5, 2, 3), leg_l=(-21, 0, 3), leg_r=(-11, 0, -2), root_loc=(-3, 6, 0)),
            pose(25, root=(-21, -7, -8), spine_01=(8, 4, 10), spine_03=(7, 4, 11), spine_05=(-5, 0, -8), neck=(3, 0, -2), head=(8, 8, -3),
                 arm_l=(34, -16, -31), arm_r=(-7, 12, 5), forearm_l=(19, 0, -36), forearm_r=(-3, 0, 8), hand_l=(0, -10, -6), hand_r=(0, 5, 3),
                 thigh_l=(15, -4, -7), thigh_r=(4, 4, 2), leg_l=(-29, 0, 4), leg_r=(-9, 0, -1), root_loc=(-5, 7, 0)),
            pose(37, root=(-12, -3, -4), spine_01=(5, 2, 6), spine_03=(4, 2, 7), spine_05=(-3, 0, -5), head=(4, 4, -2),
                 arm_l=(24, -9, -22), arm_r=(-11, 7, 9), forearm_l=(12, 0, -25), forearm_r=(-5, 0, 11),
                 thigh_l=(9, -2, -4), thigh_r=(5, 2, 3), leg_l=(-20, 0, 3), leg_r=(-11, 0, -2), root_loc=(-3, 6, 0)),
            pose(49, root=(-5, 0, -2), spine_01=(2, 0, 2), spine_03=(2, 0, 3), arm_l=(15, -4, -13), arm_r=(-17, 4, 15),
                 forearm_l=(7, 0, -15), forearm_r=(-8, 0, 17), thigh_l=(6, 0, -3), thigh_r=(7, 0, 3), leg_l=(-13, 0, 2), leg_r=(-15, 0, -2), root_loc=(-1, 5, 0)),
        ],
    },
    {
        "name": "TS_JET_BankGlide_R",
        "display": "Jetpack — Bank Glide Right",
        "frames": 48,
        "loop": True,
        "hero": 25,
        "tags": "jetpack,flight,bank,right,glide,loop,upright,in-place",
        "mirror_of": "TS_JET_BankGlide_L",
    },
    {
        "name": "TS_JET_PowerAscent_Turn",
        "display": "Jetpack — Power Ascent Turn",
        "frames": 60,
        "loop": False,
        "hero": 38,
        "tags": "jetpack,flight,ascent,turn,vertical,upright,in-place",
        "poses": [
            pose(1, root=(0, -5, -9), spine_01=(5, 0, 7), spine_03=(-3, 0, -5), arm_l=(15, -4, -14), arm_r=(-15, 4, 14),
                 forearm_l=(8, 0, -17), forearm_r=(-8, 0, 17), thigh_l=(20, 0, -7), thigh_r=(20, 0, 7), leg_l=(-39, 0, 5), leg_r=(-39, 0, -5), root_loc=(0, -8, 0)),
            pose(10, root=(0, -12, -13), spine_01=(7, 0, 9), spine_03=(-5, 0, -7), arm_l=(26, -8, -24), arm_r=(-26, 8, 24),
                 forearm_l=(14, 0, -28), forearm_r=(-14, 0, 28), thigh_l=(25, 0, -9), thigh_r=(25, 0, 9), leg_l=(-48, 0, 6), leg_r=(-48, 0, -6), root_loc=(0, -13, 0)),
            pose(20, root=(0, 12, 3), spine_01=(-5, 0, -5), spine_03=(4, 0, 6), arm_l=(-5, -15, 8), arm_r=(5, 15, -8),
                 forearm_l=(-4, 0, 10), forearm_r=(4, 0, -10), thigh_l=(-4, 0, -2), thigh_r=(-4, 0, 2), leg_l=(8, 0, 1), leg_r=(8, 0, -1), root_loc=(0, 7, 0)),
            pose(38, root=(2, 58, 0), spine_01=(-3, -5, -3), spine_03=(2, -7, 4), head=(-2, 8, 1),
                 arm_l=(-10, -22, 12), arm_r=(10, 20, -12), forearm_l=(-8, 0, 14), forearm_r=(8, 0, -14),
                 thigh_l=(-2, 0, -2), thigh_r=(-1, 0, 2), leg_l=(4, 0, 1), leg_r=(3, 0, -1), root_loc=(0, 12, 0)),
            pose(52, root=(-1, 88, -2), spine_01=(1, 4, 1), spine_03=(-1, 5, -1), arm_l=(11, 8, -10), arm_r=(-11, -8, 10),
                 forearm_l=(5, 0, -12), forearm_r=(-5, 0, 12), thigh_l=(4, 0, -2), thigh_r=(5, 0, 2), leg_l=(-9, 0, 1), leg_r=(-10, 0, -1), root_loc=(0, 8, 0)),
            pose(61, root=(0, 90, 0), spine_01=(-2, 0, 2), spine_05=(2, 0, -2), arm_l=(18, -5, -16), arm_r=(-18, 5, 16),
                 forearm_l=(8, 0, -18), forearm_r=(-8, 0, 18), thigh_l=(6, 0, -3), thigh_r=(6, 0, 3), leg_l=(-13, 0, 2), leg_r=(-13, 0, -2), root_loc=(0, 5, 0)),
        ],
    },
    {
        "name": "TS_JET_HeroLanding_Recover",
        "display": "Jetpack — Hero Landing Recover",
        "frames": 72,
        "loop": False,
        "hero": 36,
        "tags": "jetpack,flight,landing,hero,recovery,in-place",
        "poses": [
            pose(1, root=(0, 0, 2), spine_01=(-3, 0, -3), spine_03=(2, 0, 4), arm_l=(-8, -10, 10), arm_r=(8, 10, -10),
                 forearm_l=(-5, 0, 12), forearm_r=(5, 0, -12), thigh_l=(-2, 0, -2), thigh_r=(-2, 0, 2), leg_l=(4, 0, 1), leg_r=(4, 0, -1), root_loc=(0, 10, 0)),
            pose(16, root=(0, 0, -3), spine_01=(2, 0, 3), spine_03=(-1, 0, -2), arm_l=(14, -7, -14), arm_r=(-14, 7, 14),
                 forearm_l=(8, 0, -16), forearm_r=(-8, 0, 16), thigh_l=(10, 0, -4), thigh_r=(10, 0, 4), leg_l=(-20, 0, 3), leg_r=(-20, 0, -3), root_loc=(0, 2, 0)),
            pose(26, root=(4, -8, -12), spine_01=(10, 8, 12), spine_03=(-8, 10, -10), arm_l=(28, 16, -32), arm_r=(-20, -8, 24),
                 forearm_l=(18, 0, -34), forearm_r=(-14, 0, 26), thigh_l=(30, 8, -12), thigh_r=(35, -6, 14), leg_l=(-57, 0, 7), leg_r=(-66, 0, -8), root_loc=(0, -10, 0)),
            pose(36, root=(12, -18, -20), spine_01=(18, 16, 20), spine_03=(-15, 18, -17), spine_05=(10, -7, 12), neck=(-8, 5, -5), head=(-12, 10, -7),
                 arm_l=(52, 28, -58), arm_r=(-36, -18, 42), forearm_l=(44, 8, -60), forearm_r=(-30, -4, 45), hand_l=(12, -18, -22),
                 thigh_l=(48, 15, -18), thigh_r=(57, -10, 22), leg_l=(-82, 0, 11), leg_r=(-96, 0, -13),
                 foot_l=(24, 0, -9), foot_r=(-28, 0, 11), root_loc=(-3, -18, 0)),
            pose(48, root=(7, -9, -12), spine_01=(12, 10, 13), spine_03=(-9, 12, -11), arm_l=(35, 20, -40), arm_r=(-25, -12, 30),
                 forearm_l=(26, 3, -42), forearm_r=(-18, -2, 32), thigh_l=(34, 10, -13), thigh_r=(41, -7, 16),
                 leg_l=(-64, 0, 8), leg_r=(-74, 0, -10), root_loc=(-2, -11, 0)),
            pose(62, root=(2, -2, -4), spine_01=(4, 3, 5), spine_03=(-3, 4, -4), arm_l=(18, 8, -20), arm_r=(-16, -7, 18),
                 forearm_l=(10, 0, -22), forearm_r=(-9, 0, 20), thigh_l=(15, 3, -6), thigh_r=(18, -2, 7), leg_l=(-31, 0, 4), leg_r=(-36, 0, -5), root_loc=(0, -4, 0)),
            pose(73, root=(0, 0, 0), spine_01=(0, 0, 0), spine_03=(0, 0, 0), arm_l=(4, -2, -5), arm_r=(-4, 2, 5),
                 forearm_l=(2, 0, -6), forearm_r=(-2, 0, 6), thigh_l=(5, 0, -2), thigh_r=(6, 0, 2), leg_l=(-10, 0, 1), leg_r=(-12, 0, -1)),
        ],
    },
]


BONE_KEYS = {
    "root": "root.x",
    "root_loc": "root.x",
    "spine_01": "spine_01.x",
    "spine_03": "spine_03.x",
    "spine_05": "spine_05.x",
    "neck": "neck.x",
    "head": "head.x",
    "shoulder_l": "shoulder.l",
    "shoulder_r": "shoulder.r",
    "arm_l": "arm_stretch.l",
    "arm_r": "arm_stretch.r",
    "forearm_l": "forearm_stretch.l",
    "forearm_r": "forearm_stretch.r",
    "hand_l": "hand.l",
    "hand_r": "hand.r",
    "thigh_l": "thigh_stretch.l",
    "thigh_r": "thigh_stretch.r",
    "leg_l": "leg_stretch.l",
    "leg_r": "leg_stretch.r",
    "foot_l": "foot.l",
    "foot_r": "foot.r",
}
ANIMATED_BONES = sorted(set(BONE_KEYS.values()))


def mirrored_poses(source_poses):
    out = []
    for src in source_poses:
        mirrored = {}
        for key, value in src["bones"].items():
            if key == "root":
                mirrored[key] = (-value[0], -value[1], value[2])
            elif key == "root_loc":
                mirrored[key] = (-value[0], value[1], value[2])
            elif key.endswith("_l"):
                v = value
                mirrored[key[:-2] + "_r"] = (-v[0], -v[1], -v[2])
            elif key.endswith("_r"):
                v = value
                mirrored[key[:-2] + "_l"] = (-v[0], -v[1], -v[2])
            else:
                v = value
                mirrored[key] = (-v[0], -v[1], -v[2])
        out.append({"frame": src["frame"], "bones": mirrored})
    return out


def resolve_mirrors():
    by_name = {clip["name"]: clip for clip in CLIPS}
    for clip in CLIPS:
        if "mirror_of" in clip:
            clip["poses"] = mirrored_poses(by_name[clip["mirror_of"]]["poses"])


def isolate_preview_variant():
    for collection in bpy.data.collections:
        if collection.name in {"LFM_V1_Scout", "LFM_V2_Runner", "LFM_V3_Recon", "LFM_V4_Duelist", "OFFICIAL_MEDIUM_ARMOR"}:
            collection.hide_viewport = True
            collection.hide_render = True
        elif collection.name == "LFM_V5_Infiltrator":
            collection.hide_viewport = False
            collection.hide_render = False
    for obj in bpy.data.objects:
        if obj.name.startswith("LFM_V5_Infiltrator_LOD"):
            visible = obj.name == MESH_NAME
            obj.hide_viewport = not visible
            obj.hide_render = not visible


def reset_pose(rig):
    for pb in rig.pose.bones:
        pb.rotation_mode = "XYZ"
        pb.location = (0, 0, 0)
        pb.rotation_euler = (0, 0, 0)
        pb.scale = (1, 1, 1)


def ensure_export_root(rig):
    export_root = bpy.data.objects.get(EXPORT_ROOT_NAME)
    legacy_root = bpy.data.objects.get("root")
    if export_root is None and legacy_root is not None and legacy_root.type == "EMPTY" and rig.parent == legacy_root:
        legacy_root.name = EXPORT_ROOT_NAME
        export_root = legacy_root
    if export_root is None:
        export_root = bpy.data.objects.new(EXPORT_ROOT_NAME, None)
        export_root.empty_display_type = "PLAIN_AXES"
        rig.users_collection[0].objects.link(export_root)
    export_root.location = (0, 0, 0)
    export_root.rotation_euler = (0, 0, 0)
    export_root.scale = (1, 1, 1)
    if rig.parent != export_root:
        world = rig.matrix_world.copy()
        rig.parent = export_root
        rig.matrix_world = world
    return export_root


def create_action(rig, clip):
    old = bpy.data.actions.get(clip["name"])
    if old:
        bpy.data.actions.remove(old)
    action = bpy.data.actions.new(clip["name"])
    action.use_fake_user = True
    action["tarsiege_suite"] = "MovementSuiteV1"
    action["display_name"] = clip["display"]
    action["loop"] = clip["loop"]
    action["tags"] = clip["tags"]
    action["fps"] = FPS
    action["frame_start"] = 1
    action["frame_end"] = clip["frames"] + 1
    action.use_cyclic = clip["loop"]
    rig.animation_data_create()
    rig.animation_data.action = action

    for key_pose in clip["poses"]:
        reset_pose(rig)
        for key, values in key_pose["bones"].items():
            bone_name = BONE_KEYS[key]
            pb = rig.pose.bones.get(bone_name)
            if not pb:
                continue
            if key == "root_loc":
                pb.location = values
            else:
                pb.rotation_euler = deg(values)
        for bone_name in ANIMATED_BONES:
            pb = rig.pose.bones.get(bone_name)
            if not pb:
                continue
            pb.keyframe_insert("rotation_euler", frame=key_pose["frame"], group=bone_name)
            if bone_name == "root.x":
                pb.keyframe_insert("location", frame=key_pose["frame"], group=bone_name)

    # Weighted, clamped curves give readable anticipation and prevent mechanical overshoot.
    fcurves = []
    if hasattr(action, "fcurves"):
        fcurves.extend(action.fcurves)
    else:
        for layer in action.layers:
            for strip in layer.strips:
                if hasattr(strip, "channelbags"):
                    for channelbag in strip.channelbags:
                        fcurves.extend(channelbag.fcurves)
    for fcurve in fcurves:
        for kp in fcurve.keyframe_points:
            kp.interpolation = "BEZIER"
            kp.handle_left_type = "AUTO_CLAMPED"
            kp.handle_right_type = "AUTO_CLAMPED"
        # Full rotations must progress through each authored angle, never take a short path.
        if 'pose.bones["root.x"].rotation_euler' in fcurve.data_path and fcurve.array_index == 1:
            for kp in fcurve.keyframe_points:
                kp.interpolation = "LINEAR"
    return action


def aim_object(obj, target):
    direction = Vector(target) - obj.location
    obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()


def setup_review_camera():
    scene = bpy.context.scene
    camera = bpy.data.objects.get("LFM_ReviewCamera")
    if camera:
        camera.location = (4.4, -7.2, 1.45)
        camera.data.lens = 58
        aim_object(camera, (0, 0, 0.92))
        scene.camera = camera
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 640
    scene.render.resolution_y = 640
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False


def export_action(export_root, rig, mesh, clip, action):
    bpy.ops.object.mode_set(mode="OBJECT") if bpy.context.object and bpy.context.object.mode != "OBJECT" else None
    bpy.ops.object.select_all(action="DESELECT")
    export_root.select_set(True)
    rig.select_set(True)
    bpy.context.view_layer.objects.active = rig
    rig.animation_data.action = action
    bpy.context.scene.frame_start = 1
    bpy.context.scene.frame_end = clip["frames"] + 1
    filepath = os.path.join(UNITY_OUT, clip["name"] + ".fbx")
    authored_rig_name = rig.name
    rig.name = "root"
    try:
        bpy.ops.export_scene.fbx(
            filepath=filepath,
            use_selection=True,
            object_types={"EMPTY", "ARMATURE"},
            global_scale=1.0,
            apply_unit_scale=True,
            apply_scale_options="FBX_SCALE_ALL",
            use_space_transform=True,
            bake_space_transform=False,
            add_leaf_bones=False,
            armature_nodetype="NULL",
            use_armature_deform_only=True,
            bake_anim=True,
            bake_anim_use_all_bones=True,
            bake_anim_use_nla_strips=False,
            bake_anim_use_all_actions=False,
            bake_anim_force_startend_keying=True,
            bake_anim_step=1.0,
            bake_anim_simplify_factor=0.0,
            path_mode="AUTO",
            embed_textures=False,
        )
    finally:
        rig.name = authored_rig_name
    return filepath


def render_preview(rig, clip, action):
    scene = bpy.context.scene
    rig.animation_data.action = action
    scene.frame_start = 1
    scene.frame_end = clip["frames"] + 1
    scene.frame_set(clip["hero"])
    scene.render.filepath = os.path.join(PREVIEW_OUT, clip["name"] + ".png")
    bpy.ops.render.render(write_still=True)
    return scene.render.filepath


def main():
    os.makedirs(os.path.dirname(SOURCE_OUT), exist_ok=True)
    os.makedirs(PREVIEW_OUT, exist_ok=True)

    # Save-as first keeps the character-generation source pristine.
    if os.path.abspath(bpy.data.filepath) != os.path.abspath(SOURCE_OUT):
        bpy.ops.wm.save_as_mainfile(filepath=SOURCE_OUT)

    rig = bpy.data.objects.get(RIG_NAME)
    mesh = bpy.data.objects.get(MESH_NAME)
    if not rig or rig.type != "ARMATURE":
        raise RuntimeError(f"Required armature not found: {RIG_NAME}")
    if not mesh or mesh.type != "MESH":
        raise RuntimeError(f"Required preview mesh not found: {MESH_NAME}")

    resolve_mirrors()
    isolate_preview_variant()
    setup_review_camera()
    export_root = ensure_export_root(rig)
    bpy.context.scene.render.fps = FPS
    bpy.context.scene.render.fps_base = 1.0

    actions = []
    exports = []
    previews = []
    for clip in CLIPS:
        action = create_action(rig, clip)
        actions.append(action)
        exports.append(export_action(export_root, rig, mesh, clip, action))
        previews.append(render_preview(rig, clip, action))

    rig.animation_data.action = actions[0]
    bpy.context.scene.frame_start = 1
    bpy.context.scene.frame_end = CLIPS[0]["frames"] + 1
    bpy.context.scene.frame_set(CLIPS[0]["hero"])
    reset_selection = [rig]
    bpy.ops.object.select_all(action="DESELECT")
    for obj in reset_selection:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.wm.save_as_mainfile(filepath=SOURCE_OUT)
    return {
        "blend": SOURCE_OUT,
        "rig": RIG_NAME,
        "actions": [a.name for a in actions],
        "exports": exports,
        "previews": previews,
        "fps": FPS,
    }


if __name__ == "__main__":
    BUILD_RESULT = main()
