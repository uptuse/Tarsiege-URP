#!/usr/bin/env bash
# lease.sh — single-writer editor lease for Tarsiege (FABLE rule 5, mechanized).
#
# The lease file .claude/editor-lease.json marks who may drive a Unity editor
# (GUI, MCP, or batch) against this project. unity-batch.sh and the tarsiege_*
# MCP tools refuse to mutate without a live lease. This is coordination, not
# authentication: the point is that two agents never race one editor.
#
# usage:
#   Tools/session/lease.sh status                      # JSON; exit 0 free/held
#   Tools/session/lease.sh acquire --owner NAME [--ttl SECS]
#   Tools/session/lease.sh ensure  --owner NAME [--ttl SECS]  # acquire, re-entrant
#   Tools/session/lease.sh release --owner NAME
#   Tools/session/lease.sh steal   --owner NAME [--ttl SECS]  # explicit takeover
#
# exit: 0 ok · 1 refused (held by someone else) · 2 tool error / bad usage.
# bash 3.2 + python3 stdlib only.

set -u
set -o pipefail

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
project_root="$(cd "$script_dir/../.." && pwd -P)"
lease_file="$project_root/.claude/editor-lease.json"

cmd="${1:-status}"
[[ $# -gt 0 ]] && shift

owner=""
ttl=14400  # 4h default

while (($# > 0)); do
  case "$1" in
    --owner) (($# >= 2)) || exit 2; owner="$2"; shift 2 ;;
    --ttl)   (($# >= 2)) || exit 2; ttl="$2"; shift 2 ;;
    *) echo "unknown argument: $1" >&2; exit 2 ;;
  esac
done

export LEASE_FILE="$lease_file" LEASE_OWNER="$owner" LEASE_TTL="$ttl" LEASE_CMD="$cmd"
python3 <<'PY'
import json, os, sys, time

path = os.environ["LEASE_FILE"]
owner = os.environ["LEASE_OWNER"]
ttl = int(os.environ["LEASE_TTL"])
cmd = os.environ["LEASE_CMD"]
now = int(time.time())


def read_lease():
    try:
        with open(path, "r", encoding="utf-8") as fh:
            return json.load(fh)
    except FileNotFoundError:
        return None
    except Exception as exc:
        print(json.dumps({"verdict": "tool-error",
                          "message": "lease file unreadable: %s" % exc}))
        sys.exit(2)


def live(lease):
    if lease is None:
        return False
    expires = int(lease.get("expires_at") or 0)
    return expires == 0 or now < expires


def write_lease():
    os.makedirs(os.path.dirname(path), exist_ok=True)
    lease = {"owner": owner, "acquired_at": now, "expires_at": now + ttl,
             "host": os.uname().nodename}
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(lease, fh, indent=2)
        fh.write("\n")
    return lease


lease = read_lease()

if cmd == "status":
    if lease is None:
        print(json.dumps({"verdict": "free", "lease": None}))
    else:
        state = "held" if live(lease) else "expired"
        print(json.dumps({"verdict": state, "lease": lease, "now": now}))
    sys.exit(0)

if not owner:
    print(json.dumps({"verdict": "tool-error", "message": "--owner required"}))
    sys.exit(2)

if cmd in ("acquire", "ensure"):
    if live(lease) and lease.get("owner") != owner:
        print(json.dumps({"verdict": "refused", "held_by": lease.get("owner"),
                          "expires_at": lease.get("expires_at"), "now": now}))
        sys.exit(1)
    if cmd == "acquire" and live(lease) and lease.get("owner") == owner:
        # acquire is strict about double-acquire to surface bugs; ensure is not.
        print(json.dumps({"verdict": "already-held", "lease": lease}))
        sys.exit(0)
    print(json.dumps({"verdict": "acquired", "lease": write_lease()}))
    sys.exit(0)

if cmd == "steal":
    prev = lease.get("owner") if lease else None
    print(json.dumps({"verdict": "stolen", "previous_owner": prev,
                      "lease": write_lease()}))
    sys.exit(0)

if cmd == "release":
    if lease is None:
        print(json.dumps({"verdict": "already-free"}))
        sys.exit(0)
    if live(lease) and lease.get("owner") != owner:
        print(json.dumps({"verdict": "refused", "held_by": lease.get("owner"),
                          "message": "not your lease; use steal for explicit takeover"}))
        sys.exit(1)
    os.remove(path)
    print(json.dumps({"verdict": "released", "previous_owner": lease.get("owner")}))
    sys.exit(0)

print(json.dumps({"verdict": "tool-error", "message": "unknown command %r" % cmd}))
sys.exit(2)
PY
