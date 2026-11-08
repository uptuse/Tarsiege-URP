# Let Gravity Wait replay container (G5a)

**Status:** local format, writer, reader, validator, and synthesized golden fixture.
There is no Unity recorder or playback integration in this lane; those are G5b.

The replay is a container around ordered, opaque records from the declared E1 wire
boundary. It does not infer Netcode message identities, account identities, Unity object
graphs, or simulation state. Compatibility is pinned by both `protocol_version` and the
32-byte `SimulationContentHash` (§C8).

## 1. File layout

All integers are little-endian. Schema 1 has no optional or variable header fields.
Unknown versions, flags, record kinds, gap reasons, reserved bits, or sizes are errors.

### Header — 84 bytes

| Offset | Width | Field | Rule |
|---:|---:|---|---|
| 0 | 4 | magic | ASCII `TSRP` |
| 4 | 2 | container version | `1` |
| 6 | 2 | header bytes | `84` |
| 8 | 4 | protocol version | unsigned, nonzero |
| 12 | 32 | simulation content hash | raw SHA-256 bytes |
| 44 | 4 | flags | only the four flags below |
| 48 | 4 | record count | `1..1,000,000` |
| 52 | 8 | index offset | first byte of the index |
| 60 | 8 | first tick | must equal the first record |
| 68 | 8 | final tick | includes the end of a final gap |
| 76 | 4 | header CRC32 | CRC32 of bytes 0–75 |
| 80 | 4 | reserved | zero |

The flags are:

- `FINALIZED` — the writer completed the record stream and index. A file without this
  flag is physical truncation and is rejected.
- `SOURCE_TRUNCATED` — the valid container intentionally ended before the source match.
  This is an explicit statement, not inferred from a short file.
- `HAS_GAPS` — at least one gap record exists. It must agree with the records.
- `SHEDDING_OCCURRED` — at least one gap has reason `shedding`. It must agree with the
  records.

This distinction is deliberate: §C2 permits the recorder to be shed, so an indexed replay
can be valid while incomplete. Unexpected physical truncation or corruption is never
upgraded into an intentional incomplete replay.

### Record

Each record is a 28-byte header followed by its payload.

| Offset | Width | Field | Rule |
|---:|---:|---|---|
| 0 | 1 | kind | `1` wire, `2` gap |
| 1 | 1 | flags | zero in schema 1 |
| 2 | 2 | reserved | zero |
| 4 | 8 | tick | unsigned game tick |
| 12 | 8 | sequence | `0..2^63-1`; gap records use zero |
| 20 | 4 | payload bytes | wire maximum 1 MiB; gap exactly 40 bytes |
| 24 | 4 | payload CRC32 | covers only the payload |

Records appear in strictly increasing `(tick, sequence)` order. Calls to the writer are
not silently sorted. No later record may have a tick inside an earlier gap.

A wire payload is non-empty and opaque at this layer. Today the E1 target frame is not
emitted by the Unity build; treating an arbitrary Netcode datagram as a known Tarsiege
message here would reproduce the false-attribution problem documented in
`WIRE_SCHEMA.md`. G5b must supply a declared record payload and validate it at the wire
boundary before recording.

### Gap payload — 40 bytes

| Offset | Width | Field | Rule |
|---:|---:|---|---|
| 0 | 8 | first missing tick | inclusive |
| 8 | 8 | last missing tick | inclusive, not before first |
| 16 | 8 | dropped records | count, or all ones for unknown |
| 24 | 8 | dropped bytes | count, or all ones for unknown |
| 32 | 1 | reason | shedding, source missing, or process restart |
| 33 | 7 | reserved | zero |

Unknown counts are represented as `None` by the Python API. Zero means a measured zero;
it is not the unknown sentinel. A shedding record is therefore both a valid ordering
element and a machine-readable warning that playback cannot claim continuity.

### Index

The index starts with a 16-byte `RIDX` header containing record count, fixed entry size
(`32`), and a CRC32 over every entry. Each entry is `(record offset, tick, sequence,
kind)`, followed by seven reserved zero bytes. The reader checks every index entry
against the record at that position. The index must end exactly at EOF; trailing or
unindexed bytes are refused.

CRC32 detects accidental damage and supports strict corruption tests. It is not a
signature, an authenticity mechanism, or evidence provenance.

## 2. Bounds and failure behavior

`Tools/replay/format.py` defaults to:

- 256 MiB maximum file;
- 1,000,000 maximum records;
- 1 MiB maximum wire payload;
- 1,024 characters maximum input/output path; and
- no overwrite unless explicitly requested.

The loader stats the path before reading and requires a regular file. Header and record
lengths are checked before slicing. CRCs, ordering, gap overlap, header tick range,
flags, index cardinality, entry offsets, and exact EOF are all validated. A parse error
returns exit 2 from the CLI; there is no repair mode.

## 3. Golden replay and commands

The golden is synthesized in memory by `golden_bytes()` so the test exercises the writer
that defines the bytes. Its schema-1 SHA-256 is:

```text
e5e861100675a18c2a796032523e5871392e02405bcff9b72e9288723e809db5
```

It contains a wire record, a three-tick shedding gap with measured drop counts, and a
second wire record. It also declares source truncation. Tests parse it, pin its digest,
and reject every strict prefix truncation plus targeted header, payload, index, flag, and
trailing-byte corruptions.

```sh
python3 Tools/replay/format.py validate capture.tsrp --json
python3 Tools/replay/format.py synthesize-golden /tmp/golden.tsrp
python3 -m unittest discover -s Tools/replay -p 'test_*.py'
```

Synthesized goldens prove format determinism and parser behavior. They are not gameplay,
performance, bandwidth, or replay-fidelity evidence.

## 4. Honest limitations

1. G5b recorder and playback do not exist here; no live match has produced this format.
2. Payload validation belongs to the E1 wire integration. The container preserves bytes
   and compatibility identity but cannot prove their simulation meaning.
3. There is no compression, encryption, signature, account identity, or random access
   playback API. CRC32 is accidental-corruption detection only.
4. A labelled gap makes continuity unavailable to a playback consumer. This lane does
   not invent missing commands, snapshots, events, or side effects (§C5/§C16).
