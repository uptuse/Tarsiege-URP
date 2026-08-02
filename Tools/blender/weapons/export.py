"""LOD generation, FBX export and manifest writing.

The naming contract here is not cosmetic -- `SpinfusorVisualForge.LoadMeshes` on
the Unity side resolves geometry by `mesh.name`, so a mesh named wrong is a mesh
that silently does not appear. The contract is:

    {Variant}_{Category}_LOD{0|1|2}

with Category drawn from the project's seven-material family plus the three disc
categories, and Variant a PascalCase model identifier unique within the FBX.

Triangle budgets come from `Assets/Tests/EditMode/SpinfusorVisualTests.cs`:
LOD0 <= 90 000, LOD1 <= 35 000, LOD2 <= 12 000. Those are asserted here so a
budget failure surfaces at generation time rather than in a Unity test run
twenty minutes later.
"""

from __future__ import annotations

import json
import math
import os

import bpy

from hardsurface import bevel, core
from hardsurface.core import ALL_CATEGORIES, DISC_CATEGORIES  # noqa: F401

LOD_RATIOS = (1.0, 0.42, 0.14)
LOD_BUDGETS = (90_000, 35_000, 12_000)
LOD_SCREEN_HEIGHTS = (0.42, 0.16, 0.035)


def _decimate(obj: bpy.types.Object, ratio: float) -> None:
    if ratio >= 0.999:
        return
    mod = obj.modifiers.new(name="lod", type="DECIMATE")
    mod.decimate_type = "COLLAPSE"
    mod.ratio = ratio
    mod.use_collapse_triangulate = True
    # Keep panel lines and hard corners intact -- collapsing across a sharp edge
    # is what produces the classic mushy LOD1 that pops on cross-fade.
    if hasattr(mod, "use_symmetry"):
        mod.use_symmetry = False
    core.apply_modifiers(obj)


def build_lods(ctx: core.BuildContext, variant: str, take: dict) -> dict:
    """Merge parts per category, run the bevel pass, emit three LOD rungs.

    The bevel pass runs on the merged LOD0 geometry rather than per-part, so
    edges where two parts abut get a single consistent break instead of two
    competing ones.
    """
    report: dict = {"categories": {}, "lods": {}, "bevel": {}}
    lod0_objs: dict[str, bpy.types.Object] = {}

    for cat in ALL_CATEGORIES:
        parts = ctx.parts.get(cat) or []
        if not parts:
            continue
        merged = core.join(list(parts), f"{variant}_{cat}_LOD0")
        if merged is None:
            continue
        hist = bevel.pass_over(merged, scale=take.get("bevel_scale", 1.0),
                               segments=int(take.get("bevel_segments", 2)))
        report["bevel"][cat] = hist
        lod0_objs[cat] = merged
        report["categories"][cat] = core.tri_count(merged)

    # LOD1/LOD2 are copies of the already-beveled LOD0, so the chamfers survive
    # into the lower rungs as normal-map-friendly geometry.
    lod0_total = sum(core.tri_count(o) for o in lod0_objs.values())

    exported: list[bpy.types.Object] = []
    for lod, ratio in enumerate(LOD_RATIOS):
        # Target the BUDGET, not a fixed ratio.
        #
        # A constant decimate ratio ties LOD2's size to whatever LOD0 happens to
        # weigh, so a design change upstream -- a heavier bevel, one more segment
        # -- silently pushes the lowest rung over budget and fails the export.
        # The ratio is the starting point; if it does not fit, tighten it.
        if lod > 0 and lod0_total > 0:
            ratio = min(ratio, (LOD_BUDGETS[lod] * 0.94) / lod0_total)

        total = 0
        for cat, src in lod0_objs.items():
            if lod == 0:
                obj = src
            else:
                obj = src.copy()
                obj.data = src.data.copy()
                bpy.context.collection.objects.link(obj)
                obj.name = f"{variant}_{cat}_LOD{lod}"
                _decimate(obj, ratio)
                core.shade_hard(obj, 35.0)
            obj.data.name = obj.name
            exported.append(obj)
            total += core.tri_count(obj)
        report["lods"][f"LOD{lod}"] = total
        report.setdefault("lod_ratios", {})[f"LOD{lod}"] = round(ratio, 4)
        if total > LOD_BUDGETS[lod]:
            raise RuntimeError(
                f"{variant} LOD{lod} is {total} tris, budget is {LOD_BUDGETS[lod]}. "
                "LOD0 itself is too heavy to decimate into range -- reduce greeble "
                "counts or segment counts in the spec."
            )
    report["exported"] = [o.name for o in exported]
    return report


def _forensics() -> dict:
    """Geometry forensics that AR-2 cannot compute from an FBX alone.

    Run here, at export, so the manifest is self-sufficient and the review stage
    stays pure Python with no Blender dependency.

    axis_aligned_face_ratio
        Fraction of surface area whose normal points down a world axis. Stacked
        primitives score very high; a model built from lofted, beveled, boolean-cut
        forms scores low. This is the most direct numeric proxy for "looks like
        boxes".

    mirror_asymmetry
        Mean distance from each sampled point to the nearest point on the
        X-mirrored copy of the same mesh, normalised by model size. A perfectly
        bilaterally symmetric weapon scores ~0.
    """
    import bmesh as _bm
    from mathutils import Vector as _V
    from mathutils.kdtree import KDTree

    axis_area = 0.0
    total_area = 0.0
    pts: list[_V] = []

    for obj in bpy.data.objects:
        if obj.type != "MESH" or not obj.name.endswith("_LOD0"):
            continue
        mw = obj.matrix_world
        nm = mw.to_3x3()
        for poly in obj.data.polygons:
            area = poly.area
            total_area += area
            n = (nm @ _V(poly.normal)).normalized()
            if max(abs(n.x), abs(n.y), abs(n.z)) > 0.9994:   # within ~2 degrees
                axis_area += area
            pts.append(mw @ _V(poly.center))

    if not pts:
        return {}

    lo = _V((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = _V((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    diag = max((hi - lo).length, 1e-6)

    sample = pts if len(pts) <= 4000 else pts[:: max(1, len(pts) // 4000)]
    tree = KDTree(len(sample))
    for i, p in enumerate(sample):
        tree.insert(p, i)
    tree.balance()
    dist = 0.0
    for p in sample:
        mirrored = _V((-p.x, p.y, p.z))
        _, _, d = tree.find(mirrored)
        dist += d
    mirror = (dist / len(sample)) / diag

    return {
        "axis_aligned_face_ratio": axis_area / total_area if total_area else 0.0,
        "mirror_asymmetry": mirror,
        "sampled_faces": len(sample),
    }


def audit_all(variant: str) -> dict:
    """Post-bevel forensics across every LOD0 mesh. Feeds AR-2."""
    out: dict[str, dict] = {}
    for obj in bpy.data.objects:
        if obj.type == "MESH" and obj.name.endswith("_LOD0"):
            out[obj.name] = bevel.audit(obj)
    agg = {"hard_edges": 0, "right_angle_edges": 0, "unbeveled_hard_edges": 0}
    for v in out.values():
        for k in agg:
            agg[k] += int(v[k])
    agg["right_angle_ratio"] = (agg["right_angle_edges"] / agg["hard_edges"]
                                if agg["hard_edges"] else 0.0)
    agg.update(_forensics())
    return {"per_mesh": out, "aggregate": agg}


def write_fbx(path: str) -> None:
    """Write every mesh in the scene to one FBX.

    Axis settings are Blender-native on purpose: the existing project pipeline
    imports Blender FBX and corrects the basis on the Unity side with
    Euler(-90,180,0). Changing the export axes here without changing that
    rotation silently rotates every weapon in the game.
    """
    os.makedirs(os.path.dirname(path), exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    for obj in bpy.data.objects:
        if obj.type == "MESH":
            obj.select_set(True)
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        apply_unit_scale=True,
        global_scale=1.0,
        apply_scale_options="FBX_SCALE_NONE",
        object_types={"MESH"},
        use_mesh_modifiers=True,
        mesh_smooth_type="FACE",
        use_tspace=True,
        add_leaf_bones=False,
        bake_anim=False,
        path_mode="STRIP",
        axis_forward="-Z",
        axis_up="Y",
    )


def envelope() -> dict:
    """Bounding box of all shipping geometry, reported in both spaces."""
    lo = [1e9, 1e9, 1e9]
    hi = [-1e9, -1e9, -1e9]
    for obj in bpy.data.objects:
        if obj.type != "MESH" or not obj.name.endswith("_LOD0"):
            continue
        blo, bhi = core.bbox(obj)
        for i in range(3):
            lo[i] = min(lo[i], blo[i])
            hi[i] = max(hi[i], bhi[i])
    if lo[0] > hi[0]:
        return {}
    size_b = [hi[i] - lo[i] for i in range(3)]
    return {
        "blender_min": lo,
        "blender_max": hi,
        "blender_size": size_b,
        # Unity: x <- -x, y <- z, z <- y
        "unity_size": [size_b[0], size_b[2], size_b[1]],
    }


def write_manifest(path: str, ctx: core.BuildContext, spec: dict, take_id: str,
                   take: dict, variant: str, reports: dict) -> dict:
    os.makedirs(os.path.dirname(path), exist_ok=True)
    arch = spec["archetype"]

    empties = {name: list(core.blender_to_unity(v)) for name, v in ctx.empties.items()}
    muzzle_z = empties.get("MuzzleVisual", [0, 0, 0])[2]
    min_z = float(arch.get("muzzle_min_z", 0.70))
    if muzzle_z <= min_z:
        raise RuntimeError(
            f"{variant}: MuzzleVisual.z = {muzzle_z:.3f} in Unity space but the "
            f"contract requires > {min_z}. Move the ring forward in the spec."
        )

    features: dict[str, int] = {}
    spacing_sets: list[list[float]] = []
    for f in ctx.features:
        features[f.kind] = features.get(f.kind, 0) + max(f.count, 1)
        if len(f.spacings) >= 3:
            spacing_sets.append(f.spacings)

    doc = {
        "model_id": f"{arch['id']}_{take_id}",
        "archetype": arch["id"],
        "family": arch["family"],
        "variant": variant,
        "take": take_id,
        "take_label": take.get("label", take_id),
        "seed": ctx.seed,
        "weapon_id": arch.get("weapon_id"),
        "viewmodel_id": arch.get("viewmodel_id"),
        "empties_unity": empties,
        "envelope": envelope(),
        "tiers": {
            "primary": ctx.tier_count(1),
            "secondary": ctx.tier_count(2),
            "tertiary": ctx.tier_count(3),
        },
        "asymmetric_features": ctx.asymmetric_count(),
        "features": features,
        "spacing_sets": spacing_sets,
        "lods": reports["lod"]["lods"],
        "categories": reports["lod"]["categories"],
        "meshes": reports["lod"]["exported"],
        "lod_screen_heights": list(LOD_SCREEN_HEIGHTS),
        "lod_budgets": list(LOD_BUDGETS),
        "bevel_audit": reports["audit"],
        "bevel_classes": reports["lod"]["bevel"],
        "requirements": {
            "tier2_min": spec.get("detail", {}).get("tier2_min", 0),
            "tier3_min": spec.get("detail", {}).get("tier3_min", 0),
            "asymmetric_min": spec.get("detail", {}).get("asymmetric_min", 3),
            "cables": spec.get("detail", {}).get("cables", 0),
        },
    }
    with open(path, "w") as fh:
        json.dump(doc, fh, indent=2)
    return doc
