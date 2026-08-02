# Dependency graph

## Current graph

```text
Tarsiege.Networking
  -> Tarsiege.Simulation
  -> Tarsiege.Runtime
       -> Tarsiege.Simulation.Unity
       -> Unity.InputSystem                 R2-TRN-002
       -> Unity.Cinemachine                 currently unguarded transitively
       -> Unity.RenderPipelines.Universal   R2-TRN-001
       -> Unity.Animation.Rigging           R2-TRN-003
  -> Unity.Cinemachine                      R2-REF-001
  -> NGO / UTP / NetworkSimulator
```

`NetworkPlayerOwnership` also names concrete input, gameplay, camera, audio, and renderer types.
Consequently the assembly direction makes presentation ownership part of networking.

## Target graph

```text
                          Tarsiege.Simulation
                              ^          ^
                              |          |
                   Tarsiege.Networking   Tarsiege.Simulation.Unity
                    ^       ^    ^                  ^
                    |       |    |                  |
          Runtime adapter   |  Evidence composition|
                    ^       |         ^             |
                    |       |         |             |
               Tarsiege.Runtime ------+-------------+
                    ^
                    |
      Tarsiege.Presentation.Networking  [!UNITY_SERVER]
                    |
             Cinemachine / camera / audio / renderers
```

Edges are read `consumer -> dependency`; arrows above point toward dependencies. In list form:

- Networking -> Simulation, NGO, UTP, NetworkSimulator only.
- Runtime -> Networking, Simulation, Simulation.Unity, and its existing client packages.
- Networking.Evidence -> Networking and Runtime.
- Presentation.Networking -> Networking, Runtime, Cinemachine; excluded when `UNITY_SERVER` is set.
- No edge from Networking to Runtime, Evidence, Presentation, Cinemachine, URP, Input System,
  Animation Rigging, UI, or audio.

## Why this is not a rename

The B1 harness is explicitly a composition/evidence consumer and the Runtime adapter implements a
Networking-owned interface. Core Networking no longer sees the concrete implementation. The gate is
also widened to reject Runtime and Presentation by name plus transitive Cinemachine. Moving the old
code to an unscanned `Tarsiege.Networking.Client` assembly without changing the direction is rejected.

## Dedicated-server compilation

With `UNITY_SERVER`:

```text
compiled:  Simulation, Simulation.Unity, Networking, Runtime,
           Networking.Evidence (only in evidence flavor)
absent:    Presentation.Networking
```

The Runtime assembly still has legacy presentation dependencies today. Reversing the dependency
removes them from core Networking, but does not by itself prove Unity's linker removed them from the
server executable. `parse-build-report.py` plus `verify-server-elf.sh` decide that. If either fails,
the follow-up is a Runtime/Presentation assembly extraction; accepting a baseline is not an option.
