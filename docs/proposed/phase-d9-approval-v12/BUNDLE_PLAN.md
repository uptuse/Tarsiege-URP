# D9 approval activation — post-v11 v12 transaction design

Status: **isolated executable proposal**. The sibling apply/model/test artifacts operate
only on a marked temporary tree; they explicitly refuse the live repository. Nothing in
this directory activates the gate, changes a frozen table, or authorizes an operator
history write. It was derived on 2026-08-14 while the tree
still reported `SimulationProtocol.Version = 10` and the staged v11 transaction had
not yet been applied. Every candidate value below is therefore conditional on the
exact v11 predecessor named in section 1.

The sibling apply script models only the governed text transaction after live runtime
integration has been reviewed. It deliberately cannot patch or validate the controller
inside the repository and is not promotable to `Tools/session`; section 4 remains a
precondition for the future real operator transaction.

## 0. Decision

Activate the already-built D9 content seam as protocol v12. The live NGO connection
request becomes exactly 34 bytes:

| Offset | Bytes | Encoding | Meaning |
|---:|---:|---|---|
| 0 | 2 | little-endian `ushort` | `SimulationProtocol.Version` |
| 2 | 8 | little-endian `ulong` | `ContentHash256.A` |
| 10 | 8 | little-endian `ulong` | `ContentHash256.B` |
| 18 | 8 | little-endian `ulong` | `ContentHash256.C` |
| 26 | 8 | little-endian `ulong` | `ContentHash256.D` |

There is no padding, length prefix, Tarsiege message ID, tolerant tail, or version-only
fallback. A null, short, or long payload is `approval_payload_malformed`; a readable
payload with the wrong version is `protocol_version_mismatch`; a matching version with
any different hash word is `content_hash_mismatch`. That order is normative.

The connection blob is NGO handshake data, not an RPC, `NetworkVariable`, Tarsiege
frame, or custom message. It therefore receives an E1 byte-layout row but no A2
`protocol-messages.tsv` or `bandwidth-budget.tsv` row and no message ID.

## 1. Preconditions — void rather than rebase

The v12 operator preflight must refuse unless all of these are simultaneously true:

- v11 is already frozen, with A2 history tail
  `11 / ecd1edf1bf541ac5 /
  1d5a3098a6a8424db28e2cca888e59442c4c25b7ce37f83f8bbcb8435c56b8d7`;
- E1 history tail is `11 / c1476b95fa28e0c2`;
- the A2 surface has exactly 451 lines and full SHA-256
  `ecd1edf1bf541ac5a3a94e678a3e16a1dcc453661215b56008664bb4fececb8c`;
- `SimulationProtocol.Version` and its test pin are exactly 11;
- the v11 D6 golden round trips are live green, not skipped;
- all D9 canonical manifest, registered-prefab, initial-population, approval-codec,
  regeneration, and field-sensitivity tests are green;
- `CanonicalManifestSource.Build()` is complete and deterministic, and every generated
  D9 artifact is fresh;
- the v12 operator script has byte-for-byte pins for every input it will read or write,
  including the live controller, approval gate, shared content snapshot, session
  installer, their tests, `reason-codes.tsv`, all E1 registry inputs, both histories,
  and the golden file.

If any expected digest moves, regenerate this plan's candidate values from the new
reviewed predecessor. Do not silently recompute a value inside the applying script and
then bless the value it just produced.

## 2. Exact A2 surface delta

The D9 runtime/controller activation is in Networking/Runtime code which contributes no
new A2 atom. `SimDiagnosticCode.ContentHashMismatch = 14` and
`SimulationConfig.ContentHash` already exist. No message schema changes.

The complete A2 surface delta is therefore exactly one changed-in-place atom:

```text
-const SimulationProtocol.Version=11
+const SimulationProtocol.Version=12
```

Postcondition:

- line count: **451**, unchanged;
- full surface SHA-256:
  `1520346cb6c3708c31165ec8c3a7fd38b3e23f09ce4be6780110ae28dedb75d9`;
- A2 history fingerprint: **`1520346cb6c3708c`**;
- set delta: exactly one removal and one addition, both the version line;
- generated `protocol-messages` and `bandwidth-budget` views: byte-identical to v11.

These values were independently derived by transforming the measured 452-line staged
surface into the operator script's known v11 surface, first reproducing the exact v11
full SHA above, and then changing only 11 to 12.

## 3. Exact E1 registry delta

### 3.1 Layout declaration

Add `connection_payload` to `BYTE_LAYOUT_KINDS`, but not to `WIRE_KINDS`.
Add this exact `messages.tsv` data row:

```text
-	ConnectionApprovalPayload	connection_payload	struct_packed	Server	NGOHandshake	34	34	12	NGO connection-request data: ushort protocol version followed by ContentHash256 A/B/C/D, exactly 34 bytes and not a Tarsiege message ID.
```

Add these exact `fields.tsv` data rows:

```text
ConnectionApprovalPayload	1	ProtocolVersion	ushort	16	raw_u16	-	1	Little-endian SimulationProtocol.Version at offsets 0..1.
ConnectionApprovalPayload	2	ContentHash	ContentHash256	256	raw_u64x4	-	1	Little-endian ContentHash256 A/B/C/D at offsets 2..33.
```

`ContentHash256`, codec `u64x4`, and quantization `raw_u64x4` already exist; no type or
quantization row is added. Change their stale notes which currently say nothing carries
the hash, without changing their data columns.

Because vectors were previously the first executable user of `u64x4`, `schema.py` must
also make these two correctness fixes in the same transaction:

1. component lists recursively parse each scalar, testing integer syntax before the
   `e`/`E` floating-point heuristic (hex values can contain `e`);
2. decode returns all four `u64x4` words, as it already does all three `f32x3`
   components, rather than returning only `raw[0]`.

### 3.2 Exact sentinel

Add these exact `vectors.tsv` rows:

```text
approval-version-content-sentinel	ConnectionApprovalPayload	ProtocolVersion	0x1234
approval-version-content-sentinel	ConnectionApprovalPayload	ContentHash	0x0807060504030201;0x100f0e0d0c0b0a09;0x1817161514131211;0x201f1e1d1c1b1a19
```

They must encode to exactly 34 bytes:

```text
34120102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f20
```

Append this exact golden row after the v11 additions:

```text
approval-version-content-sentinel	ConnectionApprovalPayload	34120102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f20	ProtocolVersion 0x1234; ContentHash A=0x0807060504030201, B=0x100f0e0d0c0b0a09, C=0x1817161514131211, D=0x201f1e1d1c1b1a19. Proves exact 34-byte layout and little-endian word order.
```

Conditional on the exact v11 predecessor and exact rows above:

- E1 v12 registry fingerprint: **`18c56576ac53447d`**;
- v12 golden full SHA-256:
  **`a7e27bdf21f5db614a82f2d979d9aeb6afacd29e78e3464b3adb23d97327fd98`**.

The candidate encoder produced the stated 34 bytes and decoded the hash as four words
`[578437695752307201, 1157159078456920585, 1735880461161533969,
2314601843866147353]`. The golden SHA derivation first reproduced the expected v11
SHA exactly, then appended only the row above.

### 3.3 Registry tests

Add fail-closed tests proving:

- `connection_payload` is sized/encodable but never appears in the generated A2
  protocol-message view and may not carry a numeric message ID;
- the declared field sum and both declared sizes are exactly 34;
- the sentinel encodes byte-for-byte and decode returns four hash words;
- hex components containing `e` parse as integers, not floats;
- removing, reordering, resizing, or changing either field moves E1 and/or fails the
  golden;
- a 2-byte version-only golden cannot satisfy this layout.

## 4. Live activation

### 4.1 One frozen content snapshot

`SessionContentSnapshot` already provides the process-local freeze seam. Activation must
make `NetworkSessionController` the sole production owner of its **logical-session
lifetime**. `SandboxSimulationSessionInstaller` is a consumer of the frozen instance,
not a reset authority. Remove its production call to `SessionContentSnapshot.Reset()`.

The controller caches both the exact `SimulationContentManifest` instance and its
encoded connection payload. It obtains them once after `CanStart` succeeds and before
any NGO `StartHost`, `StartClient`, or `StartServer` call. The instance and payload stay
frozen across the bounded initial client retry; a retry is the same logical session,
not permission to rebuild content.

Both consumers must use that instance:

- `NetworkSessionController` uses `snapshot.Hash` for outgoing connection data and the
  server approval callback;
- `SandboxSimulationSessionInstaller` binds that same manifest instead of independently
  calling `CanonicalManifestSource.Build()`.

This closes the otherwise possible time-of-check/time-of-bind gap. A controller-local
hash plus a separately rebuilt installer manifest is not acceptable even when the two
usually compare equal.

Snapshot release must be identity-checked, for example
`SessionContentSnapshot.Reset(expectedManifest)`. A stale controller or delayed destroy
callback must not be able to clear a newer session's snapshot. Unconditional reset is
reserved for subsystem/test isolation, not ordinary production teardown.

All terminal paths converge on one idempotent controller operation. In order, it:

1. waits until NGO is no longer listening and `ShutdownInProgress` is false;
2. unsubscribes network callbacks and clears the approval callback plus
   `NetworkConfig.ConnectionData`;
3. synchronously tears down `SandboxSimulationSessionInstaller`;
4. releases the snapshot by expected identity;
5. nulls the controller's cached manifest and payload;
6. clears D7, overrun, retry, and remaining session state; and
7. publishes the terminal `Offline` or `Failed` state.

Terminal paths include an NGO start returning false after freeze, retry exhaustion,
ordinary non-retrying disconnect, explicit shutdown, server-overrun shutdown, and
component destruction. Content construction failure calls no NGO start and leaves no
frozen snapshot. Disable/destruction must not merely stop a shutdown coroutine and
abandon ownership: it uses an idempotent hard-terminal fallback after making NGO inert.
A subsequent `Start*` is legal only after both controller cache fields and the static
snapshot are empty, and it must build exactly one new manifest.

### 4.2 Approval gate API

Make 34 bytes the unambiguous live contract:

- `PayloadBytes = HashOffset + 32` (34);
- `BuildLocalPayload(ContentHash256)` delegates to
  `BuildPayload(SimulationProtocol.Version, hash)`;
- `Decide(byte[], ContentHash256)` delegates to
  `Decide(payload, SimulationProtocol.Version, hash)`;
- remove the public parameterless/two-byte live overloads, or rename them explicitly
  as legacy test helpers which production code cannot select;
- length is checked before reading; version mismatch has precedence over hash mismatch;
- compare all four words (or `ContentHash256.Equals`), never a prefix or string form.

### 4.3 Controller changes

Add controller fields for the owned manifest and the exact encoded payload. For host,
client, and server preparation:

1. after `CanStart`, obtain and cache the frozen session snapshot before NGO starts;
2. encode and cache `BuildLocalPayload(_sessionContent.Hash)` exactly once;
3. set `ConnectionApproval = true`;
4. set `ConnectionData` from the cached payload;
5. install the callback which calls
   `ConnectionApprovalGate.Decide(request.Payload, _sessionContent.Hash)`;
6. on approval, add the client to `_contentApprovedClients` unconditionally — delete
   the temporary `PayloadBytes == HashOffset + 32` guard;
7. on rejection, leave `CreatePlayerObject = false`, remove any content approval, set
   `response.Reason`, set `LastRejectionReasonCode`, and record exactly one
   `connection_approval_rejected` event;
8. if content snapshot construction fails, do not call NGO `Start*`; leave the static
   snapshot unfrozen and fail the start with a named local error and no version-only
   fallback.

If NGO `Start*` returns false after the snapshot was frozen, run the common terminal
operation, release that exact instance, and publish `Failed`. The bounded initial client
retry reuses the cached instance and byte-identical payload on every attempt. Transient
`Offline` during that retry is not terminal. Retry exhaustion and an ordinary
post-connect disconnect with no retry are terminal and release the snapshot.

`Shutdown()` may return early only when there is no pending retry and no owned logical
session/snapshot. Explicit shutdown and server-overrun shutdown use the same NGO wait and
terminal sequence. `OnDisable`/`OnDestroy` must provide an idempotent hard-terminal
fallback; after ownership fields are nulled, stale callbacks and repeated destruction
are no-ops.

### 4.4 Reason registry flip

Change only the `content_hash_mismatch` row from:

```text
content_hash_mismatch	compatibility	Networking connection approval (§C8)	failure	planned	connection_approval_rejected	...
```

to this exact row:

```text
content_hash_mismatch	compatibility	Networking/Bootstrap/ConnectionApprovalGate.cs + Networking/Bootstrap/NetworkSessionController.cs	failure	emitted	connection_approval_rejected	SimulationContentHash disagreed at approval. §C8: identity is never a path, a name, or an incidental prefab hash, so this rejection names the hash and not the file that differed.
```

Do not rename the code, add a synonym, or change diagnostic value 14. The registry flip
lands atomically with the live callback selection, never ahead of it.

### 4.5 Runtime tests

The activation is incomplete without the codec and admission tests for: exact local
34-byte output; every wrong length; each hash-word sensitivity; version precedence;
exact-match approval; callback trace/reason; and rejected clients never entering
`_contentApprovedClients`, late-join admission, or player spawn.

The lifecycle matrix must additionally prove:

- host, client, and server each build one manifest before NGO start and use the same
  cached 34-byte payload/hash in outgoing data and the approval callback;
- the initial retry reuses the same manifest instance and byte-identical payload, does
  not invoke the factory again, and releases once on exhaustion;
- content-factory failure calls no NGO start and leaves the snapshot unfrozen;
- NGO start returning false releases the frozen instance, ends `Failed`, and permits a
  later session to build a new instance;
- an ordinary post-connect disconnect with no retry terminalizes and releases;
- explicit shutdown during start and repeated shutdown are safe and release exactly
  once;
- server-overrun shutdown reaches `Offline`, releases once, and permits a new session;
- destroying the connected controller root performs hard terminal cleanup and permits a
  new snapshot;
- approval callback and connection data are cleared before snapshot release;
- installer teardown does **not** reset a controller-owned snapshot;
- an expected-identity reset refuses a stale owner's instance; and
- five repeated session cycles share one controller/installer instance within each
  cycle, leave no shell residue, and use a distinct new instance in the next cycle.

## 5. Atomic history/golden transaction

After implementation and all preflight tests are green, the guarded v12 operator script
performs one rollback-capable transaction:

1. verify every pin and all section-1 predecessor invariants;
2. switch the live controller/gate calls if they were deliberately staged non-live;
3. change `SimulationProtocol.Version` and its test pin 11 -> 12;
4. apply the E1 kind/layout/field/vector/parser/decode changes;
5. append the single approval golden row;
6. flip `content_hash_mismatch` to emitted;
7. append, never edit, the A2 v12 row:

```text
12	1520346cb6c3708c	a7e27bdf21f5db614a82f2d979d9aeb6afacd29e78e3464b3adb23d97327fd98	D9 content approval activation. A2 surface changes only SimulationProtocol.Version 11->12 (451 lines unchanged); NGO ConnectionData changes from version-only to exact 34-byte version + canonical ContentHash256. No Tarsiege message ID or protocol-message/bandwidth row is added. E1 declares the handshake byte layout and pins the little-endian sentinel; content_hash_mismatch becomes emitted. Applied only by the guarded v12 operator transaction after v11 was frozen.
```

8. append, never edit, the E1 v12 row:

```text
12	18c56576ac53447d	D9 v12 NGO connection-approval payload: non-message-ID connection_payload layout, exact 34-byte ushort version plus ContentHash256 A/B/C/D, with executable little-endian sentinel. Frozen atomically with A2 v12 and the content_hash_mismatch reason flip.
```

9. run A2, E1, registry, and non-Unity tests; verify the exact postcondition values;
10. reconnect Unity MCP, compile clean, and run focused plus relevant aggregate EditMode
    and PlayMode suites;
11. commit only if every postcondition passes; otherwise restore every governed write.

The operator script must not rewrite v11, infer its own expected hashes, partially land
one history, or declare success before Unity verification is recorded.

## 6. Two-build negative control

Produce two isolated v12 build families, each with a Linux dedicated server and a
standalone client:

- **A (control):** reviewed v12 content;
- **B (mutant):** identical source/protocol surface except
  `Assets/Resources/Data/Armors/Heavy.asset` changes canonical `mass` from `130` to
  `131` through Unity MCP before building. No schema, source, generated table, version,
  or stable ID changes.

The mutation is chosen because `CanonicalManifestSource.EncodeArmor` explicitly writes
`mass`; it needs no generator and cannot be dismissed as presentation-only. Build in
isolated worktrees/output roots. Never mutate the shared evidence tree in place.

Record before launch for both A and B:

- commit/worktree provenance and build report IDs;
- `SimulationProtocol.Version = 12`;
- A2 surface `1520346cb6c3708c`, E1 `18c56576ac53447d`;
- complete 64-hex manifest hash and 34-byte connection payload hex;
- proof that A and B hashes differ and all non-content protocol fingerprints agree.

Run this four-cell matrix with fresh processes. Before the tested client in every cell,
connect and keep alive a matching-build incumbent until it reaches
`late_join_activated`. That incumbent supplies a non-empty visible baseline source for
the later positive truth client:

| Server | Live incumbent | Tested client | Required result |
|---|---|---|---|
| A | A | A | approved only after receiving, applying, and acking the incumbent's current full baseline |
| A | A | B then recovery A | B rejected with exactly `content_hash_mismatch`; A proves the full-baseline truth seam before activation |
| B | B | A then recovery B | A rejected with exactly `content_hash_mismatch`; B proves the full-baseline truth seam before activation |
| B | B | B | approved only after receiving, applying, and acking the incumbent's current full baseline |

For each negative cell require: one server-side `connection_approval_rejected` event
with the exact reason; zero `protocol_version_mismatch`; zero
`approval_payload_malformed`; no rejected client in `ConnectedClientsIds`, content
approval, late-join activation, baseline send, or player spawn; and the server remains
healthy. Immediately connect the matching client after each rejection to prove the
refusal did not poison admission state. For every positive/recovery client require a
same-tick `baseline_received(full=true)` → `baseline_applied(full=true)` pair before the
server's second `late_join_activated`. The incumbent must still be live, both activation
network IDs must be distinct, and a zero-length visible-source set is an explicit
refusal rather than a vacuous baseline success. D7's second activation is the server-side
proof that the immediately-sent `AppliedAck` matched the current baseline generation and
tick.

Finally restore the B worktree's mass to 130 through Unity MCP, rebuild its manifest,
and prove its manifest hash and relevant asset SHA return exactly to A. Archive raw
server/client logs, traces, process exit codes, build reports, payloads, hashes, and a
machine-readable verdict. A unit test that mutates a byte is mechanism evidence; it is
not this two-build negative control.

## 7. Stop conditions

Do not freeze v12 if v11 is absent, any candidate fingerprint differs, the 34-byte
layout appears in A2's Tarsiege message view, the snapshot is built twice, the two-byte
API remains selectable by production, the reason flips before activation, or either
cross-build mismatch produces any result other than a pre-spawn
`content_hash_mismatch` rejection, or any positive cell can activate without a live
matching incumbent and a non-empty received/applied current-full-baseline proof.
