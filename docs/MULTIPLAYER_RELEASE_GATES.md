# Multiplayer release gates: R1–R9 and G8 staging

This document records the adopted local tooling for release bundles R1–R9 and the G8
staging boundary. It is not a
ship verdict. A green parser, a ratchet pass, an example table, or an exit 2 must never
be relabelled as release evidence.

All commands below are valid with macOS Bash 3.2 and Python 3. Exit codes are uniform:
`0` means the requested check ran and passed, `1` means it ran and found a violation,
and `2` means it could not produce the requested verdict.

## R1: closed release-gate ledger

Run:

```sh
PYTHONDONTWRITEBYTECODE=1 python3 Tools/release/gate_ledger.py --summary
```

`Tools/release/release-gates.tsv` is a closed, fail-closed inventory. The parser rejects
header drift, unknown evidence/status values, malformed blockers, invalid verdict
sources, duplicate/invalid gate IDs, inconsistent adoption and blocker states, and
adopted runners that do not resolve. Its summary counts runnable, claim-capable gates;
that count is capability metadata, not proof that any runner passed.

Current inventory (2026-08-14): 70 gates: 37 `local-provable`, 16 `local-linux`, 6
`local-unity`, 7 `external`, and 4 `not-evidence`; 48 `ready`, 19 `proposed`, 2
`reporting`, and 1 `retired`. Twenty-one gates are blocked. Thirty-six are currently runnable and
claim-capable, but that number is explicitly not pass evidence.

The E2 decoder/attribution suite, E5 fixture orchestrator, and A2-009-enforced F1 structural
record are present and ready. E4 drives the target-build command seam and E8 now drives
the production `NetworkSessionController` shed/refuse/abort path. The v11 strip-clean
server preflight closed the tooling seam, so stale generic payload blockers are removed
from scale, capture, server-kill, and soak rows. Protocol v12 is now finalized and its
replacement server rebuild is in progress; the v11 bytes are not the shipping candidate.
Those gates still need their named adoption and Linux runs;
the render gate separately names its missing metric producer/reference run.
The operator-owned protocol-v12 transaction is finalized under token
`dd180cfd526c04e563b9aca3b3d31a3c10657e045dda7c830612244f2200c9bd`.
The exact adopted `version.registry`, `version.surface`, and `bw.schema` commands pass
and are independently bound in `Tools/release/evidence/v12.version-gates.json` (SHA-256
`b80f4a81fccc706d7ebb0a572f936a04265147995d0d563536e10c720c63b9d4`). The receipt
records E1 `18c56576ac53447d`, A2 `1520346cb6c3708c`, 451 surface lines, surface SHA
`1520346cb6c3708c31165ec8c3a7fd38b3e23f09ce4be6780110ae28dedb75d9`, and golden SHA
`a7e27bdf21f5db614a82f2d979d9aeb6afacd29e78e3464b3adb23d97327fd98`.

Reproduce that server-independent receipt from the finalized transaction journal with:

```sh
python3 Tools/release/capture_v12_version_gates.py \
  --promotion-token dd180cfd526c04e563b9aca3b3d31a3c10657e045dda7c830612244f2200c9bd \
  --evidence Tools/release/evidence/v12.version-gates.json
```

The writer refuses an unhashed, model, promoted-but-unfinalized, or mismatched journal
before executing the three exact gate commands.

## R2: dedicated-server stripping

Run the source and assembly ratchet:

```sh
bash Tools/release/check-server-strip.sh
```

Run the stronger zero-debt proof:

```sh
bash Tools/release/check-server-strip.sh --no-baseline
```

The default mode compares live findings with
`Tools/release/server-strip-baseline.tsv`. It prevents new debt but does not prove that
the §C1 boundary is clean. Only a zero exit from `--no-baseline` is a zero-violation
proof. A missing or malformed baseline never silently changes the mode; it exits 2.

Current source/assembly result (2026-08-14): both the ratchet and `--no-baseline` exit 0
with zero live violations. This is now a zero-tolerance source/asmdef proof rather than
only a no-regression result.

The adopted BuildReport parser has a digest-bound green finalized-v12 Unity MCP result.
BuildReport `760927c4d80a490ebd2d129153981703` succeeded with 0 errors / 40 build warnings
and recorded 125 shipped BuildReport files / 126 artifacts. The parser exits 0: the
exact closure contains six assemblies emitted and then pruned plus the retained
`UnityEngine.dll` compatibility facade, with zero forbidden live managed payload.

The same receipt records a 10-second Ubuntu launch ending in the expected timeout with
zero assembly-load or fatal errors. It also records 110 non-fatal presentation
serialization warnings from stripped client-only scene data. Those warnings are not
hidden or reclassified as clean scene-serialization evidence. The digest-bound receipt
is `Tools/release/evidence/strip.buildreport.json`.

The root-attribution validator now exercises its clean-report path against the same
GUID. It passes with zero forbidden payloads and zero root rows, meaning
`no-remaining-payload-debt`; its schema-only attribution remains fail-closed if debt
reappears. Its receipt is `Tools/release/evidence/strip.payload-roots.json`.

The shipped-artifact check is separate:

```sh
bash Tools/release/verify-server-elf.sh --server Builds/Linux64/TarsiegeServer
```

It requires a real Linux host, an ELF server artifact, `file`, `ldd`, and either
`readelf` or `objdump`. It inspects both the binary's `DT_NEEDED` entries and the
resolved dependency closure. Missing tools, unresolved libraries, malformed policy,
dynamic-section inspection failure, a non-ELF artifact, or execution on macOS exits 2.
Current finalized-v12 BuildReport `760927c4d80a490ebd2d129153981703` names
`Builds/Linux64/TarsiegeServer`, and `file(1)` identifies that artifact as an x86-64
GNU/Linux ELF. Its verifier passed in an Ubuntu 24.04 `linux/amd64` container with `ldd`
and `readelf`: zero forbidden and zero recorded native graphics or audio dependencies.
The digest-bound receipt is `Tools/release/evidence/strip.elf.json`. The managed and
native receipts bind the same build GUID, v12 promotion token, and native bytes and
independently pass their respective gates.

## R3: fleet compatibility and rollback

The fleet table records this complete §C8 compatibility tuple: protocol version,
protocol-surface fingerprint, wire-registry fingerprint, and content hash. Candidate
and recorded fleet artifacts must also resolve to locally readable files. The
example-only table is now named directly by blocker `no-recorded-fleet` rather than the
stale `no-server-build`. Protocol v12 is finalized and its fresh strip-clean server
receipts are green, but no real candidate/fleet tuple or compatible client row has been
recorded. These receipts do not authorize inventing deployment state, a content hash,
or a candidate/fleet row.

Validate table shape only:

```sh
bash Tools/release/version-gate.sh --validate
```

Check a recorded candidate against every recorded fleet row:

```sh
bash Tools/release/version-gate.sh --candidate path/to/candidate-version.tsv
```

Derive every client × server compatibility cell, or verify rollback closure:

```sh
python3 Tools/release/compat_matrix.py
python3 Tools/release/compat_matrix.py --rollback
```

`example` provenance is allowed only for shape validation and always prints `NO RELEASE
VERDICT`. Candidate, matrix, and rollback modes refuse example rows with exit 2. Remote
artifact URLs are not relabelled as locally verified or provider evidence. Rollback
chains must resolve within the same role, terminate without a cycle, preserve the full
compatibility tuple, move only to an artifact recorded no later than the current one,
and resolve every artifact locally.

Current result (2026-08-01): the two-row fleet table is shape-valid but contains zero
recorded rows and two examples. Shape validation exits 0 with `NO RELEASE VERDICT`;
candidate mode exits 2 because `candidate-version.tsv` is absent; matrix and rollback
modes exit 2 because examples cannot support a release verdict.

### Post-v12 native runner inputs

`Tools/scale/candidate_bind.py` is the shared fail-closed input seam for the adopted
`scale.connect` and `chaos.serverkill` runners. Neither has a v11 receipt. Each future
run requires all of the following from one post-v12 build family:

- executable Linux dedicated-server and standalone-client artifacts;
- a recorded candidate TSV whose artifact is that exact server, plus recorded fleet
  server/client rows with the same protocol/surface/registry/content tuple and the exact
  supplied client path;
- a native, non-fixture build attestation binding both executable hashes, the E4 driver,
  build log, test report, clean-console report, canonical content manifest, and wire
  registry; build/tests must be exit 0 and `console_clean` true;
- fresh green `strip.buildreport` and `strip.elf` receipts with the candidate build ID,
  both binding the supplied server hash and reporting zero forbidden findings; and
- for `scale.connect`, a Linux host with `tcpdump`, the closed eight-cell topology,
  reference-hardware JSON, preregistration, and enough time for all three repetitions;
  for `chaos.serverkill`, process-group signal support and retained traces/logs.

`scale.connect` passes only after all 8 topology cells x 3 repetitions are native and
every declared process connected. It explicitly makes no frame-time or bandwidth claim.
`chaos.serverkill` waits for a real client connection, kills the server process group,
and passes only when the production B1 analyzer refuses the truncated trace for missing
`session_end`, no finalized `native-evidence.json` or temporary survives, and console
policy remains clean.

`bw.capture.quiet` is now adopted on the same binding. Its closed topology adds only
`quiet-c01` (one standalone client, zero impairment, three 600-second repetitions), and
the driver passes the distinct `quiet-v1` selector instead of reusing movement profile
`scale-v1`. Native evidence must echo that selector. The E2 analyzer requires the real
tcpdump sidecar naming the `any` interface, exact server-port BPF and dedicated-server
capture point, exact capture hash, no synthetic frame/provenance, no snaplen loss or
decoder finding, exact byte reconciliation, known direction for every directional byte,
at least 600 seconds, and at least one packet. Its receipt exposes mean directional
`bytes_per_s` plus each repetition's capture and sidecar digests. It remains blocked until the real post-v12 recorded
client/server bundle and Linux captures exist; no v11 receipt was created.

`bw.capture.traversal` now has the Tools half of the same contract: the only selected
row is `traversal-c64` (64 standalone clients, zero impairment, three 600-second
repetitions), the only accepted selector is `traversal-v1`, and every client trace must
echo one target-emitted `load_profile_active` event naming both that profile and the
condition. The analyzer additionally requires zero unattributed bytes, reconciles every
message type's gross bytes to net plus retransmitted bytes, requires the same non-empty
type set in all repetitions, and reports mean and peak gross/net bytes per second per type with
the exact capture/sidecar hashes.

The live runtime now accepts only the closed profile/condition pairs declared by the
native runner. `quiet-v1` emits no movement, look, action, or weapon intent;
`traversal-v1` emits deterministic movement/look/jet/ski intent with fire and weapon
switching disabled. A standalone target records exactly one registered
`load_profile_active(profile,condition,client_index,seed)` event after successful
configuration. Unity job `127376d560d34a9690408c86a4544a9d` passed the focused
EditMode contract 30/30 with a clean compile and console.

The traversal runner remains deliberately blocked on `no-netcode-framing-type-map`.
`Tools/wire/schema/framing.tsv` still marks live NGO framing and the
runtime `MessageType` map unproven, while the declared Tarsiege frame is not emitted by
any build. Therefore no current native capture can honestly satisfy complete per-type
attribution. The remaining functional seam is a runtime-emitted NGO framing/type map
consumed by the decoder. No native traversal receipt was created.

### Post-D9 Unity evidence plan

Three rows previously shared the coarse `no-macos-runner` blocker, but they do not need
the same execution environment:

- `version.contenthash`: the adopted Tools-only verifier is now
  `python3 Tools/release/verify-contenthash-repro.py --left
  Artifacts/release-input/contenthash/checkout-a.json --right
  Artifacts/release-input/contenthash/checkout-b.json`. The release receipt invocation
  appends `--evidence Tools/release/evidence/version.contenthash.json`. It requires two production JSON
  emissions from distinct live Git roots and run IDs; validates both roots' live HEAD,
  tree, and empty status; and compares commit, Unity version, manifest format, entry
  count, and content hash before atomically writing a digest-bound receipt. Fixture mode
  cannot write evidence. The existing C4 and D9 EditMode fixtures prove same-process
  determinism, exact inventory coverage, sensitivity, and fail-closed behavior, but
  they do not emit a candidate hash. Run the exact filters
  `Tarsiege.Tests.Lifecycle.C4CanonicalManifestTests` (8),
  `Tarsiege.Tests.Lifecycle.D9MapColliderCanonicalContentTests` (10),
  `Tarsiege.Tests.Lifecycle.D9NetworkPrefabCanonicalContentTests` (11), and
  `Tarsiege.Tests.Lifecycle.D9MapInitialPopulationContentTests` (3) through the
  connected Editor and assert all 32 tests were discovered as a preflight. Unity MCP job
  `81a2444c8553402e9eaa869e1a60ccd0` passed all 32 on 2026-08-14 with zero failures or
  skips. The Unity-side emitter now exists at exact method
  `Tarsiege.EditorBuild.ContentHashEvidenceEmitter.Emit`; run it sequentially against two
  isolated clean checkouts of the same commit and Unity version, writing each JSON outside
  its checkout, then invoke the adopted verifier command above while both roots still
  exist. This does not intrinsically require hosted CI; it does require clean-tree
  executions that one long-running dirty Editor session cannot supply.

  **ATTEMPTED 2026-08-15, REFUSED TWICE — and the refusals are the finding.** Two detached
  worktrees of `f8f2e43f` were created clean (`git status --porcelain` empty in both), the
  32-test preflight passed exactly 32/32, and the emitter still refused, because **Unity's
  own first import dirties the checkout it is being asked to certify**. Two independent
  causes, in order:

  1. `Assets/UniversalRenderPipelineGlobalSettings.asset` — the first import **empties
     `m_RuntimeSettings.m_List`**, fifteen `rid` entries to `[]`, with `m_AssetVersion: 10`
     unchanged. It is a one-time migration: restoring the file and re-running against the
     now-warm `Library/` does not reproduce it. A fresh checkout hits it every time, so it
     recurs once per checkout — which is exactly what this gate needs two of. **This is not
     a gate defect and must not be fixed by relaxing the cleanliness check.** It is a live
     render-pipeline question — a committed URP settings asset that this Unity silently
     rewrites — and it belongs to the project owner, not to a release-evidence lane.
  2. `Assets/Settings/LUTs.meta` was never committed, while every PNG inside
     `Assets/Settings/LUTs/` and every one of their `.meta` files is tracked. Unity requires
     a folder `.meta`, so each fresh checkout generated one — with a **different random
     GUID** each time (`82227824…` in the working tree, `1445d27a…` in the new worktree).
     That is GUID instability across clones, independent of this gate. **Fixed** by
     committing the folder meta at the working tree's existing GUID.

  With (2) fixed, (1) alone still blocks `version.contenthash`, and it needs an owner
  decision rather than a workaround.
- `scale.render`: `Tools/scale/orchestrate.py` deliberately writes an empty
  `scale-inputs.json`, all checked-in topology rows are co-tenanted and
  `render_eligible=false`, and no analyzer currently converts `FrameBudgetMonitor`
  output into the evidence envelope. The connected Editor can compile and preflight
  that component, but cannot establish the gate. Closing it requires a standalone
  client on named non-co-tenanted reference hardware, 63 remote peers, 1080p High, the
  preregistered window/warm-up/outlier declaration, and a producer for
  `client_render_ms_p95` in `RUN_DIR/scale-inputs.json` beside the bound
  `RUN_DIR/manifest.json`. The final current report command is
  `python3 Tools/evidence/scale_report.py RUN_DIR --format json`. Hosted CI alone is
  not a substitute for that reference run.
- `ci.consoleevidence`: local MCP console inspection is a useful preflight only. The
  authoritative input is the clean `Artifacts/ci/editmode.log` uploaded by the
  self-hosted macOS `build` job in `.github/workflows/multiplayer.yml`. The Ubuntu
  `a2-evidence` job must run:

  ```sh
  Tools/check-simulation-boundary.sh --evidence-log Artifacts/ci/editmode.log --require-evidence
  ```

  First calibrate the warning counts from a green clean job and remove
  `continue-on-error`. This gate genuinely requires the hosted workflow and an
  available licensed macOS runner.

The exact `version.contenthash` capture order, once two isolated clean checkouts are
available, is:

```sh
set -euo pipefail

coordinator="$(pwd -P)"
candidate_commit="$(git rev-parse HEAD)"
checkout_parent="$(mktemp -d -t tarsiege-contenthash)"
checkout_a="$checkout_parent/checkout-a"
checkout_b="$checkout_parent/checkout-b"
unity_version="$(awk '/^m_EditorVersion:/ { print $2; exit }' ProjectSettings/ProjectVersion.txt)"
unity_editor="/Applications/Unity/Hub/Editor/$unity_version/Unity.app/Contents/MacOS/Unity"

git worktree add --detach "$checkout_a" "$candidate_commit"
git worktree add --detach "$checkout_b" "$candidate_commit"
mkdir -p "$coordinator/Artifacts/release-input/contenthash"

"$unity_editor" -batchmode -nographics -projectPath "$checkout_a" \
  -executeMethod Tarsiege.EditorBuild.ContentHashEvidenceEmitter.Emit \
  -contentHashEvidenceOut "$coordinator/Artifacts/release-input/contenthash/checkout-a.json" \
  -logFile "$coordinator/Artifacts/release-input/contenthash/checkout-a.log" \
  -quit

"$unity_editor" -batchmode -nographics -projectPath "$checkout_b" \
  -executeMethod Tarsiege.EditorBuild.ContentHashEvidenceEmitter.Emit \
  -contentHashEvidenceOut "$coordinator/Artifacts/release-input/contenthash/checkout-b.json" \
  -logFile "$coordinator/Artifacts/release-input/contenthash/checkout-b.log" \
  -quit

test -s "$coordinator/Artifacts/release-input/contenthash/checkout-a.json"
test -s "$coordinator/Artifacts/release-input/contenthash/checkout-b.json"

python3 Tools/release/verify-contenthash-repro.py \
  --left Artifacts/release-input/contenthash/checkout-a.json \
  --right Artifacts/release-input/contenthash/checkout-b.json \
  --evidence Tools/release/evidence/version.contenthash.json
```

Keep both worktrees present until verification finishes. Only after exit 0 should the
receipt file's SHA-256 and timestamp be appended to `release-evidence.tsv`; the verifier
never edits the evidence ledger itself.

## Regression suite

Run all planted fail-open and positive-path tests with:

```sh
PYTHONDONTWRITEBYTECODE=1 python3 -m unittest discover -s Tools/release -p 'test_*.py'
bash -n Tools/release/check-server-strip.sh Tools/release/verify-server-elf.sh Tools/release/version-gate.sh
```

The suite plants malformed ledgers and policies, missing runners/baselines/artifacts,
assembly graph defects, source violations, ELF dependencies and tool failures, example
provenance, version mismatches, incomplete matrices, broken rollback targets, cycles,
remote artifacts, secret/account leakage, stale allowlists, retention overflow, runbook
drift, workflow path filters, evidence-class promotion, and partial staging output. Its
success proves the tools behave as specified; it does not
prove that the project is ready to ship.

## R4–R7: services, security, and local chaos contracts

The discovery and provider-independent identity suites are adopted release gates. They
cover bounded parsing, TTL-on-read, compatibility filtering, token issue/validation,
expiry, revocation, approval ordering, opaque match slots, stale authority, and injected
clock skew. They do not prove internet reachability or real-provider semantics; those
remain `external` rows.

Run the closed security scope and package-dependency checks:

```sh
python3 Tools/release/security_scope.py
python3 Tools/release/security_scope.py --deps
```

Run tracked-source and candidate-artifact hygiene:

```sh
python3 Tools/release/artifact_hygiene.py --tree
python3 Tools/release/artifact_hygiene.py --artifacts Artifacts/release-input
```

The scanner reports detector names and paths, never matched values. Exact exceptions are
closed in `artifact-hygiene-allowlist.tsv`, and a stale exception fails.

`chaos.registry` is now an adopted `local-unity` gate. Unity MCP job
`8040263a46344f0d9a430220dae74e03` passed the exact focused EditMode test 1/1: the real
`RegistryBrowserClient.FetchServers` coroutine queried a refused loopback endpoint and
returned an empty list plus an error, while a persisted `ServerBookmarkStore`
direct-connect bookmark and its file bytes remained unchanged. The digest-checked local
receipt is `Tools/release/evidence/chaos.registry.json`; this proves the client fallback,
not public-registry reachability.

D7's production admission seam is locally proven at its current ceiling.
`NetworkPlayerOwnership` now implements `ILateJoinBaselineSource` and reports completion
only after the currently sent full baseline is acknowledged; tick zero is valid when the
positive sent/acknowledged facts are present, and recovery invalidates the old
acknowledgement. Unity MCP EditMode job `76a0ce…` passed 23/23 and PlayMode job
`447b703…` passed 1/1 with clean compilation and console. The PlayMode proof confirms
that an approved connection remains playerless before authoritative admission. This does
not activate D7 for shipping: the complete content approval is a v12 transaction and has
not been approved. Consequently `bw.capture.latejoin` remains blocked and has no receipt;
these Unity tests are behavior evidence, not a native byte-rate capture.

## R8: runbooks and retention

`docs/MULTIPLAYER_RELEASE_RUNBOOK.md` carries one exact command and an operational
response for every adopted verdict-bearing local gate. Validate command resolution and
closed ledger coverage with:

```sh
python3 Tools/release/runbook_lint.py
python3 Tools/release/runbook_lint.py --gates
python3 Tools/release/artifact_hygiene.py --retention
```

Retention classification is read-only: it reports pruning eligibility and fails when a
file has no rule or the artifact tree exceeds its byte cap. It does not delete evidence.

## R9: CI enforcement and evidence audit

`.github/workflows/release-gates.yml` runs on every push and pull request without path
filters. `run_local_gates.py` selects adopted, unblocked, verdict-bearing
`local-provable` rows directly from the ledger and deduplicates identical commands. The
workflow contract itself is locally checked:

```sh
python3 Tools/release/run_local_gates.py --check-workflow
python3 Tools/release/run_local_gates.py --ci
```

Evidence receipts live in `Tools/release/release-evidence.tsv`. The class audit verifies
local paths and SHA-256 digests for local runs, HTTPS attestations for external evidence,
and forbids receipts for `not-evidence` gates:

```sh
python3 Tools/release/phase_g_audit.py
python3 Tools/release/phase_g_audit.py --ship
python3 Tools/release/ship_gap_report.py
```

The receipt table now contains digest-checked passes for every currently runnable,
adopted claim-capable gate: 33 `local-provable` gates selected from the ledger, the
focused `local-unity` `chaos.registry` and `strip.buildreport` gates, and the Linux
`strip.elf` gate. The aggregate local execution preserved the
complete stdout/stderr plus their digests for 20 deduplicated commands in
`Tools/release/evidence/g8.local-gates.json` (SHA-256
`dee3754d5d5b3e0ca9bf8bf3ee2cb6d55a4b6f034bad688a05cbaa35af8aa9b7`).

`--ship` still exits 1, now only for genuinely blocked or reporting rows. The exact
machine-readable remainder is `Tools/release/evidence/g8.ship-gaps.json`: 23 locally
actionable gaps and 7 external gaps (SHA-256
`be652ce226045382be36d07ce22bce7e81a8e479dc58c01d3952b1441d8a28c5`).
The generic `no-server-build` and `no-linux-host`
buckets are empty, and `server-payload-not-stripped` is also empty. Thirteen Linux gates
are clear of that payload blocker but still need run receipts: six bandwidth captures,
five scale gates, `chaos.serverkill`, and `audit.soak`. `scale.connect` and
`chaos.serverkill`, `bw.capture.quiet`, and `bw.capture.traversal` now have adopted
post-v12 candidate-binding runners; the other nine remain proposed. Together with `stage.image` and the three
version gates, seven gates now
wait directly on recorded fleet rows. One gate each waits on clean Unity content-hash emissions,
a render-metric producer/reference run, a hosted macOS console-evidence run, a
compressed-counter build, a chaos-injection build, and completion of the evidence set.
The traversal capture's target profile/condition echo is implemented and proven locally;
the gate now waits only on a live NGO framing/message-type map.
Externally, four depend on hosting, and one each on
identity, signing, and real-player authority. The commercial anti-cheat provider row is
retired, not waived: ADR-0009 R5 explicitly excludes EAC/BattlEye from the selected
community-server launch posture. A later distribution decision must add a new external
gate rather than silently reviving the superseded requirement.
These receipts cannot substitute for those missing results; the refusal is the correct
current verdict.

### External completion audit

The selected launch posture retires no additional external gate. ADR-0009 removes the
commercial client anti-cheat dependency, but it does not waive public reachability,
identity, real-network behavior, deployment, public multiplayer validation, or honest
capacity/cost evidence. An undecided distribution target also cannot be treated as an
explicit decision to ship unsigned. The seven remaining external rows therefore stay
red until the smallest authority-bearing action below is recorded:

| Gate | Binding source | Smallest external action and authority | Decision |
| --- | --- | --- | --- |
| `registry.reachability` | G1 discovery contract, `DISCOVERY_PROTOCOL.md` §9, ADR-0009 community-server posture | A registry/TLS operator advertises one dedicated server; a client on an independently routed network dials it while registry, client, and server timestamps are retained. | Required: community listing still has to be reachable across real NAT/firewall/PMTU conditions. |
| `identity.provider` | G2 and `IDENTITY_BOUNDARY.md` (`PRODUCTION_READY=false`) | The owner selects one production identity authority and demonstrates real issuance, asymmetric verification/key rotation, expiry, revocation, ban propagation, and TLS. | Required: Steamworks, EOS, or UGS is a choice, not a requirement to procure all three; ADR-0009 preserves privileged credential boundaries. |
| `scale.realnetwork` | Execution-map §9 real-network release evidence | Operators provide two independently routed real hosts and retain named route/hardware provenance, synchronized traces, and packet capture under real RTT, jitter, loss, reordering, and asymmetry. | Required: simulated impairment cannot prove internet distributions and already carries a local CPU-confound risk. |
| `sec.signing` | Execution-map §10.8 client distribution | Product/distribution authority selects the launch channels; each selected channel's signing, notarization, or store identity then verifies its actual client artifact. | Required but conditional on the selected channels; no current ADR explicitly excludes signing, and the gate does not require Apple and Windows simultaneously. |
| `stage.deploy` | G8 and ADR-0009 community operation | A provider or community operator pushes one digest-bound image to a TLS-protected registry/host and proves that exact candidate is running in the recorded reachable fleet. | Required: ADR-0009 makes paid central hosting optional, not real deployment optional. |
| `audit.publicsoak` | Execution-map §9 sustained public soak | A coordinator runs the candidate with external players across named hardware, drivers, locales, and networks and retains the build/run manifests. | Required: ADR-0009 delays public spectators, not public multiplayer validation. |
| `audit.cost` | G10 and `COST_MODEL.md` | The selected operator/provider supplies authoritative prices or bills plus measured capacity/egress, then exercises a real autoscaling group under join churn. | Required for the shipping capacity/cost claim: community operation changes who supplies facts, not whether facts are needed. |

No remote state was changed during this audit. Any later posture that removes one of
these requirements needs an explicit superseding decision; absence of credentials,
provider selection, or a platform decision is a blocker, not evidence of non-applicability.

The dependency order is explicit. The operator-owned v12 transaction and its fresh
strip-clean server receipts are complete. The remaining order is:

1. Produce the exact finalized-v12 client and emitted content hash that belong to the
   strip-clean server build; example rows remain non-evidence.
2. From that v12 clean baseline, build the compressed-counter and
   overrun-injection variants
   rather than treating the ordinary ELF as either special artifact.
3. Run scale/capture/chaos and soak work on Linux. The current ELF closure is already
   digest-bound green; repeat it after any payload-changing rebuild rather than treating
   the current receipt as proof for new bytes.
4. Record candidate/fleet/rollback rows only from real compatible client/server
   artifacts and an emitted content hash, then run the version/fleet and image gates.

## G8: deterministic staging, not deployment

`stage_release.py` checks the complete candidate/fleet tuple plus green G1/G2 Unity
contract results, refuses symlinks and partial overwrite, and writes a deterministic
server archive and digest manifest. `.github/workflows/release.yml` additionally scans
the candidate, verifies the real ELF dependency closure, passes build/protocol/content
values into OCI labels, builds the unprivileged shipping image, and uploads the stage.

The exact local runners were executed on 2026-08-14. The current release suite passed
187/187 and
supports the separate `stage.bundle` and `stage.determinism` receipts; the workflow
contract check also passed and supports `stage.workflow`. Their digest-checked reports
are under `Tools/release/evidence/`. They prove deterministic staging behavior and the
checked-in workflow shape, not a hosted workflow execution.

The staging workflow deliberately contains no push or deployment command. Registry and
hosting credentials, TLS, a reachable recorded fleet, provider identity, signing and
notarization, real-player soak, and provider-priced cost evidence remain external G8
blockers. No local fixture substitutes for them.

`stage.image` now has an adopted fail-closed runner,
`Tools/release/stage_image.py`. It requires managed and native strip receipts to bind the
same build GUID and exact server bytes, validates the candidate/fleet tuple and green
G1/G2 Unity XML, builds the deterministic stage plus Docker image, and verifies all five
OCI compatibility labels before writing evidence. The finalized-v12 strip receipts are
now green, but the image gate still needs a real candidate/fleet tuple and the exact `DiscoveryProtocolTests` plus
`IdentityApprovalTests` XML. The gate is blocked by `no-recorded-fleet`; no v11 image is
registered as the shipping candidate.

The read-only `Tools/release/remote_truth.py` audit replaces the stale “no remote” claim
with exact current facts. `origin` is the private GitHub repository
`uptuse/Tarsiege-URP`; it is reachable, authenticated `gh` access works, and both remote
HEAD and the repository default name resolve to `master` at
`214fe271608b650a7815be44c6050e990c3613d0`.

The hosted state is not green. GitHub lists only `boundary.yml` and `multiplayer.yml` as
active; the locally checked `release-gates.yml` and `release.yml` are absent from the
hosted default branch. All five workflow runs returned by the audit are non-passing
(three failures, two cancellations). The branch API reports `master` as unprotected,
while the detailed classic-protection and rulesets endpoints both return HTTP 403 with
the private-repository plan message. That means detailed protection is not visible and
must not be inferred; it does not turn the observable `protected=false` into pass
evidence. The exact reporting-only snapshot is
`Tools/release/evidence/g8.remote-truth.json`. No remote state was changed.

The latest failed logs also name concrete local work. Boundary run `31802800139` exited
2 because MSBuild could not find the analyzer project (`MSB1009`); multiplayer run
`31802800140` failed A2-005 on a stale `SpinfusorBE.asset` manifest entry, after which
the Linux build/smoke jobs were cancelled. These are historical hosted results for the
remote commit, not claims about the current dirty worktree, but a new hosted run must
replace them before remote enforcement can be called green.
