# Dedicated-server presentation split: serialized-safe Unity move order

## Invariants

- Run only after the operator v11 freeze and after the D9 owner releases Unity.
- Use Unity MCP `manage_asset(action="move")` for every script. Never copy/delete,
  move through the filesystem, or regenerate a `.meta`; the GUID in
  `server-payload-serialized-moves.tsv` must travel with the script.
- Keep the namespace, primary class name, filename, and every serialized field name
  unchanged during the move transaction. Contract/field migrations happen before or
  after the asset move in separately compiling steps.
- Do not save an open scene or prefab while compilation is red. A GUID-preserving move
  does not require resaving serialized assets.

## Unity MCP transaction

1. Pin the exact `Tarsiege-URP@…` instance, exit Play Mode, save intended user work,
   wait for compilation to settle, clear the Console, and record a zero missing-script
   baseline for `TarsiegeSandbox` and the player prefab.
2. Through `manage_asset(create_folder)`, create `Assets/Scripts/Presentation` and its
   `Audio`, `Base`, `Camera`, `Match`, `Movement`, `Networking`, `Playtest`, `Rendering`,
   `Sandbox`, `UI`, `Vehicles`, `Weapons`, and `World` folders.
3. Create/import the empty `Tarsiege.Presentation` and
   `Tarsiege.Presentation.Networking` asmdefs first. Add the presentation references to
   `Tarsiege.Editor`, `Tarsiege.Tests.EditMode`, and `Tarsiege.Tests.PlayMode` before any
   concrete type changes assembly. Compile-settle and require zero errors.
4. Add all Runtime/Networking-owned contracts and retarget the core callers listed in
   `server-payload-companion-closure.tsv`. Apply the pinned NPO gate only after freeze.
   Create the presentation implementations while the concrete presentation types still
   live in Runtime. Compile-settle and require zero errors.
5. Move dependent/consumer scripts first, each with Unity MCP `manage_asset(move)`:
   `SettingsScreen`, `ArmorVisualController`, `GunFeelTestDirector`,
   `VisualQualityController`, `AutoQualityProbe`, `CommandMapScreen`, `PoseLab`,
   `NightModeController`, `NightVisionController`, `WeaponFeelController`,
   `MenuCinematicController`, `FlagFxController`, `SfxSourceTag`, `UiSfxSource`, and
   `TuningScreen`. This direction is compile-safe because Presentation may reference
   types that still remain in Runtime; the reverse edge is forbidden.
6. Move the remaining providers and independent scripts: `CameraModeController` before
   `CameraDirector`; `SkyDirector` before `TarsiegeAtmosphereFeature`, `UrpExposure`, and
   `VisualQualityProfile`; then `TarsiegeNightVisionFeature`,
   `TarsiegeScreenSpaceReflectionsFeature`, `WeaponPresentationProfile`, `SoundMixer`,
   `MinimapSystem`, `DeathCamController`, `DynamicResolutionController`,
   `FrameBudgetMonitor`, `FlagLockStatus`, `MusicDirector`, `PhotoMode`, and
   `SkiFlowFeedback`.
7. After each numbered move batch, wait for compilation through Unity MCP and inspect
   Console errors. Query every destination with `manage_asset(get_info)` and compare its
   GUID to `server-payload-serialized-moves.tsv` before continuing.
8. Only after all 33 destination GUIDs match, remove Cinemachine/URP references from
   Runtime/Networking asmdefs. Compile-settle again. Run focused EditMode and PlayMode
   presentation tests.
9. Through Unity MCP, inspect `TarsiegeSandbox`, `Player.prefab`, all 13
   `SfxSourceTag` prefabs, the three URP renderer assets, and the six presentation profile
   assets. Require zero missing scripts and intact component/asset fields. Do not resave
   merely because paths changed.
10. Update non-serialized path inventories that intentionally name source locations:
    `Tools/boundary/a2/content-sources.tsv` for `VisualQualityProfile` and
    `WeaponPresentationProfile`; `Tools/boundary/boundary.json` and its baseline entry for
    `SkyDirector`; and retire/regenerate `server-payload-roots.tsv` from the fresh clean
    BuildReport. Documentation links may then be updated without affecting serialization.

No Editor/forge C# file contains a literal old script source path. The files listed in
`server-payload-editor-type-dependencies.tsv` hard-reference moved concrete types, so the
Editor asmdef must reference `Tarsiege.Presentation`; their C# call sites do not need path
rewrites because namespace and type names remain unchanged.
