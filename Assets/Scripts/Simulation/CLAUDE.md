# Simulation assembly — determinism rules (loaded only when working here)

This assembly is pure C# with **no UnityEngine reference** (`noEngineReferences: true`,
asserted by `SimulationDurabilityTests`). Everything here feeds the deterministic
60 Hz core; a careless edit desyncs clients or invalidates goldens.

- **Forbidden** (SIM001–007, `Tools/boundary/boundary explain <rule>`): wall-clock
  `Time.*`, unseeded `Random`, direct `Instantiate`/`Destroy`, static `GameEvents`,
  direct `Physics.*`, `NetworkManager`, live input reads. RNG comes from
  `DeterministicRng` named streams only.
- **Every field** in sim-adjacent classes carries `[SimField(SimFieldClass.X)]` —
  SimState/SimConfig/DerivedCache/Presentation. An unclassified mutable field is an
  A2-002 finding. Advice table: `Tools/boundary/a2/simfield-advice.tsv`.
- **Protocol surface is frozen** (A2-006): message schemas, enums,
  `PlayerMovementState`, `SimulationConfig` layout, codec byte sizes. Changing any
  of it requires a `SimulationProtocol.Version` bump + human-blessed goldens.
  Goldens are deny-listed, but stopping is not the deliverable: **author a reviewed,
  git-scoped, self-refusing staged apply script** with a freshness pin and hand it to the user
  (`Tools/session/apply-c4-freeze.sh` is the worked example; full ritual in the root contract
  and the `gate-runbook` skill).
- Stable IDs are append-only, block-allocated (`python3 Tools/content/id_alloc.py`);
  `WeaponTypeIds.Ordered` must stay ascending, paired by index with
  `LegacyWeaponIds` (`ValidateTable` throws otherwise). Append at the end.
- Pipeline stages are append-only and sealed; partial-tick failures latch fatal by
  design — never "fix" that by catching.
- After ANY edit here: `RG=Tools/session/rg-shim.sh Tools/check-simulation-boundary.sh`
  (self-test first) + `Tools/boundary/boundary check` + Simulation EditMode tests.
