# First-person weapon recipes

Each emitted `VM_gun_*` has one `FPW_gun_*.asset`. The Light, Medium, and Heavy
viewmodels reference the same asset, so framing, palm offsets, wrist rotations,
elbow hints, finger curls, and animation rollout cannot drift between tiers.

For now, Light, Medium, and Heavy armor all bind `TIER_Light` in first person.
Their third-person bodies remain distinct. This makes every approved hand recipe
operate in one skeleton/bone space until per-tier 1P retargeting is revisited.

`FP_Animation_StableGrip.asset` is the shared safe motion recipe. It contains all
idle, movement, fire, reload, and equip offsets. Imported Humanoid rotation and
support-hand release are opt-in; leave them disabled unless an animation was
authored and visually approved for that weapon's exact grips.

## Tuning workflow

1. Tune framing with F8. Scale remains tier-compensated and is not stored in the
   shared recipe.
2. Tune the right hand with F9 and the left hand with F10.
3. Use **Save framing to recipe** or **Save both hands to recipe**. Saving updates
   only that section of the asset and synchronizes every loaded armor tier. A hand
   save cannot overwrite framing, and a framing save cannot overwrite hand data.
4. Test idle, fire, reload, equip, and weapon switching. A saved wrist rotation
   must remain the final authority throughout every grip-locked action.

Elbow values are small camera-space pole corrections, not joint positions. Both
the panel and recipe application clamp each axis to `-0.5 ... +0.5`; use `(0,0,0)`
for the automatic elbow solve. Finger curl, trigger-index ratio, and thumb ratio
live in the same per-weapon recipe so they also remain identical across armor tiers.

`LockedGunForge` reapplies these assets after regeneration, so forging cannot
silently restore obsolete hand values.
