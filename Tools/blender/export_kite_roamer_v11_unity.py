#!/usr/bin/env -S blender --background --python
"""Export the geometry-only V11 Kite/Roamer candidate for Unity."""

from pathlib import Path
import sys


REPO = Path("/Users/koshy/Tarsiege-URP")
sys.path.insert(0, str(REPO / "Tools/blender"))
import export_kite_roamer_v9_unity as exporter  # noqa: E402
import bpy  # noqa: E402


exporter.OUTPUT = str(
    REPO / "Assets/Meshes/Character/SK_Kite_Roamer80_SurfaceAuthoredV11.fbx")


if __name__ == "__main__":
    donor = bpy.data.objects["Kite_Roamer_Donor_PelvisAndLegs"]
    triangulate = donor.modifiers.new("Unity valid-triangle export", "TRIANGULATE")
    triangulate.quad_method = "BEAUTY"
    triangulate.ngon_method = "BEAUTY"
    exporter.main()
