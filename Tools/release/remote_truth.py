#!/usr/bin/env python3
"""Read-only audit of the Git/GitHub state behind the G8 release claims."""

from __future__ import annotations

import json
import shutil
import subprocess
import sys
from datetime import datetime, timezone
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
REPOSITORY = "uptuse/Tarsiege-URP"
EXPECTED_RELEASE_WORKFLOWS = (
    ".github/workflows/release-gates.yml",
    ".github/workflows/release.yml",
)


class CannotRun(RuntimeError):
    pass


def run(argv: list[str]) -> subprocess.CompletedProcess[str]:
    try:
        return subprocess.run(
            argv,
            cwd=ROOT,
            check=False,
            capture_output=True,
            text=True,
            timeout=30,
        )
    except (OSError, subprocess.TimeoutExpired) as exc:
        raise CannotRun(f"cannot run {' '.join(argv)}: {exc}") from exc


def require(argv: list[str]) -> str:
    result = run(argv)
    if result.returncode != 0:
        detail = (result.stderr or result.stdout).strip().splitlines()
        raise CannotRun(f"{' '.join(argv)} exited {result.returncode}: "
                        f"{detail[-1] if detail else 'no output'}")
    return result.stdout.strip()


def json_output(argv: list[str]):
    text = require(argv)
    try:
        return json.loads(text)
    except json.JSONDecodeError as exc:
        raise CannotRun(f"{' '.join(argv)} did not return JSON") from exc


def api_visibility(endpoint: str) -> dict:
    result = run(["gh", "api", "-H", "Accept: application/vnd.github+json", endpoint])
    combined = "\n".join(part.strip() for part in (result.stdout, result.stderr) if part.strip())
    status = None
    message = None
    for line in reversed(combined.splitlines()):
        if not line.startswith("{"):
            continue
        try:
            payload = json.loads(line)
        except json.JSONDecodeError:
            continue
        status = payload.get("status")
        message = payload.get("message")
        break
    return {
        "visible": result.returncode == 0,
        "exit_code": result.returncode,
        "http_status": status,
        "message": message,
    }


def main() -> int:
    try:
        origin_urls = require(["git", "remote", "get-url", "--all", "origin"]).splitlines()
        head_lines = require(["git", "ls-remote", "--symref", "origin", "HEAD"]).splitlines()
        head_ref = next((line.split()[1] for line in head_lines if line.startswith("ref: ")), None)
        head_sha = next((line.split()[0] for line in head_lines
                         if not line.startswith("ref: ") and line.endswith("\tHEAD")), None)
        heads = {}
        for line in require(["git", "ls-remote", "--heads", "origin"]).splitlines():
            sha, ref = line.split()
            heads[ref.removeprefix("refs/heads/")] = sha

        gh_path = shutil.which("gh")
        if gh_path is None:
            raise CannotRun("gh is not on PATH")
        gh_version = require(["gh", "--version"]).splitlines()[0]
        auth = run(["gh", "auth", "status", "--hostname", "github.com"])
        if auth.returncode != 0:
            raise CannotRun("gh auth status reports no active github.com account")
        login = require(["gh", "api", "user", "--jq", ".login"])

        repository = json_output([
            "gh", "repo", "view", REPOSITORY, "--json",
            "nameWithOwner,url,isPrivate,defaultBranchRef",
        ])
        workflows = json_output([
            "gh", "workflow", "list", "--repo", REPOSITORY, "--all", "--json",
            "id,name,path,state",
        ])
        runs = json_output([
            "gh", "run", "list", "--repo", REPOSITORY, "--limit", "100", "--json",
            "databaseId,workflowName,event,status,conclusion,headBranch,headSha,createdAt,updatedAt,url",
        ])
        branch = json_output([
            "gh", "api", "-H", "Accept: application/vnd.github+json",
            f"repos/{REPOSITORY}/branches/{repository['defaultBranchRef']['name']}",
        ])

        hosted_paths = sorted(item["path"] for item in workflows if item["state"] == "active")
        conclusion_counts: dict[str, int] = {}
        for item in runs:
            conclusion = item.get("conclusion") or item.get("status") or "unknown"
            conclusion_counts[conclusion] = conclusion_counts.get(conclusion, 0) + 1

        default_branch = repository["defaultBranchRef"]["name"]
        payload = {
            "audit": "g8.remote-truth",
            "recorded_at": datetime.now(timezone.utc).isoformat(timespec="seconds").replace("+00:00", "Z"),
            "mode": "read-only",
            "git": {
                "origin_urls": origin_urls,
                "remote_head_ref": head_ref,
                "remote_head_sha": head_sha,
                "heads": heads,
            },
            "github_cli": {
                "path": gh_path,
                "version": gh_version,
                "authenticated": True,
                "login": login,
            },
            "repository": repository,
            "default_branch_matches_remote_head": head_ref == f"refs/heads/{default_branch}",
            "workflows": {
                "active": workflows,
                "expected_local_release_paths": list(EXPECTED_RELEASE_WORKFLOWS),
                "missing_from_hosted_default_branch": sorted(
                    set(EXPECTED_RELEASE_WORKFLOWS) - set(hosted_paths)),
                "runs_returned": len(runs),
                "conclusions": conclusion_counts,
                "runs": runs,
            },
            "branch_protection": {
                "branch": default_branch,
                "branch_api_protected": bool(branch.get("protected")),
                "classic_protection_detail": api_visibility(
                    f"repos/{REPOSITORY}/branches/{default_branch}/protection"),
                "rulesets_detail": api_visibility(f"repos/{REPOSITORY}/rulesets"),
            },
            "verdict": "reporting-only",
        }
    except (CannotRun, KeyError, TypeError, ValueError) as exc:
        print(f"RULE COULD NOT RUN: {exc}", file=sys.stderr)
        return 2

    print(json.dumps(payload, indent=2, sort_keys=True))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
