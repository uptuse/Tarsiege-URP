# Phase A2 — the §C9 guardrails that need no Unity

`docs/MULTIPLAYER_DESIGN.md` §C9 lists seven conditions that must fail the build, and
says the guardrails "start as `rg`-based CI checks; graduate to Roslyn analyzers and a
prefab/content validator."

`Tools/boundary` is the Roslyn graduation of the **first** condition — forbidden APIs
across `Runtime/**` and `Networking/**`, ratcheted against 144 recorded findings. Its
README is straight about the rest:

> No prefab, ScriptableObject or protocol validation yet — §C9 also asks for stable-ID
> and message-ID uniqueness, entity-policy presence and content-manifest coverage.
> Those are asset-YAML checks and need no Unity either; this tool does not do them yet.

`Tools/check-simulation-boundary.sh` is those checks, plus the boundary rules applied at
**zero tolerance** to the new `Tarsiege.Simulation` assembly.

```bash
Tools/check-simulation-boundary.sh              # lint the repository
Tools/check-simulation-boundary.sh --self-test  # exact-code fixtures + layout/hash assertions
```

```
Tarsiege simulation boundary — §C9 phase A2 (rg)

  root  /Users/koshy/Tarsiege-URP
  11 simulation files · 330 declarations · 3 wire members · 46 content entries

  Rule     Title                                                   Findings  Status
  ──────── ────────────────────────────────────────────────────── ───────── ───────
  A2-001   Forbidden API or dependency in simulation code                 0  OK
  A2-002   Unclassified mutable simulation field                          0  OK
  A2-003   Network prefab without stable ID or full entity policy         0  OK
  A2-004   Duplicated stable ID, message ID or enum value                 0  OK
  A2-005   Simulation-sensitive content missing from the manifest         0  OK
  A2-006   Protocol surface changed without version and goldens           0  OK
  A2-007   Network message without max size or delivery policy            0  OK
  A2-008   Evidence-log allowlist and count baseline                      0  OK/SKIP
```

## The green means something now

An earlier cut of this gate also reported all eight rules green. It was green because
three of them were not doing what their titles claim. Each was strengthened, each went
red on real problems, and each has since been cleared:

- **A2-003** compared `network-prefabs.tsv` against itself and never opened a prefab. The
  first run that actually read `Player.prefab` found **three of its eight serialized
  values disagreeing with the inventory**: `stableContentId` 1001 against a declared
  7001, `simulation` OwnerPredicted against a declared ServerOnly, and `relevance`
  DistanceTiered against a declared Always. A §C8 identity mismatch and the §C11
  authority model, neither visible while the rule was checking a table against itself.
  The prefab now serializes the declared policy.
- **A2-002** exempted the eight unclassified fields that existed when it was written — in
  an assembly where everything existed when it was written — and read `readonly` as
  immutable. Un-grandfathering plus container awareness surfaced **eighteen** fields: the
  eight baselined ones and ten `readonly` containers. All eighteen now carry a
  `[SimField]` attribute, and `simfield-advice.tsv` is back to a header.
- **A2-006** left both the message table and `SimulationConfig` out of the protocol
  surface. Messages are now derived from their declarations. Every `SimulationConfig`
  instance field is now emitted in declaration order with its normalized type, name,
  and relevant `SimFieldClass`; both shapes are pinned as golden rows.

A gate that goes red on real problems the moment it starts looking is working. The
version of it that stayed green was not.

Requirements: `bash` (3.2 is fine — macOS system bash), POSIX `awk`, `rg`, and either
`shasum` or `sha256sum`. No jq, no Python, no .NET, no Unity, no licence. The whole run
is about two seconds.

---

## Fail-closed

**A rule that could not run has not passed.** A missing inventory, a malformed header, a
row with the wrong number of columns, a GUID that resolves to nothing, an RPC parameter
whose type has no declared size, a regex that does not compile, a missing `rg` — each is
reported under the code of the rule it defeated, and the run exits **2**. There is no
path through this script where an absent input produces a green tick.

| Exit | Meaning |
|---|---|
| 0 | every rule ran, no findings |
| 1 | every rule ran, findings |
| 2 | a rule could not run |

The one thing that can legitimately be skipped is the **evidence log**, because it is an
artifact of a build rather than a file in the tree. Its absence prints `OK/SKIP`, never
`OK`, and the report says in as many words that SKIPPED is not a pass.
`--require-evidence` turns absence into exit 2 for the job that does have a log.

Refusing to fall back to `grep` when `rg` is missing is the same principle: the regex
dialects differ, and a silently weaker match is worse than no gate.

---

## The rules

### A2-001 — forbidden APIs and dependencies

§C4: *"Simulation never directly reads `Time`, `Input`, `UnityEngine.Random`, global
singletons, static `GameEvents`, or `NetworkManager`."*

Seventeen `rg` patterns in `Tools/boundary/a2/forbidden-apis.tsv`, each with the reason it
is forbidden and what to use instead, matched over every `.cs` file under
`Assets/Scripts/Simulation`. Plus the assembly definition itself: `noEngineReferences`
must be `true` and `references` must be empty, because an asmdef that quietly re-adds an
engine reference defeats every pattern by making the forbidden types available again.

Source is passed through `lib/strip-cs.awk` first, which blanks comments and literals
while preserving line numbers. That is not a nicety.
`Assets/Scripts/Simulation/DeterministicRng.cs` mentions `UnityEngine.Random` and
`UnityEngine` twice — in doc comments explaining why the file must never reference
them. A raw `rg` reports two violations in the one file most careful about not having
any, which is exactly the failure mode `Tools/boundary/README.md` documents for the old
grep-based counter.

### A2-002 — every mutable simulation field is classified

§C6: *"an unclassified mutable field in a simulation component fails the build."*

`lib/scan-cs.awk` extracts field declarations, and every field carrying classifiable
mutable state must have `[SimField(SimFieldClass.X)]`. The argument is checked against
the `SimFieldClass` enum **read from source**, so a typo is not mistaken for a
classification.

Two kinds of field qualify:

- **not `const`, not `readonly`** — the plain case.
- **`readonly`, holding a mutable container** — `readonly` pins the *binding*, not the
  object. A `readonly List<T>`, `Dictionary<K,V>`, `HashSet<T>` or array is a field that
  can never be repointed and whose contents change every tick, which is exactly the
  state §C6 exists to classify. The type patterns live in `mutable-containers.tsv` so
  the judgement is reviewable data rather than a buried regex, and they are an explicit
  allowlist of *mutable* containers: `ReadOnlyMemory`, `ImmutableArray`,
  `IReadOnlyList` and `string` match nothing and stay exempt. Every pattern is checked
  for compilability before use — one that will not compile is a rule that could not run,
  not a rule that passed.

**Nothing is grandfathered.** `simfield-baseline.tsv` used to exempt the eight fields
that were unclassified when the rule was written, and `simfield-advice.tsv` replaces it
with a table that exempts nothing: a row supplies the *suggested class*, which the gate
appends to the finding so the fix is a one-line edit rather than a fresh judgement call.
The ratchet argument in `Tools/boundary/README.md` does not transfer here. It is sound
for `Runtime/**` and `Networking/**`, which carry years of pre-existing debt;
`Tarsiege.Simulation` is a new assembly, so exempting everything that predates the rule
exempts everything, and a rule that has never once failed is not a rule. Advice rows are
keyed on file + declaring type + field name, and a row that no longer matches an
unclassified field **fails**, so stale advice cannot pile up behind a green tick.

Un-grandfathering surfaced eighteen unclassified fields: the eight that had been
baselined, plus ten `readonly` containers the old heuristic could not see —
`SimPipeline`'s `_systems` and `_ids`, `ComposedStateAdapterRegistry`'s `_adapters` and
`_ids`, `SimulationContentEntry._canonicalPayload`, `SimulationContentManifest._entries`,
`SimulationContentManifestBuilder`'s `_entries` and `_ids`,
`ProtocolMessageRegistry._messages` and `StableIdRegistry._entries`. All eighteen are
classified now, so the advice table is a header and nothing else.
`DeterministicRngStreams._states` is a `readonly Dictionary` too and had been classified
`SimState` by hand all along — the rule now agrees with the judgement its author had
already made, which is the check that the container list is reading the right signal.

### A2-003 — network prefabs carry a NetworkObject, a stable ID and a full entity policy

§C9: *"a network-relevant prefab has no entity policy (§C11) or stable ID"*. §C11:
*"'Local-only' is an explicit classification, not the absence of networking."*

`Assets/DefaultNetworkPrefabs.asset` is the authority for **which** prefabs are network
relevant — it is the list Netcode spawns from. Every GUID in it is resolved through
`.prefab.meta` and must have a row in `network-prefabs.tsv` carrying a positive stable ID
and all seven §C11 policy fields. Each field is validated against the corresponding enum
in `Assets/Scripts/Simulation/EntityPolicy.cs`, so the table cannot drift from the code
that has to honour it. An empty cell fails: §C11 validates *the combination*, so a
missing channel is not a smaller policy, it is no policy.

**The asset is then read.** All of the above compares a table with itself, and a table
that agrees with a table proves nothing about the prefab Netcode spawns. The gate
resolves the GUID of `entity_policy_authoring_script` (`NetworkEntityPolicyAuthoring`)
from its `.meta`, finds the serialized `MonoBehaviour` inside each listed prefab with
`lib/scan-prefab.awk`, and compares all eight serialized values — `stableContentId` plus
the seven policy enums, which Unity writes as integers — against the row. Each integer
is mapped back to a member name using the enums read from source, so the finding names
what the asset actually says:

```
A2-003  Assets/Resources/Prefabs/Player/Player.prefab
        serialized simulation is 2 (OwnerPredicted) but Tools/boundary/a2/network-prefabs.tsv
        declares ServerOnly — the asset is the authority §C11 validates, so either the
        prefab or the row is wrong
```

**And the listing itself is checked.** Everything above assumes the entry points at a
prefab Netcode can actually spawn. Netcode's own test is one component: `NetworkObject`.
`NetworkPrefabs.Initialize()` discards any entry whose prefab has none, logging *"invalid
network prefab"* once at startup, after which the prefab never spawns for anybody — no
error, no retry, and nothing in the tree to look at. `Vehicle_R35` and `Vehicle_Sparrow`
lived in that state: listed, policy-stamped, DoD-recorded, and componentless, because
only the player's forge path ever added a `NetworkObject`. The gate now sweeps each
listed prefab for the script GUID named by `network_object_script_guid` in `config.tsv`
(Netcode ships `NetworkObject` inside the package, so there is no `.meta` in this tree to
resolve it from) and reports the absence against the prefab. A value that is not 32
lowercase hex digits is a rule that **could not run**, not a silent pass — a sweep for an
impossible string finds nothing and would report every prefab as clean.

The forge-side counterpart is `Assets/Scripts/Editor/Build/NetworkIdentityForge.cs`:
identity and registration in one place, both gated on a row in `network-prefabs.tsv`, so
a prefab cannot be listed without the component or given the component without a row.

Also reported: a listed prefab that serializes **no** policy component, one that
serializes more than one (ambiguous identity), an integer no enum member has, an integer
two members share, and — in the other direction — a prefab anywhere under `Assets/` that
carries a policy component but has no row, which is a §C11 classification no inventory
tracks and that A2-004 cannot check for a duplicated stable ID. A missing authoring
script, or one without a `.meta` GUID, is a rule that **could not run**: exit 2, never a
pass.

### A2-004 — no duplicated identity

Stable content IDs must be unique across `network-prefabs.tsv` and
`content-manifest.tsv` **together** — they are one `StableContentId` namespace. Message
IDs, message members and message schema fingerprints must be unique in
`protocol-messages.tsv`. And every protocol-visible enum in simulation source is checked
for two members sharing a value: `SimStage` says *"protocol-visible ordering.
Append-only; never renumber"* in the source, and a collision there is the same defect as
a duplicated stable ID.

### A2-005 — simulation-sensitive content is inventoried

§C9: *"a simulation-sensitive ScriptableObject is missing from the content manifest."*

To know what is missing you first have to know what exists. The gate computes the set of
`ScriptableObject` subclasses **transitively** — direct subclasses, then subclasses of
those, to a fixpoint, which is how the four `WeaponDefinition` subclasses are found
without naming a base class in any config. Every class in that set must be classified in
`content-sources.tsv`, as a `SimulationContentKind`, as `Presentation` (with a reason),
or as `Unclassified` (with a reason). Then every `.asset` instantiating a
non-presentation definition must appear in `content-manifest.tsv` — 46 entries today —
and every manifest row must point at a file that exists and that some source claims.
Stale entries fail in both directions.

`Unclassified` is bounded by `unclassified_content_max` in `config.tsv`, currently 7:
two vehicle definitions and five turret-barrel definitions, which are plainly
simulation-sensitive and which `SimulationContentKind` has no value for. That is a
ratchet, not permission — an eighth fails until the enum grows a value, which §C8 makes
a content version change.

### A2-006 — the protocol surface is locked to a version and a set of goldens

§C9: *"a protocol schema changes without a version bump and golden-vector update."*

The **canonical surface** is every compile-time constant in the simulation assembly,
every protocol-visible enum member and its value, `PlayerMovementState`'s field layout,
the configured `SimulationConfig` instance-field layout, **and every network message**.
Sections are sorted where order carries no meaning and kept in source declaration order
where order *is* the protocol. Print it with `--print-surface`; its fingerprint is the
first 16 hex digits of its SHA-256.

The config section has one line per instance field and excludes `const`/`static`
members. Its canonical input is:

```
simconfig|SimulationConfig|1:-:ushort:ProtocolVersion|2:-:ushort:TickRate|...
```

Each item is `index:classification:type:name`. Horizontal formatting around generic,
array, nullable, comma, and classification-qualification punctuation is normalized;
residual type whitespace is refused rather than hashed as spelling. Both
`[SimField(...)]` and `[SimFieldAttribute(...)]` canonicalize to the same
`SimFieldClass.<member>` token. A second, source-order scanner accounts for every
member statement and cross-checks the general declaration scanner. Missing/partial
types, preprocessor regions, multi-declarators, tuple/pointer/ref/fixed-buffer fields,
raw strings, ambiguous duplicate field names, scanner disagreement, and unknown
classifications make A2-006 **unable to run**: exit 2, and no surface/fingerprint is
printed.

The message section carries, per wire member, its message ID, its declared maximum size,
and the SHA-256 fingerprint of its canonical signature:

```
msgs 3
msg id=2 max=64 rpc|NetworkPlayerOwnership.HitConfirmedRpc|sendto=Owner|delivery=Reliable|params=uint;float schema=1ecf792551db0835
```

That mirrors what `ProtocolMessageRegistry.GoldenSchemaDigest()` already folds into the
digest a session negotiates on — message ID, maximum size, delivery, schema fingerprint.
Leaving it out (as the first cut of this gate did, on the argument that it would make a
message addition indistinguishable from a struct-layout change) meant an RPC could gain
a parameter, change its delivery or vanish entirely without the protocol version
noticing. They are not indistinguishable; they are both §C8 schema changes, and the
version is the only thing a peer on the far end of a socket can check.

Because the union of code-declared and table-declared members is used, **adding a
message, removing one, renumbering it, or changing its size budget, routing, delivery or
parameters all move the fingerprint** and need a version bump. And because the same
derived fingerprints are `ProtocolMessageSchema` rows in `golden/protocol-vectors.tsv`,
the golden update that a version bump also requires is a real edit rather than a byte
touched to keep the gate quiet — nothing in a movement vector moves when an RPC gains a
parameter.

If a message/size table fails to parse or the config layout cannot be read completely,
`--print-surface` and `--print-fingerprint` **refuse and exit 2**. A partial surface is
not a shorter surface; it is no compatibility surface at all.

### Version and golden policy

`protocol-history.tsv` records `version`, surface fingerprint, and golden-vector digest;
the gate recomputes all three and requires them to equal the **last** row. The ordinary
protocol-change transaction is indivisible:

1. update every affected golden row, including `SimulationConfigLayout`;
2. bump `SimulationProtocol.Version`;
3. append the new triple to `protocol-history.tsv`.

History versions must strictly increase. A changed surface at the old version, a bump
with byte-identical goldens, a golden change without a surface change, a missing config
golden, or an unrecorded triple all fail.

There is one explicit pre-shipment exception. A correction to the **definition of the
surface** may restate the sole/current unshipped version when no `Assets/**` subject
changed and no peer ever negotiated the old fingerprint. The snapshot gate can prove
only that source, goldens, and the last triple agree; it cannot prove shipment history
or the contents of a commit diff. Those two conditions require review. After a version
ships, every compatibility change is a bump plus append. Fixture `rule-6m` pins the
narrow mechanical same-version acceptance; `rule-6n` pins rejection of a bumped version
whose goldens stayed frozen.

Two further arithmetic checks ride along, because they catch the same class of mistake:
the packed size of `PlayerMovementState`'s declared fields must equal
`PlayerMovementStateCodec.ByteSize` (77), and each golden vector must decode to exactly
that many bytes. Adding a field and forgetting the codec fails here.

### A2-007 — every network message declares a size and a delivery policy

§C9: *"a new network message lacks a maximum-size and delivery-policy declaration."*

`lib/scan-net.awk` sweeps `Assets/Scripts/Networking` for the things that actually put
bytes on the wire — `[Rpc]`/`[ServerRpc]`/`[ClientRpc]` methods and `NetworkVariable<T>`
fields — and every one needs a row in `protocol-messages.tsv`. Three exist today. Each
row is held to the code, not merely to itself:

- **delivery** must match the attribute. `Delivery = RpcDelivery.Unreliable` must be
  declared `Unreliable`; an `[Rpc]` with no `Delivery` is `Reliable`, Netcode's default;
  a `NetworkVariable` is `ReliableSequenced`. The value must be a
  `NetworkDeliveryPolicy` member.
- **max_size_bytes** must be nonzero (mirroring `ProtocolMessageDescriptor`, which
  throws on zero), must cover the declared parameters plus a framing allowance, and must
  fit under the datagram ceiling. Parameter sizes come from `codec-sizes.tsv`, where an
  **unknown type is an error rather than a zero** — silently sizing an unrecognised
  parameter at nothing would pass exactly the change this exists to catch. Adding a
  parameter to an RPC without raising its declared maximum fails.
- **schema_fingerprint** must be nonzero 16-digit hex, as
  `ProtocolMessageDescriptor.SchemaFingerprint` requires — and must be **derived**, not
  chosen. The gate hashes the canonical signature the code declares,

  ```
  <rpc|netvar>|<member>|sendto=<X>|delivery=<Y>|params=<t1;t2;...>
  ```

  takes the first 16 hex digits of its SHA-256, and reports the value to write when the
  table disagrees. A fingerprint that stands for the field layout has to be a function
  of the field layout; sixteen digits typed by hand are sixteen digits that stay put
  while the signature moves underneath them, which is the one failure this column exists
  to make impossible.

A row whose member no longer exists in code also fails, so the table cannot drift in
either direction.

### A2-008 — the evidence-log allowlist and count baseline

§C9: *"No build counts as evidence unless console, build, test, and artifact
prerequisites pass"*, and clean console *"means an allowlist, not literal silence …
zero unexpected errors or exceptions, plus an allowlisted and count-bounded warning
baseline. New warning text, or a count above baseline, fails the run."*

The shape of `evidence-baseline.tsv` is validated on **every** run — severities, counts,
and that each pattern compiles — so a malformed baseline fails the gate instead of
quietly disabling the console check. Its contents are applied when a log is presented:
an error-class line matching no error row fails (there are no error rows: zero
unexpected errors means zero), a warning-class line matching no warning row fails as new
warning text, and a warning row matched more often than `max_count` fails as a count
above baseline.

**The counts remain provisional until native CI calibrates them on a clean target build.**
They have been exercised locally against `Builds/Logs/mac-client.log`: every entry was
allowlisted and remained within its count bound, so A2-008 passed that artifact. A local
development-player log is not a substitute for the first native CI sample; the
fail-closed job uses `--require-evidence`, and `--evidence-log FILE` prints the observed
counts if the native environment exposes a tighter or different baseline.

---

## The self-test

A lint that reports nothing looks exactly like a lint that has quietly stopped working.
The planted fixtures are the only thing separating the two, which is why CI runs the
self-test **first** and stops if it fails. The full command currently runs **41
exact-code cases plus 38 semantic layout assertions**.

`Tools/boundary/a2/fixtures/valid/` is a complete miniature repository that passes all
eight rules. Each overlay directory is copied over a fresh copy of it and the gate runs
against the result via `--root`.

**`rule-*` — a planted violation.** The comparison is **set equality, not membership**:
a fixture fails if its own rule stays silent *and* if any other rule speaks up, because
a gate that fires on everything proves as little as one that fires on nothing. A few
overlays declare two codes, which is not slack — one edit can defeat two rules honestly,
and `EXPECT` records which.

The discriminating case is `rule-7b-fingerprint-hand-edited`: a schema fingerprint that
is nonzero, lowercase and sixteen digits — everything the rule used to check — and is
not the hash of the signature it stands for. A2-007 must fire and A2-006 must stay
**silent**, because the surface carries the fingerprint derived from the code rather
than the one written in the table. If A2-006 fires there, the surface is being built
from the table and the table is checking itself again.

**`unable-*` — a broken input.** These do not plant a violation; they break something
the gate needs — a missing authoring script, a regex that will not compile, a table with
no header — and assert exit **2** plus a `RULE COULD NOT RUN` marker on every code they
declare. Matching the code alone would not do: an ordinary finding carries the same
code. Fixtures marked `SURFACE_REFUSED` additionally assert that `--print-surface` exits
2 rather than printing a partial surface.

This half exists because the failure this gate is most exposed to is not a wrong answer.
It is a rule that stopped running and kept reporting OK — which is precisely what A2-003
was doing before it read the prefab, and what A2-002 was doing for the eight fields it
grandfathered.

**Layout/hash assertions.** Exact code-set equality cannot by itself prove that a pure
field reorder moved the canonical section for the right reason. The companion harness,
invoked automatically by `--self-test`, rehashes printed config lines independently,
compares them with the committed golden, proves const/static exclusion and type/class
normalization, proves all add/remove/reorder/retype/reclassify hashes are distinct, and
asserts every unsupported-syntax overlay exits 2 without printing a partial surface.

See `Tools/boundary/a2/fixtures/README.md` for the full table and for how the overlays
avoid collateral damage — `rule-1` and `rule-2` *add* a file rather than editing one, so
neither perturbs the protocol surface and trips A2-006 by accident.

---

## Maintenance

| Change | What to do |
|---|---|
| New network prefab | add a row to `network-prefabs.tsv` first (next free ID in the 7000 block, all seven §C11 fields), then let the forge do the rest: `NetworkIdentityForge.EnsureDeclared` gives it the `NetworkObject` and the `DefaultNetworkPrefabs.asset` entry off that row. Never hand-add either — a prefab is forge output |
| New weapon / armour / pack asset | add a row to `content-manifest.tsv` with the next free ID in its block |
| New definition **type** | classify it in `content-sources.tsv` first — the gate fails until it is |
| New RPC or `NetworkVariable` | add a row to `protocol-messages.tsv` with the next free message ID, its delivery policy, and a size covering its parameters |
| New parameter type on the wire | give it a size in `codec-sizes.tsv` |
| Protocol schema or `SimulationConfig` layout change | regenerate every affected row in `golden/protocol-vectors.tsv`, bump `SimulationProtocol.Version`, then append the triple from `--print-fingerprint` to `protocol-history.tsv` |
| Message signature, delivery, routing, ID or size change | the same three steps — a message is part of the protocol surface. The finding prints the derived fingerprint and the `ProtocolMessageSchema` golden row to write |
| Prefab policy change | edit the prefab **and** its row in `network-prefabs.tsv`; the gate compares the serialized integers with the row and reports which side disagrees |
| Classifying a listed field | add the `[SimField]` attribute **and** delete its row from `simfield-advice.tsv` — a stale row fails. Deleting the row alone changes nothing: advice exempts nothing |
| A new mutable container type | add its pattern to `mutable-containers.tsv` |

Stable IDs are block-allocated (1000 armour, 2000 weapons, 3000 packs, 4000 vehicles,
5000 turret barrels, 6000 settings, 6100 map, 7000 network prefabs) and the initial
assignment was made in C-locale path order. **That ordering produced the table; it is not
a rule for maintaining it.** A new entry takes the next free number in its block. It
never renumbers its neighbours: reordering these IDs changes every §C8 content hash and
rejects every client on a different build.

---

## Limitations

Written out because a guardrail that overstates its reach is worse than one that does
not exist — it stops people looking.

**Scope.** A2-001 and A2-002 cover `Assets/Scripts/Simulation` only. `Runtime/**` and
`Networking/**` remain the territory of the Roslyn gate in `Tools/boundary`, which
already ratchets 144 findings there; running both over the same files would either
re-litigate that baseline or produce a second, disagreeing count of the same debt.

**The general field scanner is a heuristic, not a parser.** `lib/scan-cs.awk` tracks
braces and statements; it has no semantic model. Specifically:

- A `readonly` field holding a mutable reference is now classified as state when its
  type matches `mutable-containers.tsv`. What that list cannot see is a *custom* mutable
  type — `readonly RingBuffer<T> _history`, where `RingBuffer` is a project class — which
  stays exempt until someone adds a pattern for it. The list is an allowlist by design
  (a blanket "any generic type" would fire on `ReadOnlyMemory` and `ImmutableArray`), and
  that choice trades a false-negative tail for no false positives.
- Outside `SimulationConfig`, a multi-declarator field (`int a, b;`) is not split. It is
  reported as unclassified unless classified, and advice can key only on the last
  declarator. The config-specific second scanner refuses this shape entirely.
- `new` used as a modifier (`public new int X;`) is skipped by the general scanner. For
  `SimulationConfig`, that creates a scanner disagreement and the surface is refused.
- C# 11 raw string literals (`""" … """`) are not understood by the stripper. A raw
  string anywhere in the file declaring `SimulationConfig` refuses its surface.
- C# 12 primary constructors on types (`record Foo(int X)`) would be read as a method.
  None exist.
- **Preprocessor directives are ignored** by general rules, so `#if UNITY_EDITOR`
  regions *are* analysed. This differs from `Tools/boundary`. A directive inside
  `SimulationConfig` is instead refused because an editor/player-dependent field set
  has no single compatibility layout.

**A2-003 sees registered prefabs, plus anything carrying a policy component.**
`DefaultNetworkPrefabs.asset` defines "network-relevant", and the reverse sweep adds any
prefab under `Assets/` that serializes a `NetworkEntityPolicyAuthoring`. A gameplay
prefab that ought to be networked, was never registered, *and* carries no policy
component is still invisible, so §C11's *"an unclassified gameplay prefab fails CI"* is
enforced for those two sets and not yet for the whole gameplay set.

Within a prefab, the reader has two blind spots and reports both rather than guessing:

- **Prefab variants.** `lib/scan-prefab.awk` does not follow a variant to its base. A
  variant whose policy lives in the base serializes no component of its own and is
  reported as having none — fail-closed, and wrong in the direction that asks a human.
- **Instance overrides.** A `PrefabInstance` modification whose `propertyPath` is one of
  the eight policy fields is reported as unresolvable rather than applied. No prefab in
  this repository does either today.

Prefab *contents* beyond the policy are still not validated: §C8 asks that a nominally
presentation-only change be prevented from altering a collider, a gameplay layer, or a
physics material, and nothing here diffs those.

**A2-005 is coverage and identity, not the §C8 content hash.** There is deliberately no
payload-digest column. §C8 says the hash is built from stable IDs and each definition's
simulation-relevant *fields*, canonically serialized, and says explicitly that hashing
raw Unity asset files is wrong because they "vary without any gameplay-relevant change".
A shell gate cannot read a ScriptableObject's schema, so hashing the YAML would either
produce the wrong hash or make every presentation-only edit look like a compatibility
break. `SimulationContentManifestBuilder` computes the hash, in Unity. Separately, the
subclass fixpoint is textual: a definition type whose base class is named through a
generic parameter, or split across a `partial` declaration whose other half holds the
base list, would be missed.

**A2-006's golden vectors are derived, not executed.** The bytes in
`golden/protocol-vectors.tsv` come from `PlayerMovementStateCodec`'s documented layout,
and the gate checks their length against `ByteSize` and against the packed field list —
but it does not run the C# codec. Asserting that `Serialize`/`Deserialize` reproduces
these exact bytes is an EditMode test and belongs to phase B. The same gap applies to the
`ProtocolMessageSchema` rows: they pin the *signature* a message is declared with, which
is what a version bump has to notice, and not the bytes Netcode puts on the wire for it.

The message schema and `SimulationConfig` layout **are** part of the surface
fingerprint. The earlier argument for
leaving it out — that folding it in would make a message addition indistinguishable from
a struct-layout change — does not hold: they are both §C8 schema changes, and the
protocol version is the only thing a peer on the far end of a socket can compare. The
first history row was restated twice at the same unshipped version as the definition
grew: first for messages, then for the config layout. A tree-only script cannot prove
that a row was not rewritten or that a version never shipped; review owns those two
facts, and the explicit policy above forbids restatement after shipment.

**A2-007's framing allowance is a constant.** 48 bytes is a fixed budget for Netcode's
message header, not a calculation of it; the ceiling of 1200 is a datagram-fit
heuristic, not a measurement of the transport's MTU. Custom `INetworkSerializable`
parameters cannot be sized and would be reported as unknown types until given an entry
in `codec-sizes.tsv`.

Schema fingerprints are derived from the *declared* signature, which is what
`lib/scan-net.awk` can see: the parameter **type names as written**. Two consequences.
Renaming a type without changing its layout moves the fingerprint, which is a false
positive that costs a version bump; and changing the layout of a type *behind* an
unchanged name — adding a field to a `struct` passed by an RPC — does not move it. The
second is the one that matters, and the guard against it is that such a struct would
also need a `codec-sizes.tsv` entry whose byte count no longer matches. A fingerprint
over the transitive field layout needs a semantic model, which is the Roslyn graduation.

**A2-008's counts are uncalibrated**, as described above, and its error/warning
classifiers are text heuristics over log lines rather than a parse of Unity's console.
The CI job that applies them to a real editor log is deliberately `continue-on-error`
until the baseline is set from a green build; the comment in
`.github/workflows/multiplayer.yml` says exactly which two lines to change.

**General.** Patterns are Rust-regex, so no backreferences and no lookaround. The gate
reads a snapshot of the tree and never starts Unity, so anything knowable only at import
time is out of scope. Findings are per occurrence, so one fix can clear several.

---

## CI

`.github/workflows/multiplayer.yml` runs two jobs:

- **`a2-lint`** — hosted `ubuntu-latest`, no Unity. Self-test first, then the lint with
  `--format github` so findings land as annotations on the diff. Seconds, so it can be a
  required check on every pull request, including ones the Unity job is too slow to
  gate.
- **`a2-evidence`** — downloads the build job's editor log and checks it against the
  A2-008 baseline. **Reporting only** (`continue-on-error: true`) until the baseline is
  calibrated from a clean build; the job comment says which lines to delete to make it
  gate.
