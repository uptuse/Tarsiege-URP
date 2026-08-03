---
name: lease-and-lanes
description: Tarsiege multi-agent etiquette — when to take the editor lease, when to work in an isolated lane worktree, and how to produce the FABLE rule-9 exit report. Use before any Unity-mutating work or any task scoped as an isolated lane.
---

# Lease & lanes etiquette

Two agents racing one Unity editor corrupts sessions (a real batch boot died to a
second editor's lock on 2026-08-02). The protocol:

## Editor lease (FABLE rule 5, mechanized)

- Before ANY Unity mutation (MCP tool, batch boot, opening an editor):
  `Tools/session/lease.sh ensure --owner <you> --ttl <secs>` — re-entrant for the
  same owner, exit 1 when held by someone else (then STOP; steal only with the
  user's explicit say-so: `steal`).
- `Tools/unity-batch.sh` ensures/releases automatically (set `TARSIEGE_LEASE_OWNER`).
  The tarsiege_* MCP tools fail closed with `LEASE:` when no live lease exists.
- Release when done: `Tools/session/lease.sh release --owner <you>`.
- `Library/EditorInstance.json` can be stale OR not-yet-written during a fresh
  launch — trust `python3 Tools/session/mcp_instance.py` (process-table based).
- The USER's own GUI editor outranks everything: if they're play-testing
  (`tarsiege_preflight` → play mode, or ask), mutating steps wait.

## Isolated lanes (FABLE rules 1-9 summary)

- A lane = separate worktree `Tarsiege-Fable-<task>` on branch `fable/<task>`,
  exact path allowlist, no scope expansion, commits are PROPOSALS until the
  integration owner cherry-picks.
- Never write/format/reset in the primary worktree from a lane; treat untracked
  files there as user-owned.
- Serial-only surfaces (never parallel): `Assets/**`, scenes, prefabs, asmdefs,
  protocol versions, shared gates.
- Exit report (rule 9): `python3 Tools/session/lane_check.py --allowlist <globs>`
  verifies changed-files ⊆ allowlist and emits the report skeleton (commit hash,
  file list, verification evidence from the gates cache).
