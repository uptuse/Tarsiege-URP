# Project Game UI — Menu, Multiplayer, Options, Credits, Skin

## Context

Let Gravity Wait originally had no front end. [`GameBootstrap.Start()`](../Assets/Scripts/Runtime/Core/GameBootstrap.cs)
locked the cursor and spawned the player unconditionally, so there was no game state before
play — no way to start or join a session from the UI, and no credits surface. Four findings
shaped the work:

1. **Options was not missing.** [`SettingsScreen.cs`](../Assets/Scripts/Runtime/Sandbox/Features/SettingsScreen.cs)
   already had FOV, sensitivity, three volume sliders, ToD speed, visual quality, three
   toggles, armor tint, live-apply through `SettingsStore.Changed`, and JSON persistence.
   What it lacked was a `ScrollView` — it was a flat `Styles.Column()` at `width 460f` that
   would overflow the moment rows were added. The work was sectioning and scrolling, not a
   rewrite.

2. **Every attribution the project owes was invisible on a clean clone.** `.gitignore`
   ignores `/Assets/ThirdParty/`, `/Assets/FaxLab3D/` and `/Assets/Textures/`, so both
   existing attribution files — `Assets/ThirdParty/FPSSample/LICENSE.md` (written by
   `CharacterFetch.cs:272` *specifically to satisfy the Unity Companion License*) and the
   ambientCG README — vanish. There was no repo-level LICENSE, NOTICE, THIRD_PARTY or
   CREDITS. Adding CC-BY art made this a compliance gap rather than an omission.

3. **`MenuToggled` does not exist before the player spawns.** `PlayerInputRelay` lives on
   the *player prefab*, so with the spawn held there is no Esc event at the main menu at
   all. The three new screens read `Keyboard.current.escapeKey` directly — the
   `TuningScreen.cs:209-229` idiom. This is not a style choice; the event source is absent.

4. **Esc precedence was already N².** The "is something else up" boolean was hand-enumerated
   across `PauseScreen`, `SettingsScreen`, `CommandMapScreen`, `TuningScreen` and
   `PhotoMode`. Three more screens would have meant **+15 terms across 5 files**.

**Locked design decisions (from the user):**
- Multiplayer goes all the way to two peers connecting (`MULTIPLAYER_PLAN.md`, Phase B1).
- The menu is an overlay in the existing scene, not a new scene.
- SunGraphica art is **optional**: absent skin is a supported look, not an error.
- The multiplayer screen is direct-connect UI over already-built code. It commits to no
  player-count target of its own; `MULTIPLAYER_PLAN.md` *Decisions taken (2026-08-01)* settles
  that separately — Let Gravity Wait is the game, design for 64, ship what passes.

**Structural constraint for the implementer:** the scene and the player prefab are
forge-generated. Hand-editing `TarsiegeSandbox.unity` or `Player.prefab` is overwritten by
the next `ForgeScene` / `ForgePrefabs`. `UIDocument` is `[DisallowMultipleComponent]`, which
is why each screen owns its own child GameObject.

---

## Phase 0 — Seams and precedence

### 0.1 `MenuLayer` — one precedence ladder

[`Runtime/UI/MenuLayer.cs`](../Assets/Scripts/Runtime/UI/MenuLayer.cs). The existing
convention — *each screen owns a `_blockedLastFrame` snapshot and decides for itself* — is
load-bearing and unchanged. `MenuLayer` replaces only the right-hand side:

```csharp
_blockedLastFrame = MenuLayer.Above(MenuLayerId.Pause);   // was a 4-term boolean
```

`ApplyCapture()` additionally became the single owner of cursor lock and
`SetGameplayEnabled`, replacing five independent call sites. That removes a whole bug class:
closing one surface could previously re-lock the cursor while another was still open.

**Precedence is NOT draw order.** `MenuScreen` draws at 70 but arbitrates at 50 (it is the
root, so anything it opens must be able to take Esc off it); `TuningScreen` draws at 60 but
arbitrates at 90 (a dev overlay always wins). Conflating them looks like a tidy-up and
breaks both.

| Precedence | Layer | Draws at |
|---|---|---|
| 90 | Tuning | 60 |
| 80 | PhotoMode | — |
| 70 | Credits | 72 |
| 60 | Multiplayer | 71 |
| 50 | Menu | 70 |
| 40 | Settings | 50 |
| 30 | CommandMap | 40 |
| 20 | RouterModal | 0 |
| 10 | Pause | 45 |

`PhotoMode` registers its layer but deliberately does **not** call `ApplyCapture()` — it
wants the cursor *locked* for mouse-look, the opposite of every other surface.

### 0.2 `ISessionControl` — the Runtime↛Networking seam

[`Runtime/Net/ISessionControl.cs`](../Assets/Scripts/Runtime/Net/ISessionControl.cs), shaped
exactly like `IMatchAuthority`: interface, null default, static holder, `SubsystemRegistration`
reset. `MultiplayerScreen` lives in `Tarsiege.Runtime`, which does not reference
`Unity.Netcode`, so it talks to this and `Tarsiege.Networking` pushes an implementation in.

Enums are `SessionStatus` / `SessionRoleKind`, **not** `SessionState` / `SessionRole` —
those already exist as nested types on `NetworkSessionController`, and identical names in the
same namespace tree resolve in ways people misread.

`SessionControl.Set` rewires the inner subscription and immediately re-fires, so a screen
that outlives a session swap keeps receiving. `StatusChanged` is cleared only in the
domain-reload hook; doing it in `Set(null)` would unsubscribe the open screen on every
teardown.

---

## Phase 1 — Credits data

[`CreditsManifest`](../Assets/Scripts/Runtime/UI/CreditsManifest.cs) (ScriptableObject) is
forged by [`CreditsForge`](../Assets/Scripts/Editor/Build/CreditsForge.cs) into
`Assets/Resources/Data/Credits/Credits.asset` — tracked, so it survives a clean clone — and
the same table generates `THIRD_PARTY.md` at the repo root. One source, two distribution
channels: the shipped build and the source tree.

`licenseVerified` is the field that matters. SciFiTrooper and FaxLab3D licences are **not
recoverable from this repository** — both directories are gitignored and carry no licence
file. The forge writes them as unverified and warns; `CreditsTests` fails until someone reads
the actual terms. That failure is intentional: asserting a licence nobody has read is worse
than admitting we have not.

---

## Phase 2 — The screens

### 2.1 The boot gate

`GameBootstrap` gained `HoldForMenu` (a plain static — there is no second implementation to
swap, so an interface would be ceremony) and `BeginPlay(bool spawnLocalPlayer = true)`. Every
`Awake` runs before any `Start`, so `MenuScreen.Awake` setting the flag is deterministic
without touching script execution order. **When `HoldForMenu` is false, behaviour is
byte-for-byte identical to before** — which matters because `SmokeRunner`, `ScreenshotTool`
and `FlythroughRecorder` all open this scene. `MenuScreen` also skips the gate entirely in
batch mode.

### 2.2 The one non-obvious bug

`SettingsScreen` draws at **50**, below `MenuScreen` at **70**. Opening OPTIONS from the menu
would put it behind an opaque backdrop, so `MenuScreen.Suspend()` hides itself and releases
its layer, and `Resume()` restores both **and calls `MenuLayer.ApplyCapture()`**.

That last call is mandatory. `SettingsScreen.Close()` runs its own capture path on the way
out, and without the re-derive the menu comes back with a hidden, locked cursor. It is
invisible until you actually click OPTIONS and then CLOSE. `MultiplayerScreen` (71) and
`CreditsScreen` (72) draw *above* the menu and need no suspend.

`SettingsScreen` gained `public event Action Closed` for this — an event rather than the menu
polling `IsOpen`, because `MULTIPLAYER_TEMPLATE_AUDIT.md:116-122` rejects poll-every-frame UI.

### 2.3 The recents list is not discovery

The project has no Lobby/Relay by design, so there is nothing to enumerate.
[`ServerBookmarkStore`](../Assets/Scripts/Runtime/Net/ServerBookmarkStore.cs) records
endpoints this machine actually connected to — which is what direct-connect games ship, and
it is honest. Note `public int port`, **not `ushort`**: Unity's serializer is unreliable on
`ushort` and the value silently round-trips as `0`, which then reads as a transport bug.

---

## Phase 3 — Networking Phase 1

| Question | Decision | Why |
|---|---|---|
| Same prefab or variant? | **Same prefab** | `NetworkPlayerOwnership.Awake` already pre-gates for offline. A variant doubles the `GlobalObjectIdHash` surface and gives `SmokeRunner`/`ArmorTierTests` a second prefab to disagree about. |
| Transform sync | **`NetworkTransform`, `AuthorityMode = Server`** | `MULTIPLAYER_PLAN.md` Phase 0 exists to answer *"how bad is skiing at 100 ms unpredicted?"*. Owner authority feels better during bring-up but makes that number unmeasurable — the owner never eats RTT on its own movement. Feeling the latency **is** the deliverable. `PrefabForge.OwnerAuthoritativeMovement` flips it for a connection-debugging session. |
| Player spawning | **NGO auto-spawn via `NetworkConfig.PlayerPrefab`** | A custom `SpawnAsPlayerObject` hook is code we would delete. |
| Spawn position | **The transform's authority places** via `SpawnPoints.TryPick` | Placement from the non-authoritative side does not replicate and the player snaps back. Server places by default; the owner places if the prefab is flipped to owner authority. |
| `EnableSceneManagement` | **`false`** | With it on, NGO re-loads `TarsiegeSandbox` on the client, destroying Managers and the UI and re-running `GameBootstrap`, while the `DontDestroyOnLoad` session object survives. |

If owner authority is ever switched on, it is guarded mechanically rather than by intention:
a named constant in `PrefabForge` plus a one-time **server-side** warning in
`NetworkPlayerOwnership`, so a bring-up shortcut cannot quietly become the shipping default.

**Three real defects fixed on the way:**

- `SetOwnerPresentation` disabled `Camera` and `AudioListener`, but the player rig has
  neither — they live on the scene's MainCamera. The actual contention is the
  **`CinemachineCamera`** at Priority 20 that `PrefabForge` puts on every rig: a remote
  player's would steal the single scene `CinemachineBrain`. Now disabled with the rest.
- `OnNetworkSpawn` never raised `GameEvents.PlayerSpawned`. `UIRouter`, `MatchDirector` and
  `BaseAlarmSystem` all bind on it, so HUD, alarm and match wiring were dead in a session.
- `UIRouter.ResolveAvatar` fell back to `RegistryOf<PlayerAvatar>.Items[0]`, which in a
  session can be a **remote** player. It now prefers `LocalPlayerContext` and refuses the
  registry fallback while networked.

`NetworkObject.OnValidate → CheckForInScenePlaced()` flips the public serialized
`SceneMigrationSynchronization` when the temp GameObject is built inside a scene that is in
the build list — and `TarsiegeSandbox` is. `PrefabForge` resets it explicitly before saving,
or the contaminated value gets baked into the asset.

`NetworkSessionController.autoStartServerInBatchMode` is forced **off** in the forged scene:
it defaults true and would open a listening socket on 7979 during every batchmode
`ScreenshotTool` / `FlythroughRecorder` run. A real dedicated-server build still autostarts
through the `UNITY_SERVER` branch.

The `NetworkSession` object must be a scene **root** — `NetworkManager.OnEnable()` calls
`NetworkManagerCheckForParent()` and then `DontDestroyOnLoad`; nested it throws in a player
build.

---

## Phase 4 — Skin pipeline

Source: *Sci Fi Game UI Collection FREE Version* (SunGraphica, CC BY 4.0) — 155 PNGs, 52 MB,
plus AI/EPS/SVG/PSD. Drop the archive or the extracted folder at
`ThirdPartyStaging/SunGraphica/` and run `Pipeline.ForgeUiSkin`.

**Only White variants are imported, and tinted at runtime to `Styles.Accent`.** The pack
ships Green/Blue/Purple/Yellow/White. Let Gravity Wait uses neutral UI chrome while team
identity remains Gale green or Forge orange; tinting a neutral source keeps one file set
instead of five and lets the runtime palette reskin the UI without touching a texture.

**The rule that prevents a data-loss bug:** the manifest is derived from what exists in the
committed output folder, **never** from staging. Otherwise a developer without the archive
runs the forge and silently wipes a good manifest for everyone while the PNGs sit right there
on disk. So `EnsureStaged()` (optional) → `CopyFromStaging()` (optional) →
`ScanCommittedArt()` (**always**).

Format guards against the `AssetFetcher.PickExt` class of bug ("the material still builds, so
it fails silently"): extension whitelist, PNG magic-byte verification of *content* before
writing, post-import decode assertion, and 9-slice bounds assertion. 9-slice borders come
from a hand-authored table — auto-detecting from alpha produces plausible-looking wrong
values, which is the exact failure mode being defended against.

> **Slice units are IMPORTED pixels, not source pixels.** The postprocessor caps sources at
> `maxTextureSize` 1024, so a 1770-wide frame lands at 1024 and a border authored against the
> source reads ~1.7× too wide. Tune against the `width`/`height` recorded in
> `SkinManifest.asset`.

Import settings live in `TarsiegeTexturePostprocessor.Apply()`. Mips are **off** for two
independent reasons, and the second is the one that bites: UI Toolkit's dynamic atlas
*excludes* mipmapped textures, so leaving them on silently costs a draw call per element.

---

## Critical files

**New:** `Runtime/UI/{MenuLayer,MenuScreen,MultiplayerScreen,CreditsScreen,CreditsManifest,UiSkinManifest,SkinLibrary}.cs` ·
`Runtime/Net/{ISessionControl,ServerBookmarkStore}.cs` · `Runtime/Core/SpawnPoints.cs` ·
`Editor/Build/{CreditsForge,UiSkinForge}.cs` · `Networking/Match/NetworkMatchAuthority.cs` ·
`Networking/Bootstrap/NetworkSessionBridge.cs` · `THIRD_PARTY.md`

**Modified:** `GameBootstrap.cs` (gate) · `IMatchAuthority.cs` (`Changed`) · `UIRouter.cs`
(local-player binding + precedence) · `SettingsScreen.cs` (sections/scroll/credits +
`Closed`) · `PauseScreen.cs`, `CommandMapScreen.cs`, `TuningScreen.cs`, `PhotoMode.cs`
(precedence) · `RespawnManager.cs` · `PrefabForge.cs` · `SceneForge.cs` · `SmokeRunner.cs` ·
`Pipeline.cs` · `TarsiegePaths.cs` · `TarsiegeTexturePostprocessor.cs` ·
`Tarsiege.Editor.asmdef`, `Tarsiege.Networking.asmdef` · `NetworkPlayerOwnership.cs`

**Reuse, don't rewrite:** `Styles.*` · `Forge.CreateAsset`/`EnsureFolder`/`SetProp` ·
`TarsiegeTexturePostprocessor.Apply`/`Matches` · `IMatchAuthority` as the seam template ·
`SettingsStore`/`ProfileStore` as the JSON-store template · `CharacterFetch`'s degradation
shape · `TuningScreen.BuildUi` as the scroll template · `SettingsStore.OverridePath` as the
test hook.

---

## Tests

All EditMode. `UiPlumbingTests` (precedence ladder, session seam, match-authority events),
`CreditsTests` (the compliance gate), `SettingsStoreTests` (round-trip + the
missing-field migration hazard), `UiSkinTests` (fallback contract, slice bounds, attribution,
size budget).

**Not worth testing**, and deliberately absent: VisualElement tree shape, resolved pixel
layout, golden-image diffs, "clicking the button calls the method". A two-peer automated test
is **structurally impossible** — NGO's `Unity.Netcode.TestHelpers.Runtime` assembly does not
ship in this package snapshot, so `NetcodeIntegrationTest` is unavailable. Two-peer
verification is manual.

---

## Verification

1. `mcp__unityMCP__refresh_unity` → check `Logs/Editor.log` for `error CS`.
   **Note:** Unity relocates its log to the project-relative `Logs/Editor.log` shortly after
   launch. `~/Library/Logs/Unity/Editor.log` goes stale and will report a clean build
   forever — read the project-relative one.
2. `run_tests` EditMode + PlayMode. The pre-existing 27 + 15 must stay green.
3. `Pipeline.ForgeCredits` → `Credits.asset` **and** `THIRD_PARTY.md` regenerate.
4. `Pipeline.ForgeUiSkin` **without** the archive → actionable warning, exit 0, existing
   manifest left intact.
5. `Pipeline.ForgeUiSkin` **with** the archive → `[Forge] OK` per file, `ATTRIBUTION.txt`
   written first.
6. `Pipeline.ForgePrefabs` → `Player.prefab` has `NetworkObject`/`NetworkTransform`,
   `SceneMigrationSynchronization` uncontaminated, registered in `DefaultNetworkPrefabs`.
7. `Pipeline.ForgeScene` → new validation lines pass. `Pipeline.RunSmoke` → all checks pass.
8. **Clean-clone rehearsal** — clone to a scratch dir, `ForgeScene` + `RunSmoke`. The only
   thing that proves the attribution actually survives, which is the point of Phase 1.
9. Play mode, single player: menu appears, PLAY spawns and locks the cursor, Esc reaches
   Pause. **Click OPTIONS → CLOSE and confirm the cursor is still free.**
10. Play mode, two peers (Multiplayer Play Mode): HOST on one, JOIN `127.0.0.1:7979` on the
    other. Both capsules appear, each moves the other's view, the HUD binds to the *local*
    player, and only one Cinemachine vcam is active per peer.
