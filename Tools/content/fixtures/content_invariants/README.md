# content_invariants planted fixtures

Consumed by `python3 Tools/content/content_invariants.py --self-test`. Each file is a
synthetic, minimal Unity scene YAML — a terrain at the origin, two base roots, a
`Managers` object, one flag stand and one flag per team, and four spawn markers per
team. `clean.unity` is the control and must produce **no scene-shaped findings**; every
other file plants **exactly one** defect and names the rule that must fire.

A gate is not trusted green until it has been seen red on every rule it claims to own.
If `--self-test` cannot make a fixture red, that rule is decorative.

| Fixture | Planted defect | Rule that must fire |
|---|---|---|
| `clean.unity` | none — the control | *(none)* |
| `no-spawn-markers.unity` | every `SpawnPoint` component removed | `spawn_markers_per_team` |
| `spawns-deactivated-parent.unity` | Alpha `SpawnPoints` parent `m_IsActive: 0` | `spawn_markers_per_team` |
| `spawn-outside-terrain.unity` | one Alpha marker at (9000, 180, 9000) | `spawn_outside_terrain` |
| `spawns-stacked.unity` | two Alpha markers at an identical position | `spawn_markers_stacked` |
| `spawn-at-fallback.unity` | one Alpha marker authored at `SpawnAllocator.FallbackPosition` | `spawn_at_fallback_position` |
| `duplicate-ordinals.unity` | two Alpha markers share ordinal 100 | `spawn_ordinals_not_unique` |
| `missing-flag.unity` | the Beta `CarryableFlag` removed | `objective_missing` |
| `duplicate-matchdirector.unity` | two `MatchDirector` components on `Managers` | `scene_singleton_count` |

`spawns-deactivated-parent.unity` is the one that matters most. It is the only fixture
here that **`Tools/forge/scene_durability.py` and `SmokeRunner` both pass**: the marker
names are all still present in the YAML (so the inventory count is satisfied) and
`SmokeRunner` enumerates with `FindObjectsInactive.Include` (so the component count is
satisfied), while at runtime `OnEnable` never fires on any of them and
`RegistryOf<SpawnPoint>.Items` stays empty for that team.

Fixtures that are *not* the control also fire `scene_not_in_build`, because they are not
in `EditorBuildSettings`. That is correct and deliberate — the self-test asserts that the
expected rule is *among* those fired, not that it is the only one.

## Guid coupling

The fixtures carry real script guids as literals (`SpawnPoint`, `FlagStand`,
`CarryableFlag`, `MatchDirector`, `GameBootstrap`), because the validator resolves those
guids from the live `.cs.meta` files under `Assets/Scripts`. Rename or recreate one of
those scripts and its meta guid changes, the fixture stops matching, and `--self-test`
goes **fail** rather than quietly green — which is the intended behaviour. Regenerate the
affected fixture rather than relaxing the rule.
