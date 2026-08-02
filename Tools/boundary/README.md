# `boundary` — the §C9 simulation-boundary gate

A Roslyn static analysis of `Assets/Scripts` that **runs without starting the Unity Editor**, without
a Unity licence, and without a NuGet feed. `docs/MULTIPLAYER_DESIGN.md` §C9 says the guardrails should
"start as `rg`-based CI checks; graduate to Roslyn analyzers." This is that graduation.

```bash
Tools/boundary/boundary check
```

```
Tarsiege simulation boundary — §C9

  164 files scanned · semantic model from UnityEngine modules + Library/ScriptAssemblies
  72 simulation · 41 presentation · 32 harness · 19 infrastructure

  Rule     Title                                   Files   Found  Allowed
  ──────── ────────────────────────────────────── ────── ─────── ────────
  SIM001   Wall-clock time in simulation              32      76       76
  SIM002   Unseeded randomness in simulation           2       2        2
  SIM003   Direct Instantiate/Destroy in simulat…      8      13       13
  SIM004   Static GameEvents from simulation           9      28       28
  SIM005   Direct Physics query in simulation         19      24       24
  SIM007   Live input read in simulation               1       1        1

  No regression against baseline (144 recorded).
```

## Commands

| | |
|---|---|
| `boundary check` | analyse, compare to baseline, **exit 1** on regression |
| `boundary report` | full finding list; always exits 0 |
| `boundary baseline --update` | re-record the permitted debt |
| `boundary explain SIM004` | what a rule means and what to do instead |

`--format text\|markdown\|json\|github`. `github` emits Actions `::error` annotations so regressions
land on the diff. `markdown` is what `Tools/generate-status.sh` splices into `docs/STATUS.generated.md`.

## Why not grep

`Tools/generate-status.sh` used to count `Time\.[a-zA-Z]+` with `grep`. On the same 48 files that
regex returns **80** hits where the compiler sees **76**. The four extras:

```
NetworkPlayerOwnership.cs:53   public double ScenarioStartServerTime => …   ← identifier, not the type
NetworkPlayerOwnership.cs:319  _scenarioStartServerTime.Value >= 0d         ← identifier
NetworkPlayerOwnership.cs:320  _scenarioStartServerTime.Value = …           ← identifier
SpawnPoints.cs:26              /// reads <c>Time.time</c> on their behalf   ← doc comment
```

It ignores comments, string literals and `nameof(...)` by construction — they are not expressions in
the syntax tree — and it resolves `using Random = System.Random` aliases and identifiers shadowed by
a local or field.

Direction matters both ways: **SIM006 reports 0** because the only `NetworkManager` mention in
simulation code is inside a comment. A grep would have called that a violation.

Being straight about where it *doesn't* currently help: for SIM003 the old pattern
`\b(Instantiate|Destroy)\(` returns **13** on these files and so does the analyser. The difference is
structural rather than numeric — 10 of the 13 are unqualified calls, and the analyser confirms each
binds to `UnityEngine.Object` rather than to a same-named method on the class. A class that defined
its own `Destroy(…)` would split the two counts; none currently does.

## How it runs without Unity

Two independent facts make this work:

1. **Unity ships a complete .NET 8 SDK** at
   `Unity.app/Contents/Resources/Scripting/DotNetSdk/`, including the Roslyn assemblies at
   `sdk/*/Roslyn/bincore/`. The `boundary` script prefers a system `dotnet`, then falls back to
   Unity's. Reading those files is not driving the Editor — nothing here launches Unity or takes a
   licence seat.
2. **Parsing needs no references.** A semantic model is layered on *opportunistically*: when Unity's
   managed assemblies and `Library/ScriptAssemblies` are on disk, every candidate is bound to a real
   symbol. Without them the detector drops to scope-aware syntactic matching.

Semantic mode only ever **removes** false positives; it never adds findings. On this codebase both
modes return identical counts, which is why a baseline recorded on a developer machine is valid in
Unity-free CI. The mode used is printed on every run — don't infer it.

## The ratchet

`docs/STATUS.generated.md` already stated the principle: *"Track the trend, not the absolute."*
`baseline.json` makes that executable. It records existing debt per file and per rule; `check` fails
only on counts **above** it. So the gate can be made a required check today, against 144 real
findings, instead of waiting for a cleanup that a permanently-red build would only discourage.

Counts are per file so that moving a violation between files stays visible, and a file that gets
worse cannot hide behind one that improved. When you fix something, re-record:

```bash
Tools/boundary/boundary baseline --update
```

`check` tells you when that is worth doing.

## Configuration

`boundary.json` decides **which files are simulation**, and therefore which rules apply. It is the
architectural document here — everything else is bookkeeping.

> ⚠️ **The role table currently shipped is a proposal, not an observation.** It was inferred from
> directory names, because the codebase has no classification attribute and one flat `Tarsiege`
> namespace — exactly the state `STATUS.generated.md` calls "unclassified". **Review it before
> trusting any number this tool prints.** In particular: `Runtime/World` and `Runtime/Base` were
> classed as simulation, and `Runtime/Sandbox` as harness, on directory name alone.

Matching is first-match-wins in written order, so groups run most-specific first — that is how
`**/*VisualController.cs` pulls a file out of `Runtime/Movement/` without restating the directory.

Roles: `simulation` (rules are errors) · `presentation` · `infrastructure` · `harness` ·
`unclassified` (reported as BND001, no other rule applies).

`exemptions` are permanent reasoned carve-outs and **require** a `reason`, which is printed in the
report — an exemption has to argue for itself. Temporary debt belongs in the baseline instead.

## Preprocessor symbols

No symbols are defined by default, so `#if UNITY_EDITOR` regions are **inactive**. That analyses the
shipping player configuration, which is what §C9 is written about. Add symbols with `--define SYM`.

## Rules

| | | |
|---|---|---|
| `SIM001` | wall-clock time | tick supplies `dt`; `Time.*` makes the result frame-rate dependent |
| `SIM002` | unseeded randomness | process-global; use the tick-seeded `DeterministicRng` |
| `SIM003` | direct `Instantiate`/`Destroy` | lifetime is replicated (§C11) — no stable ID, no late-join |
| `SIM004` | static `GameEvents` | unscoped global state cannot be captured, restored or rewound |
| `SIM005` | direct `Physics.*` | binds the default scene; defeats rewind and shadow simulation |
| `SIM006` | `NetworkManager` | simulation cannot run headless or inside a rewind |
| `SIM007` | live input | the tick consumes a replayable command, not the device |
| `BND001` | no classification | *(warn)* what makes every count above provisional |

`boundary explain <rule>` prints the full reasoning.

## Limits

- **The role table is inferred.** See the warning above. Every per-rule number is downstream of it.
- **`SIM003` cannot see intent.** Tearing down a pooled effect and spawning a replicated entity look
  identical at this level; the rule flags both.
- Findings are counted per occurrence, so one refactor can move several at once.
- No prefab, ScriptableObject or protocol validation yet — §C9 also asks for stable-ID and
  message-ID uniqueness, entity-policy presence and content-manifest coverage. Those are asset-YAML
  checks and need no Unity either; this tool does not do them yet.
  **`Tools/check-simulation-boundary.sh` does** — the phase-A2 `rg` gate covers those four, and
  applies the boundary rules at zero tolerance over `Assets/Scripts/Simulation`, which the `roots`
  above deliberately exclude. The two gates do not overlap: `Runtime/**` and `Networking/**` are
  analysed here and only here. See `docs/MULTIPLAYER_A2_LINT.md`.
- **The ratchet argument below is scoped to this tool.** "It fails only on debt above baseline, so it
  is safe to make required today against the existing pile" is sound here, over two roots carrying
  144 recorded findings from before the rule existed. It is not transferable. The A2 gate borrowed it
  to grandfather eight unclassified fields in `Tarsiege.Simulation` — a new assembly, where
  everything predates the rule, so the exemption covered the whole assembly and the rule never once
  failed. That baseline is gone; A2-002 reports all of them and supplies a suggested class instead.
