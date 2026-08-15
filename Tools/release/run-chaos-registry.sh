#!/usr/bin/env bash
# Reproduce chaos.registry in a closed-Editor Unity batch process.
set -uo pipefail

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
project_root="$(cd "$script_dir/../.." && pwd -P)"
test_name="Tarsiege.Tests.Networking.RegistryOutageFallbackTests.RegistryOutagePreservesPersistedDirectConnectBookmark"

project_version="$(awk '/^m_EditorVersion:/ { print $2; exit }' "$project_root/ProjectSettings/ProjectVersion.txt")"
unity_editor="/Applications/Unity/Hub/Editor/$project_version/Unity.app/Contents/MacOS/Unity"
if [[ -z "$project_version" || ! -x "$unity_editor" ]]; then
  echo "RULE COULD NOT RUN: Unity $project_version is not installed" >&2
  exit 2
fi

# Batchmode cannot share the project lock with the connected Editor used by MCP.
instance_json="$project_root/Library/EditorInstance.json"
if [[ -f "$instance_json" ]]; then
  open_pid="$(awk -F': ' '/"process_id"/ { gsub(/[^0-9]/, "", $2); print $2; exit }' "$instance_json")"
  if [[ -n "$open_pid" ]] && kill -0 "$open_pid" 2>/dev/null; then
    echo "RULE COULD NOT RUN: close the Unity Editor before using the batch reproducer (pid $open_pid)" >&2
    exit 2
  fi
fi

timestamp="$(date -u +%Y%m%dT%H%M%SZ)"
result_dir="$project_root/Artifacts/testresults"
log_dir="$project_root/Artifacts/logs"
mkdir -p "$result_dir" "$log_dir"
results="$result_dir/chaos-registry-$timestamp.xml"
log="$log_dir/chaos-registry-$timestamp.log"

"$unity_editor" -batchmode -nographics \
  -projectPath "$project_root" \
  -runTests -testPlatform EditMode -testFilter "$test_name" \
  -testResults "$results" -logFile "$log"
unity_exit=$?

if [[ ! -s "$results" ]]; then
  echo "RULE COULD NOT RUN: Unity wrote no NUnit result (exit $unity_exit; log $log)" >&2
  exit 2
fi

python3 - "$results" "$test_name" "$unity_exit" <<'PY'
import hashlib
import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

path, wanted, unity_exit = Path(sys.argv[1]), sys.argv[2], int(sys.argv[3])
try:
    root = ET.parse(path).getroot()
except (OSError, ET.ParseError) as exc:
    print(f"RULE COULD NOT RUN: cannot parse {path}: {exc}", file=sys.stderr)
    raise SystemExit(2)

matches = [case for case in root.iter("test-case")
           if case.attrib.get("fullname") == wanted or case.attrib.get("full-name") == wanted]
payload = {
    "gate_id": "chaos.registry",
    "test": wanted,
    "unity_exit": unity_exit,
    "matches": len(matches),
    "result": matches[0].attrib.get("result") if len(matches) == 1 else "missing",
    "evidence": str(path),
    "sha256": hashlib.sha256(path.read_bytes()).hexdigest(),
}
print(json.dumps(payload, sort_keys=True))
if len(matches) != 1 or matches[0].attrib.get("result") != "Passed" or unity_exit != 0:
    raise SystemExit(1)
PY
