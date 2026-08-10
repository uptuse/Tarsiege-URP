#!/bin/zsh
set -eu

VIEWER_DIR="${0:A:h}"
REPO_DIR="${VIEWER_DIR:h:h}"
PORT=8877
URL="http://127.0.0.1:${PORT}/Tools/gun-viewer/"
RUNTIME="$VIEWER_DIR/node_modules/@google/model-viewer/dist/model-viewer.min.js"

if [[ ! -f "$RUNTIME" ]]; then
  echo "Preparing the 3D viewer…"
  npm install --prefix "$VIEWER_DIR" --silent
fi

if ! curl --silent --fail "$URL" >/dev/null 2>&1; then
  python3 -m http.server "$PORT" --bind 127.0.0.1 --directory "$REPO_DIR" \
    >"/tmp/tarsiege-gun-viewer.log" 2>&1 &
  SERVER_PID=$!
  for _ in {1..40}; do
    curl --silent --fail "$URL" >/dev/null 2>&1 && break
    sleep 0.1
  done
  if ! kill -0 "$SERVER_PID" 2>/dev/null; then
    echo "Could not start the gun viewer. See /tmp/tarsiege-gun-viewer.log"
    read -k 1 "?Press any key to close."
    exit 1
  fi
fi

open -a Safari "$URL"
