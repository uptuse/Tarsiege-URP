#!/usr/bin/env python3
"""Gate: every painted terrain layer must resolve a real depth map.

Why this exists
---------------
Terrain relief in this project comes from each layer's ``_disp.png``. Two consumers read
it: ``TerrainSurfaceForge`` displaces the heightmap from it offline, and the terrain
shader's parallax pass reads it per-pixel out of the mask map's B channel.

When a slug has no ``_disp.png``, neither fails. ``GetOrBakeTerrainMask`` silently
substitutes diffuse luminance, and ``TerrainSurfaceForge`` logs a warning nobody reads
and contributes no shape for that layer. The terrain still builds, the forge still
reports OK, and the map is quietly flat. That has already happened once here: three of
four painted layers were in this state because the layer builder resolved a folder while
the depth maps lived under the other texture root.

This is a PRE-FLIGHT check. It reads the filesystem, needs no Unity, and answers the
question before a forge boot rather than after one.

Usage
-----
    python3 Tools/terrain/disp_coverage.py [--repo PATH] [--log FORGE_LOG] [--json]
    python3 Tools/terrain/disp_coverage.py --self-test

Exit codes: 0 pass, 1 fail, 2 could-not-run (2 is a failure, never a skip).
"""

from __future__ import annotations

import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile

TERRAIN_FORGE = "Assets/Scripts/Editor/Build/TerrainForge.cs"
TERRAIN_TEXTURES = "Assets/Scripts/Editor/Build/TerrainTextures.cs"

# new LayerDef("rocky_terrain_02", 26f, ...)
LAYER_RE = re.compile(r'new\s+LayerDef\s*\(\s*"([^"]+)"\s*,\s*([0-9.]+)f')
# "Assets/ThirdParty/Textures/Terrain/",  — inside the Roots initialiser
ROOTS_BLOCK_RE = re.compile(r"Roots\s*=\s*\{(.*?)\}", re.S)
ROOT_RE = re.compile(r'"([^"]+)"')
# [TerrainSurface] Displaced from 4/4 layer depth maps; ...
DISPLACED_RE = re.compile(r"Displaced from (\d+)/(\d+) layer depth maps")


class CouldNotRun(Exception):
    """Inputs were unreadable or unparseable — never report this as a pass."""


def read(path: str) -> str:
    try:
        with open(path, "r", encoding="utf-8") as handle:
            return handle.read()
    except OSError as exc:
        raise CouldNotRun(f"cannot read {path}: {exc}") from exc


def parse_layers(repo: str):
    """Painted layer slugs, in alphamap channel order."""
    source = read(os.path.join(repo, TERRAIN_FORGE))
    layers = [(m.group(1), float(m.group(2))) for m in LAYER_RE.finditer(source)]
    if not layers:
        raise CouldNotRun(
            f"no 'new LayerDef(\"slug\", tile' entries found in {TERRAIN_FORGE} — "
            "the table shape changed and this gate is parsing the wrong thing"
        )
    return layers


def parse_roots(repo: str):
    """Texture search roots, in the same order TerrainTextures resolves them."""
    source = read(os.path.join(repo, TERRAIN_TEXTURES))
    block = ROOTS_BLOCK_RE.search(source)
    if not block:
        raise CouldNotRun(f"no 'Roots = {{ ... }}' initialiser found in {TERRAIN_TEXTURES}")
    roots = ROOT_RE.findall(block.group(1))
    if not roots:
        raise CouldNotRun(f"'Roots' initialiser in {TERRAIN_TEXTURES} is empty")
    return roots


def resolve(repo: str, roots, slug: str, suffix: str):
    """Mirror of TerrainTextures.Resolve: first root holding the file wins."""
    for root in roots:
        rel = f"{root}{slug}/{slug}{suffix}"
        if os.path.isfile(os.path.join(repo, rel)):
            return rel
    return None


def check_log(repo: str, log_path: str):
    """Confirm the last run actually shaped every layer, not just that files exist."""
    text = read(log_path if os.path.isabs(log_path) else os.path.join(repo, log_path))
    match = None
    for match in DISPLACED_RE.finditer(text):
        pass  # keep the last occurrence — a log may hold several runs
    if match is None:
        raise CouldNotRun(
            f"no '[TerrainSurface] Displaced from N/M' line in {log_path} — "
            "the run did not reach the surface pass, so its result is unknown"
        )
    return int(match.group(1)), int(match.group(2))


def run(repo: str, log_path=None):
    layers = parse_layers(repo)
    roots = parse_roots(repo)

    entries, missing = [], []
    for slug, tile in layers:
        disp = resolve(repo, roots, slug, "_disp.png")
        entry = {
            "slug": slug,
            "tile_metres": tile,
            "disp": disp,
            "arm": resolve(repo, roots, slug, "_arm.png"),
            "has_depth": disp is not None,
        }
        entries.append(entry)
        if disp is None:
            missing.append(slug)

    result = {
        "verdict": "pass" if not missing else "fail",
        "layers": entries,
        "roots": roots,
        "covered": len(entries) - len(missing),
        "total": len(entries),
        "missing_depth_maps": missing,
    }

    if log_path is not None:
        shaped, of = check_log(repo, log_path)
        result["log"] = {"shaped": shaped, "of": of, "path": log_path}
        if shaped != of or of != len(entries):
            result["verdict"] = "fail"
            result.setdefault("notes", []).append(
                f"last run shaped {shaped}/{of} layers against {len(entries)} painted"
            )

    if missing:
        result.setdefault("notes", []).append(
            "run Pipeline.FetchAssets to download the missing depth maps; a layer "
            "without one is flat at any amplitude and its mask height silently falls "
            "back to diffuse luminance"
        )
    return result


# --------------------------------------------------------------------------- self-test

FORGE_STUB = '''namespace Tarsiege.EditorBuild {{
    internal static class TerrainForge {{
        static readonly LayerDef[] LayerDefs =
        {{
{layers}
        }};
    }}
}}
'''

TEXTURES_STUB = '''namespace Tarsiege.EditorBuild {
    internal static class TerrainTextures {
        internal static readonly string[] Roots =
        {
            "Assets/ThirdParty/Textures/Terrain/",
            "Assets/Textures/Terrain/",
        };
    }
}
'''


def _plant(tmp: str, slugs_with_disp):
    """Build a fake repo. slugs_with_disp maps slug -> whether it gets a _disp.png."""
    for rel in (TERRAIN_FORGE, TERRAIN_TEXTURES):
        os.makedirs(os.path.join(tmp, os.path.dirname(rel)), exist_ok=True)
    rows = "\n".join(
        f'            new LayerDef("{slug}", 26f, new Color(0f,0f,0f), '
        f"new Vector2(0f,0f), 1f, 0.1f, new Vector4(1f,1f,1f,1f)),"
        for slug in slugs_with_disp
    )
    with open(os.path.join(tmp, TERRAIN_FORGE), "w", encoding="utf-8") as handle:
        handle.write(FORGE_STUB.format(layers=rows))
    with open(os.path.join(tmp, TERRAIN_TEXTURES), "w", encoding="utf-8") as handle:
        handle.write(TEXTURES_STUB)

    for slug, has_disp in slugs_with_disp.items():
        folder = os.path.join(tmp, "Assets/ThirdParty/Textures/Terrain", slug)
        os.makedirs(folder, exist_ok=True)
        open(os.path.join(folder, f"{slug}_arm.png"), "wb").close()
        if has_disp:
            open(os.path.join(folder, f"{slug}_disp.png"), "wb").close()


def self_test() -> int:
    """Prove the gate red against a planted failure BEFORE trusting any green."""
    failures = []

    # 1. Planted failure: one layer deliberately without a depth map.
    tmp = tempfile.mkdtemp(prefix="dispcov-red-")
    try:
        _plant(tmp, {"good_rock": True, "flat_rock": False})
        got = run(tmp)
        if got["verdict"] != "fail":
            failures.append("planted missing _disp.png did NOT go red")
        if got["missing_depth_maps"] != ["flat_rock"]:
            failures.append(f"wrong slug blamed: {got['missing_depth_maps']}")
    finally:
        shutil.rmtree(tmp, ignore_errors=True)

    # 2. Green case: every layer covered.
    tmp = tempfile.mkdtemp(prefix="dispcov-green-")
    try:
        _plant(tmp, {"good_rock": True, "also_good": True})
        got = run(tmp)
        if got["verdict"] != "pass":
            failures.append(f"fully covered set did not pass: {got}")
        if got["covered"] != 2 or got["total"] != 2:
            failures.append(f"bad count: {got['covered']}/{got['total']}")
    finally:
        shutil.rmtree(tmp, ignore_errors=True)

    # 3. A log claiming fewer shaped layers than painted must go red even when the
    #    files are all present — that is the false-green this gate exists to close.
    tmp = tempfile.mkdtemp(prefix="dispcov-log-")
    try:
        _plant(tmp, {"good_rock": True, "also_good": True})
        log = os.path.join(tmp, "run.log")
        with open(log, "w", encoding="utf-8") as handle:
            handle.write("[TerrainSurface] Displaced from 1/2 layer depth maps; "
                         "largest move 3.0 m.\n")
        if run(tmp, log_path=log)["verdict"] != "fail":
            failures.append("log reporting 1/2 shaped did NOT go red")
    finally:
        shutil.rmtree(tmp, ignore_errors=True)

    # 4. Unparseable input must be could-not-run, never a pass.
    tmp = tempfile.mkdtemp(prefix="dispcov-broken-")
    try:
        os.makedirs(os.path.join(tmp, os.path.dirname(TERRAIN_FORGE)), exist_ok=True)
        with open(os.path.join(tmp, TERRAIN_FORGE), "w", encoding="utf-8") as handle:
            handle.write("// the table moved somewhere else\n")
        try:
            run(tmp)
            failures.append("unparseable LayerDefs did not raise CouldNotRun")
        except CouldNotRun:
            pass
    finally:
        shutil.rmtree(tmp, ignore_errors=True)

    for line in failures:
        print(f"SELF-TEST FAIL: {line}", file=sys.stderr)
    print(json.dumps({
        "verdict": "pass" if not failures else "fail",
        "self_test": True,
        "cases": 4,
        "failures": failures,
    }, indent=2))
    return 0 if not failures else 1


def repo_root(explicit):
    if explicit:
        return explicit
    try:
        out = subprocess.run(["git", "rev-parse", "--show-toplevel"],
                             capture_output=True, text=True, check=True,
                             cwd=os.path.dirname(os.path.abspath(__file__)))
        return out.stdout.strip()
    except (OSError, subprocess.CalledProcessError):
        return os.getcwd()


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__,
                                     formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--repo", default=None, help="repository root (default: git toplevel)")
    parser.add_argument("--log", default=None,
                        help="also assert a forge log reached 'Displaced from N/N'")
    parser.add_argument("--json", action="store_true", help="machine-readable output only")
    parser.add_argument("--self-test", action="store_true",
                        help="prove the gate red against a planted failure")
    args = parser.parse_args()

    if args.self_test:
        return self_test()

    try:
        result = run(repo_root(args.repo), log_path=args.log)
    except CouldNotRun as exc:
        print(json.dumps({"verdict": "could-not-run", "error": str(exc)}, indent=2))
        return 2

    print(json.dumps(result, indent=2))
    if not args.json and result["verdict"] == "fail":
        for slug in result["missing_depth_maps"]:
            print(f"MISSING DEPTH MAP: {slug}", file=sys.stderr)
    return 0 if result["verdict"] == "pass" else 1


if __name__ == "__main__":
    sys.exit(main())
