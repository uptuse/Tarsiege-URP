#!/usr/bin/env python3
"""balance_sheet.py — bulk weapon balance passes as one wide TSV.

Export every weapon spec as rows × field columns; edit cells in any spreadsheet
or by script; import validates and writes ONLY the changed cells back into the
spec JSONs, then lists the `weapon_spec.py sync` + forge commands that push the
changes into the live code and assets.

Usage:
  python3 Tools/content/balance_sheet.py export [> balance.tsv]
  python3 Tools/content/balance_sheet.py import <balance.tsv> [--dry-run]
  python3 Tools/content/balance_sheet.py --self-test

Only weapons with a spec participate (extract first: weapon_spec.py extract X).
Exit: 0 ok · 1 refused (validation) · 2 tool error.  Stdlib only.
"""
import json
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
SPEC_DIR = os.path.join(ROOT, "Assets", "Content", "Specs", "weapons")


def load_specs():
    specs = {}
    if not os.path.isdir(SPEC_DIR):
        return specs
    for f in sorted(os.listdir(SPEC_DIR)):
        if f.endswith(".json"):
            with open(os.path.join(SPEC_DIR, f), encoding="utf-8") as fh:
                specs[f[:-len(".json")]] = json.load(fh)
    return specs


def export(specs, out=sys.stdout):
    columns = []
    for spec in specs.values():
        for fname, _ in spec.get("fields", []):
            if fname not in columns:
                columns.append(fname)
    out.write("weapon\tdef_type\t" + "\t".join(columns) + "\n")
    for name, spec in specs.items():
        fields = {f[0]: f[1] for f in spec.get("fields", [])}
        row = [name, spec.get("def_type", "")]
        row += [fields.get(c, "") for c in columns]
        out.write("\t".join(row) + "\n")
    return {"verdict": "exported", "weapons": len(specs), "columns": len(columns)}


def parse_sheet(lines):
    header = lines[0].rstrip("\n").split("\t")
    if header[:2] != ["weapon", "def_type"]:
        raise ValueError("first two columns must be weapon, def_type")
    columns = header[2:]
    rows = {}
    for n, line in enumerate(lines[1:], 2):
        if not line.strip():
            continue
        cells = line.rstrip("\n").split("\t")
        if len(cells) != len(header):
            raise ValueError("line %d: %d cells, expected %d"
                             % (n, len(cells), len(header)))
        rows[cells[0]] = dict(zip(columns, cells[2:]))
    return rows


def import_sheet(specs, rows, dry_run):
    changed = {}
    problems = []
    for name, cells in rows.items():
        if name not in specs:
            problems.append("unknown weapon %r (no spec; extract it first)" % name)
            continue
        spec = specs[name]
        spec_fields = {f[0]: f for f in spec.get("fields", [])}
        deltas = []
        for column, value in cells.items():
            if value == "":
                continue
            if column not in spec_fields:
                continue  # blank/foreign columns from other def types
            if spec_fields[column][1] != value:
                deltas.append({"field": column,
                               "before": spec_fields[column][1],
                               "after": value})
                if not dry_run:
                    spec_fields[column][1] = value
        if deltas:
            changed[name] = deltas
            if not dry_run:
                with open(os.path.join(SPEC_DIR, name + ".json"), "w",
                          encoding="utf-8") as fh:
                    json.dump(spec, fh, indent=1)
    if problems:
        return {"verdict": "refused", "problems": problems, "changed": changed}
    next_steps = None
    if changed and not dry_run:
        next_steps = ["python3 Tools/content/weapon_spec.py sync %s" % w
                      for w in sorted(changed)] + ["Tools/forge.sh ForgeGameAssets"]
    return {"verdict": "dry-run" if dry_run else
            ("imported" if changed else "no-changes"),
            "changed": changed, "next": next_steps}


def self_test():
    failures = []
    specs = {
        "GunA": {"def_type": "ProjectileWeaponDef",
                 "fields": [["damage", "10f"], ["fireInterval", "1f"]]},
        "GunB": {"def_type": "HitscanWeaponDef",
                 "fields": [["damage", "5f"], ["range", "100f"]]},
    }
    import io
    buf = io.StringIO()
    export(specs, buf)
    lines = buf.getvalue().splitlines(keepends=True)
    rows = parse_sheet(lines)
    if rows["GunA"]["damage"] != "10f" or rows["GunB"]["range"] != "100f":
        failures.append("export/parse round trip broken: %r" % rows)
    if rows["GunB"]["fireInterval"] != "":
        failures.append("foreign column should export empty")
    rows["GunA"]["damage"] = "12f"
    out = import_sheet(specs, rows, dry_run=True)
    if out["changed"].get("GunA", [{}])[0].get("after") != "12f":
        failures.append("dry-run delta missing: %r" % out)
    if specs["GunA"]["fields"][0][1] != "10f":
        failures.append("dry-run mutated the spec")
    rows["GunX"] = {"damage": "1f"}
    out2 = import_sheet(specs, rows, dry_run=True)
    if out2["verdict"] != "refused":
        failures.append("unknown weapon not refused")
    print(json.dumps({"verdict": "pass" if not failures else "fail",
                      "failures": failures}))
    return 0 if not failures else 2


def main(argv):
    args = argv[1:]
    if args == ["--self-test"]:
        return self_test()
    if not args:
        print(json.dumps({"verdict": "tool-error",
                          "message": "usage: export | import <tsv> [--dry-run]"}))
        return 2
    try:
        specs = load_specs()
        if args[0] == "export":
            result = export(specs)
            sys.stderr.write(json.dumps(result) + "\n")
            return 0
        if args[0] == "import" and len(args) >= 2:
            with open(args[1], encoding="utf-8") as fh:
                rows = parse_sheet(fh.readlines())
            # Import writes spec JSONs in place; sync/forge push further.
            out = import_sheet(specs, rows, dry_run="--dry-run" in args)
            print(json.dumps(out))
            return 1 if out["verdict"] == "refused" else 0
        raise ValueError("unknown command %r" % args[0])
    except Exception as exc:
        print(json.dumps({"verdict": "tool-error", "message": str(exc)}))
        return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
