#!/usr/bin/env python3
"""sync_doctor.py — names the weapon touchpoint you forgot.

Adding a weapon touches ~9 files with no single source of truth. This doctor
cross-checks every known weapon name against each touchpoint and reports
exactly which file is missing it — the interim answer until the weapon-spec
codegen lands, and the safety net after.

Touchpoint tiers:
  required  every weapon must appear (missing ⇒ exit 1)
  expected  hand-held weapons must appear; turret shots legitimately absent
  info      reported, never failing (loadout/bot membership is a choice)

Usage: python3 Tools/content/sync_doctor.py [--json] [--self-test]
Exit: 0 consistent · 1 required touchpoint missing · 2 tool error.
Stdlib only, read-only.
"""
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))


def read(path):
    with open(path, encoding="utf-8") as fh:
        return fh.read()


def word_in(text, name):
    return re.search(r"\b%s\b" % re.escape(name), text) is not None


def build_universe(root):
    """Weapon names + class. Universe = manifest rows of kind Weapon ∪
    WeaponTypeIds legacy names. Turret BARRELS (5000-block TurretBarrelDefs)
    are deliberately not weapons. Class 'hand' (Data/Weapons) carries stricter
    expectations than 'turret' (Data/Turrets shots: no viewmodel, no smoke row).
    """
    names = {}
    manifest = read(os.path.join(root, "Tools/boundary/a2/content-manifest.tsv"))
    for line in manifest.splitlines():
        if line.startswith("#") or not line.strip():
            continue
        cols = line.split("\t")
        if len(cols) == 4 and cols[1].strip() == "Weapon":
            stem = os.path.basename(cols[3].strip())[:-len(".asset")]
            klass = "turret" if "/Turrets/" in cols[3] else "hand"
            names[stem] = klass
    ids_text = read(os.path.join(
        root, "Assets/Scripts/Simulation/WeaponTypeIds.cs"))
    legacy_block = ids_text.split("LegacyWeaponIds")[1].split("};")[0]
    for m in re.findall(r'"([A-Za-z0-9]+)"', legacy_block):
        names.setdefault(m, "hand")
    return names


def touchpoints(root):
    def exists_asset(name):
        return any(os.path.exists(os.path.join(
            root, "Assets/Resources/Data", sub, name + ".asset"))
            for sub in ("Weapons", "Turrets"))

    # SpinfusorBE's def is created by BloodEagleForge, not AssetForge — any
    # def-creating forge satisfies the requirement.
    def_forge = (read(os.path.join(root, "Assets/Scripts/Editor/Build/AssetForge.cs"))
                 + read(os.path.join(root, "Assets/Scripts/Editor/Build/BloodEagleForge.cs")))
    files = {
        "def_forge": def_forge,
        "manifest": read(os.path.join(root, "Tools/boundary/a2/content-manifest.tsv")),
        "weapon_type_ids": read(os.path.join(root, "Assets/Scripts/Simulation/WeaponTypeIds.cs")),
        "smoke": read(os.path.join(root, "Assets/Scripts/Editor/Build/SmokeRunner.cs")),
        "aesthetics": read(os.path.join(root, "Assets/Scripts/Editor/Build/AestheticForge.cs")),
        "viewmodel": read(os.path.join(root, "Assets/Scripts/Runtime/Movement/ViewmodelController.cs")),
        "bots": read(os.path.join(root, "Assets/Scripts/Runtime/AI/OfflineBotDirector.cs")),
        "loadout": read(os.path.join(root, "Assets/Scripts/Runtime/Core/Loadout.cs")),
    }
    return [
        # (key, tier, applies_to, checker) — tier 'expected' only for 'hand'.
        ("data_asset", "required", "all", exists_asset),
        ("def_forge", "required", "all", lambda n: word_in(files["def_forge"], n)),
        ("manifest", "required", "all", lambda n: ("/%s.asset" % n) in files["manifest"]),
        ("weapon_type_ids", "required", "all", lambda n: word_in(files["weapon_type_ids"], n)),
        ("smoke", "expected", "hand", lambda n: word_in(files["smoke"], n)),
        ("viewmodel", "expected", "hand", lambda n: word_in(files["viewmodel"], n)),
        ("aesthetics", "info", "all", lambda n: word_in(files["aesthetics"], n)),
        ("bots", "info", "all", lambda n: word_in(files["bots"], n)),
        ("loadout", "info", "all", lambda n: word_in(files["loadout"], n)),
    ]


def diagnose(root):
    universe = build_universe(root)
    checks = touchpoints(root)
    report = {}
    for name, klass in sorted(universe.items()):
        entry = {"class": klass, "missing_required": [],
                 "missing_expected": [], "absent_info": []}
        for key, tier, applies_to, fn in checks:
            if applies_to != "all" and applies_to != klass:
                continue
            if fn(name):
                continue
            if tier == "required":
                entry["missing_required"].append(key)
            elif tier == "expected":
                entry["missing_expected"].append(key)
            else:
                entry["absent_info"].append(key)
        report[name] = entry
    return report


def summarize(report):
    broken = {n: e for n, e in report.items() if e["missing_required"]}
    warned = {n: e for n, e in report.items()
              if e["missing_expected"] and not e["missing_required"]}
    return {
        "verdict": "inconsistent" if broken else "consistent",
        "weapons": len(report),
        "broken": {n: e["missing_required"] for n, e in sorted(broken.items())},
        "warnings": {n: e["missing_expected"] for n, e in sorted(warned.items())},
    }


def self_test():
    """Planted fixture: FixtureGun is missing from exactly one required file."""
    froot = os.path.join(HERE, "fixtures", "sync-doctor")
    names = ["FixtureGun"]
    files = {key: read(os.path.join(froot, key + ".txt"))
             for key in ("asset_forge", "manifest", "weapon_type_ids", "smoke")}
    checks = [
        ("asset_forge", "required", lambda n: word_in(files["asset_forge"], n)),
        ("manifest", "required", lambda n: ("/%s.asset" % n) in files["manifest"]),
        ("weapon_type_ids", "required", lambda n: word_in(files["weapon_type_ids"], n)),
        ("smoke", "expected", lambda n: word_in(files["smoke"], n)),
    ]
    missing = [key for key, tier, fn in checks
               if tier == "required" and not fn(names[0])]
    ok = missing == ["manifest"]
    print(json.dumps({"verdict": "pass" if ok else "fail",
                      "expected_missing": ["manifest"], "got": missing}))
    return 0 if ok else 2


def main(argv):
    if argv[1:] == ["--self-test"]:
        return self_test()
    try:
        report = diagnose(ROOT)
    except Exception as exc:
        print(json.dumps({"verdict": "tool-error", "message": str(exc)}))
        return 2
    out = summarize(report)
    if "--json" in argv:
        out["detail"] = report
    print(json.dumps(out, indent=1))
    return 1 if out["verdict"] == "inconsistent" else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
