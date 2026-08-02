# Editor/Build (the forges) — conventions (loaded only when working here)

Every file here is a generator; its OUTPUT is committed elsewhere. Change the
generator, re-run it, never hand-edit outputs.

- **Guard trap**: `Pipeline.*` public entries call `EditorApplication.Exit` — batch
  only. Live editor / chains: `PipelineSteps.RunOne/RunSteps/VerifyBundle` (this
  dir). New step = add the method to Pipeline AND a row to `PipelineSteps.Table`
  AND a row in `Tools/forge-graph.tsv` (ValidateStepTable fails closed on drift).
- **GUID stability is sacred**: create assets via `Forge.CreateAsset<T>`
  (copy-serialized in place). Delete-then-create invalidates every scene/prefab
  reference — that is WHY composite chains exist (ArmorChain etc.).
- Ordering rules live in `Tools/forge-graph.tsv` (after-edges + notes), not in
  anyone's memory. Meshes/materials are delete-then-create: downstream re-runs.
- Weapon stat blocks inside `AssetForge.ForgeWeapons` between the
  `<weapongen:auto>` markers are GENERATED from `Assets/Content/Specs/weapons/` —
  edit the spec (`Tools/content/weapon_spec.py`), never the region.
- Postprocessor rules live in static `Apply()` methods so forges can re-run them
  over governed assets; follow that pattern for new import policy.
- After changes here: re-run the affected forge (`Tools/forge.sh <step>` headless,
  or `tarsiege_forge_run` with the lease) + smoke. `SmokeRunner` is the gate.
