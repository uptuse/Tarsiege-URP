<!-- Proposed decision aid, 2026-08-20. Pre-gate review of the landing waves; supersedes
     WIP_LANDING_REVIEW.md where they conflict. Delete after the WIP lands or is shelved.
     Produced editor-free (read-only static analysis + git archaeology); every gate named
     here still has to actually RUN before any commit claims done. -->
# Pre-gate findings — the landing waves, reviewed

Three parallel adversarial reviews (movement, lifecycle/networking, presentation + strays)
against snapshot diffs taken 2026-08-20. Tree was live (weapon-cleanup-agent editing wave 1).

## 1. Corrections to the four-wave map

1. **Wave 2's tune already shipped.** `dragFreeSpeed` 50→75 and the softcap **enforcement
   deletion** landed 2026-08-05 in `69da0065` (the "aging-out checkpoint" that swept in-editor
   tuning WIP). Every playtest since ran uncapped. The glide-jet red exists because *nothing
   reads* `jetVerticalSoftCap` anymore (declaration at `PlayerMotor.cs:276` + a stale comment;
   the ledger row is blessed to 2026-09-30). The actual dirty `PlayerMotor` diff is the
   **ski-glue wall-thrust feature** (new `glueThrustAcceleration` 24, `glueThrustCap` 72,
   glue input-language rework) — reviewed low-risk overall, see §4.
2. **The dirty `SkiGlueGauntletForge.cs` fixes an existing HEAD compile break.** Committed
   `SceneForge.cs:2283` calls `SkiGlueGauntletForge.PlaceInScene(null)`; that method exists
   only in the dirty file. A fresh clone of HEAD does not compile `Tarsiege.Editor` — the
   same class `1e5a2ec5` fixed for MountainRingForge. Front of the landing queue.
3. **`Tools/playtest`'s 47 dirty files are session evidence** (screenshots + `sessions/*.jsonl`
   + a `BASE_REEL_ENABLE` marker), not tooling. Nothing to review; archive or gitignore.

## 2. Landing order (each step gated before the next)

1. **Repair pair** — `SkiGlueGauntletForge.cs` + `SkiGlueGauntletDirector.cs` (fixes §1.2;
   Director's activate-in-scene approach also kills the layer-16 runtime-collider host latch).
   Gates: affected forge re-run + smoke + scene-durability.
2. **Wave 3 (lifecycle/networking)** — verdict: **code is gate-ready quality** (no blocking
   defect in ~820 added lines; frozen-protocol check PASS: `Assets/Scripts/Simulation`
   byte-clean, zero RPC/NetworkVariable added, zero A2-006/007 triggers) — **but the landing
   doc's 7-file list is wrong in both directions.** Exact set in §5.
   Gates: Roslyn ratchet + EditMode/PlayMode, reddiff SAME/IMPROVED, nonzero counts,
   assert the 7 new fixtures actually executed.
3. **Wave 4 safe set** — HUD trio + `HudArtLibrary` (+`HUD2026` resources + tests),
   `GlueViewTilt` + tests, `VisualQualityProfile` + re-forged quality assets (far-clip
   3500→6000 fix), `SkyDirector`, `RuntimePresentationHooks`, `TracerPresentation`,
   `BaseComplexForge` + ceiling assets, `TarsiegeTexturePostprocessor`, FX explosion cluster
   (`ExplosionVfxController` + `ExplosionFxForge` + `FxGauntlet` — coordinate with the weapon
   agent: `PrefabForge` bakes the same Mortar numbers), Diagnostics cluster + the
   StaticGripPoseKeeper reset (§6) in the same commit.
4. **Holds:**
   - **Weapon wave** — weapon-cleanup-agent's lane. Includes `Runtime/Weapons/*`,
     `ReplicatedWeaponFireCue`, `NetworkPrefabCanonicalData.cs` (its presentation-exemption
     additions are literally the wave-1 to-do), `RuntimePresentationHookInstaller` (needs
     untracked `WeaponShotFeedback`).
   - **Vehicle/tether cluster** (own decision, gate-worthy): `FlyerMotor` GroundSkimmer mode,
     `VehicleDefinition` locomotion enum, `VehicleSeat` R35 tether (+new `[SimField]`s),
     `VehicleJetRig`, `ShipVisualForge`, `ExhaustFxForge`, `SupplyCrate` (needs
     `PlayerAvatar.TryEquipDroppedWeapon`), `PlayerAvatar`/`PlayerAnimationDriver`/
     `CameraModeController` (all compile-coupled to `VehicleCameraActive`),
     `ApplyExternalFrameMotion` in `PlayerMotor`, the 4 dirty vehicle prefabs + Player.prefab,
     and **`NetworkPrefabRevision.g.cs`** (GENERATED; its 7002/7003 digests describe the
     uncommitted prefab edits — committing digests without their prefabs poisons connection
     approval for that checkout).
   - **Horizon set** — `HorizonParallaxLayer` deletion is **MUST-NOT-LAND-ALONE**: safe only
     with `MountainRingForge.cs` + re-forged `TarsiegeSandbox.unity` + `M_MountainPanorama.mat`
     + panorama texture + postprocessor rule, and the set is blocked by two defects (§4.1–.2).
     The scene is the shared surface every wave serializes into — land it last.
   - **Wave 3 spawn stragglers**: `SpawnPoints.cs` (`EnsureAboveActiveTerrain`, the F0059-shaped
     under-map cold-start fix) + `RespawnManager.cs` (inseparable pair) — ride wave 3 or
     immediately after with the same gate class.

## 3. Open owner decisions (deferred 2026-08-20)

- **Jet climb** — owner explicitly deferred. Options preserved: (A) bless the uncapped jet:
  re-pin test to ~22 climb / apex band ~50, delete dead fields, drop ledger row, reopen F0009;
  (B) restore the Aug-3 hard clamp: one line, test greens, but a literal velocity clamp that
  eats earned launch speed — momentum-rule regression, ledger row says "do NOT quietly clamp";
  (C) cap-the-add at `PlayerMotor.cs:1096` (`_velocity.y = min(y + thrust·dt, max(cap, y))`):
  jet stops pushing at 14 but never deletes carried speed; existing test passes untouched,
  cap becomes a live dial. Until decided, the blessed red stands (expiry 2026-09-30).
- **Vehicle cluster scope** — land as one gated feature commit, or park past the playtest.
- **`SkyDirector.ApplyMoon`** drops the `_sunDriven` gate (moon now driven from `sunElev`
  even when SkyDirector doesn't own the sun) — probably intended; one deliberate look.

## 4. Defects found (fix before their wave lands)

1. **Re-forged scene has NO `MountainRing` root** (0 hits; HEAD has 1) — violates
   `Tools/forge/scene-inventory.tsv:53` (`mountain_ring min 1`); scene-durability gate goes
   red if this scene lands. Re-forge with the ring present, or amend the row in-change.
2. **Black-mountain bug**: `MountainRingForge.BuildBand` allocates `new Color[cols*Rows]` and
   never writes an element while the backdrop shader renders vertex colour only — next
   re-forge produces solid-black bands. Also `UploadMeshData(true)` makes the mesh
   non-readable, contradicting the deleted comment's warning.
3. **`PlayerMotor.ApplyExternalFrameMotion`** (dropship carry) teleports the sim frame with no
   collision check and mutates sim position outside the tick — multiplayer lane must confirm
   authority-only invocation before the vehicle cluster lands.
4. **Wave-3 F5 (low)**: a throw *inside* `RegisterAvatarColliders`' loop escapes the unwind
   (map written only after the loop) → retry hits duplicate derived ids. F6 (low): unwind
   deliberately leaves `BindHealthIdentity` residue; bounded by the 192 reserve; comment owed.
5. **Pre-existing, ledger-not-fix**: `PooledEntityLifecycleBackend.TryPromote` (~:312–328)
   leaks a LIVE ordering slot when `TryRegisterColliders` fails after `TryBegin`.
6. **Performance tier far clip 4600 < band radii 4700/4900/5100** — ring will far-plane-clip
   on that tier when it returns (High is fixed at 6000).
7. Minor: stale tooltip at `PlayerMotor.cs:266` (says dragFreeSpeed 50); `jetForwardSoftCap`
   equally dead — decide its fate with the jet-climb call; wall-thrust pays full energy drain
   near the 72 cap for near-zero gain.

## 5. Wave 3 — the exact commit

Rides (9 source): `Networking/Bootstrap/NetworkSessionBridge.cs`,
`Networking/Players/LifecycleOrderingPolicy.cs`, `Networking/Simulation/
{PooledEntityLifecycleBackend,SandboxSimulationSessionInstaller,SessionCapabilitiesInstaller}.cs`,
`Runtime/Simulation/{IAuthoritativeLifecycleOrdering,SimulationDamageEgress,
SimulationHostBootstrap,SimulationRuntimeBridges}.cs`.
`SessionCapabilitiesInstaller` is REQUIRED (it is the sizing line — without it the
structural-exhaustion fix silently doesn't land: 2137 live vs `new LifecycleOrderingPolicy(2048)`);
`SimulationRuntimeBridges` is REQUIRED (compile: `RetireEntity` called from
`SimulationHostBootstrap.AbandonAvatarRegistration`).

Rides (tests): modified `EditMode/Simulation/D3bHostNeverPredictsTests.cs` (authority-literal
3→4) + `PlayMode/C4ShippingSceneBindPlayModeTests.cs` (scene-vs-lifecycle collider split) —
landing source without these leaves two tracked tests newly red; plus 7 new files each with
`.meta`: `EditMode/Networking/{AvatarDisconnectIdentityReleaseTests,AvatarRouteRetirementTests,
DamageEgressBindAtomicityTests,LifecycleOrderingCapacityTests,LifecycleOrderingLifetimeTests}.cs`,
`EditMode/Simulation/SimulationHostColliderOwnershipTests.cs`,
`PlayMode/MenuJoinCompositionPlayModeTests.cs`.

Excludes: `NetworkPrefabCanonicalData.cs` (wave 1), `NetworkPrefabRevision.g.cs` (vehicle
regeneration byproduct), everything else dirty. Watch during PlayMode: the three adjacent
expected reds (`RepeatedSessionTests` ×2, `C4ProductionLifecyclePlayModeTests`) for signature
drift — reddiff SAME is the requirement, not an assumption. A full draft commit message with
evidence slots exists in the wave-3 review transcript; fill counts/job ids from the real run.

## 6. StaticGripPoseKeeper — the last unblessed EditMode red

Two honest fixes; the second is the closer precedent:
(a) GlueBoostPad shape — `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.
SubsystemRegistration)] static void ResetStatics() { }` after `FingerBones` (:34) — exempts
the whole type (future mutable statics become invisible to the audit);
(b) **preferred**: add `"StaticGripPoseKeeper.FingerBones"` to
`StaticResetTests.ImmutableLookupTables` (:221–222) beside the two FirstPersonArmPresentation
finger tables — per-field, honest, audit keeps watching the type. Note: the Diagnostics QA
prefabs serialize this script's GUID — the Diagnostics scripts + `Assets/Diagnostics/` content
must land together.
