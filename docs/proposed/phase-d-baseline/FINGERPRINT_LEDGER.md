# D-6 baseline/state protocol ledger

Status: predeclared before runtime code. Current frozen protocol: v10. D-4 is recorded as a
zero-atom skip in `MULTIPLAYER_D4_SCOPE_RESULT.md`, so D-6 owns the next transaction, v11.

This ledger refines `MULTIPLAYER_D6_BASELINE_DESIGN.md` §3/§7 into the exact append-only surface.
History/goldens remain operator-applied only; implementation may make A2-006 red, but no executor
may hand-edit or silently bless the frozen files.

## One governed transaction

### Simulation records

- `enumdecl BaselineControlOperation : byte`: `RequestFull=1`, `AppliedAck=2`.
- `AvatarBaselineFull`: `CurrentSchemaVersion=1`; fields in order:
  `ulong EntityId`, `uint AuthoritativeTick`, `uint Generation`,
  `ulong LayoutFingerprint`, `uint ArmourManifestContentId`, `byte WeaponCount`,
  `uint Weapon0`, `uint Weapon1`, `uint Weapon2`, `uint Weapon3`,
  `float HeadingDegrees`, `byte ComponentMask`, `byte[] ComponentPayloads` with exactly 615 bytes.
- `AvatarBaselineFullCodec.ByteSize=667` literal.
- `AvatarStateDelta`: `CurrentSchemaVersion=1`; fields in order:
  `ulong EntityId`, `uint AuthoritativeTick`, `uint Generation`, `uint BaselineTick`,
  `ulong LayoutFingerprint`, `float HeadingDegrees`, `byte ComponentMask`, `ushort PayloadLength`,
  `byte[] ComponentPayloads` with a maximum of 615 bytes.
- `AvatarStateDeltaCodec.MaxByteSize=652` literal.
- `BaselineControl`: `CurrentSchemaVersion=1`; fields in order:
  `BaselineControlOperation Operation`, `ulong EntityId`, `uint Generation`,
  `uint BaselineTick`.
- `BaselineControlCodec.ByteSize=19` literal.

Component body order and fixed sizes are movement 77, ground 2, energy 39, health 27,
weapon 31, ammo 72, pack 367. Full mask is `0x7f`; delta masks are nonzero subsets.
No field arithmetic or managed name crosses the wire.

`HeadingDegrees` is the reviewed pre-freeze amendment required to make the remote snapshot presenter
the sole position-and-rotation writer: the seven-component aggregate contains no avatar yaw. It is
canonical in `[0,360)` and was added before any v11 history or golden was generated.

### Networking records and permanent IDs

- ID 6 `NetworkPlayerOwnership.BaselineFullRpc(BaselineFullMessage)`, specified-client,
  Reliable, maximum 768 bytes.
- ID 7 `NetworkPlayerOwnership.StateDeltaRpc(StateDeltaMessage)`, specified-client,
  Unreliable, maximum 768 bytes.
- ID 8 `NetworkPlayerOwnership.BaselineControlRpc(BaselineControlMessage,RpcParams)`,
  server, Reliable, maximum 96 bytes.

Each wrapper is a fixed bounded buffer and converts malformed input to
`SimDiagnosticCode.BaselineInvalid`; transport callbacks enqueue only.

### Frozen replacements/deletions in the same transaction

- Protocol message row 4 is removed and its ID remains permanently retired.
- `_replicatedHealth`, `MirrorServerLoadoutForPresentation`, the residual client loadout mirror,
  and Player `NetworkTransform` are deleted only after the two-client successor proof in the
  design is green. If that proof is not green, the v11 history transaction must not run.

### Golden set

The operator script must generate and independently decode: full minimum, full four-weapon
extremes, movement-only delta, all-component delta, request control, applied-ack control, and the
three protocol-message schema rows. Existing vectors must remain byte-identical.

The packed-size gate governs `AvatarBaselineFull`, maximum-size `AvatarStateDelta`, and
`BaselineControl` through `config.tsv`. The movement-only vector is labelled
`AvatarStateDeltaSparse` in the golden file so the existing fixed-size check does not falsely
require a 114-byte sparse message to equal the declared 652-byte maximum; its exact 114-byte
length and mask are asserted by `D6GoldenVectorRoundTripTests` after the operator freeze.

## Refusal conditions

- Any ID other than 6/7/8, any fourth D-6 message, any delivery change, or any payload maximum
  change stops and requires a reviewed ledger amendment.
- F2-B/D-5 may not consume ID 9 until v11 is frozen or D-6 is explicitly rescheduled.
- No history or golden file is edited except by the staged, user-run apply script.
