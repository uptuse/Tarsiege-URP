# Posture — what is live right now

Last-Reviewed: 2026-08-14 (v12 finalized; finalized-v12 server build green; native A/B matrix
and release captures remain unrun)

Hand-written and deliberately short. This is the ONLY hand-maintained volatile file in the repo:
it answers what is active, what is forbidden today, and what comes next. It states no background,
no rationale, and nothing already in `MULTIPLAYER_DESIGN.md`, `MULTIPLAYER_PLAN.md`, or `docs/adr/`.
If it starts growing sections, it has become a second handoff doc — cut it back.

## READ THIS FIRST — the v12 body is COMMITTED as of `453ea06c`

The tree had run ~5 hours ahead of git. That is closed: `453ea06c` (591 files) records protocol
**v12**, all 12 `protocol-history.tsv` rows, and the whole D-5…G8 body. `git log` is a current
indicator again for code, tools, docs and tests.

Still uncommitted and NOT this lane's to commit: the user's art/terrain WIP under
`Assets/{Materials,Meshes,Prefabs,Textures,Animations,Audio,Settings,Screenshots,Content,Resources}`
and `URP/`, plus `Tools/blender/**` (weapon lane). `Assets/Settings/TerrainSliceTiling.asset` is
staged by the user and was deliberately left staged.

Rescue copies outside the repo, both checksummed:
`~/Tarsiege-snapshots/2026-08-14-2015-codex-uncommitted/` (pre-crash) and
`…/2026-08-14-2100-codex-post-crash/` (+ `RESUME_BRIEF.md`, the 391 MB family-A server build, the
crash dump, and the pre-restore ProjectSettings). The D-3 R2–R9 matrices are archived compressed at
`~/Tarsiege-snapshots/artifacts-d3-matrices/`. The rest of `Artifacts/` is still unbacked.

## Active lane

**D-9 — protocol v12 content approval, native evidence tranche.**

v12 is LIVE and finalized under promotion token `dd180cfd…00c9bd`: history rows 11 (D-6
baseline/state channel, `ecd1edf1bf541ac5`) and 12 (D-9 content approval,
`1520346cb6c3708c`), golden `a7e27bdf…27fd98`, E1 fingerprint `18c56576ac53447d`.
NGO `ConnectionData` is exactly 34 bytes: little-endian protocol version followed by the four
`ContentHash256` lanes, each serialized little-endian. The display hash is not wire byte order.
The finalization transaction passed 92/92 Unity tests with clean compile/Console and all nine §C9
A2 rules at zero.

The lane's deliverable is the four-case native content-approval matrix (AA/AB/BA/BB) defined by
`Tools/session/V12_NATIVE_MATRIX.md` and `Tools/session/v12/matrix-cases.tsv`, run by
`Tools/session/v12-native-matrix.py` against two independently built Linux families A and B.

The runtime/build prerequisites are landed and focused-green. Runtime `candidate_bind` binds the
frozen manifest, exact payload, target BuildReport GUID and launch-executable SHA-256; the registered
server chain is `connection_approval_accepted` → non-empty `baseline_full_sent` →
`player_spawned` → `late_join_activated`. The Linux client BuildReport producer is also present
(`tarsiege.client-build-report.v1`). Focused evidence: EditMode 13/13, PlayMode 10/10, clean
compile/Console. Quiet/traversal target support is also live: closed `quiet-v1` and
`traversal-v1` profiles emit `load_profile_active`; focused EditMode passed 30/30.

One finalized-v12 **server** build is green: BuildReport `760927c4d80a490ebd2d129153981703`,
0 errors / 40 build warnings, parser-clean with zero forbidden live managed payload, zero payload
roots, and a green Ubuntu linux/amd64 ELF/launch receipt. It is strip evidence, not an A/B family
or matrix result; its 110 non-fatal presentation serialization warnings are preserved.

The matrix/prep tooling now models the same lane-little-endian payload and refuses raw display-hash
concatenation; its focused suite is green 25/25. **Still open:** independently build server+client
families A and B per `V12_NATIVE_MATRIX.md` (Heavy `mass: 130` → A, `131` → B, restore `130`
through Unity), produce both client reports/manifests, and run AA/AB/BA/BB on linux/amd64.
**One of the four builds exists**: run `v12-dd180cfd-20260815t004052z`, family A SERVER sealed
20:47 (content hash `5f172291…09f0`, build GUID `85906a6c…5218`, tar + report + SHAs recorded at
`~/Tarsiege-v12-inputs/`). The A-CLIENT build **crashed the editor** at 20:52:47
(`mono_crash.b0c892376.0.json`, 6.5 GB resident, during shader stripping); B is untouched and the
matrix has not run. Heavy.asset is verified back at the family-A preimage, so a successor resumes
without undoing anything. Quiet has no native capture; traversal has neither a native
capture nor the required live NGO framing/message-type map. Candidate/fleet rows are still examples,
so G8 staging and the native scale/chaos/capture gates must continue to refuse.

## Where each phase actually stands

| | State |
|---|---|
| D-1, D-2, D-2.5 | landed; `duplicate_or_out_of_order` and `command_timeout` RETIRED |
| D-3 / D-3a | landed; v10 blessed 2026-08-09 |
| D-3b | **CLOSED** as `activation landed, absorbing failure fixed, residual routed`. Owner prediction is live. Rows 8b/10/12/13/14/17 were each measured, refuted and reverted — cadence remains INELIGIBLE. Residual (RTT/window/absolute-margin, five velocity hards, clean-soft/bias gate, B2-3 envelope) is routed to a separately reviewed successor. No residual behaviour gate was promoted. Frozen record: `MULTIPLAYER_D3B_CLOSURE_RESULT_2026-08-14.md` |
| D-4 | **SKIPPED, slot unspent** — C4/C5 already shipped its machinery (`MULTIPLAYER_D4_SCOPE_RESULT.md`) |
| D-5 | exact source-census/scope record exists; production merge/cancel wiring remains open |
| D-6 | v11 baseline/state-channel transaction is live: bounded full/delta/recovery/ack machinery and production transport are landed |
| D-9 | v12 content approval and canonical manifest are live; native AA/AB/BA/BB evidence remains open |
| D-7 | fixed-capacity tick-deadlined late-join admission is wired; its native release proof remains blocked on D-9's matrix |
| D-8 | generation-aware final-state → committed-effects → despawn ordering policy + tests. Production lifecycle wiring OPEN |
| D-10 | landed on native CI evidence |
| E1/E2 | v12 registry/goldens are finalized; decoder/capture tooling plus quiet/traversal runtime selectors are landed. No native bandwidth receipt exists; traversal still lacks the live NGO framing/type map |
| E4 | deterministic integer-quantized command-agent core, one command per contiguous tick. Target-build binding + frozen-B1 equivalence run OPEN |
| E5 | fail-closed build attestation + 64-client fixture orchestrator. **Fixture output is explicitly NOT scale evidence** |
| E7 | preregistered (`MULTIPLAYER_E7_PREREGISTRATION.md`); the native relevance run has NOT been done |
| E8 | terminal overrun ladder shed → refuse → abort landed, 11/11 EditMode + 3/3 PlayMode focused |
| F1 | `feature-dod.tsv` schema closed, prefabs 7001–7003 covered, 11-test validator enforced by A2-009 |
| G | 70-gate ledger: 48 ready, 21 blocked. Ship audit still names 23 locally actionable and 7 external gaps; `no-recorded-fleet` is the largest direct blocker |

## Forbidden today

- **v12 is FROZEN.** The gate is nine-A2-rules-zero with nothing staged. Any new const, enum member
  or struct field under `Assets/Scripts/Simulation/` fails A2-006 immediately. The next bump starts
  from clean and needs the full ritual — reviewed staged apply script with a freshness pin, run by
  the user. Never edit goldens, `protocol-history.tsv` or any `*-baseline.tsv` directly.
- **`duplicate_or_out_of_order` and `command_timeout` are RETIRED** — writing either is a hard
  error in `registry.py`.
- **Do not raise `MaxBytesPerSecond` or `BurstBytes`** — the frozen-clock derivation says they were
  never the constraint. **Do not promote `MaxHeldRepeatTicks` to a const** (Q4). **Do not retune
  `FutureTicks=8`** outside a D-3 successor holding P3's uncensored-tail data.
- **Do not fit another D-3b cadence mechanism.** Six were refuted and reverted; the successor
  constraint is an authority-carried tick with a stated arrival-age/margin budget, or the
  separately reviewed RTT/window contract. No third NGO-observation filter, no R8 threshold fit.
- The B1 dirty-log gate and the integrity predicate are NOT to be loosened. Content approval is live,
  but unit/host evidence and one strip-clean server build must not be relabelled as the native A/B
  approval matrix, a fleet record, a scale result, or a ship verdict.
- **Host mode is never evidence.** `Tools/scale` fixture output says so itself; do not launder it
  into a scale claim.

## Who holds what

The primary tree is shared and dirty; current writers coordinate explicit file and Unity-editor
leases. This file is not a lease oracle: obtain an explicit handoff and confirm current activity
before touching shared Assets, governed TSVs, release evidence, or build outputs. This posture
update did not take or call Unity.

## Current recorded evidence (this posture edit itself was editor-free)

| Gate | Verdict |
|---|---|
| §C9 A2, all nine rules | 0 findings (A2-008 SKIPPED — no evidence log presented; skip is not a pass) |
| Roslyn ratchet | no regression; 20 findings below the 144 baseline in 11 places |
| `tsv_lint.py` | clean, 0 findings |
| `registry.py` | OK — 56 reason codes, 64 trace events, 14 ledger rows |
| Tools suites | wire 70 · services 242 · replay 22 · scale 41 · release 187 · relevancy 8 · evidence 170 — all OK |
| v12 finalization | token `dd180cfd…00c9bd`; 92/92 Unity tests; compile/Console clean; A2/E1 receipts bound |
| Runtime candidate/baseline chain | focused EditMode 13/13 + PlayMode 10/10; registered events and client report producer compiled clean |
| Quiet/traversal target support | focused EditMode 30/30 (`127376d560d34a9690408c86a4544a9d`); no native capture |
| D-9 matrix/prep tooling | lane-little-endian approval-payload contract and raw-display-hash refusal green 25/25; no builds/runs |
| Finalized-v12 server | BuildReport `760927c4d80a490ebd2d129153981703` succeeded; managed/payload-root/ELF/launch receipts green |
| `gate_ledger.py` | every rule ran and passed; 70 gates, 21 blocked; ship audit remains non-pass with 23 local + 7 external gaps |
| Native D-9 / scale evidence | **NOT RUN:** no A/B matrix, no recorded fleet, no quiet/traversal receipt; traversal type map absent |

Local host-mode editor evidence is developer convenience, never evidence for server-authority,
latency or scale claims.
