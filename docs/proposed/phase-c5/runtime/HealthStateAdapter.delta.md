# `HealthStateAdapter` — EXISTS, LANDED. This is a delta, not a candidate.

The C5 README tables `runtime/HealthStateAdapter.cs.proposed` as a new file to be written.
**It was written and landed by C3.** `Assets/Scripts/Runtime/Core/HealthStateAdapter.cs`,
`ComponentTypeId(4)`, registered, tested by `C3HealthStateAdapterTests`.

A `.cs.proposed` copy of a landed, tested file is a fork: it goes stale silently and
reviews as a rewrite instead of a diff (README's own rule for existing files). So this is
the anchor list instead.

## The adapter itself: NO CHANGE

```csharp
public ushort SchemaVersion => HealthState.CurrentSchemaVersion;   // follows 1 -> 2 free
public byte[] Capture() => HealthStateCodec.Serialize(_health.CaptureSimulationState());
public void Restore(ReadOnlySpan<byte> s) => _health.RestoreSimulationState(HealthStateCodec.Deserialize(s));
```

Every member already delegates. The schema version is read from the struct, the codec sizes
itself, and `AppendExact`/`AppendDiagnostic` call through to the state. **The adapter needs
zero edits for HealthState v2** — which is the payoff for C3 having written it as a
delegation rather than a copy, and worth saying out loud because it is the reason the F21
merge is a small change rather than a large one.

## `Health.cs` — the two anchors that DO change

| Anchor | Today | After |
|---|---|---|
| `Health.CaptureSimulationState()` | returns `{ Current, Team = (byte)team, MaxHealthAtCapture = maxHealth }` | + `DeathTick = _deathTick`, `DespawnCommitTick = _despawnCommitTick` |
| `Health.RestoreSimulationState(in HealthState)` | validates, then `Current = state.Current; team = (Team)state.Team;` | + `_deathTick = state.DeathTick; _despawnCommitTick = state.DespawnCommitTick;` |

Both keep their existing guards verbatim — the `Validate()` throw and the bitwise
`MaxHealthAtCapture` mismatch throw (*"Health config mismatch: live max … differs from
capture max …"*). Those are the checks the F21 merge exists to preserve.

New backing fields on `Health`, both `[SimField(SimFieldClass.SimState)]`:

```csharp
ulong _deathTick;            // latched by the death transition, cleared by revive
ulong _despawnCommitTick;    // authority only, at or before the frontier
```

and the read-only surface the plan's §2.1 asks for, restated against what landed:

```csharp
public SimTick DeathTick => new SimTick(_deathTick);
public SimTick DespawnCommitTick => new SimTick(_despawnCommitTick);
public bool IsDead => _deathTick != 0UL;
```

**`IsAlive` stays `Current > 0f` and must NOT become `!IsDead`.** The landed `Repair`
raises `Current` above zero one frame before the revive threshold clears the death, so the
two predicates deliberately disagree during that window — see the argument at the foot of
`DeathCommitment.cs.proposed`. Changing `IsAlive` silently changes revive behaviour on
generators, switches and turrets, all of which subscribe to `Revived`.

## Tests that MUST move in the same commit

These are landed assertions that read `11`. They are not collateral damage; they are the
gate that proves the append was an append.

| Test | Assertion today | After |
|---|---|---|
| `C3StateCodecTests.HealthStateRoundTripsBitExactly` | round-trips 3 fields, `ByteSize == 11` | 5 fields, `ByteSize == 27` |
| `C3HealthStateAdapterTests.RestoreReturnsExactStateWithoutPresentationNotifications` | 3 fields | + the death pair, and **still no notification** |
| `C3HealthStateAdapterTests.RestoreRejectsDifferentFrozenMaximum` | unchanged | unchanged — the guard this proves must survive verbatim |
| `C3HealthStateAdapterTests.InvalidStateIsRejectedBeforeMutation` | unchanged | + the two new invalid shapes (`commit_without_death`, `commit_before_death`) |

## The new test R20(2) requires, and the order of its assertions

```csharp
[Test]
public void DeathRoundTripsThroughCaptureAndRestore()
{
    // FIRST assertion, before anything else: the adapter is REGISTERED.
    // A round-trip test against an unregistered adapter passes while proving nothing —
    // it exercises a codec, not the state pipeline — and that is the false green this
    // ordering exists to prevent. The registry count is the cheapest possible proof
    // that the thing under test is wired into the thing that matters.
    Assert.That(StateAdapterRegistry.Count, Is.GreaterThan(0));
    Assert.That(registry.Contains(HealthStateAdapter.StableComponentType), Is.True);

    // ... kill, capture, revive, restore, assert DeathTick returns latched and
    //     DespawnCommitTick survives; assert the exact hash differs between a live and a
    //     dead capture (otherwise the death is not in the hash and divergence is blind).
}
```

## Pre-declared fingerprint atoms

**NONE from this file.** `Runtime/**` is outside the A2-006 surface entirely — the surface
is Simulation-assembly constants, protocol-visible enums and governed struct layouts. The
`Health.cs` and adapter edits are gated by the Roslyn ratchet (SIM001–007) and the EditMode
suites, not by A2-006. The fingerprint movement for this milestone comes wholly from
`HealthState.cs.proposed`, which declares its two lines there.
