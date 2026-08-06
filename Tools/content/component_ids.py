#!/usr/bin/env python3
"""component_ids.py — ComponentTypeId registry + adapter-coverage doctor.

ComponentTypeIds are hand-assigned in each *StateAdapter.cs
(`new ComponentTypeId(N)`); the composed registry restores in ascending-ID
order, so collisions or gaps are protocol bugs. This tool:

  registry   scan all assignments → table, collisions, next free id,
             ExpectedAdapterCount vs found-adapter drift
  doctor     pre-flight (#58): every component with [SimField(SimState)]
             fields must have a registered *StateAdapter — named BEFORE a
             forge/test run discovers it at runtime

Usage:
  python3 Tools/content/component_ids.py registry
  python3 Tools/content/component_ids.py doctor
  python3 Tools/content/component_ids.py --self-test

Exit: 0 clean · 1 findings · 2 tool error.  Stdlib only, read-only.
"""
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
SCAN_DIRS = ("Assets/Scripts/Runtime", "Assets/Scripts/Simulation",
             "Assets/Scripts/SimulationUnity")

RE_ID = re.compile(r"new ComponentTypeId\((\d+)\)")
RE_SIMSTATE = re.compile(r"\[SimField\(SimFieldClass\.SimState[^\)]*\)\]")
# Anchored to a declaration line so prose like "this class owns the
# accumulator" in comments can't produce a phantom class name.
RE_CLASS = re.compile(
    r"^\s*(?:\[[^\]]*\]\s*)*(?:public|internal|private|protected)?\s*"
    r"(?:sealed\s+|abstract\s+|static\s+|partial\s+)*class\s+([A-Za-z_]\w*)",
    re.M)

# SimState fields these classes carry belong to the simulation HOST lifecycle
# (captured through the host, not a per-avatar adapter). Extending this list
# is a conscious, diff-visible act — the alternative is writing an adapter.
DOCTOR_EXEMPT = {
    "SimulationHostBootstrap",
    "UnityFrameClock",
}


def cs_files(root, dirs=SCAN_DIRS):
    for d in dirs:
        base = os.path.join(root, d)
        for dirpath, _dirnames, filenames in os.walk(base):
            for f in filenames:
                if f.endswith(".cs"):
                    yield os.path.join(dirpath, f)


def scan_registry(root):
    assignments = {}
    collisions = []
    adapters = []
    expected_count = None
    composed = set()
    for path in cs_files(root):
        rel = os.path.relpath(path, root)
        with open(path, encoding="utf-8", errors="replace") as fh:
            text = fh.read()
        if rel.endswith("StateAdapterSet.cs"):
            m = re.search(r"ExpectedAdapterCount\s*=\s*(\d+)", text)
            if m:
                expected_count = int(m.group(1))
            # The count belongs to the SET, so it is compared against the adapters the
            # set COMPOSES, not against every adapter in the tree. Before C5 milestone 5
            # those were the same list; a projectile is a spawned entity with no slot in
            # a sealed per-avatar layout, so its adapter exists without being registered
            # here — and a tree-wide count would have demanded the set claim an adapter
            # it must not build.
            composed = set(re.findall(r"new\s+(\w+StateAdapter)\s*\(", text))
            continue
        if "IComponentStateAdapter" in text and rel.endswith("StateAdapter.cs"):
            adapters.append(rel)
        for m in RE_ID.finditer(text):
            cid = int(m.group(1))
            if "StableComponentType" not in text and not rel.endswith("StateAdapter.cs"):
                continue  # usages elsewhere (comparisons, docs) aren't assignments
            if rel.endswith("StateAdapter.cs"):
                if cid in assignments and assignments[cid] != rel:
                    collisions.append({"id": cid, "files": [assignments[cid], rel]})
                assignments.setdefault(cid, rel)
    findings = []
    for c in collisions:
        findings.append("ComponentTypeId %d assigned in both %s"
                        % (c["id"], " and ".join(c["files"])))
    if expected_count is not None and len(composed) != expected_count:
        findings.append(
            "AvatarStateAdapterSet.ExpectedAdapterCount=%d but the set composes %d "
            "adapters (%s) — update the set (and the count) together"
            % (expected_count, len(composed), ", ".join(sorted(composed)) or "none"))
    next_free = (max(assignments) + 1) if assignments else 1
    return {
        "assignments": {str(k): v for k, v in sorted(assignments.items())},
        "adapters_found": sorted(adapters),
        "adapters_composed_by_set": sorted(composed),
        "expected_adapter_count": expected_count,
        "next_free_id": next_free,
        "findings": findings,
    }


def scan_doctor(root):
    """Components carrying [SimField(SimState)] fields need an adapter."""
    simstate_classes = {}
    adapter_targets = set()
    for path in cs_files(root):
        rel = os.path.relpath(path, root)
        with open(path, encoding="utf-8", errors="replace") as fh:
            text = fh.read()
        if rel.endswith("StateAdapter.cs"):
            adapter_targets.add(os.path.basename(rel)[:-len("StateAdapter.cs")])
            continue
        if not RE_SIMSTATE.search(text):
            continue
        stripped = re.sub(r"//[^\n]*", "", text)
        # Bind each SimState field to its ENCLOSING class — the nearest class
        # declaration ABOVE it — not to the first class in the file. One file
        # can hold several types (Projectile.cs holds two static helpers before
        # the MonoBehaviour), and attributing the field to whichever type was
        # declared first names a class that has no state and misses the one
        # that does.
        decls = [(m.start(), m.group(1)) for m in RE_CLASS.finditer(stripped)]
        fallback = os.path.basename(rel)[:-3]
        for hit in RE_SIMSTATE.finditer(stripped):
            cls = fallback
            for pos, name in decls:
                if pos < hit.start():
                    cls = name
                else:
                    break
            simstate_classes[cls] = rel
    missing = {cls: rel for cls, rel in sorted(simstate_classes.items())
               if cls not in adapter_targets and cls not in DOCTOR_EXEMPT
               # Pure-simulation state structs are captured by their owning
               # adapter, not one of their own; only MonoBehaviour-side files
               # under Runtime/ need a paired adapter.
               and rel.startswith(os.path.join("Assets", "Scripts", "Runtime")
                                  .replace("\\", "/"))}
    return {
        "simstate_classes": len(simstate_classes),
        "adapters": sorted(adapter_targets),
        "missing_adapters": missing,
    }


def self_test():
    import tempfile
    failures = []
    with tempfile.TemporaryDirectory() as tmp:
        base = os.path.join(tmp, "Assets", "Scripts", "Runtime", "X")
        os.makedirs(base)

        def put(name, text):
            with open(os.path.join(base, name), "w", encoding="utf-8") as fh:
                fh.write(text)

        put("FooStateAdapter.cs",
            "class FooStateAdapter : IComponentStateAdapter {\n"
            "  public static readonly ComponentTypeId StableComponentType = new ComponentTypeId(1);\n}")
        put("BarStateAdapter.cs",
            "class BarStateAdapter : IComponentStateAdapter {\n"
            "  public static readonly ComponentTypeId StableComponentType = new ComponentTypeId(1);\n}")
        put("Baz.cs",
            "class Baz {\n  [SimField(SimFieldClass.SimState)] int hp;\n}")
        put("Foo.cs",
            "class Foo {\n  [SimField(SimFieldClass.SimState)] int x;\n}")

        # The set claims THREE adapters and composes two. An extra *StateAdapter.cs
        # in the tree that the set does not compose (BarStateAdapter here, standing in
        # for ProjectileStateAdapter) must NOT be counted against it — that is the C5
        # milestone-5 widening, and without it a spawned-entity adapter would force the
        # avatar set to claim a slot it must not build.
        put("XStateAdapterSet.cs",
            "class XStateAdapterSet {\n"
            "  public const int ExpectedAdapterCount = 3;\n"
            "  static void Build() { var a = new FooStateAdapter(f);"
            " var b = new QuxStateAdapter(q); }\n}")

        reg = scan_registry(tmp)
        if not any("assigned in both" in f for f in reg["findings"]):
            failures.append("collision not detected: %r" % reg["findings"])
        if not any("composes 2 adapters" in f for f in reg["findings"]):
            failures.append("set/count drift not detected: %r" % reg["findings"])
        if "BarStateAdapter" in reg["adapters_composed_by_set"]:
            failures.append("an uncomposed tree adapter was counted against the set")
        doc = scan_doctor(tmp)
        if "Baz" not in doc["missing_adapters"]:
            failures.append("missing adapter for Baz not detected: %r" % doc)
        if "Foo" in doc["missing_adapters"]:
            failures.append("Foo has an adapter but was flagged")
    print(json.dumps({"verdict": "pass" if not failures else "fail",
                      "failures": failures}))
    return 0 if not failures else 2


def main(argv):
    args = argv[1:]
    if args == ["--self-test"]:
        return self_test()
    try:
        if args[:1] == ["registry"]:
            out = scan_registry(ROOT)
            out["verdict"] = "clean" if not out["findings"] else "findings"
            print(json.dumps(out, indent=1))
            return 0 if not out["findings"] else 1
        if args[:1] == ["doctor"]:
            out = scan_doctor(ROOT)
            out["verdict"] = "clean" if not out["missing_adapters"] else "findings"
            print(json.dumps(out, indent=1))
            return 0 if not out["missing_adapters"] else 1
        print(json.dumps({"verdict": "tool-error",
                          "message": "usage: registry | doctor | --self-test"}))
        return 2
    except Exception as exc:
        print(json.dumps({"verdict": "tool-error", "message": str(exc)}))
        return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
