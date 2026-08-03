#!/usr/bin/env bash
# forge.sh — dependency-aware forge runner. The end of memorized incantations.
#
#   Tools/forge.sh weapon-tail                  # 4 steps, ONE Unity boot
#   Tools/forge.sh ForgeGameAssets ForgePrefabs # topo-ordered automatically
#   Tools/forge.sh full-reforge --dry-run       # show the plan, run nothing
#
# Resolves chains and ordering edges from Tools/forge-graph.tsv, skips steps
# whose declared inputs are unchanged since their last successful run (stamps
# in Library/ForgeStamps.json; --force overrides), then executes the surviving
# steps in ONE batch boot via unity-batch.sh → PipelineSteps.RunSteps.
#
# exit: 0 all ran clean (or nothing dirty) · 1 a step failed · 2 tool error.
# bash 3.2 + python3 stdlib only.

set -u
set -o pipefail

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
project_root="$(cd "$script_dir/.." && pwd -P)"
graph="$script_dir/forge-graph.tsv"
stamps="$project_root/Library/ForgeStamps.json"
run_json="$project_root/Logs/forge-run.json"

force=0
dry_run=0
timeout_secs=3600
targets=""

while (($# > 0)); do
  case "$1" in
    --force) force=1; shift ;;
    --dry-run) dry_run=1; shift ;;
    --timeout) (($# >= 2)) || exit 2; timeout_secs="$2"; shift 2 ;;
    -h|--help) sed -n '2,16p' "$0" >&2; exit 0 ;;
    -*) echo "unknown option: $1" >&2; exit 2 ;;
    *) targets="$targets $1"; shift ;;
  esac
done

[[ -n "${targets// /}" ]] || { sed -n '2,16p' "$0" >&2; exit 2; }

plan_json="$(FORGE_GRAPH="$graph" FORGE_STAMPS="$stamps" FORGE_FORCE="$force" \
  FORGE_ROOT="$project_root" python3 - $targets <<'PY'
import glob, hashlib, json, os, sys

graph_path = os.environ["FORGE_GRAPH"]
stamps_path = os.environ["FORGE_STAMPS"]
force = os.environ["FORGE_FORCE"] == "1"
root = os.environ["FORGE_ROOT"]
targets = sys.argv[1:]

steps, chains, order = {}, {}, []
with open(graph_path, encoding="utf-8") as fh:
    for n, line in enumerate(fh, 1):
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        cols = line.rstrip("\n").split("\t")
        while len(cols) < 7:
            cols.append("")
        name, kind, gpu, after, inputs, members, _notes = cols[:7]
        name = name.strip()
        row = {
            "gpu": gpu.strip() == "1",
            "after": [a.strip() for a in after.split(",") if a.strip()],
            "inputs": [i.strip() for i in inputs.split(";") if i.strip()],
        }
        if kind.strip() == "chain":
            chains[name] = [m.strip() for m in members.split(",") if m.strip()]
        else:
            steps[name] = row
            order.append(name)

def fail(msg):
    print(json.dumps({"verdict": "tool-error", "message": msg}))
    sys.exit(2)

selected = []
for t in targets:
    expansion = chains.get(t, [t])
    for s in expansion:
        if s not in steps:
            fail("unknown step %r (target %r); see %s" % (s, t, graph_path))
        if s not in selected:
            selected.append(s)

# Topological order over `after` edges restricted to the selected set,
# stable by graph declaration order.
selected.sort(key=order.index)
placed, result = set(), []
remaining = list(selected)
while remaining:
    progressed = False
    for s in list(remaining):
        deps = [d for d in steps[s]["after"] if d in selected]
        if all(d in placed for d in deps):
            result.append(s); placed.add(s); remaining.remove(s)
            progressed = True
    if not progressed:
        fail("ordering cycle among: %s" % ", ".join(remaining))

try:
    with open(stamps_path, encoding="utf-8") as fh:
        stamps = json.load(fh)
except Exception:
    stamps = {}

def input_hash(patterns):
    digest = hashlib.sha256()
    matched = 0
    for pat in patterns:
        target = os.path.join(root, pat)
        paths = sorted(glob.glob(target, recursive=True)) or (
            [target] if os.path.exists(target) else [])
        for p in paths:
            if os.path.isdir(p):
                for sub in sorted(glob.glob(os.path.join(p, "**", "*"),
                                            recursive=True)):
                    if os.path.isfile(sub):
                        matched += 1
                        digest.update(sub.encode())
                        with open(sub, "rb") as fh:
                            digest.update(hashlib.sha256(fh.read()).digest())
            elif os.path.isfile(p):
                matched += 1
                digest.update(p.encode())
                with open(p, "rb") as fh:
                    digest.update(hashlib.sha256(fh.read()).digest())
    return digest.hexdigest() if matched else None

plan = []
for s in result:
    row = steps[s]
    h = input_hash(row["inputs"]) if row["inputs"] else None
    if row["inputs"] and not force and h and stamps.get(s, {}).get("hash") == h:
        plan.append({"step": s, "run": False, "why": "inputs unchanged",
                     "gpu": row["gpu"], "hash": h})
    else:
        why = "forced" if force else ("no inputs declared" if not row["inputs"]
                                      else "inputs changed or never run")
        plan.append({"step": s, "run": True, "why": why,
                     "gpu": row["gpu"], "hash": h})

print(json.dumps({
    "verdict": "plan",
    "ordered": [p["step"] for p in plan],
    "to_run": [p["step"] for p in plan if p["run"]],
    "skipped_clean": [p["step"] for p in plan if not p["run"]],
    "gpu": any(p["gpu"] for p in plan if p["run"]),
    "detail": plan,
}))
PY
)" || { echo "$plan_json"; exit 2; }

to_run="$(printf '%s' "$plan_json" | python3 -c 'import json,sys; print(",".join(json.load(sys.stdin)["to_run"]))')"
needs_gpu="$(printf '%s' "$plan_json" | python3 -c 'import json,sys; print("1" if json.load(sys.stdin)["gpu"] else "0")')"

if ((dry_run == 1)); then
  printf '%s\n' "$plan_json"
  exit 0
fi

if [[ -z "$to_run" ]]; then
  printf '%s\n' "$plan_json" | python3 -c 'import json,sys; d=json.load(sys.stdin); print(json.dumps({"verdict":"clean","skipped_clean":d["skipped_clean"],"message":"all requested steps have unchanged inputs; use --force to run anyway"}))'
  exit 0
fi

gpu_flag=""
[[ "$needs_gpu" == "1" ]] && gpu_flag="--gpu"

echo "forge: running [$to_run] in one boot" >&2
# Drop any previous run's report first. unity-batch.sh can bail BEFORE Unity starts
# (held lease, missing editor), and a stale forge-run.json then gets summarised below
# as {"verdict":"pass"} for steps that never ran this invocation — a green line after
# a refused run, which is how a failed re-forge reads as success.
rm -f "$run_json"
TARSIEGE_STEPS="$to_run" "$script_dir/unity-batch.sh" $gpu_flag --timeout "$timeout_secs" RunSteps
batch_exit=$?

FORGE_STAMPS="$stamps" FORGE_RUN_JSON="$run_json" FORGE_PLAN="$plan_json" \
  python3 - <<'PY'
import json, os, time

stamps_path = os.environ["FORGE_STAMPS"]
plan = json.loads(os.environ["FORGE_PLAN"])
try:
    with open(os.environ["FORGE_RUN_JSON"], encoding="utf-8") as fh:
        run = json.load(fh)
except Exception as exc:
    print(json.dumps({"verdict": "tool-error",
                      "message": "forge-run.json unreadable: %s" % exc}))
    raise SystemExit(0)

ok_steps = {s["step"] for s in run.get("steps", []) if s.get("ok")}
try:
    with open(stamps_path, encoding="utf-8") as fh:
        stamps = json.load(fh)
except Exception:
    stamps = {}
for p in plan["detail"]:
    if p["run"] and p["step"] in ok_steps and p["hash"]:
        stamps[p["step"]] = {"hash": p["hash"], "stamped_at": int(time.time())}
os.makedirs(os.path.dirname(stamps_path), exist_ok=True)
with open(stamps_path, "w", encoding="utf-8") as fh:
    json.dump(stamps, fh, indent=1)

print(json.dumps({"verdict": run.get("verdict"),
                  "steps": run.get("steps"),
                  "skipped_clean": plan["skipped_clean"],
                  "stamped": sorted(s for s in ok_steps
                                    if any(p["step"] == s and p["hash"]
                                           for p in plan["detail"]))}))
PY

# --- forged-scene durability (the wipe tripwire) --------------------------------
# ForgeScene rebuilds TarsiegeSandbox.unity from EMPTY, so any scene contribution not
# chained from the tail of SceneForge.Run is silently destroyed. Checking here, right
# after the boot that rebuilt it, is the only place the loss is still attributable to
# the run that caused it. Read-only YAML parse, no Unity, ~instant.
if ((batch_exit == 0)) && [[ ",$to_run," == *",ForgeScene,"* ]]; then
  if ! python3 "$script_dir/forge/scene_durability.py"; then
    echo "forge: FORGED-SCENE DURABILITY GATE FAILED — the re-forge dropped scene" >&2
    echo "forge: content listed in Tools/forge/scene-inventory.tsv. Chain the forge" >&2
    echo "forge: that authors it from the tail of SceneForge.Run (see CLAUDE.md)." >&2
    exit 1
  fi
fi

exit "$batch_exit"
