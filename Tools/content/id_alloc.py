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

# kind → (block base, manifest kind string to WRITE). Vehicles/turrets ride as
# Unclassified today (SimulationContentKind lacks their values — catalog #112
# kind-migrate); writing the aspirational kind would trip the A2 gate.
BLOCKS = {
    "armor": (1000, "Armor"),
    "weapon": (2000, "Weapon"),
    "pack": (3000, "Pack"),
    "vehicle": (4000, "Unclassified"),
    "turret": (5000, "Unclassified"),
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
    for candidate in range(lo, hi + 1):
        if candidate not in used:
            return candidate
    raise ValueError("block %d..%d exhausted" % (lo, hi))


def main(argv):
    args = argv[1:]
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
