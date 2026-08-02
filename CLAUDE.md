# Tarsiege — AI Working Contract

Unity 6000.5.3f1 · URP 17.5 · Netcode for GameObjects 2.11 · deterministic 60 Hz sim core.

**This repo is generator-first.** Nearly all content — assets, prefabs, materials, meshes, audio,
the sandbox scene, the entire UI — is *emitted by editor forges* (`Assets/Scripts/Editor/Build/`).
`.asset`/`.prefab`/`.unity` files are build outputs: hand-edits are destroyed by the next forge run.
**Change the generator, not the output.** (Escape hatch for scene work: the overlay ledger /
`PatchSpawnPoints`, not direct scene edits.)

## Orientation (start of session)
- The SessionStart hook injects state-of-world; refresh manually with `Tools/session/state_of_world.sh --cached`.
- Full tool catalog + priorities: `~/.claude/plans/i-want-you-to-reactive-breeze.md` (approved 2026-08-02).

## Editor lease (single writer — never skip)
Only one agent may drive a Unity editor on this project at a time (Codex sessions count).
- Check/acquire: `Tools/session/lease.sh status|acquire|release` (state: `.claude/editor-lease.json`).
- All mutating Unity work — MCP tool calls, batch boots, opening the editor — requires holding the lease.
- `Library/EditorInstance.json` can be stale; trust `lease.sh status` (it checks the PID).

## Architecture (compiler-enforced asmdef ladder)
`Tarsiege.Simulation` (pure C#, **no UnityEngine**) → `Simulation.Unity` → `Runtime` → `Networking`; `Tarsiege.Editor` sees all.
- `Runtime/Presentation/**` is presentation-only — never gameplay state or rules.
- Every stateful gameplay component needs an `IComponentStateAdapter` + `[SimField]` classification on every field.
- Match state mutates only via `MatchDirector` gated on `MatchAuthority.IsAuthority`.

## Protected paths (deny-listed; blessing is a human act)
`Tools/boundary/baseline.json` · `Tools/boundary/a2/golden/**` · `Tools/boundary/a2/protocol-history.tsv` ·
`Tools/boundary/a2/evidence-baseline.tsv` · `Tools/release/*-baseline.tsv` · `ProjectSettings/**` ·
`Packages/manifest.json` · `.claude/worktrees/**` (other lanes' work — never touch).
The a2 inventory TSVs (`content-manifest.tsv`, `network-prefabs.tsv`, …) are **append-only via
`python3 Tools/content/id_alloc.py`** (+ tsv lint) — never renumber or rewrite existing rows.

## Running forges & Unity batch work
- Never hand-write `-batchmode -executeMethod` incantations. Use:
  - `Tools/forge.sh <steps...>` — dependency-aware, dirty-tracked, runs N steps in ONE boot.
  - `Tools/unity-batch.sh <PipelineStep>` — single step, canonical wrapper (lease check, log capture, first-error extraction).
  - In a live editor you hold the lease for: MCP `tarsiege_forge_run` (any Pipeline step, ~seconds).
- Step ordering/dependencies are data: `Tools/forge-graph.tsv`. Load-bearing rules encoded there:
  meshes/materials are delete-then-create (downstream must re-run); `TriageWeapons` before `ForgeCredits`;
  visual weapon forges after `ForgeCharacter`; `BakeApv`/flythrough need a GPU (no `-nographics`).
- Batch logs land in `Artifacts/logs/`; on failure read the extracted first error, not the raw log.

## Gates — run before claiming done
| You touched | Required gates |
|---|---|
| `Assets/Scripts/Simulation*/**` | `RG=Tools/session/rg-shim.sh Tools/check-simulation-boundary.sh` (exit 2 = failure, not skip; no system rg on this Mac — the shim multiplexes Claude's bundled one) + `Tools/boundary/boundary check` + Simulation EditMode tests |
| `Runtime/**` or `Networking/**` | `Tools/boundary/boundary check` (ratchet vs baseline) + EditMode/PlayMode tests |
| `Assets/Scripts/Editor/Build/**` | Smoke (`Tools/unity-batch.sh RunSmoke` or MCP `tarsiege_smoke`) |
| Content (`Resources/Data`, prefabs, specs) | Affected forges re-run + Smoke + a2 lint (manifest rows present) |
| Protocol surface (messages/enums/`SimulationConfig`) | A2-006: version bump + new goldens — goldens are human-blessed, stop and ask |
| Docs with generated numbers | `Tools/generate-status.sh --check` |
Every gate: exit 0 pass / 1 fail / 2 could-not-run (**2 is a failure, never a skip**).

## Tests
- Prefer MCP: `run_tests` → poll `get_test_job`; **assert a nonzero test count** — a filter matching
  nothing reports "0 failed" (false green). Never report green off a `clear_stuck` job.
- The known-red set is data: `Tools/testledger/expected-failures.tsv`. After a run,
  `python3 Tools/testledger/reddiff.py` must report `SAME` or `IMPROVED`. A new red is only
  acceptable with a row (reason + owner + expiry) added in the same change.
- "A test that passes while throwing is not a pass" — check the console after runs.

## Multi-agent etiquette
- The primary worktree is often dirty with user-owned work: never format/stage/reset/clean broadly;
  preserve unrelated failures and report them instead of fixing drive-by.
- Isolated task lanes follow `docs/FABLE_SAFE_WORK_PROMPT.md` (separate worktree, exact path
  allowlist, commits are proposals until the integration owner cherry-picks).
- Coordination board: `docs/MULTIPLAYER_PARALLEL_BOARD.md`. Serial-only surfaces: `Assets/**`,
  scenes, prefabs, asmdefs, protocol versions, shared gates.

## Map
- `Assets/Scripts/Editor/Build/Pipeline.cs` — all batch entry points; `Assets/Scripts/Editor/McpTools/` — project MCP tools.
- `Assets/Scripts/Runtime/Core/TarsiegePaths.cs` — every Resources path constant.
- `Tools/` lanes: `boundary` (gates) · `testledger` · `session` · `logs` · `artifacts` · `content` ·
  `wire`/`evidence`/`scale`/`release`/`replay` (python, stdlib-only) · `blender`+`weapons` (kitbash).
- Conventions for new tooling: python stdlib-only, bash 3.2-compatible, JSON out with a top-level
  `verdict`, and every new gate ships a planted failing fixture (prove it red before trusting green).
