#!/bin/zsh
set -eu

VIEWER_DIR="${0:A:h}"
REPO_DIR="${VIEWER_DIR:h:h}"
cd "$REPO_DIR"

echo "Exporting FBX and OBJ donors through Blender…"
blender --background --python Tools/gun-viewer/export_glb.py

if [[ ! -d "$VIEWER_DIR/.python/trimesh" ]]; then
  echo "Preparing the legacy Collada converter…"
  python3 -m pip install --quiet --target "$VIEWER_DIR/.python" trimesh pycollada
fi

echo "Exporting legacy Collada donors…"
python3 Tools/gun-viewer/export_dae_glb.py

echo "All 30 donor models are ready."
read -k 1 "?Press any key to close."
