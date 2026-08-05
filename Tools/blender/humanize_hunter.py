#!/usr/bin/env -S blender --background --python
"""Humanize the Hunter robot body for the Tarsiege Light armor tier.

Targets the body, legs, and midsection — the head was already addressed in the
prior humanize pass and is NOT this script's concern.

Usage:
    blender --background --python Tools/blender/humanize_hunter.py -- [--preview]

Reads:  Assets/FaxLab3D/SciFiRobotCharactersPack/Models/SK_Hunter.fbx
        (or the prior derived model at Assets/Meshes/Character/SK_Hunter_Codex.fbx)
Writes: Assets/Meshes/Character/SK_Hunter_Codex.fbx

Pass --preview to skip export and open a Blender window for visual inspection.

Proportional corrections applied (all preserve armature, UVs, and bone weights):

  Midsection / waist:  widen X ×1.18, deepen Z ×1.10 — kills the wasp-waist
  Lower abdomen:       widen X ×1.12, deepen Z ×1.08 — fills the pelvic gap
  Upper thigh:         widen X ×1.10 — less skeletal at the hip joint
  Mid thigh:           widen X ×1.06 — smoother taper toward the knee
  Knee joint:          widen X ×1.08, deepen Z ×1.06 — covers the mechanical gap
  Shin / calf:         widen X ×1.05 — fills out the lower leg
  Upper torso / chest: widen X ×1.06, deepen Z ×1.04 — broadens the ribcage
"""

import bpy, os, sys, math

# --------------------------------------------------------------------------- config

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))

VENDOR_FBX  = os.path.join(REPO, "Assets", "FaxLab3D",
                           "SciFiRobotCharactersPack", "Models", "SK_Hunter.fbx")
DERIVED_FBX = os.path.join(REPO, "Assets", "Meshes", "Character",
                           "SK_Hunter_Codex.fbx")

# Use the prior derived model if it exists (it already has plantigrade legs,
# transplanted boots/gloves, cranium adjustments). Fall back to the raw vendor.
INPUT_FBX = DERIVED_FBX if os.path.isfile(DERIVED_FBX) else VENDOR_FBX
OUTPUT_FBX = DERIVED_FBX

PREVIEW = "--preview" in sys.argv


# --------------------------------------------------------------------------- helpers

def patch_fbx_lights():
    """Blender 5.x aborts FBX import on light data; stub it out."""
    try:
        import importlib
        m = importlib.import_module("io_scene_fbx.import_fbx")
        if hasattr(m, "blen_read_light"):
            m.blen_read_light = lambda *a, **k: None
    except Exception:
        pass


def smooth_weight(y, lo, hi):
    """Smooth interpolation weight: 1 at the band center, 0 at edges."""
    if y < lo or y > hi:
        return 0.0
    mid = (lo + hi) / 2.0
    half = (hi - lo) / 2.0
    t = 1.0 - abs(y - mid) / half
    return t * t * (3.0 - 2.0 * t)  # smoothstep


def apply_band(mesh_obj, y_lo, y_hi, sx=1.0, sy=1.0, sz=1.0, falloff=0.06):
    """Scale vertices within a Y band with smooth falloff beyond the edges.

    All transforms happen in the mesh object's local space. The armature and
    bone weights are untouched — only vertex positions move.
    """
    mesh = mesh_obj.data
    extended_lo = y_lo - falloff
    extended_hi = y_hi + falloff

    for v in mesh.vertices:
        y = v.co.y  # Blender Z-up after FBX import, but co.y is local mesh Y
        # FBX import with default settings: Y is up in the mesh data
        # But Blender converts to Z-up, so the height axis in vertex data
        # depends on whether the armature applies a rotation.
        # We'll detect the axis in the main function.
        pass  # Placeholder — actual work done in apply_corrections


def find_height_axis(mesh_obj):
    """Determine which local axis is 'up' (height) for this mesh.

    FBX models imported into Blender may have Y-up or Z-up vertex data
    depending on the import settings and any armature transforms.
    """
    mesh = mesh_obj.data
    if not mesh.vertices:
        return 2  # default to Z

    ys = [v.co.y for v in mesh.vertices]
    zs = [v.co.z for v in mesh.vertices]
    y_range = max(ys) - min(ys)
    z_range = max(zs) - min(zs)

    # The axis with the larger range is the height axis
    return 1 if y_range > z_range else 2


# Correction bands: (y_lo, y_hi, scale_lateral, scale_depth)
# Heights are normalized 0..1 where 0=feet, 1=top of head.
# These are applied to the lateral (X) and depth (forward/back) axes.
BANDS = [
    # region               y_lo   y_hi   sx     sz     label
    ("upper_torso",        0.62,  0.74,  1.06,  1.04,  "broaden ribcage"),
    ("midsection",         0.50,  0.62,  1.18,  1.10,  "fill wasp-waist"),
    ("lower_abdomen",      0.42,  0.52,  1.12,  1.08,  "fill pelvic gap"),
    ("upper_thigh",        0.35,  0.44,  1.10,  1.04,  "widen hip joint"),
    ("mid_thigh",          0.26,  0.36,  1.06,  1.03,  "smooth thigh taper"),
    ("knee_joint",         0.22,  0.30,  1.08,  1.06,  "cover knee mechanism"),
    ("shin_calf",          0.12,  0.24,  1.05,  1.03,  "fill lower leg"),
]

FALLOFF = 0.03  # normalized units of smooth blending at band edges


def apply_corrections(mesh_obj, height_axis):
    """Apply all proportional corrections to the mesh vertices."""
    mesh = mesh_obj.data
    h_idx = height_axis  # 1=Y, 2=Z

    # Determine the model's height range and center X
    heights = [v.co[h_idx] for v in mesh.vertices]
    h_min, h_max = min(heights), max(heights)
    h_range = h_max - h_min
    if h_range < 0.01:
        print("WARN: mesh %s has near-zero height range, skipping" % mesh_obj.name)
        return

    # Lateral axis is always X (left-right symmetry axis)
    # Depth axis is the remaining one (Y or Z, whichever isn't height)
    depth_idx = 2 if h_idx == 1 else 1

    # Find the mesh centerline in X (should be ~0 for a symmetric model)
    xs = [v.co.x for v in mesh.vertices]
    center_x = (max(xs) + min(xs)) / 2.0

    # Find depth center
    ds = [v.co[depth_idx] for v in mesh.vertices]
    center_d = (max(ds) + min(ds)) / 2.0

    modified = 0
    for v in mesh.vertices:
        h_norm = (v.co[h_idx] - h_min) / h_range  # 0..1 normalized height

        # Accumulate scaling from all overlapping bands
        total_sx = 1.0
        total_sz = 1.0

        for name, y_lo, y_hi, sx, sz, label in BANDS:
            w = smooth_weight(h_norm, y_lo - FALLOFF, y_hi + FALLOFF)
            if w > 0.001:
                # Blend toward the band's scale factor
                total_sx *= 1.0 + (sx - 1.0) * w
                total_sz *= 1.0 + (sz - 1.0) * w

        if abs(total_sx - 1.0) > 0.001 or abs(total_sz - 1.0) > 0.001:
            # Scale relative to centerline (preserves symmetry)
            v.co.x = center_x + (v.co.x - center_x) * total_sx
            v.co[depth_idx] = center_d + (v.co[depth_idx] - center_d) * total_sz
            modified += 1

    print("  modified %d / %d vertices" % (modified, len(mesh.vertices)))


# --------------------------------------------------------------------------- main

def main():
    print("=" * 60)
    print("humanize_hunter: proportional body corrections")
    print("  input:  %s" % INPUT_FBX)
    print("  output: %s" % OUTPUT_FBX)
    print("=" * 60)

    if not os.path.isfile(INPUT_FBX):
        print("ERROR: input FBX not found: %s" % INPUT_FBX)
        sys.exit(2)

    # Clean scene
    patch_fbx_lights()
    bpy.ops.wm.read_factory_settings(use_empty=True)

    # Import
    print("importing FBX...")
    bpy.ops.import_scene.fbx(filepath=INPUT_FBX)

    # Find all mesh objects (skip armatures, empties, etc.)
    meshes = [obj for obj in bpy.context.scene.objects if obj.type == 'MESH']
    armatures = [obj for obj in bpy.context.scene.objects if obj.type == 'ARMATURE']

    print("found %d mesh(es), %d armature(s)" % (len(meshes), len(armatures)))

    if not meshes:
        print("ERROR: no meshes found in FBX")
        sys.exit(2)

    # Apply corrections to each mesh
    for mesh_obj in meshes:
        print("processing: %s (%d verts)" % (mesh_obj.name, len(mesh_obj.data.vertices)))

        # Need to be in object mode and have the mesh selected
        bpy.context.view_layer.objects.active = mesh_obj

        # Detect height axis
        h_axis = find_height_axis(mesh_obj)
        axis_name = "Y" if h_axis == 1 else "Z"
        print("  height axis: %s" % axis_name)

        apply_corrections(mesh_obj, h_axis)

    # Recalculate normals
    for mesh_obj in meshes:
        bpy.context.view_layer.objects.active = mesh_obj
        mesh_obj.select_set(True)
        bpy.ops.object.mode_set(mode='EDIT')
        bpy.ops.mesh.select_all(action='SELECT')
        bpy.ops.mesh.normals_make_consistent(inside=False)
        bpy.ops.object.mode_set(mode='OBJECT')
        mesh_obj.select_set(False)

    if PREVIEW:
        print("\n--preview: skipping export, opening viewport")
        # Frame all objects
        for area in bpy.context.screen.areas:
            if area.type == 'VIEW_3D':
                override = bpy.context.copy()
                override['area'] = area
                with bpy.context.temp_override(**override):
                    bpy.ops.view3d.view_all()
                break
        return

    # Export
    os.makedirs(os.path.dirname(OUTPUT_FBX), exist_ok=True)
    print("exporting to: %s" % OUTPUT_FBX)

    # Select everything for export
    bpy.ops.object.select_all(action='SELECT')

    bpy.ops.export_scene.fbx(
        filepath=OUTPUT_FBX,
        use_selection=True,
        apply_scale_options='FBX_SCALE_ALL',
        bake_space_transform=False,
        object_types={'ARMATURE', 'MESH'},
        use_mesh_modifiers=True,
        mesh_smooth_type='FACE',
        add_leaf_bones=False,
        primary_bone_axis='Y',
        secondary_bone_axis='X',
        armature_nodetype='NULL',
        bake_anim=False,
        path_mode='STRIP',
    )

    size_kb = os.path.getsize(OUTPUT_FBX) / 1024
    print("OK: exported %.0f KB" % size_kb)
    print("\nNext: reimport in Unity (ForgeCharacter or manual reimport)")


if __name__ == "__main__":
    main()
