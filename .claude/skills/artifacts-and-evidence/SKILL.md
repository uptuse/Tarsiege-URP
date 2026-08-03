---
name: artifacts-and-evidence
description: How to query Tarsiege run artifacts (soaks, smokes, B1 matrices, ledgers) and what counts as evidence. Use when reasoning about multiplayer runs, soak results, or when a claim needs artifact backing.
---

# Artifacts & evidence

## Query, don't ls-archaeologize

- `python3 Tools/artifacts/index.py` — rescan Artifacts/ into index.jsonl;
  `--latest soak|smoke|b1` for the newest of a kind; `--gc-candidates` lists
  (NEVER deletes) stale dirs.
- `python3 Tools/artifacts/soak_diff.py <candidate> --against-latest` —
  BETTER|SAME|WORSE with reasons (result, completion ratio, seconds_per_run drift).
- Two-process smoke verdicts: `python3 Tools/trace/smoke2_summary.py <run-dir>`.
- Traces: `Tools/trace/query.py` (filter/stats/lint), `tailstats.py` (mid-run),
  `Tools/logs/merge_timeline.py` (server+client interleave).

## What counts as evidence (§C9/§C11 distilled)

- "No build counts as evidence unless console, build, test, and artifact
  prerequisites pass." Console-clean means ALLOWLIST-AND-COUNT vs
  `Tools/boundary/a2/evidence-baseline.tsv`, not literal silence.
- Host-mode editor observations are developer convenience, NEVER evidence for
  server-authority claims — two-process/soak/CI lanes own those.
- A number cannot escape without provenance: wrap run dirs with
  `python3 Tools/evidence/verify.py <dir>` (envelope+manifest+registry one-shot)
  before citing them.
- Fixture runs are explicitly non-evidentiary (scale lane README) — say so when
  citing them.
- Every gate: exit 2 = could-not-run = FAILURE, never a skip.
