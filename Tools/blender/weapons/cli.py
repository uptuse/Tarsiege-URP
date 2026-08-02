"""Headless entry point for the weapon generator.

    blender -b -P Tools/blender/weapons/cli.py -- --spec spinfusor --take a --seed 1

Determinism is a hard requirement: the same (spec, take, seed) triple must produce
the same FBX every run, because the bake cache and the review scorecards are keyed
on it. All randomness flows from `BuildContext.rng`, which is seeded from that
triple and nothing else -- no wall-clock, no hash randomisation, no set iteration
order feeding a position.
"""

from __future__ import annotations

import argparse
import importlib
import os
import sys
import tomllib
import traceback

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)

REPO = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
DEFAULT_OUT = os.path.join(REPO, "Tools", "weapons", "build")


def _argv() -> list[str]:
    return sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []


def load_spec(spec_id: str) -> dict:
    path = os.path.join(HERE, "specs", f"{spec_id}.toml")
    if not os.path.exists(path):
        raise SystemExit(f"no spec at {path}")
    with open(path, "rb") as fh:
        return tomllib.load(fh)


def variant_name(spec: dict, take_id: str, take: dict) -> str:
    """PascalCase mesh-name prefix, unique within the FBX."""
    arch = spec["archetype"]["id"]
    label = take.get("label", take_id)
    return f"{arch[:1].upper()}{arch[1:]}{label}"


def build_one(spec_id: str, take_id: str, seed: int, out_dir: str) -> dict:
    from hardsurface import core
    import export as export_mod

    spec = load_spec(spec_id)
    takes = spec.get("take", {})
    if take_id not in takes:
        raise SystemExit(f"spec {spec_id} has no take {take_id!r} "
                         f"(has: {', '.join(sorted(takes))})")
    take = takes[take_id]

    family_id = spec["archetype"]["family"]
    family = importlib.import_module(f"families.{family_id}")

    core.reset_scene()
    model_id = f"{spec_id}_{take_id}"
    ctx = core.BuildContext(model_id, seed)

    geometry = dict(spec.get("geometry", {}))
    geometry.setdefault("asymmetric_min",
                        spec.get("detail", {}).get("asymmetric_min", 3))

    family.build(ctx, geometry, take)

    variant = variant_name(spec, take_id, take)
    lod_report = export_mod.build_lods(ctx, variant, take)
    audit = export_mod.audit_all(variant)

    model_dir = os.path.join(out_dir, model_id)
    fbx_path = os.path.join(model_dir, f"{variant}.fbx")
    export_mod.write_fbx(fbx_path)

    doc = export_mod.write_manifest(
        os.path.join(model_dir, "manifest.json"),
        ctx, spec, take_id, take, variant,
        {"lod": lod_report, "audit": audit},
    )
    doc["fbx"] = fbx_path

    blend_path = os.path.join(model_dir, f"{variant}.blend")
    try:
        import bpy
        bpy.ops.wm.save_as_mainfile(filepath=blend_path)
        doc["blend"] = blend_path
    except Exception:
        pass

    return doc


def main() -> None:
    ap = argparse.ArgumentParser(prog="weapon-gen")
    ap.add_argument("--spec", required=True, help="spec id, e.g. spinfusor")
    ap.add_argument("--take", default="a", help="take id (a|b), or 'all'")
    ap.add_argument("--seed", type=int, default=1)
    ap.add_argument("--out", default=DEFAULT_OUT)
    args = ap.parse_args(_argv())

    takes = ["a", "b"] if args.take == "all" else [args.take]
    failures = 0
    for take_id in takes:
        try:
            doc = build_one(args.spec, take_id, args.seed, args.out)
            print(f"[ok] {doc['model_id']}  "
                  f"LOD0={doc['lods']['LOD0']} LOD1={doc['lods']['LOD1']} "
                  f"LOD2={doc['lods']['LOD2']}  "
                  f"tiers={doc['tiers']['primary']}/{doc['tiers']['secondary']}/"
                  f"{doc['tiers']['tertiary']}  asym={doc['asymmetric_features']}  "
                  f"-> {doc['fbx']}")
        except Exception as exc:  # noqa: BLE001 -- headless, want the traceback
            failures += 1
            print(f"[FAIL] {args.spec}_{take_id}: {exc}", file=sys.stderr)
            traceback.print_exc()
    if failures:
        sys.exit(1)


if __name__ == "__main__":
    main()
