#!/usr/bin/env -S blender --background --python
"""Smooth the crotch V on the humanized Hunter model.

The inner thigh surfaces create a sharp V-shape at the crotch. This script
pushes those vertices outward from the centerline with a smooth falloff,
rounding the junction into a more natural shape.

Operates on the derived SK_Hunter_Codex.fbx (the already-humanized mesh).

Usage:
    blender --background --python Tools/blender/fix_hunter_crotch.py
"""

import bpy, os, sys, math

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))

FBX_PATH = os.path.join(REPO, "Assets", "Meshes", "Character",
                        "SK_Hunter_Codex.fbx")

# Crotch region in normalized height (0=feet, 1=head)
CROTCH_LO = 0.40
CROTCH_HI = 0.52
CROTCH_FALLOFF = 0.03

# How far inward from the thigh edge counts as "inner" (fraction of thigh width)
INNER_FRAC = 0.45

# Maximum outward push as a fraction of the inner threshold distance
PUSH_STRENGTH = 0.60

# Also round the depth (Z) at the very bottom of the V
DEPTH_FILL = 0.30


def patch_fbx_lights():
    try:
        import importlib
        m = importlib.import_module("io_scene_fbx.import_fbx")
        if hasattr(m, "blen_read_light"):
            m.blen_read_light = lambda *a, **k: None
    except Exception:
        pass


def smoothstep(t):
    t = max(0.0, min(1.0, t))
    return t * t * (3.0 - 2.0 * t)


def find_height_axis(mesh_obj):
    mesh = mesh_obj.data
    if not mesh.vertices:
        return 2
    ys = [v.co.y for v in mesh.vertices]
    zs = [v.co.z for v in mesh.vertices]
    return 1 if (max(ys) - min(ys)) > (max(zs) - min(zs)) else 2


def smooth_crotch(mesh_obj, h_idx):
    mesh = mesh_obj.data
    d_idx = 2 if h_idx == 1 else 1

    heights = [v.co[h_idx] for v in mesh.vertices]
    h_min, h_max = min(heights), max(heights)
    h_range = h_max - h_min
    if h_range < 0.01:
        return

    xs = [v.co.x for v in mesh.vertices]
    center_x = (max(xs) + min(xs)) / 2.0

    # Find thigh width at crotch height to calibrate "inner"
    c_lo = h_min + CROTCH_LO * h_range
    c_hi = h_min + CROTCH_HI * h_range
    xs_at_crotch = [abs(v.co.x - center_x) for v in mesh.vertices
                    if c_lo <= v.co[h_idx] <= c_hi]
    if not xs_at_crotch:
        return

    max_x = max(xs_at_crotch)
    inner_threshold = max_x * INNER_FRAC
    push_amount = inner_threshold * PUSH_STRENGTH

    # Depth center for rounding
    ds = [v.co[d_idx] for v in mesh.vertices]
    center_d = (max(ds) + min(ds)) / 2.0

    modified = 0
    for v in mesh.vertices:
        h_norm = (v.co[h_idx] - h_min) / h_range

        # Height weight: strongest at crotch center, fades at edges
        if h_norm < CROTCH_LO - CROTCH_FALLOFF or h_norm > CROTCH_HI + CROTCH_FALLOFF:
            continue
        h_center = (CROTCH_LO + CROTCH_HI) / 2.0
        h_half = (CROTCH_HI - CROTCH_LO) / 2.0 + CROTCH_FALLOFF
        ht = 1.0 - abs(h_norm - h_center) / h_half
        h_weight = smoothstep(ht)
        if h_weight < 0.001:
            continue

        # Lateral distance from center
        dist = abs(v.co.x - center_x)
        if dist > inner_threshold:
            continue

        # Proximity weight: strongest at centerline, zero at threshold
        x_weight = smoothstep(1.0 - dist / inner_threshold)

        w = h_weight * x_weight
        if w < 0.001:
            continue

        # Push outward in X
        push = push_amount * w
        if v.co.x >= center_x:
            v.co.x += push
        else:
            v.co.x -= push

        # Slight depth fill at the very bottom of the V
        d_dist = abs(v.co[d_idx] - center_d)
        if d_dist < inner_threshold * 0.5:
            d_push = push_amount * DEPTH_FILL * w
            if v.co[d_idx] >= center_d:
                v.co[d_idx] += d_push
            else:
                v.co[d_idx] -= d_push

        modified += 1

    print("  crotch smooth: modified %d / %d vertices" % (modified, len(mesh.vertices)))


def main():
    print("=" * 60)
    print("fix_hunter_crotch: smooth the crotch V")
    print("  file: %s" % FBX_PATH)
    print("=" * 60)

    if not os.path.isfile(FBX_PATH):
        print("ERROR: FBX not found: %s" % FBX_PATH)
        sys.exit(2)

    patch_fbx_lights()
    bpy.ops.wm.read_factory_settings(use_empty=True)

    print("importing FBX...")
    bpy.ops.import_scene.fbx(filepath=FBX_PATH)

    meshes = [obj for obj in bpy.context.scene.objects if obj.type == 'MESH']
    print("found %d mesh(es)" % len(meshes))

    for mesh_obj in meshes:
        print("processing: %s (%d verts)" % (mesh_obj.name, len(mesh_obj.data.vertices)))
        bpy.context.view_layer.objects.active = mesh_obj

        h_axis = find_height_axis(mesh_obj)
        print("  height axis: %s" % ("Y" if h_axis == 1 else "Z"))

        smooth_crotch(mesh_obj, h_axis)

    # Recalculate normals
    for mesh_obj in meshes:
        bpy.context.view_layer.objects.active = mesh_obj
        mesh_obj.select_set(True)
        bpy.ops.object.mode_set(mode='EDIT')
        bpy.ops.mesh.select_all(action='SELECT')
        bpy.ops.mesh.normals_make_consistent(inside=False)
        bpy.ops.object.mode_set(mode='OBJECT')
        mesh_obj.select_set(False)

    print("\nexporting to: %s" % FBX_PATH)
    bpy.ops.object.select_all(action='SELECT')
    bpy.ops.export_scene.fbx(
        filepath=FBX_PATH,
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

    size_kb = os.path.getsize(FBX_PATH) / 1024
    print("OK: exported %.0f KB" % size_kb)


if __name__ == "__main__":
    main()
