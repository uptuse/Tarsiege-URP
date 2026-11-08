#!/usr/bin/env python3
"""Publish the client zips where players can pull them WITHOUT fighting the match.

`Tools/release/package-clients.sh` writes `Artifacts/dist/<sha>/Let-Gravity-Wait-Mac.zip`
and `Let-Gravity-Wait-Windows.zip` -- about 1 GB each. This publishes both and prints the
URLs you paste into a message for your players
(`docs/HOWTO_PLAY_WITH_FRIENDS.md` step 1).

    push    upload both zips and verify they are reachable
    urls    print the URLs (and the message) without uploading
    list    what is already published

TWO DESTINATIONS, AND THE DEFAULT CHANGED.

  bucket (default)   a Google Cloud Storage bucket, served by Google's edge.
                     Costs pennies a month and, crucially, does not touch the
                     game server at all.
  --on-server        the nginx on the game VM, under /downloads/<sha>/.

The default used to be the second one, and it is the F5 finding in
`docs/proposed/PLAN_PRESSURE_TEST.md`: the zips were served by nginx on the SAME
VM and the SAME NIC as the UDP game traffic. Sixty-four people pulling a gigabyte
each in the pre-match window is not a background task -- it is the loudest thing
on that link, at exactly the moment the match needs it. `--on-server` still works
and still prints that warning every time.

THE COMMIT STAYS IN THE PATH, on both paths. Overwriting one URL turns somebody's
cached copy into the wrong build, and they get turned away at the door by the
approval gate with no idea why. That is also why both zips move together, always:
shipping a fresh Mac zip beside last week's Windows zip is the single most likely
go-live mistake, so a one-platform push is not offered.

Config is Tools/infra/live.env, shared with deploy-live.sh. `DOWNLOADS_BUCKET`
names the bucket; left blank it is derived from PROJECT_ID, because a bucket name
is globally unique and the project id is the one string you already own.

Exit 0 pass · 1 a live command failed or a published URL did not answer ·
2 could-not-run (no config, no zips, only one platform present, no destination).

Stdlib only. Bash 3.2-compatible wrapper: host-downloads.sh.
"""

from __future__ import annotations

import argparse
import json
import re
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

ZIP_NAMES = ("Let-Gravity-Wait-Mac.zip", "Let-Gravity-Wait-Windows.zip")
DEFAULT_DIST = REPO_ROOT / "Artifacts" / "dist"

# The public read path for a GCS object. Not a signed URL and not a CDN mapping:
# the plain object URL, which is what `--member=allUsers` makes work.
GCS_PUBLIC_BASE = "https://storage.googleapis.com"

# cloud.google.com/storage/docs/buckets#naming, the subset that matters here.
BUCKET_RE = re.compile(r"^[a-z0-9][a-z0-9._-]{1,61}[a-z0-9]$")
IPV4_RE = re.compile(r"^\d+\.\d+\.\d+\.\d+$")

ON_SERVER_WARNING = (
    "F5: --on-server serves ~1 GB zips from the SAME machine and the SAME network "
    "card as the UDP game traffic. Sixty-four people downloading a gigabyte each in "
    "the pre-match window is the loudest thing on that link, at precisely the moment "
    "the match needs it. Fine for a few friends on a quiet evening; not for a launch "
    "night. Drop the flag to publish to a Cloud Storage bucket instead -- pennies a "
    "month, Google's bandwidth, zero contention with the server.")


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


# --------------------------------------------------------------------------
# destination: bucket (default)
# --------------------------------------------------------------------------

def normalise_bucket(raw: str) -> str:
    """Accept what an operator actually pastes: `gs://name`, `name/`, `name`."""
    name = (raw or "").strip()
    if name.startswith("gs://"):
        name = name[len("gs://"):]
    return name.strip("/").strip()


def derived_bucket(project_id: str) -> str:
    """A bucket name nobody has to invent.

    Bucket names are globally unique across all of GCS, so `tarsiege-downloads`
    is almost certainly taken by a stranger. The project id is a string the
    operator already owns and which is itself globally unique, so prefixing with
    it is the one derivation that cannot collide with somebody else's bucket.
    """
    return f"{normalise_bucket(project_id)}-tarsiege-downloads"


def validate_bucket(name: str) -> None:
    if not name:
        raise ConfigError(
            "no bucket name: set DOWNLOADS_BUCKET in live.env, or pass --bucket, or "
            "use --on-server to serve the zips off the game VM (read the F5 warning "
            "first).")
    if not 3 <= len(name) <= 63:
        raise ConfigError(
            f"DOWNLOADS_BUCKET={name!r} is {len(name)} characters; GCS requires 3-63")
    if not BUCKET_RE.match(name):
        raise ConfigError(
            f"DOWNLOADS_BUCKET={name!r} is not a legal bucket name: lowercase letters, "
            f"digits, dot, hyphen and underscore only, starting and ending with a "
            f"letter or digit. (An uppercase letter here is the usual cause -- GCS "
            f"names are lowercase, unlike your project's display name.)")
    if ".." in name:
        raise ConfigError(f"DOWNLOADS_BUCKET={name!r} has consecutive dots")
    if IPV4_RE.match(name):
        raise ConfigError(f"DOWNLOADS_BUCKET={name!r} looks like an IP address, "
                          f"which GCS forbids")
    if name.startswith("goog") or "google" in name or "g00gle" in name:
        raise ConfigError(
            f"DOWNLOADS_BUCKET={name!r} contains a reserved Google prefix/substring; "
            f"the create call will be rejected")


def resolve_bucket(cfg: dict[str, str], override: str | None = None) -> tuple[str, bool]:
    """(bucket name, was_derived). Validated, so a bad name fails before gcloud."""
    configured = normalise_bucket(override if override else cfg.get("DOWNLOADS_BUCKET", ""))
    derived = False
    if not configured:
        configured = derived_bucket(cfg.get("PROJECT_ID", ""))
        derived = True
    validate_bucket(configured)
    return configured, derived


def bucket_urls(bucket: str, sha: str) -> dict[str, str]:
    return {name: f"{GCS_PUBLIC_BASE}/{bucket}/{sha}/{name}" for name in ZIP_NAMES}


def build_bucket_push_steps(cfg: dict[str, str], *, dist_dir: Path, sha: str,
                            bucket: str) -> list[Step]:
    project = cfg["PROJECT_ID"]
    steps = [Step(
        f"create gs://{bucket} in {cfg['REGION']} if it is not there yet (the modern "
        f"spelling of `gsutil mb`). ALREADY-EXISTS IS A PASS -- this step is allowed to "
        f"fail so that the second and every later publish just works",
        ["gcloud", "storage", "buckets", "create", f"gs://{bucket}",
         f"--project={project}", f"--location={cfg['REGION']}",
         "--uniform-bucket-level-access"],
        allow_failure=True,
        notes=["If this fails for any reason OTHER than the bucket already existing, "
               "the upload below fails too and you will see it there."],
    ), Step(
        "make objects world-FETCHABLE but not LISTABLE -- a download link nobody "
        "can open is not a download link, but objectViewer also grants "
        "storage.objects.list, which let anyone enumerate every build ever "
        "published (found on the 2026-08-17 deploy; the owner asked for "
        "unlisted). legacyObjectReader grants get without list",
        ["gcloud", "storage", "buckets", "add-iam-policy-binding", f"gs://{bucket}",
         "--member=allUsers", "--role=roles/storage.legacyObjectReader",
         f"--project={project}"],
        notes=["If your organisation enforces public-access-prevention this is where "
               "it stops, and the honest fallback is --on-server plus its F5 warning."],
    )]
    for name in ZIP_NAMES:
        path = dist_dir / name
        size = f" ({path.stat().st_size // (1024 * 1024)} MB)" if path.is_file() else ""
        steps.append(Step(
            f"upload {name}{size} to gs://{bucket}/{sha}/ (the commit is in the path, "
            f"so this can never overwrite a build somebody already downloaded)",
            ["gcloud", "storage", "cp", str(path),
             f"gs://{bucket}/{sha}/{name}", f"--project={project}"],
        ))
    for name, url in bucket_urls(bucket, sha).items():
        steps.append(Step(
            f"fetch {name}'s headers back from the public URL -- this is the step that "
            f"catches a bucket that uploaded fine and is not actually readable",
            ["curl", "-sS", "-f", "-I", "-m", "30", url],
        ))
    return steps


def build_bucket_list_steps(cfg: dict[str, str], *, bucket: str) -> list[Step]:
    return [Step(
        f"what is already published in gs://{bucket}",
        ["gcloud", "storage", "ls", "--recursive", f"gs://{bucket}/**",
         f"--project={cfg['PROJECT_ID']}"],
        allow_failure=True,
    )]


# --------------------------------------------------------------------------
# destination: the game VM's nginx (--on-server, the F5 path)
# --------------------------------------------------------------------------

def require_public_face(cfg: dict[str, str]) -> str:
    address = cfg.get("PUBLIC_ADDRESS", "").strip()
    if not address:
        raise ConfigError(
            "PUBLIC_ADDRESS is empty in live.env, so there is no URL to give anyone. "
            "Run `deploy-live.sh create`, then paste the printed IP in.")
    if cfg.get("ENABLE_REGISTRY", "1") != "1":
        raise ConfigError(
            "ENABLE_REGISTRY=0, so there is no nginx on the box and nothing to serve "
            "the zips. Either enable it, or drop --on-server and publish to a Cloud "
            "Storage bucket (which is the default, and the one that does not share a "
            "network card with the match).")
    return address


def server_urls(cfg: dict[str, str], sha: str) -> dict[str, str]:
    address = require_public_face(cfg)
    base = f"http://{address}:{cfg['REGISTRY_PUBLIC_PORT']}/downloads/{sha}"
    return {name: f"{base}/{name}" for name in ZIP_NAMES}


def build_server_push_steps(cfg: dict[str, str], *, dist_dir: Path, sha: str) -> list[Step]:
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
        notes=[ON_SERVER_WARNING],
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
    for name, url in server_urls(cfg, sha).items():
        steps.append(Step(
            f"verify {name} is actually reachable from out here (this is the step that "
            f"catches a closed TCP {cfg['REGISTRY_PUBLIC_PORT']} or a missing "
            f"`location /downloads/` block)",
            ["curl", "-sS", "-f", "-I", "-m", "30", url],
        ))
    return steps


def build_server_list_steps(cfg: dict[str, str]) -> list[Step]:
    return [Step(
        "what is already published on the box",
        gcloud_ssh_argv(cfg, f"ls -lR {cfg['DOWNLOADS_DIR']} 2>/dev/null || "
                             f"echo 'nothing published yet'"),
        allow_failure=True,
    )]


# --------------------------------------------------------------------------
# the message a human actually sends
# --------------------------------------------------------------------------

def player_message(cfg: dict[str, str], urls: dict[str, str]) -> str:
    address = cfg.get("PUBLIC_ADDRESS", "").strip()
    lines = [
        "Let Gravity Wait is up. Grab the one for your computer:",
        f"  Mac:     {urls['Let-Gravity-Wait-Mac.zip']}",
        f"  Windows: {urls['Let-Gravity-Wait-Windows.zip']}",
        "",
    ]
    if cfg.get("REGISTRY_URL", "").strip() and address:
        lines.append(
            f"In the game: MULTIPLAYER, put {cfg['REGISTRY_URL']} in the Registry box, "
            f"press REFRESH, click my server. You only do that once.")
        lines.append(
            f"Or type the address directly: {address}:{cfg['GAME_PORT']}")
    elif address:
        lines.append(
            f"In the game: MULTIPLAYER, Address {address}, Port {cfg['GAME_PORT']}, JOIN.")
    else:
        lines.append(
            "In the game: MULTIPLAYER, then the address and port I'll send separately "
            "(live.env has no PUBLIC_ADDRESS yet, so this message cannot include it).")
    lines += [
        "",
        "Everyone needs THIS download, not a recent one -- the server turns away any "
        "copy that doesn't match, on purpose. Mac users: right-click the app and choose "
        "Open the first time. Full instructions: docs/HOWTO_PLAY_WITH_FRIENDS.md",
    ]
    return "\n".join(lines)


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
        p.add_argument("--on-server", action="store_true",
                       help="serve from the game VM's nginx instead of a bucket "
                            "(shares a NIC with the match -- see F5)")
        p.add_argument("--bucket", default=None,
                       help="override DOWNLOADS_BUCKET for this run")
        if name != "list":
            p.add_argument("--sha", default=None,
                           help="default: the newest directory under Artifacts/dist")
            p.add_argument("--dist-dir", type=Path, default=DEFAULT_DIST)
    return parser


def dispatch(args: argparse.Namespace) -> tuple[dict[str, Any], int]:
    cfg = load_config(args.env_file)
    on_server = bool(getattr(args, "on_server", False))
    bucket = None if on_server else resolve_bucket(cfg, getattr(args, "bucket", None))[0]

    if on_server:
        print("WARNING: " + ON_SERVER_WARNING, file=sys.stderr)

    if args.subcommand == "list":
        steps = (build_server_list_steps(cfg) if on_server
                 else build_bucket_list_steps(cfg, bucket=bucket))
        return execute_steps(steps, dry_run=args.dry_run,
                             extra={"destination": "server" if on_server else "bucket"})

    dist_dir, sha, warnings = find_dist(args.dist_dir, args.sha)
    urls = server_urls(cfg, sha) if on_server else bucket_urls(bucket, sha)
    message = player_message(cfg, urls)
    extra: dict[str, Any] = {
        "sha": sha, "urls": urls, "warnings": warnings, "message": message,
        "destination": "server" if on_server else "bucket",
    }
    if not on_server:
        extra["bucket"] = bucket
    else:
        extra["f5_warning"] = ON_SERVER_WARNING

    if args.subcommand == "urls":
        print(message, file=sys.stderr)
        payload = {"verdict": "pass"}
        payload.update(extra)
        return payload, 0

    steps = (build_server_push_steps(cfg, dist_dir=dist_dir, sha=sha) if on_server
             else build_bucket_push_steps(cfg, dist_dir=dist_dir, sha=sha, bucket=bucket))
    payload, code = execute_steps(steps, dry_run=args.dry_run, extra=extra)
    for warning in warnings:
        print("WARNING: " + warning, file=sys.stderr)
    if code == 0 and not args.dry_run:
        print(message, file=sys.stderr)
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
    """Offline fixtures, planted failures first. No gcloud, no gsutil, no network:
    every 'push' below is synthesised and dry-run, never executed."""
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
        (dist / "aaaaaaaaaaaa" / "Let-Gravity-Wait-Mac.zip").write_bytes(b"zip")
        try:
            find_dist(dist, None)
            record("Mac zip without the Windows zip REFUSED", False, "accepted")
        except UsageError as exc:
            record("Mac zip without the Windows zip REFUSED",
                   "Let-Gravity-Wait-Windows.zip" in str(exc), str(exc)[:140])

        (dist / "aaaaaaaaaaaa" / "Let-Gravity-Wait-Windows.zip").write_bytes(b"zip")

        try:
            find_dist(dist, "bbbbbbbbbbbb")
            record("an unknown --sha refuses", False, "accepted")
        except UsageError:
            record("an unknown --sha refuses", True)

        # PLANTED: bucket names that GCS would reject, caught before gcloud is run.
        for bad, why in (("", "empty"), ("ab", "too short"), ("x" * 64, "too long"),
                         ("Tarsiege-Downloads", "uppercase"), ("-leading", "leading dash"),
                         ("trailing-", "trailing dash"), ("a..b", "double dot"),
                         ("192.168.0.1", "IPv4"), ("google-tarsiege", "reserved word"),
                         ("goog-tarsiege", "reserved prefix")):
            try:
                validate_bucket(bad)
                record(f"bucket name rejected: {why}", False, f"accepted {bad!r}")
            except ConfigError:
                record(f"bucket name rejected: {why}", True)

        # PLANTED: no bucket AND no project to derive one from -> refuse, do not
        # invent a name and upload a gigabyte into a stranger's namespace.
        try:
            validate_bucket(normalise_bucket(""))
            record("no bucket name at all refuses", False, "accepted")
        except ConfigError as exc:
            record("no bucket name at all refuses",
                   "DOWNLOADS_BUCKET" in str(exc) and "--on-server" in str(exc),
                   str(exc)[:140])

        # PLANTED: the F5 path with no nginx on the box.
        nonginx = tmp / "nonginx.env"
        nonginx.write_text(SELF_TEST_ENV + "\nENABLE_REGISTRY=0\n", encoding="utf-8")
        try:
            require_public_face(load_config(nonginx))
            record("--on-server with ENABLE_REGISTRY=0 refuses", False, "accepted")
        except ConfigError as exc:
            record("--on-server with ENABLE_REGISTRY=0 refuses",
                   "nginx" in str(exc), str(exc)[:140])

        # PLANTED: the F5 path with no address.
        noaddr = tmp / "noaddr.env"
        noaddr.write_text(
            SELF_TEST_ENV.replace("PUBLIC_ADDRESS=203.0.113.10", "")
                         .replace("REGISTRY_URL=http://203.0.113.10:8080", ""),
            encoding="utf-8")
        noaddr_cfg = load_config(noaddr)
        try:
            require_public_face(noaddr_cfg)
            record("--on-server with no PUBLIC_ADDRESS refuses to invent a URL",
                   False, "accepted")
        except ConfigError as exc:
            record("--on-server with no PUBLIC_ADDRESS refuses to invent a URL",
                   "PUBLIC_ADDRESS" in str(exc), str(exc)[:140])

        # ...and the same config still publishes fine to a bucket, because a bucket
        # URL does not depend on the game server existing at all. That asymmetry is
        # the whole point of F5.
        no_addr_bucket, _ = resolve_bucket(noaddr_cfg)
        record("a bucket publish does NOT need the game server's address",
               all("203.0.113.10" not in url
                   for url in bucket_urls(no_addr_bucket, "aaaaaaaaaaaa").values()), "")

        # PLANTED: publishing a build that is not what HEAD says -> a warning.
        _, _, warnings = find_dist(dist, "aaaaaaaaaaaa")
        record("a sha that is not HEAD warns loudly",
               any("HEAD" in w for w in warnings), json.dumps(warnings))

        # ----------------------------------------------------------- GREEN LAST
        dist_dir, sha, _ = find_dist(dist, "aaaaaaaaaaaa")

        bucket, was_derived = resolve_bucket(cfg)
        record("with DOWNLOADS_BUCKET unset the name is derived from PROJECT_ID, "
               "which is the only globally-unique string the operator already owns",
               was_derived and bucket == "tarsiege-000000-tarsiege-downloads", bucket)
        record("an explicit DOWNLOADS_BUCKET wins",
               resolve_bucket(cfg, "my-own-bucket") == ("my-own-bucket", False), "")
        record("a pasted gs:// URL is normalised rather than refused",
               normalise_bucket("gs://my-own-bucket/") == "my-own-bucket", "")

        urls = bucket_urls(bucket, sha)
        record("the commit is in every bucket URL",
               all(f"/{sha}/" in url for url in urls.values()), json.dumps(urls))
        record("bucket URLs are https on Google's edge, not the game VM",
               all(url.startswith("https://storage.googleapis.com/") for url in urls.values())
               and not any("203.0.113.10" in url for url in urls.values()),
               json.dumps(urls))

        steps = build_bucket_push_steps(cfg, dist_dir=dist_dir, sha=sha, bucket=bucket)
        blob = "\n".join(shlex.join(s.argv) for s in steps)
        record("the DEFAULT push touches the game server nowhere -- no ssh, no scp, "
               "no VM name",
               "compute ssh" not in blob and "compute scp" not in blob
               and cfg["VM_NAME"] not in blob, blob[:200])
        record("the bucket is created before anything is copied into it",
               blob.index("buckets create") < blob.index("storage cp"), "")
        record("an already-existing bucket does not fail the publish",
               steps[0].allow_failure is True, "")
        record("objects are fetchable but the bucket is NOT listable (unlisted links)",
               "--member=allUsers" in blob
               and "--role=roles/storage.legacyObjectReader" in blob
               and "objectViewer" not in blob
               and "objectAdmin" not in blob and "objectCreator" not in blob, "")
        record("both platforms are uploaded",
               all(f"gs://{bucket}/{sha}/{name}" in blob for name in ZIP_NAMES), "")
        record("the push ends by fetching both published URLs back",
               blob.count("curl -sS -f -I") == 2, "")

        payload, code = execute_steps(steps, dry_run=True)
        record("dry-run executes nothing", payload["verdict"] == "dry-run" and code == 0, "")

        # ------------------------------------------------- the --on-server fallback
        server_steps = build_server_push_steps(cfg, dist_dir=dist_dir, sha=sha)
        server_blob = "\n".join(shlex.join(s.argv) for s in server_steps)
        record("--on-server still works",
               "compute scp" in server_blob and "chmod -R a+rX" in server_blob, "")
        record("the remote directory is created BEFORE the copy",
               server_blob.index("mkdir -p") < server_blob.index("compute scp"), "")
        record("the upload path carries the commit",
               f"/var/www/downloads/{sha}/" in server_blob, "")
        record("no remote path uses a quoted tilde",
               "'~/" not in server_blob and "~/" not in server_blob, "")
        record("--on-server carries the F5 warning where the operator will read it",
               any("F5" in note for step in server_steps for note in step.notes), "")
        record("the F5 warning names the mechanism, not just a preference",
               "network card" in ON_SERVER_WARNING and "1 GB" in ON_SERVER_WARNING, "")

        server_url_values = server_urls(cfg, sha)
        record("--on-server URLs point at the public nginx port, never the registry's "
               "loopback port",
               all(":8080/downloads/" in url for url in server_url_values.values())
               and not any("8477" in url for url in server_url_values.values()),
               json.dumps(server_url_values))

        # ------------------------------------------------------------- the message
        message = player_message(cfg, urls)
        record("the player message carries both links and the registry line",
               all(url in message for url in urls.values()) and "REFRESH" in message,
               message[:200])
        record("the player message says everyone needs THIS download",
               "not a recent one" in message, "")
        record("with no PUBLIC_ADDRESS the message still ships the links and says "
               "the address is missing, rather than printing a broken one",
               "MULTIPLAYER" in player_message(noaddr_cfg, urls)
               and "203.0.113.10" not in player_message(noaddr_cfg, urls), "")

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
