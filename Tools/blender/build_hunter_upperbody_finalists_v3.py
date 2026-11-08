#!/usr/bin/env -S blender --background --python
"""Build corrected Light upper-body finalists 01 and 10.

The plates remain separate and reversible, but are sampled densely from the
accepted Light host.  Depth tiers and non-overlapping footprints prevent one
plate (or the host mesh) from visually swallowing another.
"""

import json
import runpy
from pathlib import Path


REPO = Path("/Users/koshy/Tarsiege-URP")
GENERATOR = REPO / "Tools/blender/build_hunter_upperbody_style_study_v2.py"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_UpperBodyFinalistsV3.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/upperbody-finalists-v3"


FINALISTS = {
    "01_keystone": [
        # Central armor owns the highest tier and clears the host by 2.0 mm.
        ("central", "ChestKeystone",
         [(1.29, .095), (1.34, .165), (1.42, .185), (1.48, .135)],
         .0032, .0020),
        ("central", "AbdomenKey",
         [(1.08, .045), (1.15, .070), (1.23, .080), (1.27, .050)],
         .0026, .0017),
    ],
    "10_family_full": [
        # Center, ribs, abdomen, and waist occupy deliberate depth tiers.
        ("central", "FamilyChest",
         [(1.30, .075), (1.35, .155), (1.43, .180), (1.49, .120)],
         .0030, .0022),
        # Inner rib edge terminates at the chest footprint instead of hiding
        # beneath it.  This keeps the tier legible at front and 3/4 views.
        ("side", "FamilyRibs",
         [(1.25, .085, .145), (1.30, .082, .168),
          (1.35, .160, .190), (1.43, .184, .198)],
         .0026, .0013),
        ("central", "FamilyAbdomen",
         [(1.06, .035), (1.13, .065), (1.21, .075), (1.27, .050)],
         .0026, .0020),
        # Waist guards remain subordinate and stop short of the abdomen key.
        ("side", "FamilyWaist",
         [(1.04, .070, .105), (1.11, .080, .135), (1.19, .090, .145)],
         .0024, .0013),
    ],
}


def main():
    namespace = runpy.run_path(str(GENERATOR), run_name="hunter_style_v2_library")
    build = namespace["main"]
    globals_ = build.__globals__
    globals_["STYLES"] = FINALISTS
    globals_["OUTPUT"] = OUTPUT
    globals_["ARTIFACT_DIR"] = ARTIFACT_DIR
    globals_["METRICS"] = ARTIFACT_DIR / "metrics.json"
    report = build()
    report["revision"] = "V3 finalists: dense conformity, depth tiers, trimmed overlaps"
    (ARTIFACT_DIR / "metrics.json").write_text(
        json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_UPPERBODY_FINALISTS_V3", json.dumps(main(), sort_keys=True))
