#!/usr/bin/env python3
"""Publish the client zips on the same nginx box that fronts the registry.

`Tools/release/package-clients.sh` writes `Artifacts/dist/<sha>/Tarsiege-Mac.zip`
and `Tarsiege-Windows.zip`. This puts them under `/downloads/<sha>/` on the live
server and prints the two URLs you paste into a message for your players
(`docs/HOWTO_PLAY_WITH_FRIENDS.md` step 1). Cheapest option in
`Tools/infra/serve-downloads.md`: the box you already pay for, no new bill.

    push    upload both zips and verify they are reachable
    urls    print the URLs (and the message) without uploading
    list    what is already published on the box

THE COMMIT STAYS IN THE PATH. Overwriting one URL turns somebody's cached copy
into the wrong build, and they get turned away at the door by the approval gate
with no idea why. That is also why both zips move together, always: shipping a
fresh Mac zip beside last week's Windows zip is the single most likely go-live
mistake, so a one-platform push is not offered.

Config is Tools/infra/live.env, shared with deploy-live.sh. PUBLIC_ADDRESS and a
running nginx (ENABLE_REGISTRY=1) are what make a URL possible at all.

Exit 0 pass · 1 a live command failed or a published URL did not answer ·
2 could-not-run (no config, no zips, only one platform present, no address).

Stdlib only. Bash 3.2-compatible wrapper: host-downloads.sh.
"""

from __future__ import annotations

import argparse
import json
import shlex
import subprocess
import sys
import tempfile
from pathlib import Path
from typing import Any

HERE = Path(__file__).resolve().parent
if str(HERE) not in sys.path:
    sys.path.insert(0, str(HERE))

from deploy_live import (  # noqa: E402
    REPO_ROOT, ConfigError, Step, UsageError, DEFAULT_ENV_FILE,
    execute_steps, gcloud_scp_argv, gcloud_ssh_argv, load_config,
)

ZIP_NAMES = ("Tarsiege-Mac.zip", "Tarsiege-Windows.zip")
DEFAULT_DIST = REPO_ROOT / "Artifacts" / "dist"


def head_sha() -> str:
    try:
        out = subprocess.run(["git", "rev-parse", "--short=12", "HEAD"],
                             cwd=str(REPO_ROOT), capture_output=True, text=True,
                             check=False)
        return out.stdout.strip() if out.returncode == 0 else ""
    except OSError:
        return ""


def find_dist(dist_root: Path, sha: str | None) -> tuple[Path, str, list[str]]:
    """(directory, sha, warnings). Refuses anything it could not hand to a player."""
    warnings: list[str] = []
    if not dist_root.is_dir():
        raise UsageError(
            f"{dist_root} does not exist -- run Tools/release/package-clients.sh first. "
            f"It refuses to package a tree with uncommitted source in it, which is the "
            f"same honesty the approval gate enforces, moved earlier.")

    if sha:
        candidate = dist_root / sha
        if not candidate.is_dir():
            raise UsageError(f"no packaged build at {candidate}")
    else:
        candidates = sorted((p for p in dist_root.iterdir() if p.is_dir()),
                            key=lambda p: p.stat().st_mtime, reverse=True)
        if not candidates:
            raise UsageError(f"{dist_root} has no packaged builds in it")
        candidate = candidates[0]
        if len(candidates) > 1:
            warnings.append(
                f"{len(candidates)} packaged builds exist; picked the newest "
                f"({candidate.name}). Pass --sha to be explicit.")

    missing = [name for name in ZIP_NAMES if not (candidate / name).is_file()]
    if missing:
        raise UsageError(
            f"{candidate} is missing {', '.join(missing)}. Both platforms move together, "
            f"always -- a fresh Mac zip beside last week's Windows zip is the single most "
            f"likely go-live mistake, and every Windows player would be refused at the "
            f"door with content_hash_mismatch.")

    current = head_sha()
    if current and not (candidate.name.startswith(current) or current.startswith(candidate.name)):
        warnings.append(
            f"the build you are publishing is {candidate.name}, but HEAD is {current}. "
            f"That is fine if you are re-publishing an older build on purpose, and a "
            f"disaster if you meant to publish the one you just built -- the server has "
            f"to be running the SAME commit or everyone is refused.")
    return candidate, candidate.name, warnings


def require_public_face(cfg: dict[str, str]) -> str:
    address = cfg.get("PUBLIC_ADDRESS", "").strip()
    if not address:
        raise ConfigError(
            "PUBLIC_ADDRESS is empty in live.env, so there is no URL to give anyone. "
            "Run `deploy-live.sh create`, then paste the printed IP in.")
    if cfg.get("ENABLE_REGISTRY", "1") != "1":
        raise ConfigError(
            "ENABLE_REGISTRY=0, so there is no nginx on the box and nothing to serve "
            "the zips. Either enable it, or use the GCP bucket option in "
            "Tools/infra/serve-downloads.md.")
    return address


def download_urls(cfg: dict[str, str], sha: str) -> dict[str, str]:
    address = require_public_face(cfg)
    base = f"http://{address}:{cfg['REGISTRY_PUBLIC_PORT']}/downloads/{sha}"
    return {name: f"{base}/{name}" for name in ZIP_NAMES}


def player_message(cfg: dict[str, str], sha: str) -> str:
    urls = download_urls(cfg, sha)
    address = cfg["PUBLIC_ADDRESS"]
    lines = [
        "Tarsiege is up. Grab the one for your computer:",
        f"  Mac:     {urls['Tarsiege-Mac.zip']}",
        f"  Windows: {urls['Tarsiege-Windows.zip']}",
        "",
    ]
    if cfg.get("REGISTRY_URL", "").strip():
        lines.append(
            f"In the game: MULTIPLAYER, put {cfg['REGISTRY_URL']} in the Registry box, "
            f"press REFRESH, click my server. You only do that once.")
        lines.append(
            f"Or type the address directly: {address}:{cfg['GAME_PORT']}")
    else:
        lines.append(
            f"In the game: MULTIPLAYER, Address {address}, Port {cfg['GAME_PORT']}, JOIN.")
    lines += [
        "",
        "Everyone needs THIS download, not a recent one -- the server turns away any "
        "copy that doesn't match, on purpose. Mac users: right-click the app and choose "
        "Open the first time. Full instructions: docs/HOWTO_PLAY_WITH_FRIENDS.md",
    ]
    return "\n".join(lines)


def build_push_steps(cfg: dict[str, str], *, dist_dir: Path, sha: str) -> list[Step]:
    remote_dir = f"{cfg['DOWNLOADS_DIR']}/{sha}"
    steps = [Step(
        f"create {remote_dir} on the box BEFORE the copy, owned by the SSH user so scp "
        f"needs no sudo (scp into a missing parent fails with a message about the file, "
        f"which sends you looking in the wrong place)",
        gcloud_ssh_argv(cfg, (
            "set -eu; "
            f"sudo mkdir -p {remote_dir}; "
            f'sudo chown "$USER" {remote_dir}'
        )),
    )]
    for name in ZIP_NAMES:
        steps.append(Step(
            f"upload {name} ({(dist_dir / name).stat().st_size // (1024 * 1024)} MB)"
            if (dist_dir / name).is_file() else f"upload {name}",
            gcloud_scp_argv(cfg, str(dist_dir / name),
                            f"{cfg['VM_NAME']}:{remote_dir}/{name}"),
        ))
    steps.append(Step(
        "make them world-readable -- nginx runs as www-data, not as you",
        gcloud_ssh_argv(cfg, f"sudo chmod -R a+rX {cfg['DOWNLOADS_DIR']}"),
    ))
    urls = download_urls(cfg, sha)
    for name, url in urls.items():
        steps.append(Step(
            f"verify {name} is actually reachable from out here (this is the step that "
            f"catches a closed TCP {cfg['REGISTRY_PUBLIC_PORT']} or a missing "
            f"`location /downloads/` block)",
            ["curl", "-sS", "-f", "-I", "-m", "30", url],
        ))
    return steps


def build_list_steps(cfg: dict[str, str]) -> list[Step]:
    return [Step(
        "what is already published on the box",
        gcloud_ssh_argv(cfg, f"ls -lR {cfg['DOWNLOADS_DIR']} 2>/dev/null || "
                             f"echo 'nothing published yet'"),
        allow_failure=True,
    )]


# --------------------------------------------------------------------------

def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--self-test", action="store_true")
    sub = parser.add_subparsers(dest="subcommand")
    for name, help_text in (("push", "upload both zips and verify them"),
                            ("urls", "print the URLs and a message for players"),
                            ("list", "what is already published")):
        p = sub.add_parser(name, help=help_text)
        p.add_argument("--env-file", type=Path, default=DEFAULT_ENV_FILE)
        p.add_argument("--dry-run", action="store_true")
        if name != "list":
            p.add_argument("--sha", default=None,
                           help="default: the newest directory under Artifacts/dist")
            p.add_argument("--dist-dir", type=Path, default=DEFAULT_DIST)
    return parser


def dispatch(args: argparse.Namespace) -> tuple[dict[str, Any], int]:
    cfg = load_config(args.env_file)

    if args.subcommand == "list":
        return execute_steps(build_list_steps(cfg), dry_run=args.dry_run)

    dist_dir, sha, warnings = find_dist(args.dist_dir, args.sha)
    urls = download_urls(cfg, sha)

    if args.subcommand == "urls":
        message = player_message(cfg, sha)
        print(message, file=sys.stderr)
        return {"verdict": "pass", "sha": sha, "urls": urls,
                "warnings": warnings, "message": message}, 0

    payload, code = execute_steps(
        build_push_steps(cfg, dist_dir=dist_dir, sha=sha), dry_run=args.dry_run,
        extra={"sha": sha, "urls": urls, "warnings": warnings,
               "message": player_message(cfg, sha)})
    for warning in warnings:
        print("WARNING: " + warning, file=sys.stderr)
    if code == 0 and not args.dry_run:
        print(player_message(cfg, sha), file=sys.stderr)
    return payload, code


# --------------------------------------------------------------------------

SELF_TEST_ENV = """
PROJECT_ID=tarsiege-000000
ZONE=europe-west2-a
REGION=europe-west2
SERVER_NAME=Test Server
SERVER_ID=tarsiege-live-01
SERVER_REGION=eu-west
REGISTRY_URL=http://203.0.113.10:8080
PUBLIC_ADDRESS=203.0.113.10
"""


def self_test() -> int:
    checks: list[dict[str, Any]] = []
    passed = True

    def record(name: str, ok: bool, detail: str = "") -> None:
        nonlocal passed
        passed = passed and ok
        checks.append({"fixture": name, "ok": bool(ok), "detail": detail})

    with tempfile.TemporaryDirectory() as tmp_str:
        tmp = Path(tmp_str)
        env_path = tmp / "live.env"
        env_path.write_text(SELF_TEST_ENV, encoding="utf-8")
        cfg = load_config(env_path)

        # ------------------------------------------------------------ RED FIRST
        try:
            find_dist(tmp / "no-such-dist", None)
            record("missing Artifacts/dist refuses", False, "accepted")
        except UsageError as exc:
            record("missing Artifacts/dist refuses", "package-clients" in str(exc), str(exc)[:100])

        dist = tmp / "dist"
        (dist / "aaaaaaaaaaaa").mkdir(parents=True)
        try:
            find_dist(dist, None)
            record("an empty build directory refuses", False, "accepted")
        except UsageError as exc:
            record("an empty build directory refuses", "missing" in str(exc), str(exc)[:100])

        # PLANTED: the classic go-live mistake -- one platform only.
        (dist / "aaaaaaaaaaaa" / "Tarsiege-Mac.zip").write_bytes(b"zip")
        try:
            find_dist(dist, None)
            record("Mac zip without the Windows zip REFUSED", False, "accepted")
        except UsageError as exc:
            record("Mac zip without the Windows zip REFUSED",
                   "Tarsiege-Windows.zip" in str(exc), str(exc)[:140])

        (dist / "aaaaaaaaaaaa" / "Tarsiege-Windows.zip").write_bytes(b"zip")

        try:
            find_dist(dist, "bbbbbbbbbbbb")
            record("an unknown --sha refuses", False, "accepted")
        except UsageError:
            record("an unknown --sha refuses", True)

        # PLANTED: no address means no URL, and a URL is the whole deliverable.
        noaddr = tmp / "noaddr.env"
        noaddr.write_text(SELF_TEST_ENV.replace("PUBLIC_ADDRESS=203.0.113.10", ""),
                          encoding="utf-8")
        try:
            require_public_face(load_config(noaddr))
            record("no PUBLIC_ADDRESS refuses to invent a URL", False, "accepted")
        except ConfigError as exc:
            # Either refusal is correct: load_config catches it first when the server
            # also advertises itself (a listing with no address is useless), and
            # require_public_face catches the unlisted case.
            record("no PUBLIC_ADDRESS refuses to invent a URL",
                   "PUBLIC_ADDRESS" in str(exc), str(exc)[:120])

        unlisted_noaddr = tmp / "unlisted-noaddr.env"
        unlisted_noaddr.write_text(
            SELF_TEST_ENV.replace("PUBLIC_ADDRESS=203.0.113.10", "")
                         .replace("REGISTRY_URL=http://203.0.113.10:8080", ""),
            encoding="utf-8")
        try:
            require_public_face(load_config(unlisted_noaddr))
            record("an unlisted server with no address still refuses", False, "accepted")
        except ConfigError as exc:
            record("an unlisted server with no address still refuses",
                   "no URL" in str(exc), str(exc)[:120])

        # PLANTED: no nginx on the box means nothing can serve the files.
        nonginx = tmp / "nonginx.env"
        nonginx.write_text(SELF_TEST_ENV + "\nENABLE_REGISTRY=0\n", encoding="utf-8")
        try:
            require_public_face(load_config(nonginx))
            record("ENABLE_REGISTRY=0 refuses (no nginx to serve them)", False, "accepted")
        except ConfigError as exc:
            record("ENABLE_REGISTRY=0 refuses (no nginx to serve them)",
                   "nginx" in str(exc), str(exc)[:120])

        # PLANTED: publishing a build that is not what HEAD says -> a warning.
        _, _, warnings = find_dist(dist, "aaaaaaaaaaaa")
        record("a sha that is not HEAD warns loudly",
               any("HEAD" in w for w in warnings), json.dumps(warnings))

        # ----------------------------------------------------------- GREEN LAST
        dist_dir, sha, _ = find_dist(dist, "aaaaaaaaaaaa")
        urls = download_urls(cfg, sha)
        record("the commit is in every URL", all(sha in url for url in urls.values()),
               json.dumps(urls))
        record("URLs point at the public nginx port, not the registry's loopback port",
               all(":8080/downloads/" in url for url in urls.values())
               and not any("8477" in url for url in urls.values()), json.dumps(urls))

        steps = build_push_steps(cfg, dist_dir=dist_dir, sha=sha)
        blob = "\n".join(shlex.join(s.argv) for s in steps)
        record("the remote directory is created BEFORE the copy",
               blob.index("mkdir -p") < blob.index("compute scp"), "")
        record("both platforms are uploaded",
               all(name in blob for name in ZIP_NAMES), "")
        record("the upload path carries the commit",
               f"/var/www/downloads/{sha}/" in blob, "")
        record("uploads are made world-readable for nginx",
               "chmod -R a+rX" in blob, "")
        record("the push ends by fetching the published URLs back",
               blob.count("curl -sS -f -I") == 2, "")
        record("no remote path uses a quoted tilde",
               "'~/" not in blob and "~/" not in blob, "")

        message = player_message(cfg, sha)
        record("the player message carries both links and the registry line",
               all(url in message for url in urls.values())
               and "REFRESH" in message, message[:200])
        record("the player message says everyone needs THIS download",
               "not a recent one" in message, "")

        payload, code = execute_steps(steps, dry_run=True)
        record("dry-run executes nothing", payload["verdict"] == "dry-run" and code == 0, "")

    print(json.dumps({"verdict": "pass" if passed else "fail", "checks": checks,
                      "failed": [c["fixture"] for c in checks if not c["ok"]]}, indent=1))
    return 0 if passed else 1


def main(argv: list[str] | None = None) -> int:
    parser = build_parser()
    args = parser.parse_args(argv)
    if args.self_test:
        return self_test()
    if not args.subcommand:
        parser.print_usage(sys.stderr)
        return 2
    try:
        payload, code = dispatch(args)
    except (ConfigError, UsageError) as exc:
        print(json.dumps({"verdict": "could-not-run", "reason": str(exc)}, indent=1),
              file=sys.stderr)
        return 2
    print(json.dumps(payload, indent=1))
    return code


if __name__ == "__main__":
    raise SystemExit(main())
