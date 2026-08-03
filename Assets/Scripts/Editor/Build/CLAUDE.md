# Editor/Build (the forges) — conventions (loaded only when working here)

Every file here is a generator; its OUTPUT is committed elsewhere. Change the
generator, re-run it, never hand-edit outputs.

- **Guard trap**: `Pipeline.*` public entries call `EditorApplication.Exit` — batch
  only. Live editor / chains: `PipelineSteps.RunOne/RunSteps/VerifyBundle` (this
  dir). New step = add the method to Pipeline AND a row to `PipelineSteps.Table`
  AND a row in `Tools/forge-graph.tsv` (`ValidateStepTable` fails closed on drift, with a
  `ValidationExclusions` set for deliberate non-steps; `tsv_lint.py` cross-checks the graph against
  the table so a graph-only step can no longer cost a full boot to discover). `Table` is the
  superset — a few steps (`ForgeGeneratedWeapons`, `ForgeIcons`, the `Audit*` pair) exist only there
  and are reachable from `forge.sh`/MCP but not `unity-batch.sh`.
- **GUID stability is sacred**: create assets via `Forge.CreateAsset<T>`
  (copy-serialized in place; `AssetDatabase.DeleteAsset` only on a type change). Delete-then-create
  invalidates every scene/prefab reference — that is WHY composite chains exist (ArmorChain etc.).
  Reuse the rest of `Forge` too: `EnsureFolder`, `WriteBytesAndImport`, `WritePngAndImport`,
  `SetProp` (null-guarded, never throws), `SolidTexture`, `Ok`.
- Ordering rules live in `Tools/forge-graph.tsv` (after-edges + notes), not in
  anyone's memory. Meshes/materials are delete-then-create: downstream re-runs.
- Weapon stat blocks inside `AssetForge.ForgeWeapons` between the
  `<weapongen:auto>` markers are GENERATED from `Assets/Content/Specs/weapons/` —
  edit the spec (`Tools/content/weapon_spec.py`), never the region.
- Postprocessor rules live in static `Apply()` methods so forges can re-run them
  over governed assets; follow that pattern for new import policy.
- After changes here: re-run the affected forge (`Tools/forge.sh <step>` headless,
  or `tarsiege_forge_run` with the lease) + smoke. `SmokeRunner` is the gate.

## Traps that cost a boot (or the user's session)
- **`RunSmoke` is scene-destructive.** `SmokeRunner` is a non-playmode gate (batchmode PlayMode is
  unreliable under HDRP) and calls `OpenScene(..., Single)` — it discards whatever the user has
  open. Never run it in a live editor while the user is mid-session. It also enforces hard budgets
  (`MaxSceneLights = 32`, `MaxSceneShadowed = 6`).
- **`ForgeScene` rebuilds `TarsiegeSandbox.unity` from empty**, and `ForgePrefabs` rebuilds FX and
  vehicle prefabs from primitives — it re-chains ShipVisuals/VfxSwap/ExhaustFx precisely to restore
  imported content. Calling a bare `*Forge.Run` instead of the chain silently drops imported art.
  **Chain restoration belongs inside `*Forge.Run`, not in `Pipeline.cs`** — `PipelineSteps` bypasses
  Pipeline entirely.
- **`forge.sh` skips silently.** Dirty-tracking keys off the `inputs` globs in `forge-graph.tsv`.
  Change behaviour without touching a declared input and the step is skipped as clean — a false
  pass. Use `--force`.
- **Forges must degrade, never throw**, when a third-party source is missing: exit cleanly with an
  actionable warning (see `UiSkinForge`, `WeaponImportForge`'s per-item try/catch). One malformed
  download must never take the batch down or block the chain.
- **GPU-required steps** are marked `gpu=1` in the graph (`Screenshot`, `BakeApv`,
  `RecordCliffFlythrough`, `AuditProjectileGlow`) — they cannot run under `-nographics`.
- **Verify the artifact, not the log.** `forge.sh` refuses when an editor holds the project and can
  still print a pass-looking line; check the emitted `.asset`/prefab. Run envelopes land in
  `Library/ForgeStamps.json` and `Logs/forge-run.json` as well as `Artifacts/logs/`.
- Batch invocations pass no `-quit` — `Guard` exits by itself. Hand-rolled ones hang.
- `Pipeline.cs` is often carrying the user's uncommitted work; a tooling change that could touch it
  is deliberately kept out (hence `PipelineSteps.ReportShaderErrorsBody` duplicating
  `Pipeline.ReportShaderErrors`). Do not "DRY up" that duplication.
