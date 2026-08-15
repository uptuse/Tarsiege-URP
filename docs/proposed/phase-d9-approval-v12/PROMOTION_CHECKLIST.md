# Live-v11 audit and exact v12 promotion checklist

Status: **non-authoritative audit snapshot, 2026-08-14**. This file does not approve,
apply, or claim protocol v12. It records what a future operator transaction must prove
after the D7, `NetworkPlayerOwnership`, baseline-snapshot, and frozen-v11 changes. Every
hash below must be re-read after the active D9 lane stops writing; it is a drift detector,
not permission to copy the proposed apply script into `Tools/session`.

## Current verdict

The proposed text model remains internally consistent:

```sh
bash docs/proposed/phase-d9-approval-v12/verify-proposal.sh
# 14 tests, all pass; temporary model only
```

The live predecessor also matches the proposal's semantic v11 anchors:

| Anchor | Observed live value |
| --- | --- |
| `SimulationProtocol.Version` and test pin | `11` |
| A2 surface | 451 lines; SHA-256 `ecd1edf1bf541ac5a3a94e678a3e16a1dcc453661215b56008664bb4fececb8c` |
| A2 history tail | `11 / ecd1edf1bf541ac5 / 1d5a3098a6a8424db28e2cca888e59442c4c25b7ce37f83f8bbcb8435c56b8d7` |
| protocol golden | SHA-256 `1d5a3098a6a8424db28e2cca888e59442c4c25b7ce37f83f8bbcb8435c56b8d7` |
| E1 fingerprint/history tail | `11 / c1476b95fa28e0c2` |
| `content_hash_mismatch` | still `planned`, as required before activation |
| Heavy armour negative-control input | `mass: 130` |

This is **not promotion-ready**. Runtime activation, lifecycle ownership, a real guarded
operator script, Unity evidence, and the strengthened native matrix below are still
missing. No v12 row exists or should exist yet.

## Stale or incomplete assumptions found

1. `BUNDLE_PLAN.md` says it was derived before v11 was applied. That is historical now:
   v11 is live and green. The candidate numeric A2/E1/golden values still reproduce,
   but the future operator must start from the live v11 files, not from the normalizer's
   synthetic predecessor.
2. `overlays/model-v11-pins.sha256` is a **model pin manifest**, not a live transaction
   pin manifest. In particular, it pins modeled `protocol-history.tsv` SHA-256
   `02c58c101abbc3ca047834f8988f19030cbeab9bcea0ed72017735cbc4f5d422`,
   while the real frozen history file is
   `61a7c88297082ed5666fb96867564ba7da1c2a80231dedbecffe986af6f2ec69`.
   The semantic tail is identical, but a real atomic writer must pin the actual bytes.
3. Section 4.1 formerly said to introduce `SessionContentSnapshot`; it has already
   landed. `SandboxSimulationSessionInstaller` consumes it, but its current teardown
   reset makes the installer an independent lifetime authority. Promotion must instead
   make `NetworkSessionController` consume the same instance before NGO starts and be
   the sole production logical-session owner. Installer teardown becomes consumer-only
   and must not reset the snapshot.
4. Controller ownership needs an expected-identity release, not an unconditional reset.
   Start failure, ordinary disconnect, retry exhaustion, explicit shutdown,
   server-overrun shutdown, and component destruction must converge on one idempotent
   terminal path. A bounded transient retry retains the snapshot; a terminal path
   releases it only after NGO and the installer are inert. A stale controller must not
   be able to reset a newer session.
5. The 34-byte codec seam exists, but production still intentionally selects the
   two-byte API: `PayloadBytes = 2`, parameterless `BuildLocalPayload()`,
   `Decide(byte[])`, and the controller's temporary size guard are all live. Promotion
   must switch and narrow those APIs atomically; the current seam is mechanism proof,
   not activation.
6. D7 is no longer merely a future controller consumer. `NetworkPlayerOwnership`
   implements `ILateJoinBaselineSource`, `BaselineSnapshotSendSystem` polls positive
   acknowledgement of the current full baseline, tick zero is valid, and recovery
   invalidates prior acknowledgement. These files and tests are now transaction inputs
   and must be pinned by the real script.
7. The proposed A/A, A/B, B/A, B/B process plan does not by itself exercise that new D7
   truth seam. Its first matching client may activate with an empty visible-source set.
   Before accepting native evidence, each cross-build server must first keep a matching
   incumbent player active; the post-rejection matching recovery client must then join
   mid-course, receive the incumbent's full baseline, acknowledge the **current** tick,
   and only afterward emit `late_join_activated`. A positive cell without an incumbent
   is insufficient D7 evidence.
8. Current release receipts for `version.registry`, `version.surface`, and `bw.schema`
   prove v11. A real v12 transaction necessarily invalidates and must rerun all three.
   `version.contenthash` still lacks two independent clean-checkout emissions;
   `version.fleet`, `version.compat`, and `version.rollback` still lack a recorded
   candidate/fleet; `bw.capture.latejoin` still needs a v12-approved, strip-clean native
   build and Linux capture. None is closed by the proposal model.
9. `strip.buildreport` remains red on four managed URP/audio payloads. This is orthogonal
   to the v12 schema decision but blocks treating a v12 build as the shipping image.

## Observed runtime/test pins to replace after D9 quiesces

These are the exact live bytes observed during this audit. A future preflight must
generate its own reviewed manifest and refuse on any difference; it must not silently
rewrite this table to match whatever is present.

| File | SHA-256 observed |
| --- | --- |
| `Assets/Scripts/Networking/Bootstrap/ConnectionApprovalGate.cs` | `304294b2beba435b11c7c7c115da538eabffb00148ee288048f134d5a8dd9c7b` |
| `Assets/Scripts/Networking/Bootstrap/NetworkSessionController.cs` | `9fb0945b62ea075b87506f47542afc7db5a4fb29c1184a0741434e86d0b346a5` |
| `Assets/Scripts/Networking/Bootstrap/LateJoinAdmission.cs` | `c786856f493f59fd572610a46275cf6066c9deaeea9861d31e927873fe881383` |
| `Assets/Scripts/Networking/Simulation/SessionContentSnapshot.cs` | `d85675cd03c804221a5ab8fe19f850e6db79f74db10752456d977c86a558049c` |
| `Assets/Scripts/Networking/Simulation/SandboxSimulationSessionInstaller.cs` | `27635cb13c531f4ffb3266421c67455c8f25c3809d0f59b856612c7f78be8af0` |
| `Assets/Scripts/Networking/Simulation/BaselineSnapshotSendSystem.cs` | `edbe6d03ca813bcf085797de457aebeed78cacdacb46d50991fc55ad1d963204` |
| `Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs` | `9b19868d99d192092c2e9692232cef36b6c45859ab7a5a84c436dee945fe9c70` |
| `Assets/Tests/EditMode/Networking/ConnectionApprovalGateTests.cs` | `d563c0a5e2bcab1508153e06291bce56700c0a3234ff84a108d0f7927fd4e84c` |
| `Assets/Tests/EditMode/Networking/SessionContentSnapshotTests.cs` | `943cba47eb0968a811fbc79295a0e49eeadca31ca52a226071a3e82ed5e54869` |
| `Assets/Tests/EditMode/Networking/LateJoinAdmissionTests.cs` | `a5578c558f81f1978bdb1bc147bd28c8e3db0b4001785438d3883b4dcd134ee5` |
| `Assets/Tests/EditMode/Networking/D7BaselineTruthTests.cs` | `af98332db8163bc8ff182757a099e81cfcd962628c17d70396d8089ad6e74522` |
| `Assets/Tests/PlayMode/D7ProductionAdmissionPlayModeTests.cs` | `bf8a1b2081220c6bfee0c36d320456041366f280d206df618447afb21b897749` |
| `Assets/Resources/Data/Armors/Heavy.asset` | `33a0b952481593477d6966b05149a45e18716c5e0079d72bc672c915e4a1e13b` |

The real pin set must also include every governed file already listed by section 1,
both history files, both generated views used for byte-identical comparisons, the
canonical-manifest source/generator and generated artifacts, all five D9/C4 test files,
and the future operator script itself.

## Exact promotion checklist

### A. Quiesce and prove the predecessor

- [ ] D9 releases the Editor and declares its live runtime/generated artifacts stable.
- [ ] Record `git status --short` and a SHA-256 manifest for every read/write input.
- [ ] Run, without writing governed files:

  ```sh
  Tools/check-simulation-boundary.sh --print-surface > /tmp/d9-v12-live-surface.txt
  test "$(wc -l < /tmp/d9-v12-live-surface.txt | tr -d ' ')" = 451
  test "$(shasum -a 256 /tmp/d9-v12-live-surface.txt | awk '{print $1}')" = \
    ecd1edf1bf541ac5a3a94e678a3e16a1dcc453661215b56008664bb4fececb8c
  test "$(shasum -a 256 Tools/boundary/a2/golden/protocol-vectors.tsv | awk '{print $1}')" = \
    1d5a3098a6a8424db28e2cca888e59442c4c25b7ce37f83f8bbcb8435c56b8d7
  Tools/wire/schema.py
  Tools/wire/schema.py --print-fingerprint | grep -Fx c1476b95fa28e0c2
  bash docs/proposed/phase-d9-approval-v12/verify-proposal.sh
  python3 -m unittest discover -s Tools/wire -p 'test_*.py'
  python3 Tools/release/gate_ledger.py --format text
  ```

- [ ] Verify the actual A2 and E1 history tails are the exact v11 rows; do not accept a
  matching fingerprint elsewhere in either file.
- [ ] Verify `content_hash_mismatch` is still `planned`, the controller still uses the
  two-byte path, and no v12 history/golden/registry row is present before the transaction.

### B. Close runtime activation before any history write

- [ ] Make `NetworkSessionController` the sole production logical-session snapshot
  owner. Remove installer-owned reset; the installer only consumes the controller's
  frozen instance.
- [ ] Cache the exact manifest instance and encoded payload once after `CanStart` and
  before NGO start. Bind outgoing data, approval, and composition to that instance.
- [ ] Make 34 bytes the only production-selectable path and remove the controller's
  `PayloadBytes == HashOffset + 32` guard; add content approval unconditionally only
  after the exact version+hash decision passes.
- [ ] Add expected-identity snapshot release. Reserve unconditional reset for subsystem
  or test isolation so a stale controller cannot clear a later session.
- [ ] Prove construction failure calls no NGO `Start*` and leaves no frozen snapshot;
  prove NGO start returning false uses the common terminal cleanup and ends `Failed`.
- [ ] Prove all roles and the bounded retry reuse one snapshot/payload. Transient retry
  retains ownership; exhaustion and non-retry disconnect are terminal.
- [ ] Make explicit shutdown, overrun shutdown, disable/destruction, and repeated
  shutdown converge on one idempotent terminal operation. The operation waits for NGO
  to become inert, clears callbacks/connection data, tears down the installer, performs
  expected-identity reset, clears controller state, and only then publishes
  `Offline`/`Failed`.
- [ ] Fix the `Shutdown()` early return so an `Offline` state cannot hide a pending
  retry or owned snapshot. Ensure `OnDisable`/`OnDestroy` cannot cancel a coroutine and
  strand the logical session.
- [ ] Preserve D7 ordering: content approval is one fact only; player spawn still waits
  for scene readiness plus positive current-full-baseline acknowledgement.
- [ ] Add tests for tick-zero acknowledgement, stale acknowledgement after recovery,
  rejected-client absence from D7/baseline/spawn, and a mid-course positive join with a
  real incumbent baseline source.

#### B.1 Required lifecycle test matrix

- [ ] `RepeatedSessionTests.FiveSessionCycles_LeaveNoSessionShellResidue`: controller
  and installer share one instance per cycle; the next cycle uses a distinct instance.
- [ ] `ShutdownDuringStarting_IsSafe` and `ShutdownTwice_IsIdempotent`: release exactly
  once through the common terminal path.
- [ ] Host/client/server preparation: one factory call and one byte-identical cached
  34-byte payload used by outgoing data and approval.
- [ ] Initial retry: same manifest/payload on each attempt, no rebuild, one release on
  exhaustion.
- [ ] Factory failure: no NGO start and no frozen snapshot. NGO-start false: release,
  `Failed`, and a subsequent session can build.
- [ ] Ordinary non-retry disconnect: terminal release. Approval callback and
  `ConnectionData` must be cleared before release.
- [ ] Extend
  `E8AuthoritativeOverrunPlayModeTests.ControllerWiresRefusalAbortAndTransportShutdown`
  to prove release after `Offline` and a subsequent new session.
- [ ] Component destruction: destroying a connected controller root hard-terminalizes,
  releases once, and permits a subsequent snapshot.
- [ ] Invert
  `SessionContentSnapshotTests.ExplicitInstallerTeardownResetsOnlyAfterTheBoundHostIsGone`:
  installer teardown must not reset controller-owned content.
- [ ] Add stale-owner coverage: expected-identity reset refuses an old manifest and
  leaves the current session intact.
- [ ] Extend the snapshot source test so the controller, not only the installer, is a
  consumer of the exact frozen instance.

### C. Unity MCP preflight

After compilation and a clean console, run these exact filters and require every test
to be discovered, with zero failure/skip:

```text
Tarsiege.Tests.D6BaselineCodecTests
Tarsiege.Tests.Lifecycle.C4CanonicalManifestTests
Tarsiege.Tests.Lifecycle.D9MapColliderCanonicalContentTests
Tarsiege.Tests.Lifecycle.D9MapInitialPopulationContentTests
Tarsiege.Tests.Lifecycle.D9NetworkPrefabCanonicalContentTests
Tarsiege.Tests.Networking.ConnectionApprovalGateTests
Tarsiege.Tests.Networking.SessionContentSnapshotTests
Tarsiege.Tests.Networking.LateJoinAdmissionTests
Tarsiege.Tests.Networking.D7BaselineTruthTests
Tarsiege.Tests.Networking.D7ProductionAdmissionPlayModeTests
```

The last filter is PlayMode; the others are EditMode. Also rerun the D6 protocol-golden
filter used for the frozen-v11 receipt. A green local test is a precondition, not
permission to append history.

### D. Apply one guarded operator transaction

- [ ] Create a new real script under the operator-owned transaction lane. It must refuse
  the repository unless every reviewed live pin and predecessor invariant matches.
- [ ] Make runtime selection, version/test pin, E1 parser/layout/fields/vector, golden,
  reason flip, and both append-only history rows one rollback-capable transaction.
- [ ] Require exact modeled postconditions: A2 `1520346cb6c3708c`, 451 lines, full SHA
  `1520346cb6c3708c31165ec8c3a7fd38b3e23f09ce4be6780110ae28dedb75d9`;
  E1 `18c56576ac53447d`; golden SHA
  `a7e27bdf21f5db614a82f2d979d9aeb6afacd29e78e3464b3adb23d97327fd98`;
  sentinel bytes
  `34120102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f20`.
- [ ] Rerun A2, E1, wire, release, Unity compile/console, and the exact Unity filters
  after the write. Roll back every governed byte on any failure.

### E. Produce evidence after promotion, never before

- [ ] Build isolated A/B v12 client+server families through Unity MCP.
- [ ] Strengthen the matrix so every cross-build server has a matching incumbent before
  mismatch/recovery; require the recovery join's current-baseline ack before activation.
- [ ] Retain build reports, exact payloads/hashes, traces, process exits, incumbent and
  recovery IDs, baseline send/ack ticks, and machine verdicts.
- [ ] Run two independent clean-checkout content-hash emissions and
  `verify-contenthash-repro.py`; register `version.contenthash` only after exit 0.
- [ ] Rerun and re-receipt `version.registry`, `version.surface`, and `bw.schema` for v12.
- [ ] After a strip-clean candidate exists, record fleet/compatibility/rollback rows and
  run the native late-join bandwidth capture. Do not use the proposal model or Unity
  unit tests as substitutes for these release gates.
