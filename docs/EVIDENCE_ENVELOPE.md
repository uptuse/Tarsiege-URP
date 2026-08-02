# Evidence envelope

**What this is:** the one definition of what it means for Tarsiege to have *measured*
something, and the registries every gate in Phases E, F and G reports through.

**Status:** the N2 lane's create-only half — `Tools/evidence/`, plus
`Tools/boundary/a2/reason-codes.tsv`, `trace-events.tsv` and `bandwidth-budget.tsv`. The
library and the tables exist and are tested. Nothing is wired into
`Tools/check-simulation-boundary.sh`, `Tools/analyze-b1.py`,
`Tools/b1-latency-matrix.sh` or CI yet; [§7](#7-integration-what-is-not-wired-yet)
specifies exactly what those changes are.

**Scope:** E3 (evidence envelope and reason-code registry) and E9 (per-type budget
ledger and scale report) from `MULTIPLAYER_E_G_EXECUTION_MAP.md` §14 N2.

---

## 1. The problem

`MULTIPLAYER_PLAN.md` states the requirement in one paragraph:

> **Measurement hygiene.** Reference hardware names CPU, GPU, memory, OS, driver, power
> mode, build type, scene, quality settings. Percentiles declare window, warm-up,
> sampling method, allowed outliers.

Today those conventions exist, correctly, inside one 583-line analyzer written for one
experiment. `Tools/analyze-b1.py` hard-codes nearest-rank, the B1 preregistration
declares the 5-second warm-up and the no-outlier rule in prose, and
`Tools/b1-latency-matrix.sh` writes the hardware as a single string:
`"Apple Mac mini Mac16,10; Apple M4 10-core; 24 GB"` — a CPU and a memory size, with no
GPU, driver, power mode, build type, scene or quality settings.

That was adequate for one matrix on one machine. Phases E, F and G run 8 → 16 → 32 → 64
clients across containers and hosts, nine gameplay migration waves, and a multi-hour
soak. At that scale a percentile that has lost its window is a number nobody can
reproduce or contradict.

Separately, §C13's reason-code registry did not exist at all. §C13's whole argument is
that without component-level reasons, *"future features manifest only as 'netcode feels
bad'"*.

## 2. The four declarations, made structural

`Tools/evidence/envelope.py` turns the plan's paragraph into types. A percentile cannot
be produced without all four:

| Declaration | Type | Fails closed when |
|---|---|---|
| **Window** | `Window(unit, start, end)` | the unit is unknown, or `end <= start` |
| **Warm-up** | `WarmUp(unit, amount)` | negative, fractional samples, or a unit the window cannot be reconciled with |
| **Outliers** | `OutlierPolicy(rule)` | the rule is not one of the preregistered set — today, `none` and nothing else |
| **Reference hardware** | `ReferenceHardware(...)` | any of ten names is blank |

Plus a **percentile method** (`nearest-rank`, the only member), a **minimum sample
count**, a **source**, and the **SHA-256 of the frozen preregistration** the number
answers. `Envelope.identity` is a 16-hex digest over all of it, and it travels with
every number derived from that envelope.

### Ten hardware names, not nine

The plan names nine. The tenth is `host_id`, plus a declared `co_tenanted` flag, because
E5 says:

> Client CPU contention on one host is a confound for the *client render* gate but not
> for the *server CPU* or *bandwidth* gates; the topology file must record which host
> each client ran on so the report can refuse to state a render percentile from a
> co-tenanted run.

`ReferenceHardware.permits("client_render")` returns `False` on a co-tenanted host, and
`Envelope.reduce` raises rather than returning the number. Server-CPU and bandwidth
metrics from the same run are unaffected, exactly as E5 describes. Co-tenancy is
**declared**, never inferred — a library that guessed would be wrong in the direction
that produces a number.

### A bare list cannot become a reported percentile

```python
envelope.reduce([1.0, 2.0, 3.0], "latency", "ms", 0.95)   # EvidenceError
```

`reduce` takes a `Selection`, and there are exactly two ways to get one:

* `Envelope.select(samples)` — applies the warm-up, then the window, then the outlier
  rule, and records how many samples each step dropped; or
* `Selection.preselected(values, justification)` — for values selected upstream, which
  **requires** a written justification that then travels inside every `Reduction`
  derived from it.

There is no third path, so "we forgot the warm-up" is a type error rather than a silent
one. `percentile()` is still exported as the bare arithmetic kernel — the reproduction
suite uses it deliberately, and [§5](#5-what-this-does-not-say-about-b1) explains why
that is the honest choice there.

## 3. `not measured` instead of a derived value

E9's gate:

> The report fills the `MULTIPLAYER_PLAN.md` budget table from artifacts, with a named
> source for each cell and an explicit `not measured` for each cell without one. **No
> cell is ever computed by arithmetic from another cell.**

Three mechanisms hold that line, none of which relies on discipline:

1. **`Cell` refuses the middle ground.** A `measured` cell must have a value, a unit and
   a non-empty source. A `not-measured` or `unable` cell must have a reason and **must
   not** carry a value — which is how a placeholder becomes a quoted zero.
2. **`scale_report._cell` reads exactly one input key** and is never passed the other
   cells. `test_no_cell_is_derived_from_another` supplies one metric at a time and
   asserts every other cell stays `not-measured`; a report that filled upstream from
   downstream, or a p99 from a p95, lights up a second cell and fails.
3. **Compound plan rows are split into one metric per number.** "Per-client downstream /
   upstream" is two metrics, "Packets/sec, MTU fragmentation rate, serialization CPU" is
   three, "Server frame @ 64" is two. Collapsing them would preserve the table's shape
   and destroy its meaning.

A gate the report cannot state is `unable`, never a pass — including the report-only
rows, because §7.1 and §7.3 make *reporting* those the gate.

The unattributed residual is an **input**, never a subtraction. E2's rule is that it is
"reported, never silently absorbed"; computing it as total-minus-attributed would report
zero precisely when the decoder was incomplete.

## 4. The three registries

All three live under `Tools/boundary/a2/` in that directory's TSV dialect — `#` comments
and blank lines skipped, first surviving line is an exactly-matched header, every row
carrying the header's column count — so `Tools/check-simulation-boundary.sh` and
`Tools/evidence/registry.py` can never disagree about what a file says.

### `reason-codes.tsv` — §C13's registry

43 codes across §C13's nine categories plus two non-§C13 categories (`session`,
`harness`) the harness legitimately emits. Every §C13 category has at least one code, and
that is a test rather than a convention.

The eighteen codes the tree emits **today** are registered as `emitted` and are exactly
the string literals in `NetworkPlayerOwnership.cs` (seven command rejections),
`NetworkTraceRecorder.cs` (four session-end reasons) and `B1ScenarioCoordinator.cs`
(seven harness setup failures). The other twenty-five are `planned` — registered before
the diagnostic, which is E3's point: *"Building the registry before there are diagnostics
to register is an hour; retrofitting it across nine migration waves is not."*

One row is worth reading on its own. `duplicate_or_out_of_order` conflates §C13's
`duplicate` and `stale`, which are different diagnoses — a duplicate is a delivery
artifact, a stale command is a clock or window problem. Both successors are registered as
`planned`, and the conflating code is retired in the same change that splits it, never
before.

### `trace-events.tsv` — versioned per event

Durability risk 8 in the E→G map: `TarsiegeProtocol.TraceSchemaVersion = 1` covers every
event at once, so every additive event either invalidates prior traces or silently does
not. This table carries `schema_version` **per event**. The C# constant stays as the
schema-1 compatibility marker `analyze-b1.py` already checks on `session_start`; it is no
longer the versioning mechanism.

44 events. The 36 the tree emits today are `emitted`, and their `required_fields` are
**derived by intersecting the field sets actually observed across all 27 runs** of the
archived B1 matrix — a record of what the tree emits, not a wish about it. Eight are
`planned`: the events that will carry the §C13 categories nothing writes yet.

`carries_reason` has three shapes, and the third one is load-bearing:

| Value | Meaning |
|---|---|
| `-` | no reason field |
| `<field>` | that field holds a code registered in `reason-codes.tsv` |
| `opaque:<field>` | reason-*shaped*, deliberately not a registered code |

`client_disconnected.reason` is Netcode's transport string —
`"[Disconnect Event][Client-2][TransportClientId-…][ClosedByRemote] …"`. This project
does not author it. Without the third shape, a rule that polices fields named `reason`
either fails on a string nobody controls or hard-codes an exception in shell. Here the
exception is a reviewed table cell.

Closure is checked **both ways**: a code naming an unregistered event fails, an event
declaring a registered reason field with no codes against it fails, and an `emitted` code
may not hang off a `planned` event.

### `bandwidth-budget.tsv` — the §C11 ledger

E9's sharp end: *"what stops nine Phase F waves from consuming one unattributed pool —
the failure §C11 names explicitly. It must exist before wave B."*

Eight rows: four totals (per-client downstream, per-client upstream, server ingress,
server egress), one entity type (`7001`, `Player.prefab`), three message types (`1`, `2`,
`3` from `protocol-messages.tsv`). Both cross-references are enforced — a §C11 policy
with no ledger row fails, a declared message with no ledger row fails.

Every allocation declares `counts_against`: which total it is charged to. A client
command is upstream and a snapshot is downstream, and pooling them would report a budget
no link ever carries — `SubmitInputRpc` would eat a downstream allowance it never
touches. `sum_check(total)` sums only the rows charged to that total, and a row charged
to nothing fails, because an uncharged row is precisely the unattributed budget §C11
forbids.

**Every number is a sentinel today, for two independent reasons, and both are the point.**

`allocation_bytes_per_s` is `not-allocated` because **no per-client bandwidth total has
ever been decided.** `MULTIPLAYER_PLAN.md` says only that 200 projectiles at 12 B and
10 Hz would be "nearly the whole per-client budget" — an argument that the budget is
tight, not a declaration of what it is. Splitting an undecided total into per-type shares
would be inventing the total by arithmetic from the shares. `docs/MULTIPLAYER_E_PREREGISTRATION.md`
sets it, before the run, or it is not set.

`measured_bytes_per_s` is `not-measured` because there are no wire captures and no
decoder: E1 declares the schema, E2 decodes captures, and neither exists.

The consequence is intentional: `BudgetLedger.sum_check` returns **UNABLE**, never PASS,
and names the rows it is missing. A ledger that cannot yet add up must not report that it
adds up. The moment a total and its allocations are declared, `sum(allocations) <= total`
is arithmetic and it fails loudly.

## 5. What this does not say about B1

`Artifacts/multiplayer-b1-final-20260801-r7` failed under a preregistration frozen by
SHA-256, and **that verdict stands untouched.** Nothing in this lane rewrites, regrades or
re-derives it.

`RunManifest.grade()` answers exactly one question: *may this lane quote this run's
numbers as envelope-backed evidence?* For r7 the answer is no, because its manifest is
schema 1 and declares no envelope. That is a fact about the manifest, not an opinion about
the experiment.

The library refuses to paper over it. `manifest.hardware_text` is one string; building a
`ReferenceHardware` from it would mean inventing six facts about a machine, and
`test_no_envelope_can_be_built_for_this_run_without_inventing_hardware` asserts that the
attempt raises. The reproduction suite therefore uses the bare `percentile()` kernel and
says so in the code, rather than fabricating an envelope to make the reported path
available.

### What the reproduction suite does prove

`Tools/evidence/test_b1_reproduction.py`, in three layers of increasing strength:

1. **doc ↔ analysis** — every number in `MULTIPLAYER_B1_RESULT.md`'s eight-condition
   table equals the archived `analysis.json` value: input-to-motion p95, hit-confirm p95,
   hits/fired, and the pass/fail verdict per condition. Catches documentation drift.
2. **traces ↔ analysis** — the same numbers **recomputed from the per-run NDJSON**, using
   only `envelope.percentile` and counting. All 24 reproduce exactly. So do the matrix
   facts the document quotes in prose: 27 runs, 24 counted, 48 client-condition samples,
   5,910 server-fired rounds all hit, 1,498 shared reference samples per client,
   completion ratio 1.0. So does the failure itself — the 10 and 40 `tick_overrun` records
   in `impaired-150-01` and `-03`, the 38-tick maximum backlog, and the 4.432 m / 5.851 m
   discontinuities against `impaired-150-02`'s 0.102 m.
3. **fixture** — the identical extraction over `Tools/evidence/fixtures/b1-mini/`, a
   committed 340 KB synthetic matrix. `Artifacts/` is untracked, so layers 1 and 2 skip on
   a fresh clone; without layer 3 this file would report OK while testing nothing. The
   fixture is legitimate as an *extraction* test and illegitimate as evidence — the same
   rule E2 states for synthetic pcaps — and it never produces a gate verdict.

Layer 2 is stronger than E3's literal test line ("reproduces every number in
`MULTIPLAYER_B1_RESULT.md` from the archived `analysis.json`") because `analysis.json`
does not retain the underlying sample lists; only the raw traces can independently
confirm the recorded percentiles.

Separately, `test_envelope.py` imports `Tools/analyze-b1.py` read-only and
differential-tests the two percentile implementations over generated inputs. E3 migrates
the analyzer onto this library; a migration whose arithmetic silently differed would
restate the frozen numbers while claiming to reproduce them.

## 6. Files

| File | What it is |
|---|---|
| `Tools/evidence/envelope.py` | window, warm-up, outlier rule, reference hardware, percentile, `Selection`, `Reduction`, `Cell` |
| `Tools/evidence/manifest.py` | run-manifest schemas 1 and 2, validation, evidence grading |
| `Tools/evidence/registry.py` | fail-closed parsers and cross-reference closure for the three registries; CLI |
| `Tools/evidence/scale_report.py` | the plan's budget table filled from artifacts, plus the §C11 ledger section; CLI |
| `Tools/evidence/run-tests.sh` | the suite, plus the registry CLI; `--require-archive` turns the r7 skip into a failure |
| `Tools/evidence/fixtures/make-b1-mini.py` | regenerates the committed miniature matrix, deterministically |
| `Tools/boundary/a2/reason-codes.tsv` | §C13 registry — 43 codes |
| `Tools/boundary/a2/trace-events.tsv` | per-event trace schema — 44 events |
| `Tools/boundary/a2/bandwidth-budget.tsv` | §C11 per-type ledger — 8 rows |

170 tests: 36 envelope, 24 manifest, 50 registry, 36 scale report, 24 B1 reproduction.
Standard library only, no Unity, no network egress.

## 7. Integration — what is *not* wired yet

Deliberately out of scope for a create-only lane. Each item below is a change to a file
this lane did not touch.

### 7.1 `Tools/check-simulation-boundary.sh` — three new rules

Add to `ALL_RULES` and `rule_title`. **A2-009 is reserved for F1's §C14 Definition-of-Done
validator** (`feature-dod.tsv`), which the E→G map names explicitly, so these three start
at A2-010 rather than taking the next free number:

| Rule | Title | Fails when |
|---|---|---|
| `A2-010` | Unregistered diagnostic reason code | a reason literal in `Assets/Scripts/Networking` or `Assets/Scripts/Runtime/Net` is not in `reason-codes.tsv`, or is registered `retired` |
| `A2-011` | Unregistered or misversioned trace event | an event name passed to `RecordEvidence`/`Write` is not in `trace-events.tsv`, or an `emitted` row names an event no code writes |
| `A2-012` | Bandwidth ledger incomplete | a `network-prefabs.tsv` row or a `protocol-messages.tsv` row has no ledger row, or the allocation sum exceeds the declared per-client total |

Each rule calls `require_tsv` with the exact headers below, so a drifted header is
`UNABLE` rather than a skipped rule:

```
reason-codes.tsv       code	category	emitted_by	severity	status	trace_event	note
trace-events.tsv       event	schema_version	emitter	carries_reason	required_fields	status	note
bandwidth-budget.tsv   scope	key	name	counts_against	allocation_bytes_per_s	allocation_events_per_s	measured_bytes_per_s	capture	note
```

Add to `config.tsv` (this lane did not touch it):

```
reason_code_registry     Tools/boundary/a2/reason-codes.tsv
trace_event_registry     Tools/boundary/a2/trace-events.tsv
bandwidth_budget_ledger  Tools/boundary/a2/bandwidth-budget.tsv
diagnostic_code_root     Assets/Scripts/Networking
```

**A2-012 must report UNABLE, not PASS, while the ledger's totals are `not-allocated`.**
`registry.py`'s `SumCheck` already returns that verdict with the missing rows named; the
shell rule should surface it through `unable`, matching how `A2-008` reports a missing
evidence log. A rule that passed here would assert a budget nobody has set.

Add fixture overlays under `Tools/boundary/a2/fixtures/`, following the existing
convention (an `EXPECT` file naming the exact code set, compared by **set equality**):

```
rule-10-unregistered-reason-code/     EXPECT: A2-010
rule-10b-retired-code-still-emitted/  EXPECT: A2-010
rule-11-unregistered-trace-event/     EXPECT: A2-011
rule-11b-reason-field-not-registered/ EXPECT: A2-011
rule-12-policy-without-ledger-row/    EXPECT: A2-012
rule-12b-message-without-ledger-row/  EXPECT: A2-012
rule-12c-ledger-sum-over-total/       EXPECT: A2-012
unable-5-registry-header-drift/       EXPECT: A2-010 A2-011 A2-012
```

The `valid/` fixture tree needs all three registries added, or every new rule reports
`UNABLE` on the self-test.

### 7.2 `Tools/analyze-b1.py` — migrate onto the library

* Replace `percentile` and `rounded` with imports from `envelope`. They are already
  bit-identical; `test_envelope.py::test_percentile_matches_the_frozen_analyzer_exactly`
  is the proof, and it must keep passing after the import.
* Replace the inline `"percentile_method": "nearest-rank"` string with
  `envelope.PERCENTILE_NEAREST_RANK`.
* Emit the envelope identity into `analysis.json` under a new key **without changing
  `schema: 3`'s existing keys or their values.** `Tools/evidence/test_b1_reproduction.py`
  compares against the archived `analysis.json` field by field; adding keys is safe,
  renaming or re-rounding is not.
* Re-run against `Artifacts/multiplayer-b1-final-20260801-r7` and confirm the recorded
  verdict reproduces exactly, **including the `impaired-150` failure**. That is E3's gate.
  Do not regenerate the archived `analysis.json` — diff against it.

### 7.3 `Tools/b1-latency-matrix.sh` — manifest schema 2

The `jq -n` block writes `schema: 1` and a single `hardware` string. Schema 2 adds
`reference_hardware` (ten named fields plus `co_tenanted`) and an `envelope` block; see
`manifest.REQUIRED_FIELDS_V2`. Six of the ten fields are not currently collected — GPU,
driver, power mode, build type, scene, quality settings — so this is a real change to what
the driver gathers, not a reformatting. **Do not back-fill them for r7**; that run is
schema 1 and stays schema 1.

### 7.4 `.github/workflows/multiplayer.yml`

Add `Tools/evidence/**` and the three new TSVs to the `paths:` filter, and a step:

```yaml
- name: Evidence lane
  run: Tools/evidence/run-tests.sh
```

Use `--require-archive` only on a runner that restores
`Artifacts/multiplayer-b1-final-20260801-r7`; otherwise the r7 layer skips and the note
on stderr says so.

### 7.5 Bytecode caches

`Tools/evidence/.gitignore` excludes `__pycache__/` and `*.py[cod]` within this lane.
Sibling tool roots own equivalent narrow ignores. Existing caches elsewhere under
`Tools/` remain outside this lane and are not evidence outputs.

### 7.6 `Tools/boundary/a2/network-prefabs.tsv` — the §C11 `Budget` split

§C11's policy shape includes `Budget` (max update rate **and** max events per second).
`network-prefabs.tsv` has no budget columns, so today the Budget half of every policy
lives in `bandwidth-budget.tsv`, linked by `stable_id`. That split is a consequence of
this lane's create-only scope, not a design intent. Either add
`budget_bytes_per_s` / `budget_events_per_s` columns to `network-prefabs.tsv` and have
A2-012 reconcile them against the ledger, or record the split as deliberate in that
file's header. Leaving it undocumented is the option that decays.

## 8. Limitations

1. **No allocation is declared, so the ledger's central check cannot run.** The ledger's
   structure, cross-references and sentinels are tested; `sum(allocations) <= total` is
   tested only against synthetic ledgers. Setting real numbers is a preregistration
   decision (§7.3 of the E→G map), not a tooling one.
2. **No bandwidth is measured, so `scale_report.py` has never run against a real scale
   artifact.** It is tested against synthetic inputs and against the shipped ledger with
   no measurements at all. E2 and E5 supply the first real inputs.
3. **The r7 reproduction layer skips where the artifact is absent.** `Artifacts/` is
   untracked. The committed fixture covers the extraction path; it does not cover the
   archived numbers. `run-tests.sh --require-archive` is how CI makes the skip an error.
4. **`envelope.py` implements one percentile method and one outlier rule.** Both sets are
   deliberately closed. Adding `p99.9` interpolation or a trimming rule is a change to
   what this project means by "measured" and belongs in this document first.
5. **The registries are validated for internal consistency and against the tree as it
   reads today, not against the compiler.** `emitted` status was established by reading
   string literals and by intersecting the field sets in the archived traces. A2-010 and
   A2-011 are what make that mechanical; until they land, a new reason code added in C#
   will not fail anything.
6. **`b1_setup_failed` and `session_end` reason codes are registered under non-§C13
   categories** (`harness`, `session`). They are real emitted values of registered reason
   fields, and A2-010 would fail on them if they were absent — but they are not §C13
   diagnostics, and the "every §C13 category has a code" check deliberately ignores them.
7. **The `client_disconnected.reason` exemption is declared, not enforced.** `opaque:` is
   a reviewed table cell. A future transport whose disconnect string this project *does*
   author should be moved to registered codes rather than left opaque by inertia.
