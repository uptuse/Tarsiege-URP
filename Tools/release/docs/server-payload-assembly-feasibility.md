# Dedicated-server post-freeze assembly feasibility

The proposed split is acyclic. Assembly references point from outer client/editor
layers toward core layers, never back from Runtime or Networking into Presentation.
The deterministic internal topological order is:

1. `Tarsiege.Simulation`
2. `Tarsiege.Simulation.Unity`
3. `Tarsiege.Runtime`
4. `Tarsiege.Networking`
5. `Tarsiege.Presentation`
6. `Tarsiege.Presentation.Networking`
7. `Tarsiege.Editor`
8. `Tarsiege.Tests.EditMode`

`Tarsiege.Presentation` and `Tarsiege.Presentation.Networking` both require the
`!UNITY_SERVER` define constraint. External Unity/package assemblies are graph
leaves for this audit. The Editor and test assemblies must add references to the
new presentation assemblies because existing forges and focused tests name moved
types; those editor-only edges do not enter a player build.

The remaining migration manifest is not independently compile-complete. Seven
presentation types outside the payload-root receipt must still move with their direct
dependencies: `SettingsScreen`, `ArmorVisualController`, `GunFeelTestDirector`,
`VisualQualityController`, `CommandMapScreen`, `PoseLab`, and
`NightModeController`. `AutoQualityProbe`, `NightVisionController`, and
`WeaponPresentationProfile` already moved into `Tarsiege.Presentation` in the
safe pre-v11 tranche. Seven remaining Runtime callers must be retargeted to
Runtime-owned value/event/interface contracts: `PlayerAvatar`, `SettingsStore`,
`DemoDirector` (two presentation services), `PingSystem`, `MeteorShowerEvent`, and
`UiSfx`.

The exact evidence is in `server-payload-companion-closure.tsv`. Rows marked
`covered-by-root-manifest` are not extra work items, but record compile-sensitive
concrete references that the corresponding root extraction must remove. Package
payload elimination remains conditional on executing the full closure and then
removing Cinemachine/URP references from the core asmdefs; this DAG audit does not
claim the currently RED BuildReport is clean.
