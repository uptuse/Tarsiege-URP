# Required integration changes

This proposal is source-complete for the new schema, adapters, aggregate, tick system, and tests. The
existing components still need the following mechanical seams applied in `Assets` during the C3 PR.
They are listed here rather than silently represented as already-landed code.

## Component seams

1. Change these declarations to `partial`: `WeaponDefinition`, `PackDefinition`, `EnergyPool`,
   `Health`, `WeaponController`, `AmmoInventory`, and `PackController`. Split
   `Runtime/C3ComponentContracts.cs.proposed` beside those types without changing its contents.
2. `EnergyPool`:
   - delete `_regenBlockedUntil` and `Update()`;
   - make `BlockRegen(float)` forward to `BlockRegenC3(float)` and make `MarkEmptied()` forward to
     `MarkEmptiedC3()`;
   - `SimulationHostBootstrap.BindSession` calls `ConfigureC3(config.TickRate)` for every registered
     avatar before the first tick.
3. `WeaponController`:
   - delete `_nextFireTime` and `Update()`; the complete replacement is
     `StepWeaponsAndActionsC3(SimTime)`;
   - `SetLoadout` and `TryFire` call `WeaponDefinition.TryGetAmmoType(out StableContentId)` and only
     call the typed `AmmoInventory` overloads. Empty/zero remains infinite ammo;
   - do not call `StepWeaponsAndActionsC3` from either movement substep.
4. `AmmoInventory`:
   - delete both `Dictionary<string,int>` fields and their string-keyed runtime implementation;
   - make `RestockFull` iterate `slot = 0..AmmoTypeCatalog.Count-1`, and make pickups/HUD use the
     typed overloads;
   - a temporary string bridge may call `AmmoTypeCatalog.TryFromLegacyToken` only during asset
     import or one-time migration. No predicted tick, capture, hash, or lookup may accept a string.
5. `PackController`:
   - `Equip` writes `_equippedPackId = def == null ? 0 : def.StableContentId.Value`; `Unequip`
     clears it;
   - delete `Update()`; the complete fixed-delta replacement is `StepPackC3(SimTime)`;
   - replace `IdHas` decisions with `PackDefinition.ActiveEffect` / `DeployEffect`.
   - `_satchel` and `_deployed` are not avatar payload. They become derived handles into C4's stable
     entity-lifecycle registry. Until C4/C5 moves deploy/detonate/cap eviction to that registry,
     deployable-pack prediction must remain disabled. Calling the current GameObject-reference path
     during rollback would violate completeness.
6. `Health` only gains the C3 capture surface and classifications. Do not move `ApplyDamage`, death,
   `GameEvents`, or `Destroy` here; those are C5.
7. Add `AvatarGameplayActorSet` registration/unregistration beside the existing motor actor set.
   Register `AvatarGameplaySystem.SystemId == 20` once. The system's stable order is:
   `EnergyPool.StepC3` → `PackController.StepPackC3` →
   `WeaponController.StepWeaponsAndActionsC3`, all at `SimStage.WeaponsAndActions`.

## Required field classifications

The EditMode sweep is intentionally strict: every declared mutable instance field on the seven
registered component types needs `[SimField]`. Apply these classifications before enabling the test.

- `PlayerMotor` — `SimState`: `_velocity`, `_wasGrounded`, `_skiing`, `_jetting`, `_diving`,
  `_diveRamp`, `_groundExemptTimer`, `_skiExitTimer`, `_attached`, `_reattachTimer`, `_simPosition`,
  `_prevSimPosition`, `_simulationTickCount`, and the backing fields of `Acceleration` and
  `LastLandingQuality`. `TickScratch`: `_collisionNormals`, `_collisionNormalCount` and current
  command intent (`moveInput`, `spaceHeld`, `skiHeld`) because command ingest overwrites it at every
  tick boundary. `DerivedCache`: component references, `_appliedStepOffset`, `_walkableCos`,
  `_simInitialized`, `_discardDeltaThroughFrame`, `_relay`, `_drivenExternally`. `Presentation`:
  `_accumulator`, `enableRenderInterpolation`, and `ArmorChanged`. Authored movement/armor tuning and
  `ExternalInput` are `SimConfig`. If command ingest does not guarantee a command for every entity on
  every tick, reclassify the held intents as `SimState` and bump `PlayerMovementState` schema; do not
  weaken the test.
- `GroundProbe` — authored distances/rates `SimConfig`; `_controller`, `_normal`, `Grounded`,
  `GroundAngle`, and `GroundCollider` `DerivedCache`; `_smoothedNormal` `Presentation`. The static
  sample offsets are immutable and outside the instance-field sweep.
- `EnergyPool` — `Value`, `capacity`, `regenMultiplier`, `_regenBlockedUntilTick` `SimState`; authored
  rates/delays and `_c3TickRate` `SimConfig`; `_c3Tick` `DerivedCache`; `Changed` `Presentation`.
- `Health` — `Current` `SimState`; `maxHealth`, `team`, `category`, `destroyOnDeath` `SimConfig`;
  `damageModifier` `DerivedCache` rebuilt by PackController; `displayName` and event delegates
  `Presentation`.
- `WeaponController` — `_slot`, `_fireHeld`, `_triggerQueued`, `_spinupTime`, `_bloom`,
  `_nextFireTick` `SimState`; the frozen loadout and gameplay references `SimConfig`; `_c3WeaponTick`
  and lazily loaded grenade/mine definitions `DerivedCache`; audio, beam, viewmodel, deterministic
  evidence overrides, and event delegates `Presentation`. Delete `_nextFireTime`.
- `AmmoInventory` — `_c3Current`, `_c3Caps`, `capMultiplier`, and carried-count backing fields
  `SimState`; `Changed` `Presentation`. Delete the old dictionaries so there is no second mutable
  truth.
- `PackController` — `_equippedPackId`, `IsActive`, `_energyCapBonus` `SimState`; `Current`, component
  references, `_shieldInstalled`, `_cloak`, `_jammer`, and lifecycle handles `DerivedCache` after the
  C4/C5 seam above; `PackChanged` `Presentation`; constants are ignored.

## Ammo asset and caller migration

The current authored tokens are exactly `disc`, `bullet`, `plasma`, `grenade`, `mortar`, `missile`,
and `disc_be`; they map to IDs 1001–1007 in that order. Update all weapon assets and the forge to
write `ammoTypeStableId`; assign a separate nonzero stable content ID to every weapon and pack.
Migrate these runtime callers: `WeaponController`, `BEDiscCradle`, and `HudScreen`. `RestockFull`,
`InventoryStation`, `SupplyCrate`, and carried grenade/mine APIs remain slot/order independent.

After migration, remove `WeaponDefinition.ammoType` and all runtime string overloads. Keeping them
indefinitely would leave G8 open even if captures happen to be canonical.
