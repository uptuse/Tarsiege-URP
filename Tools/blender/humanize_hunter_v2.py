#!/usr/bin/env -S blender --background --python
"""Build the production-ready, human-proportioned Hunter Light body.

This is deliberately a rest-pose edit, not a Unity transform trick.  The script
warps every LOD and the armature's rest bones through the same vertical mapping,
then applies small region-aware volume corrections.  UVs, skin weights, topology,
LOD membership, and the vendor PBR texture layout remain intact.

Input:
    Assets/Meshes/Character/SK_Hunter_Light.fbx
Output:
    Assets/Meshes/Character/SK_Hunter_Human.fbx
    Tools/blender/generated/hunter/SK_Hunter_Human.blend

The input is the earlier Hunter repair pass: plantigrade boots, corrected hands,
shorter forearms, and a partially humanized rig.  This pass finishes the whole
body: lower knees/hips, longer ribcage, fuller waist/pelvis, and a larger helmet.
"""

import bpy
import math
import os
import sys
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
INPUT_FBX = os.path.join(
    REPO, "Assets", "Meshes", "Character", "SK_Hunter_Light.fbx")
OUTPUT_FBX = os.path.join(
    REPO, "Assets", "Meshes", "Character", "SK_Hunter_Human.fbx")
SOURCE_BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter", "SK_Hunter_Human.blend")


# Rest-pose landmarks in the existing repaired Hunter, expressed in centimeters
# (the FBX data is authored at 100 units/metre).  Destination values were chosen
# from the actual imported bone locations, not arbitrary normalized-height bands.
# The feet stay planted.  The knee and hip come down, the torso gains the height
# back, and the helmet grows; total stature remains essentially unchanged.
Z_REMAP = (
    (0.0, 0.0),
    (13.06, 13.06),       # ankle / foot pivot
    (53.72, 51.70),       # knee: lower, shorter calf
    (96.20, 91.65),       # hip: shorter thigh and total leg
    (121.00, 119.25),     # lower ribcage transition
    (146.90, 146.20),     # shoulder line
    (152.20, 151.60),     # neck base
    (173.76, 174.40),     # helmet crown: larger head, original overall height
)


TORSO_GROUP_PREFIXES = ("root", "spine_", "c_subneck", "neck")
HEAD_GROUP_PREFIXES = ("head",)
LEG_GROUP_PREFIXES = ("thigh_", "leg_", "foot", "toes_")
ARM_GROUP_PREFIXES = (
    "shoulder", "arm_", "forearm_", "hand", "c_index", "c_middle",
    "c_pinky", "c_ring", "c_thumb")

# The approved orthographic front is deliberately heroic rather than fashion-
# model slender.  This width applies to torso/arm regions and their rest bones;
# leg vertices use independent anatomical centres below, and the helmet's local
# coefficient cancels the extra torso width.  That keeps the approved heroic
# shoulder/chest silhouette without rubber-scaling the legs or cranium.
# Measured against the approved 512 px orthographic: the 1.65 pass made the
# shoulder/chest bands roughly 27% too broad.  Legs are exempt from this value,
# so this correction brings the upper body back to the reference without undoing
# the independently authored human stance below the hip.
SILHOUETTE_WIDTH = 1.10
# The narrower helmet also needs the reference's taller cranial proportion.
HEAD_HEIGHT = 1.24


def remap_z(z):
    """Piecewise-linear anatomical height mapping with stable extrapolation."""
    if z <= Z_REMAP[0][0]:
        return z + (Z_REMAP[0][1] - Z_REMAP[0][0])
    for index in range(1, len(Z_REMAP)):
        x0, y0 = Z_REMAP[index - 1]
        x1, y1 = Z_REMAP[index]
        if z <= x1:
            t = (z - x0) / max(x1 - x0, 1e-6)
            return y0 + (y1 - y0) * t
    x0, y0 = Z_REMAP[-2]
    x1, y1 = Z_REMAP[-1]
    slope = (y1 - y0) / max(x1 - x0, 1e-6)
    return y1 + (z - x1) * slope


def smoothstep(edge0, edge1, value):
    if edge1 <= edge0:
        return 0.0
    t = max(0.0, min(1.0, (value - edge0) / (edge1 - edge0)))
    return t * t * (3.0 - 2.0 * t)


def band_weight(z, lo, hi, fade):
    """One inside [lo, hi], with smooth fades outside the band."""
    return min(
        smoothstep(lo - fade, lo + fade, z),
        1.0 - smoothstep(hi - fade, hi + fade, z),
    )


def group_weight(mesh_obj, vertex, prefixes):
    """Total skin weight on a semantic body region, clamped to one."""
    total = 0.0
    for link in vertex.groups:
        name = mesh_obj.vertex_groups[link.group].name
        if name.startswith(prefixes):
            total += link.weight
    return min(total, 1.0)


def deform_mesh(mesh_obj):
    """Apply the matched skeletal warp plus subtle authored volume changes."""
    changed = 0
    for vertex in mesh_obj.data.vertices:
        original_z = vertex.co.z
        original_y = vertex.co.y
        torso_w = group_weight(mesh_obj, vertex, TORSO_GROUP_PREFIXES)
        head_w = group_weight(mesh_obj, vertex, HEAD_GROUP_PREFIXES)
        leg_w = group_weight(mesh_obj, vertex, LEG_GROUP_PREFIXES)
        arm_w = group_weight(mesh_obj, vertex, ARM_GROUP_PREFIXES)
        shoulder_w = group_weight(
            mesh_obj, vertex, ("shoulder", "arm_stretch", "arm_twist"))

        # Skeleton-matched whole-body proportion correction.  Width is applied
        # once, before local plate-volume edits, and is mirrored on the armature.
        # Legs need wider anatomical placement, not laterally stretched plates.
        # Keep their local geometry at source width here; region-specific volume
        # and centre shifts below create the approved stance without distortion.
        vertex.co.x *= SILHOUETTE_WIDTH - (SILHOUETTE_WIDTH - 1.0) * leg_w
        # The normalized prototype overlay measures the current shoulder envelope
        # 6.7% too broad while the chest itself is already aligned. Narrow only the
        # upper arm chain, fading below the elbow so hand/forearm placement remains
        # an independent correction.
        upper_arm_narrow = smoothstep(128.0, 140.0, original_z) * arm_w
        vertex.co.x *= 1.0 - .055 * upper_arm_narrow
        # The vendor rest pose splays the elbows and hands far outside the human
        # reference.  Pull only the lower arm chain toward the sagittal plane,
        # fading to zero through the shoulder so the deltoid seam is undisturbed.
        lower_arm_inset = (
            1.0 - smoothstep(120.0, 146.0, original_z)) * arm_w
        vertex.co.x *= 1.0 - 0.270 * lower_arm_inset

        # Replace the source Hunter's long outward elbow blades with the compact,
        # human forearm silhouette in the approved reference. Scale around the
        # transformed forearm bone line and cap only the outward side; this keeps
        # the wrist, inner elbow clearance, UVs, and skin weights intact.
        forearm_w = group_weight(mesh_obj, vertex, ("forearm_",))
        forearm = band_weight(original_z, 104.0, 129.0, 5.0) * forearm_w
        if forearm > 0.0:
            side = 1.0 if vertex.co.x >= 0.0 else -1.0
            along = max(0.0, min(1.0, (128.0 - original_z) / 24.0))
            # The approved arm hangs much straighter: elbows sit farther out but
            # wrists do not continue the vendor's exaggerated lateral splay.
            center_abs = 41.5 + along * 5.0
            center_x = side * center_abs
            vertex.co.x = center_x + (vertex.co.x - center_x) * (
                1.0 - .220 * forearm)
            outward = side * vertex.co.x
            outward_cap = center_abs + 3.40
            if outward > outward_cap:
                vertex.co.x = side * (
                    outward * (1.0 - forearm) + outward_cap * forearm)
            vertex.co.y *= 1.0 - .050 * forearm
            if vertex.co.y > 6.5:
                compact_y = 6.5 + (vertex.co.y - 6.5) * .18
                vertex.co.y = (vertex.co.y * (1.0 - forearm) +
                               compact_y * forearm)

        # The pointed fin itself is an elbow-transition shell shared between the
        # upper- and lower-arm weights, so a forearm-only edit cannot remove it.
        # Collapse that blended shell around the actual elbow line with a wide
        # anatomical fade; this produces the compact nested coupler in the target.
        elbow_w = group_weight(
            mesh_obj, vertex,
            ("arm_stretch", "arm_twist", "forearm_stretch"))
        elbow = band_weight(original_z, 108.0, 135.5, 5.5) * elbow_w
        if elbow > 0.0:
            side = 1.0 if vertex.co.x >= 0.0 else -1.0
            center_abs = 34.0 + max(0.0, min(8.5, 132.5 - original_z)) * .72
            center_x = side * center_abs
            vertex.co.x = center_x + (vertex.co.x - center_x) * (
                1.0 - .750 * elbow)
            outward = side * vertex.co.x
            cap = center_abs + 3.10
            if outward > cap:
                vertex.co.x = side * (
                    outward * (1.0 - elbow) + cap * elbow)
            # The source elbow fin also projects far behind the arm in profile.
            # Bring that depth onto the compact coupler volume shown in the
            # prototype while retaining the plate's lateral silhouette.
            vertex.co.y *= 1.0 - .750 * elbow

        # Match the reference's almost-straight hanging arm: the elbow coupler
        # sits about 1.8 cm farther from the torso while the shoulder and hand
        # positions remain unchanged.  Apply the same smooth bow to the rest
        # bones below so animation does not have to stretch into this silhouette.
        elbow_bow = band_weight(original_z, 106.0, 132.0, 4.5) * arm_w
        if elbow_bow > 0.0:
            vertex.co.x += math.copysign(2.00 * elbow_bow, vertex.co.x)

        rear_arm_fin = (
            band_weight(original_z, 116.0, 134.0, 4.0) * arm_w *
            smoothstep(30.0, 38.0, abs(vertex.co.x)) *
            smoothstep(2.5, 6.5, vertex.co.y))
        if rear_arm_fin > 0.0 and vertex.co.y > 2.5:
            compact_y = 2.5 + (vertex.co.y - 2.5) * .10
            vertex.co.y = (vertex.co.y * (1.0 - rear_arm_fin) +
                           compact_y * rear_arm_fin)

        terminal_arm = (
            1.0 - smoothstep(102.0, 110.0, original_z)) * arm_w
        vertex.co.x *= 1.0 - .020 * terminal_arm
        hanging_arm = (
            1.0 - smoothstep(134.0, 145.0, original_z)) * arm_w
        if hanging_arm > 0.0:
            vertex.co.x += math.copysign(4.0 * hanging_arm, vertex.co.x)
        vertex.co.z = remap_z(original_z)

        # Fuller ribcage without changing the Light class shoulder silhouette.
        chest = band_weight(original_z, 116.0, 148.0, 8.0) * torso_w
        vertex.co.x *= 1.0 + 0.320 * chest
        vertex.co.y *= 1.0 + 0.100 * chest
        back_shell = chest * smoothstep(1.5, 6.0, vertex.co.y)
        if back_shell > 0.0:
            vertex.co.y = 2.0 + (vertex.co.y - 2.0) * (
                1.0 - .120 * back_shell)

        # Replace the inherited spherical robot pauldron with the prototype's
        # flatter nested shoulder envelope.  This edits the continuous skinned
        # shell itself: no cap is stacked over the vendor armor.  The outer edge
        # is only slightly tightened (the measured width is already close), while
        # the front/back dome and high crown are compressed much more strongly.
        shoulder_shell = (
            band_weight(original_z, 133.0, 154.5, 4.0) * shoulder_w *
            smoothstep(18.0, 27.0, abs(vertex.co.x)))
        if shoulder_shell > 0.0:
            center_y = 3.0
            vertex.co.y = center_y + (vertex.co.y - center_y) * (
                1.0 - .300 * shoulder_shell)
            lateral = abs(vertex.co.x)
            if lateral > 28.0:
                compact = 28.0 + (lateral - 28.0) * .88
                vertex.co.x = math.copysign(
                    lateral * (1.0 - shoulder_shell) +
                    compact * shoulder_shell, vertex.co.x)
            crown = smoothstep(146.0, 153.5, original_z) * shoulder_shell
            if crown > 0.0 and vertex.co.z > 147.0:
                flattened = 147.0 + (vertex.co.z - 147.0) * .52
                vertex.co.z = vertex.co.z * (1.0 - crown) + flattened * crown

        # Four vendor lat/shoulder fins sit behind the arm in profile.  They are
        # torso-weighted rather than elbow-weighted, which is why the arm cleanup
        # could not touch them.  Fold that exact continuous shell back onto the
        # scapular envelope shown in the prototype; no cover or hidden overlap.
        rear_fin = (
            band_weight(original_z, 122.0, 140.0, 4.0) *
            smoothstep(10.0, 16.0, abs(vertex.co.x)) *
            smoothstep(5.0, 9.0, vertex.co.y) *
            min(1.0, torso_w + shoulder_w))
        if rear_fin > 0.0 and vertex.co.y > 5.5:
            seated_y = 5.5 + (vertex.co.y - 5.5) * .12
            vertex.co.y = vertex.co.y * (1.0 - rear_fin) + seated_y * rear_fin

        # Fill the mechanical pinch at waist and pelvis.  Torso-weight gating is
        # critical: hands happen to sit at this height and must not be pushed out.
        waist = band_weight(original_z, 91.0, 121.0, 7.0) * torso_w
        vertex.co.x *= 1.0 + 0.070 * waist
        vertex.co.y *= 1.0 + 0.080 * waist

        # Give the upper legs a slightly less skeletal read while scaling around
        # each leg's own center, so stance width and hip pivots remain unchanged.
        thigh = band_weight(original_z, 53.0, 96.0, 8.0) * leg_w
        if thigh > 0.0:
            leg_center_x = 9.0 if vertex.co.x >= 0.0 else -9.0
            vertex.co.x = leg_center_x + (vertex.co.x - leg_center_x) * (
                1.0 + 0.080 * thigh)
            vertex.co.x += (1.0 if vertex.co.x >= 0.0 else -1.0) * thigh
            vertex.co.y *= 1.0 + 0.080 * thigh

        # The approved knee is a real armored joint, not the source's narrow
        # transition. Measured front-view width is 14.9% larger than the current
        # pass, so expand around each knee centre without changing stance.  The
        # first +22% correction closed roughly half of the measured gap; +37%
        # lands the joint envelope on the approved front-view width while the
        # unchanged centre keeps the knees directly below the hips.
        knee_w = group_weight(
            mesh_obj, vertex,
            ("thigh_stretch", "thigh_twist", "leg_stretch", "leg_twist"))
        knee = band_weight(original_z, 47.0, 64.0, 5.5) * knee_w
        if knee > 0.0:
            knee_center_x = 12.0 if vertex.co.x >= 0.0 else -12.0
            vertex.co.x = knee_center_x + (vertex.co.x - knee_center_x) * (
                1.0 + 0.370 * knee)
            vertex.co.y *= 1.0 + 0.080 * knee

        # The approved silhouette carries human calf volume above comparatively
        # compact boots.  Treat those regions independently: expanding the whole
        # lower leg made the already-large mechanical feet even heavier.  The
        # first +30% pass changed the normalized envelope by only seven pixels;
        # the target needs another sixteen pixels per outside edge, equivalent
        # to about 3.2 source units at this camera scale.
        calf_w = group_weight(
            mesh_obj, vertex, ("leg_stretch", "leg_twist"))
        calf = band_weight(original_z, 17.0, 53.0, 6.0) * calf_w
        if calf > 0.0:
            side = 1.0 if vertex.co.x >= 0.0 else -1.0
            # Human calves carry their visual mass on the lateral head.  A
            # symmetric scale also pushed the medial shell into the leg gap and
            # failed the three-quarter proof.  Hold that inner contour exactly
            # and grow only the outward half of the existing continuous shell.
            lateral = side * vertex.co.x
            outward_mask = smoothstep(12.0, 16.0, lateral)
            vertex.co.x += side * 4.50 * outward_mask * calf
            vertex.co.x += side * 1.5 * calf
            vertex.co.y *= 1.0 + 0.100 * calf

        foot_w = group_weight(mesh_obj, vertex, ("foot", "toes_"))
        toe_w = group_weight(mesh_obj, vertex, ("toes_",))
        foot = (1.0 - smoothstep(12.0, 20.0, original_z)) * foot_w
        if foot > 0.0:
            foot_center_x = 14.26 if vertex.co.x >= 0.0 else -14.26
            vertex.co.x = foot_center_x + (vertex.co.x - foot_center_x) * (
                1.0 - 0.180 * foot)
            vertex.co.x += (3.0 if vertex.co.x >= 0.0 else -3.0) * foot
            foot_center_y = 5.25
            vertex.co.y = foot_center_y + (vertex.co.y - foot_center_y) * (
                1.0 - 0.350 * foot)

            # The source terminates in three long pointed toe claws.  Preserve
            # their authored panels and weights, but bring the tips onto one
            # shallow manufactured toe plane.  This turns the existing topology
            # into the prototype's broad segmented boot without adding a cover,
            # hidden overlap, or a rigid foreign shell.
            toe_tip = smoothstep(8.5, 17.0, -original_y) * toe_w * foot
            if toe_tip > 0.0 and vertex.co.y < -10.8:
                blunt_y = -10.8 + (vertex.co.y + 10.8) * 0.10
                vertex.co.y = (vertex.co.y * (1.0 - toe_tip) +
                               blunt_y * toe_tip)
            if toe_tip > 0.0:
                # Flatten the raised talon ridges into one low toe-cap crown and
                # soften only the extreme lateral corner.  The three authored
                # panels remain visible as seams, but their shared envelope reads
                # as a manufactured boot rather than three separate claws.
                if vertex.co.z > 5.35:
                    flat_z = 5.35 + (vertex.co.z - 5.35) * .18
                    vertex.co.z = (vertex.co.z * (1.0 - toe_tip) +
                                   flat_z * toe_tip)
                side = 1.0 if vertex.co.x >= 0.0 else -1.0
                lateral = side * vertex.co.x
                if lateral > 26.0:
                    compact_x = 26.0 + (lateral - 26.0) * .20
                    vertex.co.x = side * (
                        lateral * (1.0 - toe_tip) + compact_x * toe_tip)

        # A larger helmet/cranium, blended through the neck seal.  Vertical head
        # growth already comes from Z_REMAP; this supplies matching width/depth.
        head_blend = smoothstep(146.0, 158.0, original_z) * head_w
        head_anchor = 151.60
        vertex.co.z = head_anchor + (vertex.co.z - head_anchor) * (
            1.0 + (HEAD_HEIGHT - 1.0) * head_blend)
        # The concept's helmet is deliberately human-sized rather than the
        # source Hunter's underscale robotic cranium.  The coefficient is derived
        # from normalized front-view bounds in the approved 512 px reference,
        # while retaining every authored face and UV seam.
        # The whole-body width pass already supplies most of the approved cranial
        # width.  This remaining local amount preserves the target head/body ratio.
        vertex.co.x *= 1.0 + 0.023 * head_blend
        # The approved helmet has a rounded human cranial cap, not the source's
        # pinched spear point. Preserve visor width and gently fill the crown.
        crown = smoothstep(162.0, 173.5, original_z) * head_w
        vertex.co.x *= 1.0 + 0.040 * crown
        # The source helmet is shallow front-to-back; a slightly stronger depth
        # correction produces believable cranial volume in profile.
        vertex.co.y *= 1.0 + 0.050 * head_blend

        changed += 1

    mesh_obj.data.update()
    print("  deformed %s: %d vertices" % (mesh_obj.name, changed))


def deform_armature(armature):
    """Move every rest-bone endpoint through the same height mapping."""
    bpy.context.view_layer.objects.active = armature
    armature.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")

    # Capture first; connected edit bones can propagate endpoint writes.
    snapshots = {
        bone.name: (bone.head.copy(), bone.tail.copy(), bone.use_connect)
        for bone in armature.data.edit_bones
    }
    for bone in armature.data.edit_bones:
        bone.use_connect = False
    for bone in armature.data.edit_bones:
        head, tail, _ = snapshots[bone.name]
        if bone.name.startswith(LEG_GROUP_PREFIXES):
            def place_leg_endpoint(point):
                side = 1.0 if point.x >= 0.0 else -1.0
                if point.z >= 76.0:
                    shift = 1.0
                elif point.z >= 33.0:
                    shift = 1.5
                else:
                    shift = 3.0
                point.x += side * shift
            place_leg_endpoint(head)
            place_leg_endpoint(tail)
        else:
            head.x *= SILHOUETTE_WIDTH
            tail.x *= SILHOUETTE_WIDTH
            if bone.name.startswith(ARM_GROUP_PREFIXES):
                head.x *= 1.0 - .055 * smoothstep(128.0, 140.0, head.z)
                tail.x *= 1.0 - .055 * smoothstep(128.0, 140.0, tail.z)
                head.x *= 1.0 - 0.270 * (
                    1.0 - smoothstep(120.0, 146.0, head.z))
                tail.x *= 1.0 - 0.270 * (
                    1.0 - smoothstep(120.0, 146.0, tail.z))
                head.x += math.copysign(
                    2.00 * band_weight(head.z, 106.0, 132.0, 4.5), head.x)
                tail.x += math.copysign(
                    2.00 * band_weight(tail.z, 106.0, 132.0, 4.5), tail.x)
                head.x *= 1.0 - .020 * (
                    1.0 - smoothstep(102.0, 110.0, head.z))
                tail.x *= 1.0 - .020 * (
                    1.0 - smoothstep(102.0, 110.0, tail.z))
                head.x += math.copysign(
                    4.0 * (1.0 - smoothstep(134.0, 145.0, head.z)), head.x)
                tail.x += math.copysign(
                    4.0 * (1.0 - smoothstep(134.0, 145.0, tail.z)), tail.x)
        head.z = remap_z(head.z)
        tail.z = remap_z(tail.z)
        if bone.name.startswith(("head", "neck")):
            if head.z > 151.60:
                head.z = 151.60 + (head.z - 151.60) * HEAD_HEIGHT
            if tail.z > 151.60:
                tail.z = 151.60 + (tail.z - 151.60) * HEAD_HEIGHT
        bone.head = head
        bone.tail = tail
    for bone in armature.data.edit_bones:
        bone.use_connect = snapshots[bone.name][2]

    bpy.ops.object.mode_set(mode="OBJECT")
    armature.select_set(False)
    print("  remapped armature rest pose: %d bones" % len(snapshots))


def author_production_normals(mesh_obj):
    """Smooth broad shells while retaining deliberate manufactured creases."""
    for polygon in mesh_obj.data.polygons:
        polygon.use_smooth = True
    mesh_obj.data.set_sharp_from_angle(angle=math.radians(46.0))
    bpy.context.view_layer.objects.active = mesh_obj
    mesh_obj.select_set(True)
    weighted = mesh_obj.modifiers.new("Production weighted normals", "WEIGHTED_NORMAL")
    weighted.keep_sharp = True
    weighted.weight = 55
    mesh_obj.modifiers.move(len(mesh_obj.modifiers) - 1, 0)
    bpy.ops.object.modifier_apply(modifier=weighted.name)
    mesh_obj.select_set(False)


def recess_integral_panel_seams(mesh_obj):
    """Cut prototype plate breaks into the existing weighted armor shell.

    The seam vertices remain part of the original manifold and retain their
    exact UVs and skin weights.  This is deliberately not a second shell: the
    selected boundary loop moves inward by a region-specific manufactured seam
    depth and its neighboring plates remain at the authored surface, producing a
    real, animation-safe recess.
    """
    zones = {}
    for vertex in mesh_obj.data.vertices:
        head = group_weight(mesh_obj, vertex, HEAD_GROUP_PREFIXES)
        shoulder = group_weight(
            mesh_obj, vertex, ("shoulder", "arm_stretch", "arm_twist"))
        forearm = group_weight(
            mesh_obj, vertex, ("forearm_stretch", "forearm_twist"))
        knee = group_weight(
            mesh_obj, vertex,
            ("thigh_stretch", "thigh_twist", "leg_stretch", "leg_twist"))
        shin = group_weight(mesh_obj, vertex, ("leg_stretch", "leg_twist"))
        foot = group_weight(mesh_obj, vertex, ("foot", "toes_"))
        x = abs(vertex.co.x)
        y = vertex.co.y
        z = vertex.co.z

        # Three longitudinal crown plates and a five-piece rear occipital shell,
        # matching the approved front/three-quarter/back architecture.  The visor
        # and jaw remain untouched because their silhouette and emissive surface
        # are already correct.
        if head > .55 and z >= 165.2:
            zones[vertex.index] = (
                "helmet_crown", int(x >= 3.1) + int(x >= 6.0))
        elif head > .55 and y >= -1.0 and z >= 156.0:
            zones[vertex.index] = (
                "helmet_rear", int(x >= 3.4) + int(x >= 6.3),
                int(z >= 163.0))

        # Two horizontal couplers divide elbow guard, bracer, and wrist guard.
        elif forearm > .52 and 104.0 <= z <= 129.0:
            zones[vertex.index] = (
                "forearm", int(z >= 112.0) + int(z >= 121.0))

        # These are recessed couplers in the original continuous leg shell—not
        # decorative floating rings.  They separate the prototype's knee cup,
        # long calf plate, ankle guard, and segmented boot while retaining every
        # source UV and skin blend.
        elif knee > .52 and 47.0 <= z <= 65.0:
            zones[vertex.index] = (
                "knee", int(z >= 53.5) + int(z >= 60.5))
        elif shin > .55 and 16.0 <= z <= 48.0:
            zones[vertex.index] = (
                "shin", int(z >= 24.0) + int(z >= 43.0))
        elif foot > .55 and z <= 17.0:
            zones[vertex.index] = (
                "boot", int(z >= 7.0) + int(z >= 13.0))

    seam_depths = {}
    family_depth = {
        "helmet_crown": .28,
        "helmet_rear": .28,
        "forearm": .20,
        "knee": .22,
        "shin": .20,
        "boot": .18,
    }
    for edge in mesh_obj.data.edges:
        first, second = edge.vertices
        first_zone = zones.get(first)
        second_zone = zones.get(second)
        if (first_zone is not None and second_zone is not None and
                first_zone != second_zone and first_zone[0] == second_zone[0]):
            depth = family_depth[first_zone[0]]
            seam_depths[first] = max(seam_depths.get(first, 0.0), depth)
            seam_depths[second] = max(seam_depths.get(second, 0.0), depth)

    normals = {
        index: mesh_obj.data.vertices[index].normal.copy().normalized()
        for index in seam_depths
    }
    for index, normal in normals.items():
        mesh_obj.data.vertices[index].co -= normal * seam_depths[index]
    mesh_obj.data.update()
    print("  recessed integral panel seams on %s: %d vertices" %
          (mesh_obj.name, len(seam_depths)))


def bounds(meshes):
    points = [obj.matrix_world @ vertex.co
              for obj in meshes for vertex in obj.data.vertices]
    minimum = [min(point[index] for point in points) for index in range(3)]
    maximum = [max(point[index] for point in points) for index in range(3)]
    return minimum, maximum


def belt_ring_mesh(name):
    """Create the belt as a true hollow shell fitted around the Hunter waist."""
    segments = 64
    center_y = -4.8
    # The strap itself conforms to the tapered waist; the pouch bodies create the
    # wider utility silhouette.  Keeping those roles separate removes the hollow
    # side gap seen in the first proof while preserving the concept's belt width.
    outer_x, outer_y = 22.8, 12.5
    inner_x, inner_y = 20.0, 9.75
    # A narrow webbing strap remains visible between the larger equipment
    # modules, matching the reference back instead of reading as a rigid girdle.
    bottom, top = 94.0, 98.4
    vertices = []
    # Four loops: outer bottom/top, inner bottom/top.  Dimensions were measured
    # from torso-weighted Hunter vertices; the inner shell sinks only 2-4 mm into
    # the waist instead of hovering in front of it.
    for radius_x, radius_y, z in (
            (outer_x, outer_y, bottom), (outer_x, outer_y, top),
            (inner_x, inner_y, bottom), (inner_x, inner_y, top)):
        for index in range(segments):
            angle = math.tau * index / segments
            vertices.append((radius_x * math.sin(angle),
                             center_y - radius_y * math.cos(angle), z))

    faces = []
    for index in range(segments):
        nxt = (index + 1) % segments
        ob, ot = index, segments + index
        ib, it = segments * 2 + index, segments * 3 + index
        nob, not_ = nxt, segments + nxt
        nib, nit = segments * 2 + nxt, segments * 3 + nxt
        faces.extend((
            (ob, nob, not_, ot),       # outward wall
            (it, nit, nib, ib),        # inward wall
            (ot, not_, nit, it),       # top bridge
            (ib, nib, nob, ob),        # bottom bridge
        ))

    mesh = bpy.data.meshes.new(name + "Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    return obj


def beveled_box(name, location, dimensions, rotation_z, bevel=.42):
    """Build one tangent-aligned hard-surface part with manufactured edge radii."""
    bpy.ops.mesh.primitive_cube_add(location=location,
                                    rotation=(0.0, 0.0, rotation_z))
    obj = bpy.context.object
    obj.name = name
    obj.dimensions = dimensions
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    modifier = obj.modifiers.new("Manufactured edge radius", "BEVEL")
    modifier.width = bevel
    modifier.segments = 3
    modifier.limit_method = "ANGLE"
    modifier.harden_normals = True
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.modifier_apply(modifier=modifier.name)
    return obj


def beveled_trapezoid(name, location, bottom_width, top_width, depth,
                       height, rotation_z, bevel=.34):
    """Build a tapered pouch whose silhouette reads as sewn field equipment."""
    bottom = -height * .5
    top = height * .5
    half_depth = depth * .5
    vertices = (
        (-bottom_width * .5, -half_depth, bottom),
        (bottom_width * .5, -half_depth, bottom),
        (bottom_width * .5, half_depth, bottom),
        (-bottom_width * .5, half_depth, bottom),
        (-top_width * .5, -half_depth, top),
        (top_width * .5, -half_depth, top),
        (top_width * .5, half_depth, top),
        (-top_width * .5, half_depth, top),
    )
    faces = (
        (0, 1, 2, 3), (4, 7, 6, 5),
        (0, 4, 5, 1), (1, 5, 6, 2),
        (2, 6, 7, 3), (4, 0, 3, 7),
    )
    mesh = bpy.data.meshes.new(name + "Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    obj.location = location
    obj.rotation_euler.z = rotation_z
    modifier = obj.modifiers.new("Manufactured edge radius", "BEVEL")
    modifier.width = bevel
    modifier.segments = 3
    modifier.limit_method = "ANGLE"
    modifier.harden_normals = True
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.modifier_apply(modifier=modifier.name)
    return obj


def union_into(target, part):
    """Make fitted belt pieces one manifold assembly, never a floating stack."""
    bpy.context.view_layer.objects.active = target
    modifier = target.modifiers.new("Puzzle-fit union", "BOOLEAN")
    modifier.operation = "UNION"
    modifier.solver = "EXACT"
    modifier.object = part
    bpy.ops.object.modifier_apply(modifier=modifier.name)
    bpy.data.objects.remove(part, do_unlink=True)


def decimate_rigged_copy(source, name, ratio):
    """Create a lower-cost copy while preserving UVs, materials, and weights."""
    duplicate = source.copy()
    duplicate.data = source.data.copy()
    duplicate.name = name
    bpy.context.collection.objects.link(duplicate)
    bpy.context.view_layer.objects.active = duplicate
    duplicate.select_set(True)
    modifier = duplicate.modifiers.new("Production LOD reduction", "DECIMATE")
    modifier.decimate_type = "COLLAPSE"
    modifier.ratio = ratio
    modifier.use_collapse_triangulate = True
    # Place reduction before the armature so applying it cannot bake a pose.
    duplicate.modifiers.move(len(duplicate.modifiers) - 1, 0)
    bpy.ops.object.modifier_apply(modifier=modifier.name)
    duplicate.select_set(False)
    return duplicate


def build_belt(armature):
    """Build the concept's low-profile utility belt as one skinned hard-surface part."""
    belt = belt_ring_mesh("HunterBelt_Master")
    center_y = -4.8
    outer_x, outer_y = 22.8, 12.5

    # The approved belt has a readable cadence of field pouches at the front and
    # hips, with exposed webbing across the rear—not an unbroken box necklace.
    # Every pouch still penetrates the strap by .55 cm and is boolean-unified, so
    # the visible gaps are intentional negative space rather than floating parts.
    pouch_angles = (-118, -86, -54, -25, 25, 54, 86, 118)
    for serial, degrees in enumerate(pouch_angles):
        angle = math.radians(degrees)
        outward = Vector((math.sin(angle), -math.cos(angle), 0.0))
        anchor = Vector((outer_x * math.sin(angle),
                         center_y - outer_y * math.cos(angle), 96.20))
        width = 5.25 if abs(degrees) > 70 else 5.65
        depth = 2.55 if abs(degrees) > 95 else 2.85
        center = anchor + outward * (depth * .5 - .55)
        pouch = beveled_trapezoid(
            "HunterBelt_Pouch_%02d" % serial, center,
            width, width * .88, depth, 5.85, angle, .34)

        # A shallow integrated closure gives the small silhouette break visible in
        # the target without laying a loose card on top of the pouch.
        flap_center = center + outward * (depth * .5 - .10) + Vector((0, 0, .85))
        flap = beveled_box(
            "HunterBelt_Flap_%02d" % serial, flap_center,
            (width * .70, .64, 1.90), angle, .20)
        union_into(pouch, flap)
        union_into(belt, pouch)

    # Central buckle is intentionally shallower than the pouches and keys into the
    # ring.  Its long axis follows the front tangent exactly.
    buckle = beveled_box(
        "HunterBelt_Buckle", (0.0, center_y - outer_y - .65, 96.20),
        (6.10, 2.05, 5.35), 0.0, .34)
    union_into(belt, buckle)

    # Finish the union as a manufactured component rather than a boolean artifact.
    bpy.context.view_layer.objects.active = belt
    bevel = belt.modifiers.new("Final seam radius", "BEVEL")
    bevel.width = .22
    bevel.segments = 2
    bevel.limit_method = "ANGLE"
    bevel.harden_normals = True
    bpy.ops.object.modifier_apply(modifier=bevel.name)
    weighted = belt.modifiers.new("Production weighted normals", "WEIGHTED_NORMAL")
    weighted.keep_sharp = True
    bpy.ops.object.modifier_apply(modifier=weighted.name)

    # A dedicated material marker lets CharacterForge retain a dark webbing finish
    # instead of replacing this small equipment part with the armor ceramic.
    material = bpy.data.materials.get("HunterBelt")
    if material is None:
        material = bpy.data.materials.new("HunterBelt")
    belt.data.materials.append(material)

    # Stable, non-overlapping UVs for future authored wear without changing geometry.
    belt.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(58.0), island_margin=.025)
    bpy.ops.object.mode_set(mode="OBJECT")
    belt.select_set(False)

    # Match the imported skinned meshes: centimetre vertex coordinates under the
    # armature's 0.01 root scale, all vertices carried by the pelvis/root bone.
    belt.parent = armature
    belt.matrix_parent_inverse = Matrix.Identity(4)
    belt.location = Vector((0.0, 0.0, 0.0))
    group = belt.vertex_groups.new(name="root.x")
    group.add(list(range(len(belt.data.vertices))), 1.0, "REPLACE")
    armature_modifier = belt.modifiers.new("root", "ARMATURE")
    armature_modifier.object = armature
    belt.name = "HunterBelt_LOD0"

    belts = [belt]
    belts.append(decimate_rigged_copy(
        belt, "HunterBelt_LOD1", .52))
    belts.append(decimate_rigged_copy(
        belt, "HunterBelt_LOD2", .24))
    print("  built puzzle-fit Hunter belt: %d vertices, %d LOD renderers" %
          (len(belt.data.vertices), len(belts)))
    return belts


def sampled_outline(points, samples_per_edge=3):
    """Return a stable, clockwise perimeter with evenly sampled straight seams."""
    result = []
    for index, start in enumerate(points):
        end = points[(index + 1) % len(points)]
        for sample in range(samples_per_edge):
            t = sample / samples_per_edge
            result.append((start[0] * (1.0 - t) + end[0] * t,
                           start[1] * (1.0 - t) + end[1] * t))
    return result


def body_surface_y(bvh, source, x, z, front):
    """Sample the actual deformed LOD0 shell; never estimate a body parabola."""
    origin = Vector((x, -100.0 if front else 100.0, z))
    direction = Vector((0.0, 1.0 if front else -1.0, 0.0))
    hit, _normal, _face, _distance = bvh.ray_cast(origin, direction, 240.0)
    if hit is not None:
        return hit.y
    # A plate corner can deliberately sit just outside a concave silhouette where
    # an axial ray has no triangle.  Seat that corner on the nearest same-side body
    # vertex instead of inventing a depth value or leaving it airborne.
    side = [vertex for vertex in source.data.vertices
            if (vertex.co.y <= 0.0) == front]
    nearest = min(side, key=lambda vertex:
                  (vertex.co.x - x) ** 2 + (vertex.co.z - z) ** 2)
    return nearest.co.y


def transfer_nearest_weights(source, destination):
    """Copy the source rig's local skin blend to every seated panel vertex."""
    tree = KDTree(len(source.data.vertices))
    for vertex in source.data.vertices:
        tree.insert(vertex.co, vertex.index)
    tree.balance()
    groups = {}
    for source_group in source.vertex_groups:
        groups[source_group.index] = destination.vertex_groups.new(
            name=source_group.name)
    for vertex in destination.data.vertices:
        _point, nearest, _distance = tree.find(vertex.co)
        source_vertex = source.data.vertices[nearest]
        for link in source_vertex.groups:
            groups[link.group].add([vertex.index], link.weight, "REPLACE")


def shoulder_panel_zone(source, polygon):
    """Assign a source shoulder face to one of three prototype plate bands."""
    vertices = [source.data.vertices[index] for index in polygon.vertices]
    shoulder_weight = sum(group_weight(
        source, vertex, ("shoulder", "arm_stretch", "arm_twist"))
        for vertex in vertices) / len(vertices)
    x = sum(vertex.co.x for vertex in vertices) / len(vertices)
    z = sum(vertex.co.z for vertex in vertices) / len(vertices)
    if shoulder_weight < .25 or abs(x) < 18.5 or not 132.0 <= z <= 154.0:
        return None
    side = "L" if x > 0.0 else "R"
    if z >= 147.0:
        band = "Crown"
    elif z >= 139.5:
        band = "Middle"
    else:
        band = "Lower"
    return side + "_" + band


def recess_shoulder_bed(mesh_obj, depth=.48):
    """Remove the exact source volume occupied by the replacement pauldrons."""
    selected = {
        vertex_index
        for polygon in mesh_obj.data.polygons
        if shoulder_panel_zone(mesh_obj, polygon) is not None
        for vertex_index in polygon.vertices
    }
    normals = {
        index: mesh_obj.data.vertices[index].normal.copy().normalized()
        for index in selected
    }
    for index, normal in normals.items():
        mesh_obj.data.vertices[index].co -= normal * depth
    mesh_obj.data.update()
    print("  recessed shoulder replacement bed on %s: %d vertices" %
          (mesh_obj.name, len(selected)))


def create_conformal_shoulder_patch(name, source, face_indices, thickness=.48):
    """Copy one source-face band, open a projected seam, and solidify inward."""
    source_indices = sorted({
        vertex_index
        for face_index in face_indices
        for vertex_index in source.data.polygons[face_index].vertices
    })
    index_map = {source_index: local_index
                 for local_index, source_index in enumerate(source_indices)}
    faces = [tuple(index_map[index] for index in
                   source.data.polygons[face_index].vertices)
             for face_index in face_indices]

    # Only perimeter vertices move.  Projecting their tiny contraction back onto
    # the selected original surface preserves contact and curvature while opening
    # a real 2-3 mm manufactured seam between neighboring puzzle pieces.
    edge_counts = {}
    for face in faces:
        for index, first in enumerate(face):
            second = face[(index + 1) % len(face)]
            edge = tuple(sorted((first, second)))
            edge_counts[edge] = edge_counts.get(edge, 0) + 1
    boundary = {vertex for edge, count in edge_counts.items() if count == 1
                for vertex in edge}
    vertices = [source.data.vertices[index].co.copy()
                for index in source_indices]
    center = sum(vertices, Vector()) / max(1, len(vertices))
    patch_bvh = BVHTree.FromPolygons(
        [source.data.vertices[index].co.copy()
         for index in range(len(source.data.vertices))],
        [tuple(source.data.polygons[index].vertices) for index in face_indices],
        all_triangles=False)
    for local_index in boundary:
        candidate = center + (vertices[local_index] - center) * .982
        hit, _normal, _face, _distance = patch_bvh.find_nearest(candidate)
        if hit is not None:
            vertices[local_index] = hit

    mesh = bpy.data.meshes.new(name + "Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)

    panel_material = bpy.data.materials.get("HunterShoulderPanel")
    if panel_material is None:
        panel_material = bpy.data.materials.new("HunterShoulderPanel")
    seam_material = bpy.data.materials.get("HunterSeam")
    if seam_material is None:
        seam_material = bpy.data.materials.new("HunterSeam")
    obj.data.materials.append(panel_material)
    obj.data.materials.append(seam_material)
    for polygon in obj.data.polygons:
        polygon.use_smooth = True

    uv_layer = obj.data.uv_layers.new(name="UVMap")
    for loop in obj.data.loops:
        vertex = obj.data.vertices[loop.vertex_index].co
        uv_layer.data[loop.index].uv = (
            (math.atan2(vertex.y - 3.0, abs(vertex.x) - 27.0) /
             (2.0 * math.pi)) + .5,
            (vertex.z - 133.0) / 19.0)

    # Copy the exact contributing source-vertex blend before modifiers add rim
    # vertices; Blender propagates those weights through solidification/beveling.
    groups = {group.index: obj.vertex_groups.new(name=group.name)
              for group in source.vertex_groups}
    for local_index, source_index in enumerate(source_indices):
        for link in source.data.vertices[source_index].groups:
            groups[link.group].add([local_index], link.weight, "REPLACE")

    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    solidify = obj.modifiers.new("Seated shoulder plate depth", "SOLIDIFY")
    solidify.thickness = thickness
    solidify.offset = -1.0
    # Even-offset mitering is unsafe on the vendor shoulder's acute clavicle
    # poles: it can amplify a 4.8 mm shell into metre-long spikes.  Plain normal
    # offset keeps every back face within the intentionally recessed bed.
    solidify.use_even_offset = False
    solidify.material_offset = 0
    solidify.material_offset_rim = 1
    bpy.ops.object.modifier_apply(modifier=solidify.name)
    # Do not bevel this extracted topology: the vendor shoulder contains long
    # pole triangles at the clavicle, and an angle bevel turns those poles into
    # distant spikes.  The source shell already carries a manufactured rim and
    # the projected perimeter contraction supplies the visible seam radius.
    weighted = obj.modifiers.new("Shoulder weighted normals", "WEIGHTED_NORMAL")
    weighted.keep_sharp = True
    bpy.ops.object.modifier_apply(modifier=weighted.name)
    obj.select_set(False)
    return obj


def build_shoulder_panels(armature, source):
    """Build six fitted plates from the Hunter's own continuous shoulder shell."""
    zones = {}
    for polygon in source.data.polygons:
        zone = shoulder_panel_zone(source, polygon)
        if zone is not None:
            zones.setdefault(zone, []).append(polygon.index)
    expected = {side + "_" + band for side in ("L", "R")
                for band in ("Crown", "Middle", "Lower")}
    if set(zones) != expected:
        raise RuntimeError("Shoulder plate zoning incomplete: %s" % sorted(zones))
    pieces = [create_conformal_shoulder_patch(
        "HunterPanel_Shoulder_" + zone, source, zones[zone])
        for zone in sorted(zones)]
    bpy.ops.object.select_all(action="DESELECT")
    for piece in pieces:
        piece.select_set(True)
    bpy.context.view_layer.objects.active = pieces[0]
    bpy.ops.object.join()
    panels = bpy.context.object
    panels.name = "HunterShoulderPanels_LOD0"
    panels.parent = armature
    panels.matrix_parent_inverse = Matrix.Identity(4)
    panels.location = Vector((0.0, 0.0, 0.0))
    modifier = panels.modifiers.new("Hunter rig", "ARMATURE")
    modifier.object = armature
    lods = [panels]
    lods.append(decimate_rigged_copy(
        panels, "HunterShoulderPanels_LOD1", .62))
    lods.append(decimate_rigged_copy(
        panels, "HunterShoulderPanels_LOD2", .52))
    print("  built six conformal shoulder plates: %d LOD renderers" % len(lods))
    return lods


def helmet_panel_zone(source, polygon):
    """Map one source helmet face to an approved crown/temple/rear plate."""
    vertices = [source.data.vertices[index] for index in polygon.vertices]
    head_weight = sum(group_weight(
        source, vertex, HEAD_GROUP_PREFIXES) for vertex in vertices) / len(vertices)
    if head_weight < .58:
        return None
    x = sum(vertex.co.x for vertex in vertices) / len(vertices)
    y = sum(vertex.co.y for vertex in vertices) / len(vertices)
    z = sum(vertex.co.z for vertex in vertices) / len(vertices)
    # Crown plates run front-to-back and preserve the exact approved silhouette.
    if z >= 166.0:
        if x < -3.2:
            return "Crown_R"
        if x > 3.2:
            return "Crown_L"
        return "Crown_C"
    # The approved rear helmet is a five-piece occipital shell surrounding the
    # circular team mark. Keep the lower neck seal exposed as dark flexure.
    if y >= -.5 and z >= 156.0:
        if x < -3.5:
            return "Rear_R"
        if x > 3.5:
            return "Rear_L"
        return "Rear_C"
    # Side plates frame but never cover the emissive visor or black jaw insert.
    if abs(x) >= 5.0 and z >= 155.0:
        return "Temple_R" if x < 0.0 else "Temple_L"
    return None


def create_surface_patch(name, source, face_indices):
    """Copy an authored source-face region as a closed, inward-solidified plate."""
    source_indices = sorted({
        vertex_index
        for face_index in face_indices
        for vertex_index in source.data.polygons[face_index].vertices
    })
    index_map = {source_index: local_index
                 for local_index, source_index in enumerate(source_indices)}
    vertices = [source.data.vertices[index].co.copy() for index in source_indices]
    center = sum(vertices, Vector()) / max(1, len(vertices))
    # A 1.8% tangent-plane contraction opens a real recessed seam between plates.
    # Y remains on the sampled shell; the underlying body is cut inward separately.
    for vertex in vertices:
        vertex.x = center.x + (vertex.x - center.x) * .982
        vertex.z = center.z + (vertex.z - center.z) * .982
    faces = [tuple(index_map[index] for index in
                   source.data.polygons[face_index].vertices)
             for face_index in face_indices]
    mesh = bpy.data.meshes.new(name + "Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)

    panel_material = bpy.data.materials.get("HunterPanel")
    if panel_material is None:
        panel_material = bpy.data.materials.new("HunterPanel")
    seam_material = bpy.data.materials.get("HunterSeam")
    if seam_material is None:
        seam_material = bpy.data.materials.new("HunterSeam")
    obj.data.materials.append(panel_material)
    obj.data.materials.append(seam_material)
    for polygon in obj.data.polygons:
        polygon.use_smooth = True

    uv_layer = obj.data.uv_layers.new(name="UVMap")
    for loop in obj.data.loops:
        vertex = obj.data.vertices[loop.vertex_index].co
        uv_layer.data[loop.index].uv = ((vertex.x + 11.0) / 22.0,
                                        (vertex.z - 153.0) / 28.0)

    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    solidify = obj.modifiers.new("Integrated helmet plate depth", "SOLIDIFY")
    solidify.thickness = .42
    solidify.offset = -1.0
    solidify.use_even_offset = True
    solidify.material_offset = 0
    solidify.material_offset_rim = 1
    bpy.ops.object.modifier_apply(modifier=solidify.name)
    bevel = obj.modifiers.new("Helmet seam radius", "BEVEL")
    bevel.width = .09
    bevel.segments = 2
    bevel.limit_method = "ANGLE"
    bevel.harden_normals = True
    bpy.ops.object.modifier_apply(modifier=bevel.name)
    weighted = obj.modifiers.new("Helmet panel weighted normals", "WEIGHTED_NORMAL")
    weighted.keep_sharp = True
    bpy.ops.object.modifier_apply(modifier=weighted.name)
    obj.select_set(False)
    transfer_nearest_weights(source, obj)
    return obj


def build_helmet_panels(armature, source):
    """Build prototype helmet architecture from the Hunter's own skinned shell."""
    zones = {}
    for polygon in source.data.polygons:
        zone = helmet_panel_zone(source, polygon)
        if zone is not None:
            zones.setdefault(zone, []).append(polygon.index)
    pieces = [create_surface_patch("HunterPanel_Helmet_" + zone, source, faces)
              for zone, faces in sorted(zones.items()) if faces]
    if not pieces:
        raise RuntimeError("Helmet panel selection produced no geometry")
    bpy.ops.object.select_all(action="DESELECT")
    for piece in pieces:
        piece.select_set(True)
    bpy.context.view_layer.objects.active = pieces[0]
    bpy.ops.object.join()
    panels = bpy.context.object
    panels.name = "HunterHelmetPanels_LOD0"
    panels.parent = armature
    panels.matrix_parent_inverse = Matrix.Identity(4)
    panels.location = Vector((0.0, 0.0, 0.0))
    modifier = panels.modifiers.new("Hunter rig", "ARMATURE")
    modifier.object = armature
    lods = [panels]
    for lod in (1, 2):
        duplicate = panels.copy()
        duplicate.data = panels.data.copy()
        duplicate.name = "HunterHelmetPanels_LOD%d" % lod
        bpy.context.collection.objects.link(duplicate)
        lods.append(duplicate)
    print("  built %d integrated helmet pieces: %d LOD renderers" %
          (len(pieces), len(lods)))
    return lods


def recess_helmet_bed(mesh_obj):
    """Cut the legacy helmet inward exactly where replacement plates occupy it."""
    body_material = bpy.data.materials.get("HunterBody")
    if body_material is None:
        body_material = bpy.data.materials.new("HunterBody")
    seam_material = bpy.data.materials.get("HunterSeam")
    if seam_material is None:
        seam_material = bpy.data.materials.new("HunterSeam")
    mesh_obj.data.materials.clear()
    mesh_obj.data.materials.append(body_material)
    mesh_obj.data.materials.append(seam_material)
    selected_vertices = set()
    for polygon in mesh_obj.data.polygons:
        if helmet_panel_zone(mesh_obj, polygon) is None:
            polygon.material_index = 0
            continue
        polygon.material_index = 1
        selected_vertices.update(polygon.vertices)
    normals = {index: mesh_obj.data.vertices[index].normal.copy().normalized()
               for index in selected_vertices}
    for index, normal in normals.items():
        mesh_obj.data.vertices[index].co -= normal * .42
    mesh_obj.data.update()
    print("  recessed helmet bed on %s: %d vertices" %
          (mesh_obj.name, len(selected_vertices)))


def seated_panel(name, outline, bvh, source, front, thickness=.78):
    """Build one closed plate whose entire inner face touches the body shell.

    Two concentric authored rings give the visible face enough topology to follow
    the actual torso curvature.  The hidden ring is sampled at the exact same x/z
    coordinates, so there is neither an air gap nor an intersecting back slab.
    """
    # Five samples per authored seam keep the visible plate edge following the
    # curved body instead of reading as a straight card in profile.
    perimeter = sampled_outline(outline, 5)
    center = Vector((
        sum(point[0] for point in perimeter) / len(perimeter),
        sum(point[1] for point in perimeter) / len(perimeter)))
    # A deliberate recessed seam separates adjacent puzzle pieces. The source
    # shell was cut in under the whole assembly, so these are true gaps exposing
    # the undersuit—not dark lines painted over intersecting plates.
    perimeter = [(center.x + (x - center.x) * .94,
                  center.y + (z - center.y) * .94) for x, z in perimeter]
    center = Vector((
        sum(point[0] for point in perimeter) / len(perimeter),
        sum(point[1] for point in perimeter) / len(perimeter)))
    middle = [(center.x + (x - center.x) * .54,
               center.y + (z - center.y) * .54) for x, z in perimeter]
    rings = (perimeter, middle, [(center.x, center.y)])
    direction = -1.0 if front else 1.0

    outer = []
    inner = []
    for ring in rings:
        surfaces = []
        for x, z in ring:
            # The source shell has already been cut inward by exactly the plate
            # depth in prepare_panel_bed().  Sampling it without a fitted plane or
            # smoothing preserves exact contact at every vertex: no air gap, no
            # bridged concavity, and no hidden intersection.
            surfaces.append(body_surface_y(bvh, source, x, z, front))
        if not front and len(surfaces) > 2:
            # At the outer scapular silhouette an axial ray can miss the shell;
            # the nearest-vertex fallback may then jump to a distant rear lobe and
            # produce a card-like spike in strict side view.  Reject only those
            # local depth outliers while retaining the ring's real curvature.
            ordered = sorted(surfaces)
            median = ordered[len(ordered) // 2]
            surfaces = [max(median - 2.2, min(median + 2.2, value))
                        for value in surfaces]
        for (x, z), surface in zip(ring, surfaces):
            inner.append((x, surface, z))
            outer.append((x, surface + direction * thickness, z))
    ring_count = len(perimeter)
    center_index = ring_count * 2
    vertices = outer + inner
    inner_offset = len(outer)
    faces = []
    # Outer and inner annuli.
    for index in range(ring_count):
        nxt = (index + 1) % ring_count
        faces.append((index, nxt, ring_count + nxt, ring_count + index))
        faces.append((inner_offset + ring_count + index,
                      inner_offset + ring_count + nxt,
                      inner_offset + nxt,
                      inner_offset + index))
        faces.append((ring_count + index, ring_count + nxt, center_index))
        faces.append((inner_offset + center_index,
                      inner_offset + ring_count + nxt,
                      inner_offset + ring_count + index))
        # Edge wall: this is the only place outer and seated surfaces meet.
        faces.append((index, inner_offset + index,
                      inner_offset + nxt, nxt))

    mesh = bpy.data.meshes.new(name + "Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    panel_material = bpy.data.materials.get("HunterPanel")
    if panel_material is None:
        panel_material = bpy.data.materials.new("HunterPanel")
    seam_material = bpy.data.materials.get("HunterSeam")
    if seam_material is None:
        seam_material = bpy.data.materials.new("HunterSeam")
    obj.data.materials.append(panel_material)
    obj.data.materials.append(seam_material)
    # Face order is still the authored five-face packet here. Assign the fifth
    # (edge wall) before beveling, because applying a bevel legitimately reorders
    # and inserts polygons.
    for index in range(ring_count):
        obj.data.polygons[index * 5 + 4].material_index = 1
    transfer_nearest_weights(source, obj)
    for polygon in obj.data.polygons:
        polygon.use_smooth = True
    obj.data.set_sharp_from_angle(angle=math.radians(43.0))

    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bevel = obj.modifiers.new("Puzzle seam radius", "BEVEL")
    bevel.width = .18
    bevel.segments = 2
    bevel.limit_method = "ANGLE"
    bevel.harden_normals = True
    bpy.ops.object.modifier_apply(modifier=bevel.name)
    weighted = obj.modifiers.new("Panel weighted normals", "WEIGHTED_NORMAL")
    weighted.keep_sharp = True
    bpy.ops.object.modifier_apply(modifier=weighted.name)
    obj.select_set(False)
    return obj


def build_retopology_panels(armature, source):
    """Reproduce the approved front/back hard-surface grammar as seated pieces."""
    bvh = BVHTree.FromPolygons(
        [vertex.co.copy() for vertex in source.data.vertices],
        [tuple(polygon.vertices) for polygon in source.data.polygons],
        all_triangles=False)
    panel_specs = (
        # Front: a broad collar/pectoral carapace followed by a separate compact
        # abdominal stack.  The earlier single spear-shaped sternum ran from the
        # collar almost to the belt and read as an anatomical superhero suit;
        # these interlocking pieces reproduce the prototype's quiet hard-surface
        # plate cadence over visible flex material.
        ("Collar", [(-10.5, 147.0), (10.5, 147.0), (13.5, 142.5),
                    (8.0, 138.8), (-8.0, 138.8), (-13.5, 142.5)], True, .72),
        ("PectoralUpper_L", [(1.4, 139.0), (10.0, 145.4), (23.5, 142.8),
                             (26.0, 136.0), (18.2, 132.0), (7.2, 134.0)],
         True, .82),
        ("PectoralUpper_R", [(-1.4, 139.0), (-7.2, 134.0), (-18.2, 132.0),
                             (-26.0, 136.0), (-23.5, 142.8), (-10.0, 145.4)],
         True, .82),
        ("PectoralLower_L", [(7.0, 133.2), (18.3, 131.2), (24.5, 135.0),
                             (20.0, 126.8), (8.0, 125.0), (3.7, 129.2)],
         True, .72),
        ("PectoralLower_R", [(-7.0, 133.2), (-3.7, 129.2), (-8.0, 125.0),
                             (-20.0, 126.8), (-24.5, 135.0), (-18.3, 131.2)],
         True, .72),
        ("CoreUpper", [(-5.0, 137.2), (5.0, 137.2), (6.3, 129.2),
                       (0.0, 124.7), (-6.3, 129.2)], True, .80),
        ("Rib_L", [(7.0, 124.7), (19.5, 126.2), (17.0, 118.7),
                   (7.0, 115.9), (3.8, 120.5)], True, .66),
        ("Rib_R", [(-7.0, 124.7), (-3.8, 120.5), (-7.0, 115.9),
                   (-17.0, 118.7), (-19.5, 126.2)], True, .66),
        ("AbdomenUpper", [(-4.8, 123.5), (0.0, 125.3), (4.8, 123.5),
                          (4.1, 116.9), (0.0, 114.8), (-4.1, 116.9)],
         True, .68),
        ("AbdomenMid", [(-4.0, 114.3), (0.0, 116.1), (4.0, 114.3),
                        (3.5, 108.4), (0.0, 106.5), (-3.5, 108.4)],
         True, .64),
        ("AbdomenLower", [(-3.5, 106.0), (0.0, 107.5), (3.5, 106.0),
                          (3.0, 100.4), (0.0, 98.8), (-3.0, 100.4)],
         True, .60),
        # Back: three narrower interlocking scapular families per side feed into
        # the articulated spine.  This removes the previous pair of broad shelves
        # that exaggerated the lats and did not match the prototype's vertical
        # panel flow.
        ("ScapulaInner_L", [(4.5, 144.0), (9.5, 147.0), (13.5, 143.2),
                            (12.4, 136.5), (7.0, 137.2), (4.5, 140.2)],
         False, .74),
        ("ScapulaInner_R", [(-4.5, 144.0), (-4.5, 140.2), (-7.0, 137.2),
                            (-12.4, 136.5), (-13.5, 143.2), (-9.5, 147.0)],
         False, .74),
        ("ScapulaOuter_L", [(12.8, 143.6), (20.0, 144.0), (24.0, 139.6),
                            (21.5, 134.4), (14.0, 136.2), (12.0, 140.0)],
         False, .76),
        ("ScapulaOuter_R", [(-12.8, 143.6), (-12.0, 140.0), (-14.0, 136.2),
                            (-21.5, 134.4), (-24.0, 139.6), (-20.0, 144.0)],
         False, .76),
        ("ScapulaLower_L", [(6.0, 136.5), (13.0, 135.5), (21.0, 133.6),
                            (18.0, 128.2), (9.0, 130.0), (5.0, 134.0)],
         False, .68),
        ("ScapulaLower_R", [(-6.0, 136.5), (-5.0, 134.0), (-9.0, 130.0),
                            (-18.0, 128.2), (-21.0, 133.6), (-13.0, 135.5)],
         False, .68),
        # The approved lower back is intentionally narrow: articulated spine
        # plates sit between visible ribbed undersuit channels. Broad kidney
        # shells were an invented layer and produced the rejected stacked-card
        # silhouette, so they are deliberately absent.
    )
    pieces = [seated_panel("HunterPanel_" + name,
                           [(x * (.90 if front else .80), z)
                            for x, z in outline], bvh, source,
                           front, thickness)
              for name, outline, front, thickness in panel_specs]
    spine_bands = ((139.0, 145.0), (132.0, 138.0), (125.0, 131.0),
                   (118.0, 124.0), (111.0, 117.0), (104.0, 110.0),
                   (98.5, 103.5))
    for index, (bottom, top) in enumerate(spine_bands):
        half = 4.2 if index < 2 else 3.7
        outline = [(-half * .90, top), (half * .90, top),
                   ((half + .55) * .90, bottom + .9),
                   (0.0, bottom), (-(half + .55) * .90, bottom + .9)]
        pieces.append(seated_panel(
            "HunterPanel_Spine_%02d" % index, outline, bvh, source,
            False, .92))

    bpy.ops.object.select_all(action="DESELECT")
    for piece in pieces:
        piece.select_set(True)
    bpy.context.view_layer.objects.active = pieces[0]
    bpy.ops.object.join()
    panels = bpy.context.object
    panels.name = "HunterPanels_LOD0"
    panels.parent = armature
    panels.matrix_parent_inverse = Matrix.Identity(4)
    panels.location = Vector((0.0, 0.0, 0.0))
    modifier = panels.modifiers.new("Hunter rig", "ARMATURE")
    modifier.object = armature

    # Dedicated, stable planar UVs; the panel material never samples random
    # islands from the vendor atlas.
    uv_layer = panels.data.uv_layers.new(name="UVMap")
    for loop in panels.data.loops:
        vertex = panels.data.vertices[loop.vertex_index].co
        uv_layer.data[loop.index].uv = ((vertex.x + 30.0) / 60.0,
                                        (vertex.z - 96.0) / 54.0)

    lods = [panels]
    lods.append(decimate_rigged_copy(
        panels, "HunterPanels_LOD1", .66))
    lods.append(decimate_rigged_copy(
        panels, "HunterPanels_LOD2", .38))
    print("  built %d seated retopology pieces: %d LOD renderers" %
          (len(pieces), len(lods)))
    return lods


def prepare_panel_bed(mesh_obj):
    """Turn covered vendor armor into one smooth, fitted undersuit foundation.

    This is the critical anti-layering operation. The covered source shell moves
    inward by the replacement plate depth while retaining all of its existing
    curvature. The new plates therefore occupy removed volume and finish at the
    original silhouette; they are neither an overlay nor a fitted flat plane.
    """
    changed = 0
    for vertex in mesh_obj.data.vertices:
        z = vertex.co.z
        if z < 98.0 or z > 147.5:
            continue
        torso = group_weight(mesh_obj, vertex, TORSO_GROUP_PREFIXES)
        if torso < .42:
            continue
        x = vertex.co.x
        if abs(x) > 25.0:
            continue
        normal_y = vertex.normal.y
        if vertex.co.y < 0.0 and normal_y < -.20:
            # Front is negative Y; moving toward zero cuts the old plate inward.
            vertex.co.y += .82
            changed += 1
        elif vertex.co.y > 0.0 and normal_y > .20:
            # Back is positive Y; the mirrored operation preserves its recess.
            vertex.co.y -= .82
            changed += 1
    mesh_obj.data.update()
    print("  prepared seated panel bed on %s: %d vertices" %
          (mesh_obj.name, changed))


def main():
    if not os.path.isfile(INPUT_FBX):
        raise FileNotFoundError(INPUT_FBX)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=INPUT_FBX)

    meshes = [obj for obj in bpy.context.scene.objects if obj.type == "MESH"]
    armatures = [obj for obj in bpy.context.scene.objects if obj.type == "ARMATURE"]
    if not meshes or len(armatures) != 1:
        raise RuntimeError("Expected Hunter LOD meshes and exactly one armature")

    # The historical FBX accidentally carried a preview cube/camera/light.  Export
    # only actual skinned Hunter meshes and the armature in this production asset.
    skinned_meshes = [obj for obj in meshes if obj.vertex_groups]
    for obj in list(bpy.context.scene.objects):
        if obj not in skinned_meshes and obj not in armatures:
            bpy.data.objects.remove(obj, do_unlink=True)
    meshes = skinned_meshes

    before_min, before_max = bounds(meshes)
    print("before bounds:", before_min, before_max)

    for mesh in meshes:
        deform_mesh(mesh)
    source_lod0 = next(mesh for mesh in meshes if mesh.name == "Hunter_LOD0")
    shoulder_reference = source_lod0.copy()
    shoulder_reference.data = source_lod0.data.copy()
    shoulder_reference.name = "HunterShoulderSurfaceReference"
    bpy.context.collection.objects.link(shoulder_reference)
    for mesh in meshes:
        recess_shoulder_bed(mesh)
        recess_integral_panel_seams(mesh)
        prepare_panel_bed(mesh)
        author_production_normals(mesh)

    # The vendor's 661-vertex LOD2 is a different silhouette: faceted cranium,
    # mitten hands, straight peg legs, and open shoulder beds.  A controlled
    # reduction of the corrected LOD1 is still inexpensive but remains visibly
    # the same Hunter at distance and preserves the replacement-plate contact.
    source_lod1 = next(mesh for mesh in meshes if mesh.name == "Hunter_LOD1")
    legacy_lod2 = next(mesh for mesh in meshes if mesh.name == "Hunter_LOD2")
    meshes.remove(legacy_lod2)
    bpy.data.objects.remove(legacy_lod2, do_unlink=True)
    replacement_lod2 = decimate_rigged_copy(
        source_lod1, "Hunter_LOD2", .38)
    meshes.append(replacement_lod2)
    print("  replaced divergent vendor LOD2: %d vertices" %
          len(replacement_lod2.data.vertices))
    deform_armature(armatures[0])
    belt_meshes = build_belt(armatures[0])
    meshes.extend(belt_meshes)
    panel_meshes = build_retopology_panels(armatures[0], source_lod0)
    meshes.extend(panel_meshes)
    shoulder_meshes = build_shoulder_panels(
        armatures[0], shoulder_reference)
    meshes.extend(shoulder_meshes)
    bpy.data.objects.remove(shoulder_reference, do_unlink=True)

    after_min, after_max = bounds(meshes)
    print("after bounds:", after_min, after_max)

    # Store reproducible source and the Unity-consumable interchange asset.
    os.makedirs(os.path.dirname(SOURCE_BLEND), exist_ok=True)
    os.makedirs(os.path.dirname(OUTPUT_FBX), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=SOURCE_BLEND)

    bpy.ops.object.select_all(action="DESELECT")
    for obj in meshes + armatures:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = armatures[0]
    bpy.ops.export_scene.fbx(
        filepath=OUTPUT_FBX,
        use_selection=True,
        object_types={"ARMATURE", "MESH"},
        apply_scale_options="FBX_SCALE_ALL",
        bake_space_transform=False,
        use_mesh_modifiers=True,
        # Preserve the repaired source's authored split/custom normals.  FACE writes
        # every triangle as an explicit smoothing boundary and is what caused the
        # first Unity proof to read like a faceted low-poly model.
        mesh_smooth_type="OFF",
        add_leaf_bones=False,
        primary_bone_axis="Y",
        secondary_bone_axis="X",
        armature_nodetype="NULL",
        bake_anim=False,
        path_mode="STRIP",
    )
    print("wrote:", OUTPUT_FBX)
    print("source:", SOURCE_BLEND)


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:
        print("ERROR:", exc)
        raise
