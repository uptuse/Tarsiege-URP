# Assets/Tests — layout & conventions (loaded only when working here)

Two assemblies, both `autoReferenced: false`, `overrideReferences: true`,
`precompiledReferences: ["nunit.framework.dll"]`, `defineConstraints: ["UNITY_INCLUDE_TESTS"]`.

- **`EditMode/`** references `Tarsiege.Runtime`, `Tarsiege.Editor`, `Tarsiege.Networking`,
  `Tarsiege.Simulation`, `Tarsiege.Simulation.Unity` (+ the two TestRunner assemblies). It sees
  everything, including `Simulation.Unity`, which `Tarsiege.Editor` itself does not reference — so
  forge, editor, and cross-layer tests all belong here. Subfolders `AI/`, `Networking/`,
  `Simulation/`; everything else sits at the root of `EditMode/`.
- **`PlayMode/`** additionally references `Unity.InputSystem` and `Unity.Cinemachine`.
  Tests are `[UnityTest]` coroutines.

## Rules
- **`rootNamespace` is `Tarsiege.Tests` on both asmdefs, and it is the majority convention** — but
  it is *not* universal and nothing lints it. Sub-namespaces are in live use
  (`Tarsiege.Tests.Networking`, `.Lifecycle`, `.Simulation`, `.PlayMode`). **Match the file you sit
  next to**: plain `Tarsiege.Tests` at the folder root, the existing sub-namespace inside a
  subfolder that already uses one. Do not "correct" a neighbour's namespace as a drive-by.
- **There is no shared test base class or helper library — do not invent one mid-task.**
  `PlayMode/VisualHarness.cs` is *not* a base class: it is a standalone screenshot/framing harness
  that loads the real sandbox scene and **must run with a GPU** (no `-nographics`).
- Naming: `<Subject>Tests.cs`; PlayMode twins suffix `PlayModeTests`. Multiplayer work uses the
  phase prefix (`C1*`, `C3*`, `C4*`) so a phase's coverage can be filtered as a set.
- **Adding an assembly reference means editing an asmdef, and asmdefs are a serial-only surface**
  (see the board). Prefer moving the test to the assembly that already references what it needs.
- `SimulationDurabilityTests` asserts `noEngineReferences: true` on the Simulation asmdef — it is
  the compiler-enforced boundary's test twin. If it fails, the ladder broke; do not relax it.

## Running and reporting
Prefer MCP `run_tests` → poll `get_test_job` (`mcp-validation` skill). **Assert a nonzero test
count** — a filter matching nothing reports "0 failed", which is a false green. Record the run with
`Tools/testledger/ledger.py`, then `python3 Tools/testledger/reddiff.py --mode EditMode|PlayMode`;
the verdict must be `SAME` or `IMPROVED`. A newly-red test needs a row in
`Tools/testledger/expected-failures.tsv` (pattern · mode · reason · owner · expiry) **in the same
change** — and the glob must match the **test id**, not the failure message. → `red-set-policy` skill.
