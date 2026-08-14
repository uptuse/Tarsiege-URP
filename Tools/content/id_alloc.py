#!/usr/bin/env python3
"""id_alloc.py — the one allocator for Tarsiege stable content IDs.

Ends the "next weapon protocol id is 4023" tribal knowledge. Understands the
TWO id spaces and their block rules:

  manifest space  Tools/boundary/a2/content-manifest.tsv (+ network-prefabs.tsv,
                  jointly unique per A2-004): 1000 armor · 2000 weapon ·
                  3000 pack · 4000 vehicle · 5000 turret barrel · 6000 setting ·
                  6100 map · 7000 network prefab
  protocol space  Assets/Scripts/Simulation/WeaponTypeIds.cs Ordered[] —
                  weapons only, 4001.. ascending, paired by index with
                  LegacyWeaponIds[]. THIS TOOL NEVER EDITS C# — it reports the
                  id to use; codegen owns the file.

Usage:
  python3 Tools/content/id_alloc.py next <kind>              # peek, no writes
  python3 Tools/content/id_alloc.py alloc <kind> <Name> --source <asset path>
        [--schema-version 1] [--dry-run]                     # appends manifest row
  python3 Tools/content/id_alloc.py alloc netprefab <Name>   # id only; row is
        net-prefab-register's job (8 policy columns must be deliberate)
  python3 Tools/content/id_alloc.py --self-test              # planted fixtures

Ids are allocated one past a block's high-water mark, never into a hole: a hole is
a RETIREMENT and its id stays spent. See next_free().

Exit: 0 ok · 1 refused (drift/duplicate) · 2 tool error.  Stdlib only.
"""
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
MANIFEST = os.path.join(ROOT, "Tools", "boundary", "a2", "content-manifest.tsv")
NETPREFABS = os.path.join(ROOT, "Tools", "boundary", "a2", "network-prefabs.tsv")
WEAPON_IDS = os.path.join(ROOT, "Assets", "Scripts", "Simulation", "WeaponTypeIds.cs")

# kind → (block base, manifest kind string to WRITE). Catalog #112 kind-migrate
# landed with the protocol v3 widening: SimulationContentKind carries Vehicle and
# TurretBarrel, so the allocator writes the real kinds.
BLOCKS = {
    "armor": (1000, "Armor"),
    "weapon": (2000, "Weapon"),
    "pack": (3000, "Pack"),
    "vehicle": (4000, "Vehicle"),
    "turret": (5000, "TurretBarrel"),
    "setting": (6000, "PhysicsSettings"),
    "map": (6100, "MapColliderRevision"),
    "netprefab": (7000, None),
}
BLOCK_SPAN = 100  # map block is 6100..6199; others are <base>..<base+999>


def block_range(kind):
    base, _ = BLOCKS[kind]
    if kind == "map":
        return base + 1, base + BLOCK_SPAN - 1
    if kind == "setting":
        return base + 1, base + BLOCK_SPAN - 1  # 6100 belongs to map
    return base + 1, base + 999


def used_manifest_ids():
    used = {}
    for path in (MANIFEST, NETPREFABS):
        with open(path, encoding="utf-8") as fh:
            for n, line in enumerate(fh, 1):
                if not line.strip() or line.lstrip().startswith("#"):
                    continue
                cols = line.rstrip("\n").split("\t")
                for c in cols:
                    c = c.strip()
                    if re.fullmatch(r"\d{4,}", c):
                        sid = int(c)
                        if sid in used:
                            raise ValueError(
                                "duplicate stable id %d (%s:%d and %s)" %
                                (sid, os.path.basename(path), n, used[sid]))
                        used[sid] = "%s:%d" % (os.path.basename(path), n)
                        break  # first numeric column is the stable_id
    return used


def used_protocol_ids():
    with open(WEAPON_IDS, encoding="utf-8") as fh:
        text = fh.read()
    ids = [int(m) for m in re.findall(r"new StableContentId\((\d+)\)", text)]
    names = re.findall(r'"([A-Za-z0-9]+)"', text.split("LegacyWeaponIds")[1]) \
        if "LegacyWeaponIds" in text else []
    return ids, names


def next_free(used, lo, hi):
    """The next id in this block: one past the highest ever used, never a hole.

    A HOLE IS A RETIREMENT, NOT A VACANCY. When content is retired its row leaves
    the manifest but its id does not become available again — Loadout.Retired says
    why in the tree's own words: "ids are protocol, and reusing one would silently
    reinterpret old replays and mismatched clients." The same argument applies to
    the manifest space, whose ids are inputs to the §C8 content hash: hand 2020 to
    the next weapon and two builds disagree about what 2020 means while agreeing on
    its digest.

    This is the rule the protocol allocator below already follows (max + 1). Until
    this function matched it, retiring SpinfusorBE — the only intra-block hole in
    the whole inventory — silently re-offered 2020 to the next `alloc weapon`.
    """
    high = max((sid for sid in used if lo <= sid <= hi), default=None)
    candidate = lo if high is None else high + 1
    if candidate > hi:
        raise ValueError("block %d..%d exhausted" % (lo, hi))
    return candidate


def self_test():
    """Planted fixtures. Each one must have been red before the rule above existed."""
    failures = []

    def check(label, got, want):
        if got != want:
            failures.append("%s: got %r, want %r" % (label, got, want))

    # PLANTED: a retired row leaves a hole at 2020. The pre-fix allocator returned
    # 2020 here, which is the whole defect.
    holed = {2001: "x", 2019: "x", 2021: "x", 2022: "x"}
    check("hole is not reclaimed", next_free(holed, 2001, 2999), 2023)

    # PLANTED: a hole at the very bottom of a block is still a hole.
    check("bottom hole is not reclaimed",
          next_free({2002: "x"}, 2001, 2999), 2003)

    # Ids outside the block must not raise or lower the water mark.
    check("other blocks are ignored",
          next_free({1001: "x", 3001: "x", 7001: "x", 2005: "x"}, 2001, 2999), 2006)

    check("an empty block starts at its base", next_free({}, 2001, 2999), 2001)

    try:
        next_free({2999: "x"}, 2001, 2999)
        failures.append("an exhausted block must raise")
    except ValueError:
        pass

    # The live inventory must never re-offer a retired id.
    try:
        live = used_manifest_ids()
        lo, hi = block_range("weapon")
        got = next_free(live, lo, hi)
        if got in live:
            failures.append("live weapon id %d is already in use" % got)
        if got <= 2022:
            failures.append(
                "live weapon allocation %d is at or below the highest used id — a "
                "retired id is being re-offered" % got)
    except Exception as exc:                                    # pragma: no cover
        failures.append("live inventory could not be read: %s" % exc)

    print(json.dumps({"verdict": "pass" if not failures else "fail",
                      "checks": 6, "failures": failures}))
    return 0 if not failures else 1


def main(argv):
    args = argv[1:]
    if args and args[0] == "--self-test":
        return self_test()
    if not args or args[0] not in ("next", "alloc"):
        print(json.dumps({"verdict": "tool-error",
                          "message": "usage: id_alloc.py next|alloc <kind> ..."}))
        return 2
    cmd = args[0]
    if len(args) < 2 or args[1] not in BLOCKS:
        print(json.dumps({"verdict": "tool-error",
                          "message": "kind must be one of %s" % ", ".join(BLOCKS)}))
        return 2
    kind = args[1]
    name = args[2] if len(args) > 2 and not args[2].startswith("--") else None
    source = None
    schema_version = "1"
    dry_run = False
    i = 3 if name else 2
    while i < len(args):
        if args[i] == "--source" and i + 1 < len(args):
            source = args[i + 1]; i += 2
        elif args[i] == "--schema-version" and i + 1 < len(args):
            schema_version = args[i + 1]; i += 2
        elif args[i] == "--dry-run":
            dry_run = True; i += 1
        else:
            print(json.dumps({"verdict": "tool-error",
                              "message": "unknown argument %r" % args[i]}))
            return 2

    try:
        used = used_manifest_ids()
        lo, hi = block_range(kind)
        manifest_id = next_free(used, lo, hi)
        result = {"verdict": "ok", "kind": kind, "manifest_id": manifest_id,
                  "manifest_block": "%d..%d" % (lo, hi)}

        if kind == "weapon":
            proto_ids, proto_names = used_protocol_ids()
            if proto_ids != sorted(proto_ids):
                print(json.dumps({"verdict": "refused",
                                  "message": "WeaponTypeIds Ordered[] is not "
                                             "ascending — fix that before allocating"}))
                return 1
            if len(proto_ids) != len(proto_names):
                print(json.dumps({"verdict": "refused",
                                  "message": "WeaponTypeIds id/name tables differ "
                                             "in length (%d vs %d)" %
                                             (len(proto_ids), len(proto_names))}))
                return 1
            if name and name in proto_names:
                print(json.dumps({"verdict": "refused",
                                  "message": "weapon %r already in WeaponTypeIds" % name}))
                return 1
            result["protocol_id"] = max(proto_ids) + 1 if proto_ids else 4001
            result["protocol_note"] = (
                "append to BOTH arrays in %s (codegen owns the edit); "
                "Ordered stays ascending by appending at the end"
                % os.path.relpath(WEAPON_IDS, ROOT))

        if cmd == "next":
            print(json.dumps(result))
            return 0

        # alloc: manifest kinds append a row; netprefab reports id only.
        if kind == "netprefab":
            result["note"] = ("row must be added by the net-prefab flow with all "
                              "8 policy columns filled deliberately")
            print(json.dumps(result))
            return 0
        if not name or not source:
            print(json.dumps({"verdict": "tool-error",
                              "message": "alloc needs <Name> and --source <path>"}))
            return 2
        src_abs = os.path.join(ROOT, source)
        result["source_exists"] = os.path.exists(src_abs)
        row = "%d\t%s\t%s\t%s\n" % (manifest_id, BLOCKS[kind][1],
                                    schema_version, source)
        result["row"] = row.rstrip("\n")
        if dry_run:
            result["verdict"] = "dry-run"
        else:
            with open(MANIFEST, "a", encoding="utf-8") as fh:
                fh.write(row)
            result["appended_to"] = os.path.relpath(MANIFEST, ROOT)
        print(json.dumps(result))
        return 0
    except Exception as exc:
        print(json.dumps({"verdict": "tool-error", "message": str(exc)}))
        return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
