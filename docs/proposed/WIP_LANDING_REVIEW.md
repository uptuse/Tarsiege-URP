<!-- Proposed decision aid, 2026-08-19. Not authority; delete after the WIP lands or is shelved.
     2026-08-20: superseded in part by WIP_LANDING_PREGATE_FINDINGS.md — wave 2's premise was
     wrong (the tune shipped 2026-08-05 in 69da0065; the dirty PlayerMotor diff is ski-glue
     thrust), wave 3's file list is corrected there, and two horizon-set defects block wave 4's
     scene leg. Read that file first. -->
# The 52 dirty script files — what they are and how to land them

Written so the land-or-shelve call takes minutes. Until this tree is clean,
`package-clients.sh` refuses to cut new client zips (its honesty gate: a zip must
name the commit it came from), and 3 EditMode reds stay red.

## The dirt is four separate waves, not one

**1. Weapon display & first-person motion (the big one, author-incomplete).**
`LockedWeaponMotionForge` +245, `WeaponMechanicalAnimator` ±134, `PrefabForge` +88,
`LockedGunForge`, `MaterialForge`, `AestheticForge`, plus five untracked scripts
(`FirstPersonWeaponMotion`, `WeaponShotFeedback`, `WeaponIntegratedDisplay`,
`IntegratedWeaponDisplayForge`, `WeaponDisplayMarkupCapture`), the animation
controllers, and the weapon materials. **This wave owns most of the red tests:**
the spinfusor family-shader rows, the ProjectGun anchor rows, the
WeaponMechanicalAnimation rows, and the D9 canonicalization red —
`FirstPersonWeaponMotion` sits on the committed `Player.prefab` (a network prefab)
in the working tree and must be marked *gameplay or presentation* before it can land.

**2. Movement tune (small diff, big consequence).** `PlayerMotor` ±162:
`dragFreeSpeed` 50→75 (kills the F0012 speed plateau — honest top speed lands
≈90 m/s), reworked softcaps. Currently **violates the glide-jet test contract**
(measured climb 21.8 m/s vs `jetVerticalSoftCap` 14): either the tune or the
contract number is wrong — that is a feel decision, then a one-line test/const fix.

**3. Lifecycle/networking wave (looks gate-ready).** `LifecycleOrderingPolicy`
+391, `SimulationDamageEgress` +128, `SimulationHostBootstrap` +116,
`SandboxSimulationSessionInstaller` +77, `IAuthoritativeLifecycleOrdering` +63,
`PooledEntityLifecycleBackend`, `NetworkSessionBridge`. No test currently red
points here. Independent of waves 1–2.

**4. Presentation odds and ends.** `CameraModeController` +44, `SkyDirector`,
`VisualQualityProfile`, `ProjectileFlightFx` +60, ski-glue harness iterations,
`Diagnostics/` (whose `StaticGripPoseKeeper` carries the one remaining
StaticResetTests red — it needs the same 3-line `ResetStatics()` that
GlueBoostPad just got).

## Recommended order

1. Land wave 3 first (own commit, full gates) — it blocks nothing and de-risks the tree.
2. Decide the glide numbers, fix contract-or-tune, land wave 2.
3. Classify `FirstPersonWeaponMotion`, add the `ResetStatics()` to
   `StaticGripPoseKeeper`, finish or explicitly park wave 1 — it is the only
   wave whose tests say "not done yet."
4. Wave 4 rides with whichever wave touches it last.
5. Then: `package-clients.sh` (needs Windows build too, editor closed),
   fresh zips, upload, playtest.

Already committed for you tonight: `MountainRingForge` + `HorizonParallaxLayer`
(HEAD depended on them — fresh clone was broken without them).
