"""Convert legacy Collada donor meshes that Blender 5 no longer imports."""
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "Tools" / "gun-viewer" / ".python"))

import trimesh

SLUGS = (
    "gun-repulzer", "launcher-x", "rail-gun", "sci-fi-gun-2",
    "viperfang-blaster-gun",
)
SOURCE = ROOT / "Assets" / "ThirdParty" / "Weapons"
OUT = ROOT / "Tools" / "gun-viewer" / "models"
OUT.mkdir(parents=True, exist_ok=True)

for slug in SLUGS:
    source = SOURCE / slug / "model.dae"
    try:
        scene = trimesh.load_scene(source)
        scene.export(OUT / f"{slug}.glb", file_type="glb")
        print("OK", slug)
    except Exception as error:
        print("FAILED", slug, error)
