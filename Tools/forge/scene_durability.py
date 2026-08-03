#!/usr/bin/env python3
"""Forged-scene durability gate.

SceneForge.Run rebuilds TarsiegeSandbox.unity from an EMPTY scene. Anything another
forge adds to that scene is therefore destroyed on the next re-forge unless it is
chained from the tail of SceneForge.Run. The failure mode is silent: the forge still
reports OK, the scene still loads, and the loss only shows up in a playtest. It has
already cost the APV probe rig, the hero rocks, the base dressing and the interior
lights.

This gate reads the committed scene YAML (no Unity boot) and asserts the inventory
declared in Tools/forge/scene-inventory.tsv, plus one cross-file coherence rule that
no per-file check can express:

    APV coherence — if any URP tier asset has m_LightProbeSystem: 1 (Adaptive Probe
    Volumes ON), the scene MUST carry ProbeVolumePerSceneData and a linked
    LightingData. "Enabled and empty" is strictly worse than APV off: every static
    renderer gets black indirect instead of falling back to the legacy path. This is
    the exact state the repo shipped in before ApvForge.EnsureScaffold existed.

Usage:
    python3 Tools/forge/scene_durability.py [--scene PATH] [--json]
    python3 Tools/forge/scene_durability.py --self-test

Exit: 0 pass / 1 findings / 2 could-not-run. stdlib only; JSON with a top-level verdict.
"""
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE)) if os.path.basename(
    os.path.dirname(HERE)) == "Tools" else os.path.dirname(HERE)
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))

INVENTORY = os.path.join(HERE, "scene-inventory.tsv")
DEFAULT_SCENE = os.path.join(ROOT, "Assets", "Scenes", "TarsiegeSandbox.unity")
SETTINGS_DIR = os.path.join(ROOT, "Assets", "Settings")

NULL_GUID_RE = re.compile(r"^  m_LightingDataAsset: \{fileID: \d+, guid: 0{16}f0{15}, type: 0\}$")
PER_SCENE_DATA_RE = re.compile(r"^  m_Name: ProbeVolumePerSceneData$")


class ToolError(Exception):
    pass


def load_rules(path):
    """Parse scene-inventory.tsv into rule dicts, compiling each pattern."""
    if not os.path.exists(path):
        raise ToolError("inventory missing: " + path)
    rules = []
    with open(path, encoding="utf-8") as fh:
        for lineno, raw in enumerate(fh, 1):
            line = raw.rstrip("\n")
            if not line.strip() or line.lstrip().startswith("#"):
                continue
            cols = line.split("\t")
            if len(cols) != 5:
                raise ToolError(
                    "%s:%d expected 5 tab-separated columns, got %d" % (path, lineno, len(cols)))
            name, kind, count, pattern, why = (c.strip() for c in cols)
            if kind not in ("min", "max"):
                raise ToolError("%s:%d unknown kind %r (min|max)" % (path, lineno, kind))
            try:
                threshold = int(count)
            except ValueError:
                raise ToolError("%s:%d count %r is not an integer" % (path, lineno, count))
            try:
                compiled = re.compile(pattern)
            except re.error as exc:
                raise ToolError("%s:%d bad regex %r: %s" % (path, lineno, pattern, exc))
            rules.append({"name": name, "kind": kind, "threshold": threshold,
                          "pattern": pattern, "regex": compiled, "why": why,
                          "line": lineno})
    if not rules:
        raise ToolError("inventory has no rules: " + path)
    return rules


def scene_lines(scene_path):
    if not os.path.exists(scene_path):
        raise ToolError("scene missing: " + scene_path)
    with open(scene_path, encoding="utf-8", errors="replace") as fh:
        return fh.read().split("\n")


def check_inventory(rules, lines):
    findings = []
    counts = {}
    for rule in rules:
        n = sum(1 for ln in lines if rule["regex"].search(ln))
        counts[rule["name"]] = n
        if rule["kind"] == "min" and n < rule["threshold"]:
            findings.append({
                "rule": rule["name"], "kind": "min", "found": n,
                "expected": rule["threshold"],
                "detail": "%s: found %d, expected at least %d. %s"
                          % (rule["name"], n, rule["threshold"], rule["why"]),
            })
        elif rule["kind"] == "max" and n > rule["threshold"]:
            findings.append({
                "rule": rule["name"], "kind": "max", "found": n,
                "expected": rule["threshold"],
                "detail": "%s: found %d, expected at most %d. %s"
                          % (rule["name"], n, rule["threshold"], rule["why"]),
            })
    return findings, counts


def apv_enabled_tiers(settings_dir):
    """URP tier assets with Adaptive Probe Volumes switched on (m_LightProbeSystem: 1)."""
    if not os.path.isdir(settings_dir):
        return []
    on = []
    for fname in sorted(os.listdir(settings_dir)):
        if not (fname.startswith("URP_") and fname.endswith(".asset")):
            continue
        path = os.path.join(settings_dir, fname)
        try:
            with open(path, encoding="utf-8", errors="replace") as fh:
                for ln in fh:
                    if ln.startswith("  m_LightProbeSystem:"):
                        if ln.split(":", 1)[1].strip() == "1":
                            on.append(fname)
                        break
        except OSError:
            continue
    return on


def check_apv_coherence(lines, settings_dir):
    """APV on in the pipeline + no probe data in the scene = black indirect everywhere."""
    tiers = apv_enabled_tiers(settings_dir)
    if not tiers:
        return []
    has_data = any(PER_SCENE_DATA_RE.search(ln) for ln in lines)
    unlinked = any(NULL_GUID_RE.search(ln) for ln in lines)
    findings = []
    if not has_data:
        findings.append({
            "rule": "apv_coherence", "kind": "cross-file",
            "found": 0, "expected": 1,
            "detail": ("Adaptive Probe Volumes are ENABLED on %s but the scene carries no "
                       "ProbeVolumePerSceneData — APV is enabled and empty, which renders "
                       "black indirect on every static renderer instead of degrading to the "
                       "legacy probe path. Run ForgeScene (chains ApvForge.EnsureScaffold), "
                       "then BakeApv on a GPU editor." % ", ".join(tiers)),
        })
    if unlinked:
        findings.append({
            "rule": "apv_coherence_lighting_data", "kind": "cross-file",
            "found": 1, "expected": 0,
            "detail": ("Adaptive Probe Volumes are ENABLED on %s but m_LightingDataAsset is the "
                       "built-in NULL guid, so the baked reflection probes render black. "
                       "Re-run BakeApv on a GPU editor." % ", ".join(tiers)),
        })
    return findings


def run(scene_path, settings_dir, inventory=INVENTORY):
    rules = load_rules(inventory)
    lines = scene_lines(scene_path)
    findings, counts = check_inventory(rules, lines)
    findings.extend(check_apv_coherence(lines, settings_dir))
    return findings, counts


def self_test():
    """Prove the gate goes red on a planted wiped scene before trusting it green."""
    fixture = os.path.join(HERE, "fixtures", "wiped-scene.unity")
    fixture_settings = os.path.join(HERE, "fixtures", "Settings")
    if not os.path.exists(fixture):
        print(json.dumps({"verdict": "tool-error",
                          "message": "planted fixture missing: " + fixture}))
        return 2
    try:
        findings, _ = run(fixture, fixture_settings)
    except ToolError as exc:
        print(json.dumps({"verdict": "tool-error", "message": str(exc)}))
        return 2
    fired = sorted({f["rule"] for f in findings})
    # The fixture is a scene that ForgeScene rebuilt and nothing restored: probe rig
    # gone, lighting unlinked, APV still on in the tier asset.
    expected = ["apv_coherence", "apv_coherence_lighting_data",
                "apv_volume_alpha", "apv_volume_beta",
                "lighting_settings_unlinked"]
    missing = [r for r in expected if r not in fired]
    ok = not missing
    print(json.dumps({"verdict": "pass" if ok else "fail",
                      "planted_findings": len(findings),
                      "fired": fired, "not_detected": missing}, indent=2))
    return 0 if ok else 2


def main(argv):
    args = argv[1:]
    if "--self-test" in args:
        return self_test()
    scene = DEFAULT_SCENE
    if "--scene" in args:
        i = args.index("--scene")
        if i + 1 >= len(args):
            print(json.dumps({"verdict": "tool-error", "message": "--scene needs a path"}))
            return 2
        scene = args[i + 1]
    try:
        findings, counts = run(scene, SETTINGS_DIR)
    except ToolError as exc:
        print(json.dumps({"verdict": "tool-error", "message": str(exc)}))
        return 2
    except Exception as exc:  # noqa: BLE001 - gate must never crash opaquely
        print(json.dumps({"verdict": "tool-error",
                          "message": "%s: %s" % (type(exc).__name__, exc)}))
        return 2
    print(json.dumps({
        "verdict": "clean" if not findings else "findings",
        "scene": os.path.relpath(scene, ROOT),
        "count": len(findings),
        "findings": findings,
        "counts": counts,
    }, indent=2))
    return 0 if not findings else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
