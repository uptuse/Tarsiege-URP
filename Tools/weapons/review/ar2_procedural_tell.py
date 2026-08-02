"""AR-2 -- The Procedural Tell Detector.

The direct answer to the brief: *if these look procedurally generated, we have
failed.* This review is fully automated and has kill authority routed back to
Stage B (the hardsurface ops and the bevel pass).

It does not ask whether a model is attractive. It asks whether the model carries
the measurable fingerprints of parametric construction, because those fingerprints
are what a viewer reads as "generated" long before they could tell you why:

    unbeveled hard edges      no specular line on a corner -> reads as untextured CG
    right-angle survivors     a 90 degree edge that no bevel touched
    axis-aligned faces        stacked boxes, whatever the boxes are called
    bilateral symmetry        free to generate, absent from every real weapon
    uniform detail spacing    vents divided by count rather than placed
    thin detail hierarchy     primary masses with nothing supporting them
    no cables                 the cheapest authored-object signal, usually skipped

Every threshold below is a judgement call, and each carries the reasoning that
set it. They are deliberately strict: the cost of a false failure is one rebuild,
the cost of a false pass is shipping something that looks generated.

Usage:
    python3 Tools/weapons/review/ar2_procedural_tell.py [--build DIR] [--json]
"""

from __future__ import annotations

import argparse
import glob
import json
import os
import sys

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
DEFAULT_BUILD = os.path.join(REPO, "Tools", "weapons", "build")


def uniformity(positions: list[float]) -> float:
    """Coefficient of variation of the gaps. 0.0 == a perfectly even row."""
    if len(positions) < 3:
        return 1.0
    ordered = sorted(positions)
    gaps = [b - a for a, b in zip(ordered, ordered[1:])]
    mean = sum(gaps) / len(gaps)
    if abs(mean) < 1e-12:
        return 0.0
    var = sum((g - mean) ** 2 for g in gaps) / len(gaps)
    return (var ** 0.5) / abs(mean)


class Check:
    __slots__ = ("name", "value", "limit", "ok", "why")

    def __init__(self, name, value, limit, ok, why):
        self.name, self.value, self.limit, self.ok, self.why = name, value, limit, ok, why

    def as_dict(self):
        return {"check": self.name, "value": self.value, "limit": self.limit,
                "pass": self.ok, "why": self.why}


def review(doc: dict) -> tuple[list[Check], bool]:
    agg = doc.get("bevel_audit", {}).get("aggregate", {})
    req = doc.get("requirements", {})
    tiers = doc.get("tiers", {})
    feats = doc.get("features", {})
    checks: list[Check] = []

    # --- the bevel gate ---------------------------------------------------
    # Not zero. Blender's bevel clamps rather than self-intersecting, so a few
    # edges in genuinely tight corners legitimately survive unbeveled. What must
    # not survive is a *population* of them, which is what an absent or
    # misconfigured bevel pass looks like.
    hard = agg.get("hard_edges", 0)
    ratio = agg.get("right_angle_ratio", 1.0)
    checks.append(Check(
        "right_angle_ratio", round(ratio, 5), "<= 0.005", ratio <= 0.005,
        "Edges still sitting at exactly 90 degrees after the bevel pass. A "
        "population of these means the pass did not fire; a handful means the "
        "bevel clamped in a tight corner, which is fine."))
    checks.append(Check(
        "hard_edges", hard, ">= 800", hard >= 800,
        "Total hard edges. Too few means the model is a handful of smooth "
        "primitives with nothing for a specular highlight to catch."))

    # --- construction fingerprint ----------------------------------------
    # Measured empirically: a stack-of-boxes control mesh scores ~1.0 here, and a
    # lofted/boolean/beveled build lands near 0.2. 0.45 sits well clear of both.
    aaf = agg.get("axis_aligned_face_ratio", 1.0)
    checks.append(Check(
        "axis_aligned_face_ratio", round(aaf, 4), "<= 0.45", aaf <= 0.45,
        "Share of surface area facing straight down a world axis. High means "
        "stacked boxes regardless of what the primitives were called."))

    # --- asymmetry --------------------------------------------------------
    mirror = agg.get("mirror_asymmetry", 0.0)
    checks.append(Check(
        "mirror_asymmetry", round(mirror, 5), ">= 0.004", mirror >= 0.004,
        "Mean normalised distance to the X-mirrored copy of the model. Near "
        "zero means bilaterally symmetric, which no real weapon is."))
    asym = doc.get("asymmetric_features", 0)
    asym_min = req.get("asymmetric_min", 3)
    checks.append(Check(
        "asymmetric_features", asym, f">= {asym_min}", asym >= asym_min,
        "Count of deliberately one-sided features (charging handle, ejection "
        "port, sling lug, selector, data plate, cable run)."))

    # --- detail hierarchy --------------------------------------------------
    t2, t3 = tiers.get("secondary", 0), tiers.get("tertiary", 0)
    t2_min, t3_min = req.get("tier2_min", 12), req.get("tier3_min", 60)
    checks.append(Check("tier2_features", t2, f">= {t2_min}", t2 >= t2_min,
                        "Secondary forms: panels, brackets, guards, rails."))
    checks.append(Check("tier3_features", t3, f">= {t3_min}", t3 >= t3_min,
                        "Tertiary detail: fasteners, vents, greebles, welds."))

    cables = sum(v for k, v in feats.items() if "cable" in k)
    cable_min = req.get("cables", 0)
    checks.append(Check(
        "cables", cables, f">= {cable_min}", cables >= cable_min,
        "Cables and hoses. Highest readability per triangle available and "
        "almost never present in generated hardware, which is why they read as "
        "authored."))

    # --- spacing ------------------------------------------------------------
    sets = doc.get("spacing_sets", [])
    worst = min((uniformity(s) for s in sets), default=1.0)
    checks.append(Check(
        "min_spacing_variation", round(worst, 4), ">= 0.12", worst >= 0.12,
        "Coefficient of variation of gaps in the most even detail array. A row "
        "divided by count scores 0 and is the loudest procedural tell there is."))

    # --- budgets ------------------------------------------------------------
    lods, budgets = doc.get("lods", {}), doc.get("lod_budgets", [90000, 35000, 12000])
    for i, budget in enumerate(budgets):
        got = lods.get(f"LOD{i}", 0)
        checks.append(Check(f"LOD{i}_tris", got, f"<= {budget}", got <= budget,
                            "Triangle budget from SpinfusorVisualTests."))

    # --- Unity contract -----------------------------------------------------
    muzzle = doc.get("empties_unity", {}).get("MuzzleVisual", [0, 0, 0])
    checks.append(Check(
        "muzzle_unity_z", round(muzzle[2], 4), "> 0.70", muzzle[2] > 0.70,
        "MuzzleVisual depth in Unity space, asserted by SpinfusorVisualTests."))

    return checks, all(c.ok for c in checks)


def main() -> None:
    ap = argparse.ArgumentParser(prog="ar2")
    ap.add_argument("--build", default=DEFAULT_BUILD)
    ap.add_argument("--json", action="store_true")
    args = ap.parse_args()

    manifests = sorted(glob.glob(os.path.join(args.build, "*", "manifest.json")))
    if not manifests:
        print(f"no manifests under {args.build}", file=sys.stderr)
        sys.exit(2)

    results, failed, fixtures_ok = [], 0, True
    for path in manifests:
        with open(path) as fh:
            doc = json.load(fh)
        checks, ok = review(doc)

        # `control_*` builds are deliberately-primitive fixtures: stacked
        # axis-aligned boxes, perfect symmetry, evenly divided detail rows, no
        # bevel pass. They exist so every run re-proves the detector can still
        # tell generated-looking geometry from authored-looking geometry. A
        # control that PASSES means the thresholds have gone slack.
        is_fixture = doc["model_id"].startswith("control")
        if is_fixture:
            if ok:
                fixtures_ok = False
        elif not ok:
            failed += 1

        results.append({"model_id": doc["model_id"], "pass": ok,
                        "fixture": is_fixture,
                        "checks": [c.as_dict() for c in checks]})

        if not args.json:
            if is_fixture:
                head = "rejected as expected" if not ok else "LEAKED THROUGH"
            else:
                head = "PASS" if ok else "FAIL"
            print(f"\n\033[1mAR-2  {doc['model_id']}  [{head}]\033[0m")
            for c in checks:
                mark = "  ok " if c.ok else "  XX "
                print(f"{mark}{c.name:<26} {str(c.value):>12}   need {c.limit}")
                if not c.ok and not is_fixture:
                    print(f"       -> {c.why}")

    real = [r for r in results if not r["fixture"]]
    if args.json:
        print(json.dumps({"results": results, "failed": failed,
                          "fixtures_ok": fixtures_ok}, indent=2))
    else:
        print(f"\nAR-2: {len(real) - failed}/{len(real)} models pass.")
        if not fixtures_ok:
            print("      CONTROL FIXTURE PASSED -- thresholds have gone slack.")
    sys.exit(1 if (failed or not fixtures_ok) else 0)


if __name__ == "__main__":
    main()
