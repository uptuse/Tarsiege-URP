# Multiplayer D-9 native content-approval matrix — first execution, refused

**FROZEN ON WRITING — 2026-08-14.** This is the binding record of the first attempt to execute the
four-case native content-approval matrix defined by `Tools/session/V12_NATIVE_MATRIX.md`. All four
Linux targets were built and sealed, the A/B/A content cycle closed exactly, and the runner reached
`matrix-ready`. **The matrix did not pass.** It refused on case AA, and the refusal was correct: the
dedicated server aborted before `server_started`.

Two distinct blockers were found. One is a real product bug and is **fixed in this change**. The
other is a client-side native crash that cannot be attributed from this machine. D-9's native
evidence therefore remains OPEN, and no receipt is claimed.

## Provenance

| Item | Frozen reading |
|---|---|
| Measured tree | `f9ca8513`, branch `claude/hud-playtest-fixes`; primary worktree dirty with the user's unrelated art WIP |
| Unity | `6000.5.3f1`; Unity MCP was the live-editor interface for every build, import, Heavy mutation, and test run |
| Run id | `v12-dd180cfd-20260815t004052z`, inputs at `~/Tarsiege-v12-inputs/`, results at `~/Tarsiege-v12-results/` |
| Candidate | protocol 12; A2 `1520346cb6c3708c`; E1 `18c56576ac53447d`; golden `a7e27bdf…27fd98` — all three derived live and matched the frozen candidate exactly |
| Execution host | `linux/amd64` container on an arm64 Mac. Docker host Ubuntu 24.04.4 LTS, kernel 6.8.0-117. **Container CPU reports `QEMU TCG` — pure software emulation, no hardware virtualisation.** |

## The four families were built and sealed

Family A = Heavy `mass: 130`, family B = `mass: 131`, mutated and restored **through Unity MCP
only**. The runner never performed or reversed the mutation.

| Target | Build GUID | Executable SHA-256 | Archive SHA-256 |
|---|---|---|---|
| A / server | `85906a6c0baa4963bbae3dfdcd5e5218` | `d823adf9…65c30` | `2d8ae22b…6d0d` |
| A / client | `06433d4177cd49b88f1f5db78ba0906b` | `78fd4776…4096` | `a552ba41…37a5` |
| B / server | `a790ae76508e4f94a947ac45956d5b32` | `d823adf9…65c30` | `4c7374d9…3134` |
| B / client | `5cb4dab188a443019e322f5544e3bd71` | `78fd4776…4096` | `73df6b1d…f34d` |

The launcher executables are content-independent, so A and B share them by construction; the
families differ where the contract requires — asset SHA, content hash, and payload:

| | Heavy SHA-256 | content hash | payload |
|---|---|---|---|
| A | `33a0b952…1e13b` | `5f172291…09f0` | `0c00d2ab…b8c6` |
| B | `d97f8dda…044bb` | `18b0d552…011f` | `0c005b7c…82d9` |
| restored | `33a0b952…1e13b` | `5f172291…09f0` | `0c00d2ab…b8c6` |

`verify-cycle` returned `pass` on all three required equalities. `assemble-manifest` delegated to the
production loader and accepted four unique BuildReport GUIDs, every digest, and the restored live v12.
Preflight in the container returned **`matrix-ready`**.

## Blocker 1 — the dedicated server could never emit `candidate_bind` (FIXED)

Case AA refused with `process exited before server_started count 1: -6`. The server log carries a
complete managed stack:

```
* Assertion at w32process.c:48, condition `field' not met
… System.Diagnostics.Process:GetModules_icall
… System.Diagnostics.Process:get_MainModule
… Tarsiege.Networking.RuntimeCandidateAttestation:CaptureCurrentProcess
… Tarsiege.Networking.NetworkTraceRecorder:RecordCandidateBind
… Tarsiege.Networking.NetworkSessionController:StartServer
```

`RuntimeCandidateAttestation.CaptureCurrentProcess` used `Process.MainModule` to name the launch
executable it hashes. Mono's module table is unusable inside a Linux player: the dedicated server
aborts on this assertion because `ManagedStrippingLevel.High` removes the managed fields the icall
binds to, and the standalone client faults in the same call. The death lands before the first trace
line, so **no native `candidate_bind` had ever been emitted** — the surface was green only on
editor-side EditMode/PlayMode evidence, which cannot exercise a stripped player.

**Fix:** `ResolveLaunchExecutable()` answers the same question without the module table — `argv[0]`,
then the `"<executable>_Data"` sibling, then `/proc/self/exe` — and fails closed if none resolve.

**Proof it works.** A probe server built from the fixed tree, run in the same container:

| Reading | Value |
|---|---|
| exit code | `0` (was `-6`) |
| trace | `session_start` · **`candidate_bind`** · `server_started` · 1163 × `tick` · 2 × `session_state` · `session_end` |
| `content_hash` | `5f1722914d7dabd265a5c18b18bf72bab1338674dfdc4b9bc6b864ecd8a109f0` — family A exactly |
| `payload_hex` | `0c00d2ab7d4d9122175fba72bf188bc1a5659b4bdcdf748633b1f009a1d8ec64b8c6` — family A exactly |
| `executable_sha256` | `d823adf98a2846b4ade9e027db1510cb8a4befad6773f2c64fe4fe396de65c30` |
| trace SHA-256 | `8d73523938d53be61fa0ea0c03e1d38fc146dc7e46499d7b4727ed4f6ea77f0e` |

A regression test pins the resolver and forbids `MainModule` and `System.Diagnostics` from returning
to that path on any executable line.

## Blocker 2 — the Linux client segfaults during scene load (OPEN, unattributed)

The standalone client dies with `SIGSEGV` (exit 139) in native code, five frames deep in
`PlayerMain`, with no managed frames. It is **not** a networking failure and **not** related to this
change:

- it reproduces with **no `-role` argument at all**, i.e. with networking never started;
- it reproduces on a client built from the fixed tree, whose `Tarsiege.Networking.dll` contains no
  `MainModule` reference and does contain `/proc/self/exe`;
- the log stops at the same point every time — after `NullGfxDevice` selection, `AsyncResourceUpload
  failed` ×3, six `HDR Render Texture not supported` lines, and Netcode prefab registration.

The container CPU is `QEMU TCG`, so every x86-64 instruction is interpreted.

**Controlled comparison — the same client code is healthy on native hardware.** A macOS standalone
player was built from the same tree and run with the same headless invocation
(`-batchmode -nographics -autoQuitSeconds=15`, no `-role`):

| | Linux client, `linux/amd64` under QEMU TCG | macOS client, arm64 native |
|---|---|---|
| `NullGfxDevice` selected | yes | yes |
| 6 × `HDR Render Texture not supported` | yes | yes |
| Netcode prefab registration | yes | yes |
| **next** | **`SIGSEGV`, exit 139, 5 native frames in `PlayerMain`** | ran a full Metal frame loop (~5 s of `[FrameBudget]` samples, `dropped=0`), then a clean Physics/Input shutdown, exit 64 |

Both logs are identical up to the Netcode prefab lines; one then faults and the other proceeds. This
is strong evidence that the crash is emulation-specific rather than a headless-client regression, but
the platforms and render backends differ (Vulkan/GL null path vs Metal), so it is not proof. Note the
D-10 soak ran Linux clients in a comparable container at protocol v10.

**This needs real `linux/amd64` hardware (or a hardware-virtualised VM) to settle.** Do not claim the
matrix, a receipt, or a scale result until a Linux client survives scene load there. Until then
**every native two-process lane that needs a Linux client is blocked on this machine** — the matrix,
the E1/E2 bandwidth receipt, the quiet/traversal captures, and E7's relevance run.

## Status of the sealed run

`v12-dd180cfd-20260815t004052z` is **VOID as matrix input**: all four of its targets predate the
attestation fix, so their servers abort at `candidate_bind` by construction and can never pass. Its
identity captures, `verify-cycle` result, and manifest remain valid records of the A/B/A cycle. A
successor must `init` a fresh run id and rebuild all four targets from a tree containing this fix.

## Two build-path corrections a successor needs

1. **`V12_BUILD_ORCHESTRATION.md` prescribes MCP `manage_build` for the server target. That is
   wrong.** Family A's server was built through `PlayerBuilder.Build`, which forces
   `ManagedStrippingLevel.High`, runs the fail-closed managed-closure prune, writes the report, and
   **restores the subtarget**. MCP `manage_build` does none of it. The B/server built that way shipped
   179 managed assemblies against A's 86 — structurally uncomparable — and its prune refused, correctly,
   with six retained references (`Unity.ProBuilder`, `Unity.Timeline`, `glTFast`, `UnityEngine.DSPGraphModule`,
   and both `UnityWebRequest` modules). It was discarded and rebuilt through `PlayerBuilder`; the managed
   sets are then byte-identical to A's and `Tools/release/parse-build-report.py` returns PASS.
2. **Because MCP `manage_build` does not restore the subtarget, it strands the editor in
   `StandaloneBuildSubtarget.Server`.** There, `!UNITY_SERVER` excludes `Tarsiege.Presentation`, ~40
   Presentation types referenced across `Tarsiege.Editor` fail to compile, and the *next* editor launch
   blocks on an unclickable Safe Mode modal. Recovery without a display: lift the `!UNITY_SERVER`
   constraint on the two Presentation asmdefs, boot, set the subtarget back to `Player` through MCP,
   restore the asmdefs byte-for-byte. Both asmdefs were verified byte-identical to their originals
   afterwards.

Separately, `v12-native-matrix.py` derives the A2 fingerprint by executing
`Tools/check-simulation-boundary.sh`, which is rg-based by design. There is no system `rg` on this Mac
and none in `python:3.13-bookworm`, so both the host and the container runs refuse with
`A2=2 E1=0` until ripgrep is present. The container used for this run was `python:3.13-bookworm` plus
Debian `ripgrep 13.0.0`; nothing else about the generated argv changed.

## Gates

| Gate | Verdict |
|---|---|
| Roslyn ratchet (`boundary check`) | **PASS** — no regression against the 144 baseline; 20 findings below it in 11 places |
| Focused `RuntimeCandidateAttestationTests` | **PASS 4/4** (nonzero count asserted) |
| EditMode full | 1007 total · 963 passed · 43 failed · 1 skipped; reddiff **SAME** |
| PlayMode full | 118 total · 109 passed · 9 failed · 0 skipped; reddiff **SAME** |
| §C9 A2 live derivation | protocol 12, surface `1520346cb6c3708c`, golden `a7e27bdf…27fd98` — exact |
| `verify-cycle` | **pass** |
| Matrix preflight | **`matrix-ready`** |
| Matrix execute | **REFUSED** at case AA — correct refusal, see Blocker 1 |

### Inherited reds, not from this lane

The first full runs after `453ea06c` reported **REGRESSED** in both modes — seven new reds. All seven
trace to that commit — the v12 body — and none touch the two files changed here.

EditMode (4):

- `D3bHostNeverPredictsTests.EveryCompositionEntryPointYieldsServerAuthority` — the §C11 composition
  pin moved 14 → 16 (`NetworkSessionController.OnAuthoritativeCompletedTick`,
  `ServerOverrunRuntime.OnAuthoritativeCompletedTick`);
- three `SimulationDiagnosticCodeTests` — `LateJoinNotReady` is both mapped and declared unmapped.

PlayMode (3):

- `C4ShippingSceneBindPlayModeTests` and `D3bClientSessionPlayModeTests` — the authoritative
  composition gained a 13th system (D-3 `DespawnExecutionSystem` / D-3b `OwnerCorrectionSendSystem`
  at stage 10), so both pins moved 12 → 13;
- `RepeatedSessionTests.DestroyConnectedRootFinalizesOnceAndAllowsDistinctNextSnapshot` — the D-10
  stale logical-session guard now throws in `SetUp`.

The ledger baseline predated `453ea06c`, so they surfaced on the first full runs after it. They are
blessed with owner `multiplayer-v12-body`, expiry 2026-09-30, and are **deliberate-update surfaces
for the D-3b/D-5/D-7/D-10 authors** — they were not fixed drive-by from this lane. Both modes then
return `SAME`.

## What this does not claim

No release receipt. No fleet record. No scale result. No bandwidth receipt. One passing probe server
in an emulated container is **strip-and-attestation evidence only** — it is not the A/B approval
matrix, and host-mode evidence remains inadmissible throughout.
</content>
