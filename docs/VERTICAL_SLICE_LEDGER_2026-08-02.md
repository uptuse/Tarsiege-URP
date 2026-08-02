# Vertical Slice Completion — Change Ledger (2026-08-02)

Worker: Fable (vertical-slice lane), operating directly on the dirty shared worktree
by explicit user grant ("OK to work on dirty as needed"). Nothing was committed,
staged, reset, stashed, or branch-switched; this ledger plus the scratchpad baseline
snapshot (`baseline.patch` / `baseline.status`, taken before the first edit) is the
audit trail. Three lanes wrote to this tree tonight — slice (this), bots, and
multiplayer proposals; attribution below is explicit.

## What shipped (systems)

**Game loop closure** — PauseScreen gains CONTROLS / MAIN MENU / QUIT; MAIN MENU
abandons the raid silently (`MatchDirector.AbandonMatch`, flags returned first),
despawns the avatar (`RespawnManager.DespawnLocalAvatar`), reopens the front end;
PLAY from a reopened menu respawns and starts a fresh raid (world reset). Covered by
the new PlayMode `DemoLoopTests`.

**Death beat** — scene-root `DeathCamController` (priority-40 crane toward the
killer), HUD "DESTROYED BY <name>" overlay + redeploy countdown, red damage flash,
pulsing low-health frame.

**Combat feel** — `WeaponFeelController` on the rig reads the previously-orphaned
`WeaponPresentationProfile` assets: Cinemachine impulse per shot (+listener on the
fps vcam), spring viewmodel pushback, incoming-damage kick.

**Adaptive procedural soundtrack** — AudioForge synthesizes `music_menu`,
`music_calm` + `music_combat_layer` (sample-identical 36.4 s loops, phase-locked
vertical layering), victory/defeat stings, and four flag-event horn motifs.
`MusicDirector` runs menu/calm/combat states (damage-driven heat, sting ducking);
`FlagFxController` plays horns (pitch-drops for events against you), spawns the new
`FX_FlagBurst`, and parents a team-tinted beacon column to the flag carrier.

**Scoreboard + killfeed** — hold-Tab HUD scoreboard (both teams' score, captures,
generators, turrets, deaths + objective/clock; deliberately not a MenuLayer
surface); killfeed now renders `killer » victim` with accent highlighting for the
local player (DamageInfo.source was already plumbed — never displayed).

**Match rules** — `MatchRules.timeoutFavorsDefender` (raid semantics: beat the
clock or lose; three new MatchTests) wired through `SettingsData.ToMatchRules`;
fresh-install default time limit 10 min.

**Demo arc + menu presentation** — `MenuCinematicController` (aerial dawn orbit of
Alpha base behind the menu, pure vcam priority arithmetic); `DemoDirector` guided
first-raid chain (ski → course → breach → flag → capture, tolerant ladder, compass
pips, `guidedIntro` setting, auto-skips once xp>0) plus the pressure arc: as the
clock runs down, `OfflineBotDirector` counts/difficulty rise, storm weight ramps,
combat layer holds.

**Input** — full gamepad twin bindings (sticks, RT/LT fire/alt, LB ski, A jet,
D-pad equipment, Start/Select), pad look sensitivity (rate-based), invert-Y,
hold-vs-toggle ski; `PlayerInputRelay.BindingCatalog()` single-sources the new
read-only `ControlsScreen` (precedence 45 / draw 55, opened from Settings + Pause).

**Settings** — DISPLAY: fullscreen, resolution dropdown (native default), vsync,
snapped framerate cap; GAMEPLAY: pad sensitivity, invert-Y, ski toggle, guided
intro. `DisplayApplier` is the single live owner of resolution/vsync/cap;
`VisualQualityProfile.Apply` and `FrameBudgetMonitor` now defer to it (batch mode
keeps authored values). `AutoQualityProbe` steps the tier down once on first boot if
Showcase can't hold frame.

**Shipping identity** — `IconForge`: procedural 1024² icon (applied to
PlayerSettings), `com.uptuse.tarsiege` identifier, Unity splash off. Perf HUD now
hidden in player builds unless `-perfhud`. Ski trail cyan always-on (gold stays L5).
SunGraphica 9-slice fixed by re-forging the stale manifest (forge already carried
the corrected 40/40/28/28 borders); verified live.

**Accolades** — MID-AIR! detection (explosive kill on airborne victim, +15 XP
toast), speed-band toasts, session record line (kills/MA/top speed/distance
skied/hit rate) on the results screen.

**Statics hygiene** — `TuningScreen.OverridePath` reset added;
`ArmorVisualController.TintPalette` and `CompassElement.CardinalNames` converted
off mutable statics.

## Exact file delta (mine)

New runtime/editor/test files:
`Runtime/Presentation/{DisplayApplier,SfxSourceTag,DeathCamController,WeaponFeelController,MenuCinematicController,AutoQualityProbe,FlagFxController*,PlayerInputRelay*}.cs`
(* = moved here — FlagFxController from Match/, PlayerInputRelay from Movement/,
metas moved with them so GUIDs/prefab references survive; the move also corrects
their boundary-role classification to presentation),
`Runtime/UI/{ControlsScreen,UiSfx}.cs`,
`Runtime/Sandbox/Features/{AccoladeTracker,MusicDirector,DemoDirector}.cs`,
`Editor/Build/IconForge.cs`, `Tests/PlayMode/DemoLoopTests.cs`,
`Assets/Icons/AppIcon.png`, `Marketing/**`.

Edited (sole author this session — file was clean at baseline):
`HudScreen.cs`, `HudElements.cs`, `Styles.cs`, `MatchCore.cs`, `MatchTests.cs`,
`ArmorVisualController.cs`, `SkiTrailController.cs`, `FrameBudgetMonitor.cs`,
`VisualQualityProfile.cs`, `AudioForge.cs`, `ProjectSettings.asset` (icons/id/splash
via IconForge only).

Edited (file already dirty from other work — my edits are additive and localized):
`MenuScreen.cs` (replay spawn in Dismiss), `PauseScreen.cs` (buttons, accolade line,
end-beat coroutine, freeze guard), `MenuLayer.cs` (Controls=45 enum entry),
`SettingsScreen.cs` (rows + appliers + tint API rename), `SettingsStore.cs` (new
fields + defaults), `TuningScreen.cs` (static reset), `MatchDirector.cs`
(AbandonMatch, AccoladeSession.Clear, beat delegation), `RespawnManager.cs`
(DespawnLocalAvatar + spawn-time world-query fallback binding),
`SceneForge.cs` (ControlsUI root, DeathCam/MenuCinematic roots, six feature adds),
`PrefabForge.cs` (SfxSourceTag in Audio(), impulse listener + WeaponFeel on rig,
FX_FlagBurst), `SmokeRunner.cs` (per-team spawn + ordinal + new-component checks).

Bots-lane file touched (flagged): `Runtime/AI/OfflineBotDirector.cs` — removed its
duplicate killfeed Notify (HudScreen's attributed feed supersedes); this is the one
edit outside my lane, made under the user's "enhance if opportunity" grant.

Regenerated by forges (content artifacts): 9 new wavs under `Assets/Audio/Generated/`,
`FX_FlagBurst.prefab`, all 39 prefabs re-saved (SfxSourceTag/WeaponFeel baked),
`TarsiegeSandbox.unity` re-forged (8 spawn points now — 4 Alpha + 4 Beta with
ordinals — new UI/camera roots, feature wiring), `SkinManifest.asset` (border fix),
`docs/STATUS.generated.md` (regenerated via the sanctioned script).

## Evidence

- EditMode: 368 tests; red set **identical to the pre-work baseline** (credits
  by-design; MatchWorldReset ×7 + SpawnAllocation ×14 + registry/static audits in
  the bots lane's construction zone; Networking StableContentId ×1 multiplayer
  lane). All new tests green (3 raid-timeout MatchTests).
- PlayMode: 31 tests; **all scene-based and all protected tests green** — incl.
  `DemoLoopTests` (menu→play→death→respawn→menu→replay), both VisualHarness
  captures, PhaseC1 host tests, WorldQuerySharedSceneTests. Remaining 18 red are
  one root cause: bare-rig fixtures (Movement/ArmorTier/FixedStep/MotorPerf/
  Attachment) not yet migrated to explicit `ISimWorldQuery` binding — the bots
  lane's announced T2 fixture migration.
- `SmokeRunner.Run`: **ALL CHECKS PASSED** (incl. new per-team spawn asserts).
- `Tools/boundary/boundary check`: my 11 above-baseline findings cleared (role
  moves + beat refactor); remaining 12 above-baseline are all in `Runtime/AI/*`
  (bots lane). 14 findings now below baseline; baseline deliberately NOT updated.
- `Tools/check-simulation-boundary.sh`: cannot run — no system ripgrep on PATH
  (pre-existing environment gap; the zsh `rg` shim is not visible to the script).
- Build: `Builds/Mac/Tarsiege.app` (development client) — built, launched, booted
  with **zero exceptions** in Player.log, quit cleanly. Icon in the bundle.
- Screenshots: 13 bookmark renders + live menu captures (`Screenshots/GUI/
  menu_vista_v2.png` shows the fixed skin + aerial vista).

## Known interactions the other lanes must review

1. **GroundProbe binding race (real-play robustness):** the bots lane binds probes
   from `OfflineBotDirector.Update` — one frame late for fresh spawns.
   `RespawnManager.Spawn` now binds an `OfflineWorldQuery` at spawn time, but ONLY
   when the director exists and no `SimulationHostBootstrap` is present, so
   simulation fixtures still find probes unbound. Long-term this belongs in the
   bots/simulation seam.
2. **PlayMode bare-rig fixtures** (18 red) await the bots lane's binding-fixture
   migration; nothing in this lane blocks it.
3. **PlayerInputRelay moved** to `Runtime/Presentation/` (GUID preserved; prefab
   references intact). If the bots lane holds pending patches against the old path,
   re-apply them at the new path.
4. **ProjectSettings.asset** now carries icon/identifier/splash — flagged for the
   multiplayer lane's CI path filters.
5. Editor note: `PlayerBuilder.*` / `Pipeline.*` batch entry points call
   `EditorApplication.Exit` via their Guard — never invoke them inside a live
   editor (this session's one casualty: the editor was cleanly relaunched after).
6. Credits licences for `scifitrooper` / `faxlab3d` remain **honestly unverified**
   (no licence text exists anywhere on disk); `CreditsTests` stays red by design
   until the actual grant terms are obtained and recorded in `CreditsForge`.
