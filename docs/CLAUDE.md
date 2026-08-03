# docs — what may be written where (loaded only when working here)

- **`MULTIPLAYER_DESIGN.md` is the contract**, cited elsewhere by `§C` anchor. Every execution map
  says it explicitly: *a disagreement between that file and DESIGN is a bug in that file.* Changing
  DESIGN is a design act, not an edit — and a contradiction between two contract docs is a
  stop-and-escalate tripwire.
- **`adr/` is immutable. Never edit a decided ADR — write a new one that supersedes it.** A new
  decision *requires* an ADR; index in `adr/README.md`.
- **`STATUS.generated.md` is generated** by `Tools/generate-status.sh` (`--check` gates drift).
  It is the only place volatile numbers live — never hand-write counts into DESIGN or PLAN, and
  never hand-edit the generated file. Assume it may be behind HEAD; re-generate rather than trust it.
- **`POSTURE.md` is the one hand-written volatile file** and the authority on what lane is open.
  Keep it under ~25 lines with a current `Last-Reviewed:` date; the SessionStart hook injects it
  with a staleness banner. It supersedes any roadmap doc on the question "is this lane active?".
- **`proposed/` is not code.** `.cs.proposed` files are not compiled, not referenced by any asmdef,
  and greps hit them. **A proposal is not an integrated phase** — never promote one into `Assets/`
  as a side effect, and never report a phase complete because the code "exists".
- Preregistration and result docs (`*_PREREGISTRATION.md`, `*_B1_RESULT.md`, `EVIDENCE_ENVELOPE.md`)
  are **frozen**: `MULTIPLAYER_E_PREREGISTRATION.md` is hashed into every run manifest, so any edit
  creates a different experiment. Do not tidy them.
- ⚠ **`DISCOVERY_PROTOCOL.md` and `IDENTITY_BOUNDARY.md` are parsed by their own test suites**
  (`DocumentContractTests` in `Tools/services/registry/` and `Tools/services/identity/`). Editing
  their prose breaks tests — run those suites after touching them.
- Execution maps (`*_EXECUTION_MAP.md`) are decomposition, never authority. Reviews and
  implementation reports are historical verdicts, not instructions.

Default posture: **propose, don't decide.** New direction goes to `proposed/` or an ADR draft for
the user, not into the contract.
