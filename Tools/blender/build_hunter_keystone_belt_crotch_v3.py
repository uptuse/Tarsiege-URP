#!/usr/bin/env -S blender --background --python
"""V3: retain the fitted belt, narrow the front girdle into a center bridge."""

import json
import runpy
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneBeltCrotchV3.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-belt-crotch-v3"


def main():
    module = runpy.run_path(
        str(REPO / "Tools/blender/build_hunter_keystone_belt_crotch_v2.py"),
        run_name="belt_crotch_v2")
    globals_ = module["main"].__globals__
    globals_["OUTPUT"] = OUTPUT
    globals_["ARTIFACT_DIR"] = ARTIFACT_DIR
    globals_["PANEL_ROWS"] = [
        (.932, .062),
        (.948, .078),
        (.968, .096),
        (.989, .112),
    ]
    report = module["main"]()
    bpy.context.scene["hunter_revision"] = "LightKeystoneBeltCrotchV3"
    panel = bpy.data.objects["STYLE_01_KEYSTONE_PelvicPanelV2"]
    panel.name = "STYLE_01_KEYSTONE_PelvicBridgeV3"
    panel.data.name = "STYLE_01_KEYSTONE_PelvicBridgeV3_Mesh"
    panel["construction"] = (
        "Body-derived center pelvic bridge; wide/short, flat-bottomed, no V")
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    report["revision"] = "LightKeystoneBeltCrotchV3"
    report["objects"] = [
        "STYLE_01_KEYSTONE_BeltV2",
        "STYLE_01_KEYSTONE_PelvicBridgeV3",
    ]
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    (ARTIFACT_DIR / "metrics.json").write_text(
        json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_KEYSTONE_BELT_CROTCH_V3", json.dumps(main(), sort_keys=True))
