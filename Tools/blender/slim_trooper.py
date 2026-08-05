#!/usr/bin/env -S blender --background --python
"""Slim the Trooper model for Light armor — non-uniform proportional thinning.

The stock Trooper reads as Medium/Heavy. This script applies height-band-based
vertex scaling to create a Light armor silhouette: cinched waist, narrower
shoulders, leaner limbs, slightly smaller head. Think sprinter, not linebacker.

Key proportional targets relative to Medium (Tactical at 1.0):
  - V-taper: waist aggressively narrowed, shoulders moderately narrowed
  - Arms: cross-section thinned via a separate pass (height bands alone
    can't thin arm diameter in T-pose — they'd shorten the arms instead)
  - Head: uniformly scaled down toward its own center (not just X/Z)
  - Legs: progressively leaner from thigh to calf

Usage:
    blender --background --python Tools/blender/slim_trooper.py

Reads:  Assets/ThirdParty/SciFiTrooper/Models/SK_SciFiTrooperManV3.fbx
Writes: Assets/Meshes/Character/SK_Trooper_Light.fbx
"""

import bpy, os, sys, math

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))

INPUT_FBX = os.path.join(REPO, "Assets", "ThirdParty", "SciFiTrooper", "Models",
                         "SK_SciFiTrooperManV3.fbx")
OUTPUT_FBX = os.path.join(REPO, "Assets", "Meshes", "Character",
                          "SK_Trooper_Light.fbx")

PREVIEW = "--preview" in sys.argv

# ---------------------------------------------------------------------------
# Height-band corrections (scale < 1.0 = slimming)
# Heights normalized 0..1 where 0=feet, 1=top of head.
# sx = lateral (X, left-right width), sz = depth (front-back).
# The waist is the most aggressive: creates the V-taper.
# ---------------------------------------------------------------------------
BANDS = [
    # region          y_lo   y_hi   sx     sz     label
    ("neck",          0.84,  0.92,  0.90,  0.90,  "thinner neck"),
    ("shoulders",     0.74,  0.84,  0.91,  0.94,  "narrower shoulders"),
    ("upper_chest",   0.66,  0.76,  0.93,  0.95,  "lean upper torso"),
    ("lower_chest",   0.58,  0.68,  0.90,  0.92,  "lean lower torso"),
    ("waist",         0.50,  0.60,  0.82,  0.84,  "cinch the waist"),
    ("lower_abdomen", 0.44,  0.52,  0.86,  0.88,  "narrow hips"),
    ("upper_thigh",   0.36,  0.46,  0.89,  0.91,  "lean thighs"),
    ("mid_thigh",     0.28,  0.38,  0.92,  0.93,  "taper toward knee"),
    ("knee",          0.22,  0.28,  0.94,  0.94,  "thinner knees"),
    ("shin_calf",     0.10,  0.22,  0.94,  0.95,  "lean calves"),
]

FALLOFF = 0.03  # normalized blending at band edges

ARM_THIN_FACTOR = 0.84      # cross-section scale for arm vertices
ARM_X_THRESHOLD_FRAC = 0.30  # fraction of half-width beyond which = arm

HEAD_SCALE = 0.93           # uniform shrink of head toward its center
HEAD_FLOOR_NORM = 0.88      # normalized height above which = head


# ---------------------------------------------------------------------------
def patch_fbx_lights():
    try:
        import importlib
        m = importlib.import_module("io_scene_fbx.import_fbx")
        if hasattr(m, "blen_read_light"):
            m.blen_read_light = lambda *a, **k: None
    except Exception:
        pass


def smooth_weight(y, lo, hi):
    if y < lo or y > hi:
        return 0.0
    mid = (lo + hi) / 2.0
    half = (hi - lo) / 2.0
    t = 1.0 - abs(y - mid) / half
    return t * t * (3.0 - 2.0 * t)


def find_height_axis(mesh_obj):
    mesh = mesh_obj.data
    if not mesh.vertices:
        return 2
    ys = [v.co.y for v in mesh.vertices]
    zs = [v.co.z for v in mesh.vertices]
    return 1 if (max(ys) - min(ys)) > (max(zs) - min(zs)) else 2


# ---------------------------------------------------------------------------
# Pass 1: height-band torso/leg slimming
# ---------------------------------------------------------------------------
def apply_body_slim(mesh_obj, h_idx):
    mesh = mesh_obj.data
    d_idx = 2 if h_idx == 1 else 1

    heights = [v.co[h_idx] for v in mesh.vertices]
    h_min, h_max = min(heights), max(heights)
    h_range = h_max - h_min
    if h_range < 0.01:
        print("  WARN: near-zero height range, skipping")
        return

    xs = [v.co.x for v in mesh.vertices]
    center_x = (max(xs) + min(xs)) / 2.0
    ds = [v.co[d_idx] for v in mesh.vertices]
    center_d = (max(ds) + min(ds)) / 2.0

    modified = 0
    for v in mesh.vertices:
        h_norm = (v.co[h_idx] - h_min) / h_range

        total_sx = 1.0
        total_sz = 1.0
        for _name, y_lo, y_hi, sx, sz, _label in BANDS:
            w = smooth_weight(h_norm, y_lo - FALLOFF, y_hi + FALLOFF)
            if w > 0.001:
                total_sx *= 1.0 + (sx - 1.0) * w
                total_sz *= 1.0 + (sz - 1.0) * w

        if abs(total_sx - 1.0) > 0.001 or abs(total_sz - 1.0) > 0.001:
            v.co.x = center_x + (v.co.x - center_x) * total_sx
            v.co[d_idx] = center_d + (v.co[d_idx] - center_d) * total_sz
            modified += 1

    print("  body slim: modified %d / %d vertices" % (modified, len(mesh.vertices)))


# ---------------------------------------------------------------------------
# Pass 2: arm cross-section thinning
# ---------------------------------------------------------------------------
def thin_arms(mesh_obj, h_idx):
    """Scale arm cross-sections thinner.

    In T-pose the arms extend along ±X. Their 'thickness' is in the height
    and depth axes. We bin arm vertices by X-position, find each bin's
    cross-section center, and scale toward it — correctly thinning the arm
    at each point along its length.
    """
    mesh = mesh_obj.data
    d_idx = 2 if h_idx == 1 else 1

    xs = [v.co.x for v in mesh.vertices]
    center_x = (max(xs) + min(xs)) / 2.0
    half_width = (max(xs) - min(xs)) / 2.0
    threshold = half_width * ARM_X_THRESHOLD_FRAC

    # Bin arm vertices by X position
    BIN_SIZE = half_width * 0.05
    if BIN_SIZE < 0.001:
        return

    bins = {}
    for i, v in enumerate(mesh.vertices):
        dist = abs(v.co.x - center_x)
        if dist > threshold:
            bk = int(v.co.x / BIN_SIZE)
            bins.setdefault(bk, []).append(i)

    modified = 0
    for bk, indices in bins.items():
        n = len(indices)
        c_h = sum(mesh.vertices[i].co[h_idx] for i in indices) / n
        c_d = sum(mesh.vertices[i].co[d_idx] for i in indices) / n

        for i in indices:
            v = mesh.vertices[i]
            # Blend: more thinning further from body
            dist = abs(v.co.x - center_x)
            blend = min(1.0, (dist - threshold) / (half_width * 0.2))
            f = 1.0 + (ARM_THIN_FACTOR - 1.0) * blend

            v.co[h_idx] = c_h + (v.co[h_idx] - c_h) * f
            v.co[d_idx] = c_d + (v.co[d_idx] - c_d) * f
            modified += 1

    print("  arm thinning: modified %d vertices" % modified)


# ---------------------------------------------------------------------------
# Pass 3: head proportional scale-down
# ---------------------------------------------------------------------------
def shrink_head(mesh_obj, h_idx):
    """Uniformly scale the head smaller toward its own center."""
    mesh = mesh_obj.data
    d_idx = 2 if h_idx == 1 else 1

    heights = [v.co[h_idx] for v in mesh.vertices]
    h_min, h_max = min(heights), max(heights)
    h_range = h_max - h_min
    head_floor = h_min + HEAD_FLOOR_NORM * h_range

    head_verts = [v for v in mesh.vertices if v.co[h_idx] >= head_floor]
    if not head_verts:
        return

    # Head center
    cx = sum(v.co.x for v in head_verts) / len(head_verts)
    ch = sum(v.co[h_idx] for v in head_verts) / len(head_verts)
    cd = sum(v.co[d_idx] for v in head_verts) / len(head_verts)

    modified = 0
    for v in mesh.vertices:
        h_norm = (v.co[h_idx] - h_min) / h_range
        if h_norm < HEAD_FLOOR_NORM - FALLOFF:
            continue

        w = smooth_weight(h_norm, HEAD_FLOOR_NORM - FALLOFF, 1.0 + FALLOFF)
        if w < 0.001:
            continue

        f = 1.0 + (HEAD_SCALE - 1.0) * w
        v.co.x = cx + (v.co.x - cx) * f
        v.co[h_idx] = ch + (v.co[h_idx] - ch) * f
        v.co[d_idx] = cd + (v.co[d_idx] - cd) * f
        modified += 1

    print("  head shrink: modified %d vertices" % modified)


# ---------------------------------------------------------------------------
def main():
    print("=" * 60)
    print("slim_trooper: non-uniform proportional thinning")
    print("  input:  %s" % INPUT_FBX)
    print("  output: %s" % OUTPUT_FBX)
    print("=" * 60)

    if not os.path.isfile(INPUT_FBX):
        print("ERROR: input FBX not found: %s" % INPUT_FBX)
        sys.exit(2)

    patch_fbx_lights()
    bpy.ops.wm.read_factory_settings(use_empty=True)

    print("importing FBX...")
    bpy.ops.import_scene.fbx(filepath=INPUT_FBX)

    meshes = [obj for obj in bpy.context.scene.objects if obj.type == 'MESH']
    armatures = [obj for obj in bpy.context.scene.objects if obj.type == 'ARMATURE']
    print("found %d mesh(es), %d armature(s)" % (len(meshes), len(armatures)))

    if not meshes:
        print("ERROR: no meshes found")
        sys.exit(2)

    for mesh_obj in meshes:
        print("\nprocessing: %s (%d verts)" % (mesh_obj.name, len(mesh_obj.data.vertices)))
        bpy.context.view_layer.objects.active = mesh_obj

        h_axis = find_height_axis(mesh_obj)
        print("  height axis: %s" % ("Y" if h_axis == 1 else "Z"))

        apply_body_slim(mesh_obj, h_axis)
        thin_arms(mesh_obj, h_axis)
        shrink_head(mesh_obj, h_axis)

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
        print("\n--preview: skipping export")
        return

    os.makedirs(os.path.dirname(OUTPUT_FBX), exist_ok=True)
    print("\nexporting to: %s" % OUTPUT_FBX)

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


if __name__ == "__main__":
    main()
