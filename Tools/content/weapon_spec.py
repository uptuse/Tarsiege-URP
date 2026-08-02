#!/usr/bin/env python3
"""weapon_spec.py — single-source-of-truth weapon specs and their codegen.

The 9-file weapon dance, collapsed: a spec JSON in Assets/Content/Specs/weapons/
holds the ordered field literals; this tool extracts specs from the live
AssetForge blocks, regenerates them byte-faithfully (the round-trip proof),
and applies new weapons into every required touchpoint:

  AssetForge.cs        managed region inside ForgeWeapons()
  WeaponTypeIds.cs     protocol id + legacy name appended to BOTH arrays
  SmokeRunner.cs       weapons[] entry
  content-manifest.tsv row via id_alloc (2000 block)

Viewmodel dict is NOT touched: specs set viewmodelId on the def, which makes
the fallback dict irrelevant for spec'd weapons. Aesthetics/loadout/bots stay
deliberate hand choices (sync_doctor reports them as info).

Usage:
  weapon_spec.py extract <Name>              # live AssetForge block → spec JSON
  weapon_spec.py gen <Name>                  # spec → C# block on stdout
  weapon_spec.py diff <Name>                 # ROUND-TRIP PROOF: gen vs live block
  weapon_spec.py new <Name> --like <Existing> [--set field=literal ...]
  weapon_spec.py new <Name> --extends <Base> [--set ...]   # sparse child spec
  weapon_spec.py sync <Name>                 # spec → REPLACE the live block in place
  weapon_spec.py apply <Name> [--dry-run]    # insert into all touchpoints
  weapon_spec.py revert <Name>               # undo an apply (uses its record)
  weapon_spec.py --self-test

Specs may carry {"extends": "Base"}: fields resolve base-first with the child's
ordered fields overriding by name (cycle-guarded). gen/diff/sync/apply always
operate on the RESOLVED spec.

Exit: 0 ok/zero-diff · 1 drift/refused · 2 tool error.  Stdlib only.
"""
import difflib
import json
import os
import re
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
SPEC_DIR = os.path.join(ROOT, "Assets", "Content", "Specs", "weapons")
ASSET_FORGE = os.path.join(ROOT, "Assets", "Scripts", "Editor", "Build", "AssetForge.cs")
WEAPON_IDS = os.path.join(ROOT, "Assets", "Scripts", "Simulation", "WeaponTypeIds.cs")
SMOKE = os.path.join(ROOT, "Assets", "Scripts", "Editor", "Build", "SmokeRunner.cs")
RECORD_DIR = os.path.join(ROOT, ".claude", "session-state")
MARK_OPEN = "            // <weapongen:auto> — blocks below are generated from"
MARK_OPEN2 = "            // Assets/Content/Specs/weapons/*.json; edit the spec, not this."
MARK_CLOSE = "            // </weapongen:auto>"


def read(path):
    with open(path, encoding="utf-8") as fh:
        return fh.read()


def write(path, text):
    with open(path, "w", encoding="utf-8") as fh:
        fh.write(text)


def spec_path(name):
    return os.path.join(SPEC_DIR, name + ".json")


# --- extraction -------------------------------------------------------------

def forge_weapons_body(text):
    start = text.index("static void ForgeWeapons()")
    brace = text.index("{", start)
    depth, i = 0, brace
    while i < len(text):
        if text[i] == "{":
            depth += 1
        elif text[i] == "}":
            depth -= 1
            if depth == 0:
                return brace + 1, i  # body between
        i += 1
    raise ValueError("unbalanced braces in ForgeWeapons")


def extract_block(name):
    """Return (block_text, var, def_type, comment, fields) for a live weapon."""
    text = read(ASSET_FORGE)
    lo, hi = forge_weapons_body(text)
    body = text[lo:hi]
    save = re.search(
        r"Save\((\w+), TarsiegePaths\.WeaponDir, \"%s\"\);" % re.escape(name), body)
    if not save:
        raise ValueError("no Save(..., WeaponDir, \"%s\") in ForgeWeapons" % name)
    var = save.group(1)
    decl = re.search(
        r"var %s = ScriptableObject\.CreateInstance<(\w+)>\(\);" % re.escape(var), body)
    if not decl:
        raise ValueError("no CreateInstance decl for var %r" % var)
    decl_start = body.rindex("\n", 0, decl.start()) + 1
    comment = ""
    comment_start = decl_start
    prev_line_start = body.rindex("\n", 0, decl_start - 1) + 1
    prev_line = body[prev_line_start:decl_start].strip()
    if prev_line.startswith("//"):
        comment = prev_line
        comment_start = prev_line_start
    block_end = save.end()
    block = body[comment_start:block_end]
    fields = []
    for m in re.finditer(
            r"^\s*%s\.(\w+)\s*=\s*(.+?);\s*$" % re.escape(var), block, re.M):
        fields.append([m.group(1), m.group(2)])
    return block, var, decl.group(1), comment, fields


def extract(name):
    block, var, def_type, comment, fields = extract_block(name)
    return {
        "schema": "tarsiege-weapon-spec/1",
        "weapon_id": name,
        "var_name": var,
        "def_type": def_type,
        "comment": comment,
        "fields": fields,
    }


# --- inheritance -------------------------------------------------------------

def resolve_spec(spec, _seen=None):
    """Resolve an {"extends": Base} chain: base fields first, child overrides
    by field name (child-only fields append in child order). Non-field keys
    (def_type, comment, var_name) fall back to the base when absent."""
    base_name = spec.get("extends")
    if not base_name:
        return spec
    seen = _seen or set()
    if base_name in seen:
        raise ValueError("extends cycle involving %r" % base_name)
    seen.add(base_name)
    base_path = spec_path(base_name)
    base = (json.loads(read(base_path)) if os.path.exists(base_path)
            else extract(base_name))
    base = resolve_spec(base, seen)

    merged = dict(base)
    merged.update({k: v for k, v in spec.items()
                   if k not in ("fields", "extends") and v is not None})
    child_fields = {f[0]: f[1] for f in spec.get("fields", [])}
    fields = []
    for fname, literal in base.get("fields", []):
        fields.append([fname, child_fields.pop(fname, literal)])
    for fname, literal in spec.get("fields", []):
        if fname in child_fields:          # child-only additions, child order
            fields.append([fname, child_fields.pop(fname)])
    merged["fields"] = fields
    merged["weapon_id"] = spec["weapon_id"]
    merged.pop("extends", None)
    # Identity fields always follow the child's name.
    for f in merged["fields"]:
        if f[0] in ("displayName", "weaponId") and f[1] == '"%s"' % base["weapon_id"]:
            f[1] = '"%s"' % spec["weapon_id"]
    if merged.get("var_name") == base.get("var_name"):
        merged["var_name"] = spec["weapon_id"][:1].lower() + spec["weapon_id"][1:]
    return merged


def load_resolved(name):
    return resolve_spec(json.loads(read(spec_path(name))))


# --- generation -------------------------------------------------------------

def gen_block(spec):
    var = spec["var_name"]
    lines = []
    if spec.get("comment"):
        lines.append("            " + spec["comment"])
    lines.append("            var %s = ScriptableObject.CreateInstance<%s>();"
                 % (var, spec["def_type"]))
    for fname, literal in spec["fields"]:
        lines.append("            %s.%s = %s;" % (var, fname, literal))
    lines.append("            Save(%s, TarsiegePaths.WeaponDir, \"%s\");"
                 % (var, spec["weapon_id"]))
    return "\n".join(lines)


def normalize(block):
    return "\n".join(line.rstrip() for line in block.strip("\n").split("\n"))


# --- lint --------------------------------------------------------------------

def lint(spec):
    problems = []
    name = spec.get("weapon_id") or ""
    if not re.fullmatch(r"[A-Za-z][A-Za-z0-9]*", name):
        problems.append("weapon_id %r must be a bare PascalCase token" % name)
    if spec.get("def_type") not in ("ProjectileWeaponDef", "HitscanWeaponDef",
                                    "BeamWeaponDef", "DeployableWeaponDef"):
        problems.append("def_type %r unknown" % spec.get("def_type"))
    fields = dict((f[0], f[1]) for f in spec.get("fields", []))
    for required in ("displayName", "weaponId", "fireInterval", "damage"):
        if required not in fields:
            problems.append("missing field %r" % required)
    if fields.get("weaponId", "").strip('"') != name:
        problems.append("weaponId literal %s != spec name %s"
                        % (fields.get("weaponId"), name))
    clip = re.search(r'Clip\("([^"]+)"\)', fields.get("fireSound", "") or "")
    if clip:
        wav = os.path.join(ROOT, "Assets", "Audio", "Generated",
                           clip.group(1) + ".wav")
        if not os.path.exists(wav):
            problems.append("fireSound clip %r has no generated wav (%s) — "
                            "AudioForge will leave fireSound null"
                            % (clip.group(1), os.path.relpath(wav, ROOT)))
    proj = fields.get("projectilePrefabName")
    if proj:
        prefab = os.path.join(ROOT, "Assets", "Resources", "Prefabs",
                              "Projectiles", proj.strip('"') + ".prefab")
        if not os.path.exists(prefab):
            problems.append("projectilePrefabName %s has no prefab yet (%s); "
                            "ForgePrefabs must create it or reuse an existing one"
                            % (proj, os.path.relpath(prefab, ROOT)))
    return problems


# --- apply -------------------------------------------------------------------

def insert_into_asset_forge(name, spec, text):
    lo, hi = forge_weapons_body(text)
    body = text[lo:hi]
    if re.search(r"Save\(\w+, TarsiegePaths\.WeaponDir, \"%s\"\);" % name, body):
        raise ValueError("%s already present in ForgeWeapons" % name)
    block = gen_block(spec)
    if MARK_OPEN in body:
        anchor = text.index(MARK_CLOSE)
        insertion = block + "\n\n"
        return text[:anchor] + insertion + text[anchor:]
    region = ("\n" + MARK_OPEN + "\n" + MARK_OPEN2 + "\n\n"
              + block + "\n\n" + MARK_CLOSE + "\n        ")
    return text[:hi] + region + text[hi:]


def insert_into_weapon_ids(name, protocol_id, text):
    if re.search(r'"%s"' % re.escape(name), text):
        raise ValueError("%s already present in WeaponTypeIds" % name)
    ordered_last = re.search(
        r"(new StableContentId\((\d+)\))(\s*//[^\n]*\n\s*\};)", text)
    if not ordered_last:
        raise ValueError("could not anchor end of Ordered[]")
    replacement = ("%s,%s" % (ordered_last.group(1),
                              ordered_last.group(3).replace(
                                  "};",
                                  "    new StableContentId(%d)  // %s\n        };"
                                  % (protocol_id, name), 1)))
    text = text[:ordered_last.start()] + replacement + text[ordered_last.end():]
    legacy = re.search(
        r'(static readonly string\[\] LegacyWeaponIds =\s*\{)(.*?)(\n\s*\};)',
        text, re.S)
    if not legacy:
        raise ValueError("could not anchor LegacyWeaponIds")
    inner = legacy.group(2).rstrip()
    new_inner = inner + (",\n            \"%s\"" % name)
    text = text[:legacy.start(2)] + new_inner + text[legacy.end(2):]
    return text


def insert_into_smoke(name, text):
    m = re.search(r"(string\[\] weapons =\s*\{)(.*?)(\n\s*\};)", text, re.S)
    if not m:
        raise ValueError("could not anchor SmokeRunner weapons[]")
    if re.search(r'"%s"' % re.escape(name), m.group(2)):
        raise ValueError("%s already in smoke list" % name)
    inner = m.group(2).rstrip()
    new_inner = inner + (', "%s"' % name)
    return text[:m.start(2)] + new_inner + text[m.end(2):]


def sync_spec(name, dry_run):
    """Replace an EXISTING weapon's live AssetForge block with gen(resolved
    spec) — the edit-existing-weapon loop. Refuses when the weapon has no live
    block (use apply for new weapons)."""
    spec = resolve_spec(json.loads(read(spec_path(name))))
    problems = [p for p in lint(spec) if "no generated wav" not in p
                and "no prefab yet" not in p]
    if problems:
        return {"verdict": "refused", "lint": problems}
    live, _v, _t, _c, _f = extract_block(name)
    generated = gen_block(spec)
    if normalize(live) == normalize(generated):
        return {"verdict": "in-sync", "weapon": name}
    text = read(ASSET_FORGE)
    if dry_run:
        diff_text = "\n".join(difflib.unified_diff(
            normalize(live).splitlines(), normalize(generated).splitlines(),
            "live", "spec", lineterm=""))
        return {"verdict": "dry-run", "weapon": name, "diff": diff_text}
    write(ASSET_FORGE, text.replace(live, generated, 1))
    return {"verdict": "synced", "weapon": name,
            "next": "Tools/forge.sh ForgeGameAssets  (refresh the .asset)"}


def apply_spec(name, dry_run):
    spec = resolve_spec(json.loads(read(spec_path(name))))
    problems = lint(spec)
    hard = [p for p in problems if "no generated wav" not in p
            and "no prefab yet" not in p]
    if hard:
        return {"verdict": "refused", "lint": problems}

    # Compute-then-commit: derive ids and ALL new file texts from the current
    # tree first (any failure aborts with nothing touched), then append the
    # manifest row via id_alloc, then write the three C# files.
    alloc = subprocess.run(
        [sys.executable, os.path.join(HERE, "id_alloc.py"), "next", "weapon"],
        capture_output=True, text=True)
    ids = json.loads(alloc.stdout)
    if ids.get("verdict") not in ("ok",):
        return {"verdict": "refused", "id_alloc": ids}
    manifest_id, protocol_id = ids["manifest_id"], ids["protocol_id"]

    new_forge = insert_into_asset_forge(name, spec, read(ASSET_FORGE))
    new_ids = insert_into_weapon_ids(name, protocol_id, read(WEAPON_IDS))
    new_smoke = insert_into_smoke(name, read(SMOKE))

    result = {
        "verdict": "dry-run" if dry_run else "applied",
        "weapon": name,
        "manifest_id": manifest_id,
        "protocol_id": protocol_id,
        "lint_warnings": problems,
        "touched": [os.path.relpath(p, ROOT) for p in
                    (ASSET_FORGE, WEAPON_IDS, SMOKE)] + [
                    "Tools/boundary/a2/content-manifest.tsv"],
        "next": "Tools/forge.sh weapon-tail   (then smoke + gates)",
    }
    if dry_run:
        return result

    source = "Assets/Resources/Data/Weapons/%s.asset" % name
    alloc2 = subprocess.run([sys.executable, os.path.join(HERE, "id_alloc.py"),
                             "alloc", "weapon", name, "--source", source],
                            capture_output=True, text=True)
    try:
        alloc2_out = json.loads(alloc2.stdout)
    except ValueError:
        alloc2_out = {"verdict": "tool-error", "raw": alloc2.stdout}
    if alloc2_out.get("verdict") not in ("ok",):
        return {"verdict": "refused", "id_alloc": alloc2_out,
                "note": "manifest append failed; no files were modified"}
    write(ASSET_FORGE, new_forge)
    write(WEAPON_IDS, new_ids)
    write(SMOKE, new_smoke)
    os.makedirs(RECORD_DIR, exist_ok=True)
    write(os.path.join(RECORD_DIR, "weapongen-%s.json" % name), json.dumps({
        "weapon": name, "manifest_id": manifest_id, "protocol_id": protocol_id,
        "source": source}, indent=1))
    return result


def remove_array_entry(text, entry_regex):
    """Drop whole lines matching entry_regex; if the removed line was the last
    array entry, strip the trailing comma the previous entry gained on insert
    (inline comments between comma and newline are why regex-across-lines
    failed here before — stay line-based)."""
    lines = text.split("\n")
    out = []
    removed_indices = []
    for i, line in enumerate(lines):
        if re.search(entry_regex, line):
            removed_indices.append(len(out))
            continue
        out.append(line)
    for idx in removed_indices:
        # Walk back to the previous non-blank line; if the removed entry was
        # followed by the array's closing brace, that previous line is now the
        # last entry and must lose its trailing comma.
        nxt = idx
        if nxt < len(out) and out[nxt].strip().startswith("}"):
            prev = idx - 1
            while prev >= 0 and not out[prev].strip():
                prev -= 1
            if prev >= 0:
                out[prev] = re.sub(r",(\s*(//.*)?)$", r"\1", out[prev], count=1)
    return "\n".join(out)


def revert(name):
    record_path = os.path.join(RECORD_DIR, "weapongen-%s.json" % name)
    if not os.path.exists(record_path):
        return {"verdict": "refused", "message": "no apply record for %s" % name}
    record = json.loads(read(record_path))

    text = read(ASSET_FORGE)
    block, var, _t, comment, _f = extract_block(name)
    text = text.replace("\n" + block + "\n\n", "\n", 1)
    text = text.replace(block + "\n\n", "", 1)
    # Drop the weapongen region entirely when it holds no weapons any more.
    empty_region = ("\n" + MARK_OPEN + "\n" + MARK_OPEN2 + "\n\n"
                    + MARK_CLOSE + "\n        ")
    if MARK_OPEN in text:
        region_start = text.index(MARK_OPEN)
        region_end = text.index(MARK_CLOSE) + len(MARK_CLOSE)
        if "Save(" not in text[region_start:region_end]:
            text = text.replace(empty_region, "", 1)
    write(ASSET_FORGE, text)

    ids_text = read(WEAPON_IDS)
    ids_text = remove_array_entry(
        ids_text, r"new StableContentId\(%d\)\s*//\s*%s\b"
                  % (record["protocol_id"], re.escape(name)))
    ids_text = remove_array_entry(ids_text, r'^\s*"%s",?\s*$' % re.escape(name))
    write(WEAPON_IDS, ids_text)

    smoke_text = read(SMOKE).replace(', "%s"' % name, "", 1)
    write(SMOKE, smoke_text)

    manifest = os.path.join(ROOT, "Tools", "boundary", "a2", "content-manifest.tsv")
    lines = [l for l in read(manifest).splitlines(keepends=True)
             if not l.startswith("%d\t" % record["manifest_id"])]
    write(manifest, "".join(lines))

    asset = os.path.join(ROOT, record["source"])
    removed_assets = []
    for candidate in (asset, asset + ".meta"):
        if os.path.exists(candidate):
            os.remove(candidate)
            removed_assets.append(os.path.relpath(candidate, ROOT))
    os.remove(record_path)
    return {"verdict": "reverted", "weapon": name,
            "removed_assets": removed_assets}


# --- self-test ----------------------------------------------------------------

def self_test():
    failures = []
    spec = {
        "schema": "tarsiege-weapon-spec/1", "weapon_id": "FixtureGun",
        "var_name": "fix", "def_type": "ProjectileWeaponDef",
        "comment": "// ---- FixtureGun: self-test weapon.",
        "fields": [["displayName", '"Fixture Gun"'], ["weaponId", '"FixtureGun"'],
                   ["fireInterval", "0.5f"], ["damage", "10f"]],
    }
    block = gen_block(spec)
    if 'Save(fix, TarsiegePaths.WeaponDir, "FixtureGun");' not in block:
        failures.append("gen_block missing Save line")
    if lint(spec):
        failures.append("clean spec flagged: %r" % lint(spec))
    bad = dict(spec, fields=[["displayName", '"x"']])
    if not lint(bad):
        failures.append("missing-fields spec not flagged")
    fake_ids = ('        static readonly StableContentId[] Ordered =\n        {\n'
                '            new StableContentId(4001), // A\n'
                '            new StableContentId(4002)  // B\n        };\n'
                '        static readonly string[] LegacyWeaponIds =\n        {\n'
                '            "A", "B"\n        };\n')
    out = insert_into_weapon_ids("FixtureGun", 4003, fake_ids)
    if "new StableContentId(4003)  // FixtureGun" not in out or '"FixtureGun"' not in out:
        failures.append("weapon-ids insertion failed:\n%s" % out)
    smoke = 'string[] weapons =\n            {\n                "A", "B"\n            };'
    out2 = insert_into_smoke("FixtureGun", smoke)
    if '"B", "FixtureGun"' not in out2:
        failures.append("smoke insertion failed: %r" % out2)
    print(json.dumps({"verdict": "pass" if not failures else "fail",
                      "failures": failures}))
    return 0 if not failures else 2


def main(argv):
    args = argv[1:]
    if args == ["--self-test"]:
        return self_test()
    if not args:
        print(json.dumps({"verdict": "tool-error", "message": "see usage in header"}))
        return 2
    cmd = args[0]
    try:
        if cmd == "extract" and len(args) >= 2:
            spec = extract(args[1])
            os.makedirs(SPEC_DIR, exist_ok=True)
            write(spec_path(args[1]), json.dumps(spec, indent=1))
            print(json.dumps({"verdict": "extracted", "path":
                              os.path.relpath(spec_path(args[1]), ROOT),
                              "fields": len(spec["fields"])}))
            return 0
        if cmd == "gen" and len(args) >= 2:
            print(gen_block(load_resolved(args[1])))
            return 0
        if cmd == "sync" and len(args) >= 2:
            out = sync_spec(args[1], "--dry-run" in args)
            print(json.dumps(out))
            return 0 if out["verdict"] in ("synced", "in-sync", "dry-run") else 1
        if cmd == "diff" and len(args) >= 2:
            live, _v, _t, _c, _f = extract_block(args[1])
            generated = gen_block(load_resolved(args[1]))
            a, b = normalize(live), normalize(generated)
            if a == b:
                print(json.dumps({"verdict": "zero-diff", "weapon": args[1],
                                  "lines": len(a.splitlines())}))
                return 0
            diff_text = "\n".join(difflib.unified_diff(
                a.splitlines(), b.splitlines(), "live", "generated", lineterm=""))
            print(json.dumps({"verdict": "drift", "weapon": args[1],
                              "diff": diff_text}))
            return 1
        if cmd == "new" and len(args) >= 2:
            name = args[1]
            like = None
            extends = None
            sets = []
            i = 2
            while i < len(args):
                if args[i] == "--like" and i + 1 < len(args):
                    like = args[i + 1]; i += 2
                elif args[i] == "--extends" and i + 1 < len(args):
                    extends = args[i + 1]; i += 2
                elif args[i] == "--set" and i + 1 < len(args):
                    sets.append(args[i + 1]); i += 2
                else:
                    raise ValueError("unknown argument %r" % args[i])
            if extends:
                # Sparse child: only identity + overrides live in the file.
                child = {"schema": "tarsiege-weapon-spec/1", "weapon_id": name,
                         "extends": extends,
                         "var_name": name[:1].lower() + name[1:],
                         "comment": "// ---- %s: extends %s." % (name, extends),
                         "fields": [["displayName", '"%s"' % name],
                                    ["weaponId", '"%s"' % name]]}
                for setter in sets:
                    key, _, value = setter.partition("=")
                    child["fields"].append([key, value])
                resolved = resolve_spec(child)   # validates the chain now
                os.makedirs(SPEC_DIR, exist_ok=True)
                write(spec_path(name), json.dumps(child, indent=1))
                print(json.dumps({"verdict": "created", "sparse": True,
                                  "path": os.path.relpath(spec_path(name), ROOT),
                                  "resolved_fields": len(resolved["fields"]),
                                  "lint": lint(resolved)}))
                return 0
            if not like:
                raise ValueError("new requires --like <Existing> or --extends <Base>")
            template_path = spec_path(like)
            spec = (json.loads(read(template_path)) if os.path.exists(template_path)
                    else extract(like))
            spec["weapon_id"] = name
            spec["var_name"] = name[:1].lower() + name[1:]
            spec["comment"] = "// ---- %s: generated from %s spec." % (name, like)
            fields = [[f, (('"%s"' % name) if f in ("displayName", "weaponId")
                           else v)] for f, v in spec["fields"]]
            spec["fields"] = fields
            for setter in sets:
                key, _, value = setter.partition("=")
                for f in spec["fields"]:
                    if f[0] == key:
                        f[1] = value
                        break
                else:
                    spec["fields"].append([key, value])
            os.makedirs(SPEC_DIR, exist_ok=True)
            write(spec_path(name), json.dumps(spec, indent=1))
            print(json.dumps({"verdict": "created",
                              "path": os.path.relpath(spec_path(name), ROOT),
                              "lint": lint(spec)}))
            return 0
        if cmd == "apply" and len(args) >= 2:
            out = apply_spec(args[1], "--dry-run" in args)
            print(json.dumps(out))
            return 0 if out["verdict"] in ("applied", "dry-run") else 1
        if cmd == "revert" and len(args) >= 2:
            out = revert(args[1])
            print(json.dumps(out))
            return 0 if out["verdict"] == "reverted" else 1
        raise ValueError("unknown command %r" % cmd)
    except Exception as exc:
        print(json.dumps({"verdict": "tool-error", "message": str(exc)}))
        return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
