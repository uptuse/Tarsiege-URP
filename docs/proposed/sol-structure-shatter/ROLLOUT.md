# Sole-writer rollout checklist

Apply only from the main checkout with Unity open and Unity MCP connected.

1. Record the current Console and compilation state through Unity MCP; require no pre-existing
   unexpected errors.
2. Replace `Assets/Scripts/Runtime/Presentation/StructureShatter.cs` with the proposed full file,
   preserving its existing `.meta` GUID. Do not copy the proposal header comment if repository policy
   excludes handoff headers from live code.
3. Add the proposed EditMode and PlayMode test files at their target paths and let Unity create their
   `.meta` files.
4. Through Unity MCP, wait for script compilation and inspect every new Console error/warning before
   continuing. Do not edit serialized YAML directly.
5. Wire the multiplayer state adapter:
   - initial/late-join snapshot -> `SeedHealthState(current, max, stateRevision)`;
   - post-confirmation, non-replay transition ->
     `ApplyConfirmedHealthState(current, max, stateRevision)`;
   - never deliver retained cue history; revision `0` is never a confirmed transition.
6. Run focused EditMode tests through Unity MCP:
   `Tarsiege.Tests.StructureShatterTests`.
7. Run focused PlayMode tests through Unity MCP:
   `Tarsiege.Tests.StructureShatterPlayModeTests`.
8. In a normal player-role PlayMode session, inspect a static and a skinned structure through Unity
   MCP screenshots: threshold detach, debris expiry, repair return, and collider restoration at home.
9. In the ordinary player binary launched with `-role=server`, verify no StructureShatter proxy,
   Rigidbody, mesh bake, hierarchy mutation, renderer/collider change, Health subscription effect, or
   per-frame state change. Repeat in a `UNITY_SERVER` build to cover compile stripping.
10. Run the project boundary check and server/client smoke gates. Confirm cosmetic debris is absent
    from `DefaultNetworkPrefabs.asset`, entity policies, lifecycle registries, and simulation content
    hashes.
11. Inspect the final Unity Console through MCP: zero unexpected errors/exceptions and no new warning
    text beyond the count-bounded allowlist.
12. Roll out to one authored prefab first. If `DescribeAuthoringProblem()` is non-null or visual QA
    shows over-grouping, author stable `partPath` stages rather than weakening direct-root uniqueness.

Rollback is the prior `StructureShatter.cs` plus removal of the two new test files and their generated
`.meta` files. No scene/prefab migration is required unless rollout also authors new stage paths.
