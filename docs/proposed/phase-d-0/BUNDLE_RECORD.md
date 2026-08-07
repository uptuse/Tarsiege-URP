# D-0 — bundle record (single-append; no ledger by design)

R25 §3: *"D-0 and D-1 are single-append bundles: land + bump in one stretch, v5-pattern, no
deferral, no ledger beyond the bundle record."* This file is that record. There is no
FINGERPRINT_LEDGER here and there should not be one — the ledger discipline exists to hold a
deferral open across many milestones, and this bundle has no deferral to hold.

Landed 2026-08-06 against `be56934`, editor lease `claude-fable-multiplayer`.

## What landed

| Thing | Where |
|---|---|
| `SimDiagnosticCode : ushort`, 28 members at 0..27 | `Assets/Scripts/Simulation/SimulationDiagnosticCodes.cs` (new) |
| `SimDiagnosticCodes` — enum ↔ registered-string bridge | same file |
| Three command refusals rewired to name the code | `Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs` |
| Connect refusal rewired; `ApprovalDecision.Code` added | `Assets/Scripts/Networking/Bootstrap/ConnectionApprovalGate.cs` |
| 2 `planned` reason-code rows | `Tools/boundary/a2/reason-codes.tsv` |
| 7 EditMode tests + 3 assertions in two existing fixtures | `Assets/Tests/EditMode/Simulation/SimulationDiagnosticCodeTests.cs`, `.../Networking/{ConnectionApprovalGateTests,TarsiegeProtocolTests}.cs` |
| v7 staged, NOT appended | `Tools/session/apply-v7-history.sh` |

## The atoms, pre-declared then measured

**Thirty surface lines move: 29 added, 1 changed in place.** Declared before the file was
written, measured after with `--print-surface`, and the two agree exactly — the diff is
`added=30 removed=1`, the removal and one of the additions being
`const SimulationProtocol.Version` 6 → 7 (that const is itself an atom: the v4 lesson).

```
enumdecl SimDiagnosticCode:ushort
enumv SimDiagnosticCode.None=0
enumv SimDiagnosticCode.CommandMissing=1        … CommandNonFinite=9
enumv SimDiagnosticCode.StateHashMismatchByComponent=10
enumv SimDiagnosticCode.PositionThreshold=11    … AttachmentThreshold=13
enumv SimDiagnosticCode.ContentHashMismatch=14  … ProtocolVersionMismatch=15
enumv SimDiagnosticCode.PredictedArtifactMergeTimeout=16 … PredictedArtifactCancelled=17
enumv SimDiagnosticCode.EventDuplicateSuppressed=18
enumv SimDiagnosticCode.BaselineMissing=19      … BaselineRecoveryRateExceeded=21
enumv SimDiagnosticCode.RelevanceTransition=22  … DespawnOrderingViolation=26
enumv SimDiagnosticCode.CommandQueueOverflow=27
```

`surface_fingerprint` **f6927221b994d563 → 6690025b2c7d4058**.
`golden_sha256` **aa7a81e2…9b97ddb0, UNMOVED** — enum membership has no golden
representation, the rows 3 and 4 precedent. The apply script pins the digest before *and*
after the append and voids on any movement, so that is measured rather than claimed, and the
amended template's post-append round-trip obligation is vacuous **by measurement**: there is
no appended vector to round-trip.

## Four decisions worth the reader's time

**1. No `const string` in the Simulation assembly, and this is not a style choice.** A
`const` in `Assets/Scripts/Simulation` IS a surface atom. Declaring the nineteen registered
strings as constants next to the enum — which is what
`docs/proposed/phase-d-ingress/CommandDiagnosticCodes.cs.proposed` sketched — would have added
nineteen more atoms that are *aliases for rows already permanent in a registry*, and every
future code registration would then spend a protocol version on a duplicate. The literals sit
inside the switch arms; the binding between them and the registry is proved by a test that
reads `reason-codes.tsv`, which is stronger than a second copy of the string anyway.

**2. The registered string wins; the member keeps the map's name.** `CommandSenderMismatch` ↔
`sender_mismatch`, `CommandRangeInvalid` ↔ `range`. Every archived B1 trace carries the
strings, so renaming one to match a C# member is exactly the "reused code" §C13's registry
forbids: an analyzer that stops recognising `sender_mismatch` silently reclassifies history.

**3. Nineteen of twenty-eight members map; nine do not, each for a stated reason.** `None` is
not a rejection. `RelevanceTransition` and `ServerTickOverrun` are ONE member against SEVERAL
registered codes each — a function cannot pick, and folding four relevance outcomes into one
string destroys precisely what E7's gate measures. The baseline, rollback, late-join and
despawn-ordering members have no registered code because registering one means choosing a
severity and an owning emitter, which D-6/D-3/D-7/D-8 decide when they build those paths; a
guess would be permanent in an append-only registry. The unmapped set is a literal list in
the test, so a new member arriving with no decision **fails**, rather than silently landing
in the default arm.

**4. What D-0 deliberately did NOT do.**
- **`duplicate_or_out_of_order` is not retired.** The registry says it is retired by the
  change that SPLITS it into `command_duplicate`/`command_stale`, *"never before"* — that
  change is D-1. Retiring it here leaves a real rejection with no name for a bundle.
- **`approval_payload_malformed` did not get an enum member.** It is registered and emitted
  today, and adding a member for it would be an unlicensed protocol atom. The refusal carries
  the registered string with `Code = None`, and a test asserts exactly that so the gap is
  recorded rather than discovered.
- **No `ComponentDivergence` struct, no `NetworkTraceRecorder.RecordDiagnostic`, no
  `TryFindFirstDivergingComponent`.** The execution map's D-0 entry lists them; R25 §3 scopes
  this bundle to the registry, and the divergence report's only consumer is D-3's
  reconciliation. Building it now would freeze a struct layout against an unwritten caller.
- **The §C16 ingress violation** (an RPC mutating state inside the transport callback) is
  D-1's and was not touched.

## Gates

| Gate | Verdict |
|---|---|
| A2 (`check-simulation-boundary.sh`) | seven rules ZERO; **A2-006 = 1**, the expected staged shape: *"the surface changed and the version moved to 7, but the golden vectors are byte-identical"*. Clears when the operator runs the apply script (rows 3/4 precedent). |
| Roslyn ratchet (`boundary check`) | the same 2 pre-existing findings (`PlayerAvatar.cs`, `SkyDirector.cs`, SIM001) — **no third** |
| `Tools/evidence/registry.py` | exit 0; reason codes 44 → 46 |
| `Tools/content/tsv_lint.py` | exit 0 |
| `Tools/generate-status.sh --check` | current |
| EditMode | see the handoff pass; new fixtures 15/15 green |
| PlayMode | red set unmoved |

## For the operator

`bash Tools/session/apply-v7-history.sh --check` reports `ready` and writes nothing.
`BASE_COMMIT` is the sentinel `__SET_AT_REVIEW__` and must be stamped at review time —
either by editing the constant or by exporting `TARSIEGE_V7_BASE`. The guard that catches an
unstamped pin does **not** compare against the sentinel string (it checks the value's shape),
because the v6 stamping pass replaced the sentinel globally and destroyed the check it was
meant to protect; a copy stamped with `sed s/__SET_AT_REVIEW__/<sha>/g` here has a
byte-identical guard block.

## Post-append record — the eaten word (2026-08-06, coordinator)

The v7 apply run emitted `line 250: planned: command not found`: the note string is
double-quoted, and the one backtick pair in it (`planned`) executed as command
substitution — history row 7 reads "gains two  rows" where "gains two `planned` rows was
reviewed. An UNDERclaim with meaning intact; every figure in the row verified correct.
The row is append-only and stands as written, per the same doctrine as every prior row.
Template lesson for v8+ (joins the nit-b/nit-c notes): note strings must never contain
backticks while double-quoted — single-quote the printf format, or write the note via a
quoted heredoc. The other ten backticks in the script are in comments and harmless.
