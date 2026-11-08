#!/usr/bin/env -S blender --background --python
"""Build corrected finalists using a smooth, outward-only torso envelope."""

import json
import runpy
from pathlib import Path


REPO = Path("/Users/koshy/Tarsiege-URP")
GENERATOR = REPO / "Tools/blender/build_hunter_upperbody_style_study_v2.py"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_UpperBodyFinalistsV5.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/upperbody-finalists-v5"


FINALISTS = {
    "01_keystone": [
        ("central", "ChestKeystone",
         [(1.29, .095), (1.34, .160), (1.42, .165), (1.475, .115)],
         .0032, .0022),
        ("central", "AbdomenKey",
         [(1.08, .045), (1.15, .070), (1.23, .075), (1.27, .050)],
         .0026, .0020),
    ],
    "10_family_full": [
        ("central", "FamilyChest",
         [(1.30, .070), (1.35, .125), (1.43, .145), (1.475, .100)],
         .0030, .0024),
        ("side", "FamilyRibs",
         [(1.25, .070, .140), (1.31, .080, .150),
          (1.36, .130, .165), (1.43, .148, .166)],
         .0026, .0018),
        ("central", "FamilyAbdomen",
         [(1.06, .035), (1.13, .065), (1.21, .075), (1.27, .050)],
         .0026, .0022),
        ("side", "FamilyWaist",
         [(1.04, .070, .105), (1.11, .080, .135), (1.19, .090, .145)],
         .0024, .0017),
    ],
}


def main():
    namespace = runpy.run_path(str(GENERATOR), run_name="hunter_grid_library")
    build = namespace["main"]
    globals_ = build.__globals__
    globals_["STYLES"] = FINALISTS
    globals_["OUTPUT"] = OUTPUT
    globals_["ARTIFACT_DIR"] = ARTIFACT_DIR
    globals_["METRICS"] = ARTIFACT_DIR / "metrics.json"
    report = build()
    report["revision"] = "V5 outward-only smooth envelope"
    (ARTIFACT_DIR / "metrics.json").write_text(
        json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_UPPERBODY_FINALISTS_V5", json.dumps(main(), sort_keys=True))
