# V12 content-mismatch native matrix

This is the execution companion to `BUNDLE_PLAN.md` section 6. It is proposed and has
not been run. The checked-in orchestrator refuses to execute until a manifest names
four executable native artifacts, two distinct canonical hashes, two exact 34-byte
payloads, and the frozen v12 fingerprints.

## Build preparation

1. Freeze v11, land the reviewed v12 runtime transaction, and prove the modeled values
   with `verify-proposal.sh`.
2. In isolated worktree A, use Unity MCP to import and build the reviewed v12 Linux
   dedicated server and standalone client. Record build reports, full manifest hash,
   and outgoing payload hex.
3. In isolated worktree B, use Unity MCP to change only
   `Assets/Resources/Data/Armors/Heavy.asset` `mass: 130` to `mass: 131`. Reimport,
   verify that the A2/E1 fingerprints remain identical and the canonical manifest hash
   changes, then build both native targets.
4. Copy `matrix-builds.example.json` to an evidence directory and replace every
   placeholder. Do not edit the checked-in template.

The two payloads must each be 68 lowercase hex characters and begin `0c00`. A and B
must disagree in both content hash and payload while agreeing on protocol version 12,
A2 `1520346cb6c3708c`, E1 `18c56576ac53447d`, and golden SHA
`a7e27bdf21f5db614a82f2d979d9aeb6afacd29e78e3464b3adb23d97327fd98`.

## Preflight and execution

First emit the exact commands without launching:

```bash
python3 docs/proposed/phase-d9-approval-v12/orchestrate-matrix-proposed.py \
  --manifest /absolute/evidence/builds.json \
  --out /absolute/new/evidence/run \
  --port-base 18420 --seconds 12 --check
```

Review the four plans, then execute into a path that does not already exist:

```bash
python3 docs/proposed/phase-d9-approval-v12/orchestrate-matrix-proposed.py \
  --manifest /absolute/evidence/builds.json \
  --out /absolute/new/evidence/run \
  --port-base 18420 --seconds 12 --execute
```

Every cell first connects a client built from the server's own family and keeps that
matching incumbent alive through the rest of the cell. Its first
`late_join_activated` creates a real visible authoritative player/baseline source.
Only then does the matrix launch the cell's first client.

- `AA` and `BB`: the second matching client is the truth probe. Its client trace must
  contain `baseline_received(full=true,tick=X)` followed by
  `baseline_applied(full=true,tick=X)`, and the server may emit its second
  `late_join_activated` only afterward.
- `AB` and `BA`: while the incumbent remains live, the mismatched client must produce
  exactly one `content_hash_mismatch` and no baseline/activation event. The matching
  recovery client then has to prove the same received→applied full-baseline chain before
  the server's second activation.

`BaselineApplySystem` sends `AppliedAck` immediately after the full apply. D7 permits
the server activation only after `HasAcknowledgedCurrentBaseline` proves that ack names
the source's current generation and baseline tick. The paired client events plus the
later server activation therefore prove receive, named-stage apply, current-full ack,
and D7 activation as one chain. The orchestrator refuses a trace with no paired full
baseline, so the empty-visible-source shortcut cannot satisfy a positive cell.
Existing output is never deleted or overwritten.

## Required hand inspection after the automated verdict

The orchestrator proves reason selection, incumbent→mismatch→recovery ordering, recovery,
incumbent liveness, a non-empty received/applied full-baseline set, D7's ack-gated
activation, process health, and the four-cell result. Before accepting the evidence,
additionally confirm from raw traces that the rejected network ID never appears in
content approval, late-join activation, baseline send, or player spawn; archive every
raw log/trace and build report; restore B to mass 130 through Unity MCP; and prove the
restored manifest hash and asset SHA match A exactly. A passing `summary.json` without
those artifacts is incomplete evidence.
