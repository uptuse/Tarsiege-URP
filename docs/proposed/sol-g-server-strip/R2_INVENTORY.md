# Exact R2 inventory

The adopted gate counts matches, not policy rows. The nine reported rows expand to exactly 13
offending lines/edges.

| # | Rule | Current source | Concrete violation | Disposition |
|---:|---|---|---|---|
| 1 | R2-REF-001 | `Tarsiege.Networking.asmdef` | direct `Unity.Cinemachine` reference | delete reference |
| 2 | R2-SYM-001 | `NetworkPlayerOwnership.cs:489` | `CinemachineCamera` enumeration | client observer |
| 3 | R2-SYM-001 | `NetworkPlayerOwnership.cs:490` | `CinemachineCamera` enumeration | client observer |
| 4 | R2-SYM-003 | `NetworkPlayerOwnership.cs:496` | `AudioListener` enumeration | client observer |
| 5 | R2-SYM-004 | `NetworkPlayerOwnership.cs:503` | `Renderer` enumeration | client observer |
| 6 | R2-SYM-005 | `NetworkPlayerOwnership.cs:493` | `Camera` enumeration | client observer |
| 7 | R2-SYM-006 | `NetworkPlayerOwnership.cs:26` | `CameraModeController` field | remove concrete lookup |
| 8 | R2-SYM-006 | `NetworkPlayerOwnership.cs:27` | `CameraDirector` field | remove concrete lookup |
| 9 | R2-SYM-006 | `NetworkPlayerOwnership.cs:80` | `CameraModeController` lookup | client observer |
| 10 | R2-SYM-006 | `NetworkPlayerOwnership.cs:81` | `CameraDirector` lookup | client observer |
| 11 | R2-TRN-001 | Networking via Runtime | URP Runtime | reverse Runtime/Networking edge |
| 12 | R2-TRN-002 | Networking via Runtime | Input System | reverse Runtime/Networking edge |
| 13 | R2-TRN-003 | Networking via Runtime | Animation Rigging | reverse Runtime/Networking edge |

## Adjacent debt found during remediation design

These are not included in the number 13, but leaving them unguarded would make the result fragile.

- Runtime also references Cinemachine. The policy has a direct Cinemachine rule but no transitive
  Cinemachine rule. Add one.
- The policy does not directly forbid `Tarsiege.Networking -> Tarsiege.Runtime`. It happens to fail
  today because Runtime reaches three forbidden packages. Add the direct rule, or the architecture
  could regress after a Runtime split while the gate stayed green.
- The current scene stripper only processes scene instances. It does not prove that presentation
  dependencies under `Player.prefab` are absent from the server build. A native BuildReport and ELF
  verdict are mandatory.
- `B1ScenarioCoordinator` directly consumes `Health`, `PlayerMotor`, and `PlayerAvatar`; it must move
  out of core Networking before the Runtime reference can be removed.
- `Tarsiege.Runtime` currently contains four files in the `Tarsiege.Networking` namespace plus two
  cross-layer holder contracts consumed by Networking. Their physical assembly, not namespace,
  creates the edge.

## Files responsible for the Runtime edge

Move these from Runtime into core Networking, preserving namespace and `.meta` GUID:

- `Runtime/Net/LaunchArgs.cs`
- `Runtime/Net/LaunchConfigProvider.cs`
- `Runtime/Net/NdjsonTrace.cs`
- `Runtime/Net/TarsiegeProtocol.cs`
- `Runtime/Net/ISessionControl.cs`
- `Runtime/Match/IMatchAuthority.cs`

Move `Networking/Evidence/B1ScenarioCoordinator.cs` to the evidence composition assembly. Keep
`B1ScenarioTimeline` in core Networking because it is pure and is used by both ownership validation
and the harness.
