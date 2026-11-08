# Let Gravity Wait wire schema and capture attribution (E1/E2)

**Status:** executable declarations and a fail-closed classic-pcap decoder. The declared
Tarsiege frame is not emitted by the Unity build today, so synthesized frames test the
decoder but are not bandwidth evidence.

This lane has two jobs:

1. make every known Tarsiege field width, order, packing rule, and quantization rule
   machine-readable; and
2. account for every byte in a capture without inventing a Netcode message map that the
   running process did not emit.

The central accounting identity is exact:

```text
declared framing overhead + E1 message bytes + stated unattributed bytes
    == bytes in the pcap file
```

There is no tolerance bucket. A byte the decoder cannot prove is reported under a reason
code; it is never absorbed into a nearby message or omitted.

## 1. Authoritative files

| File | Authority |
|---|---|
| `Tools/wire/schema/types.tsv` | codec and width under struct-packed and RPC-parameter packing |
| `Tools/wire/schema/quantization.tsv` | semantic range, step, and bit width of each rule |
| `Tools/wire/schema/messages.tsv` | message/layout identity, delivery, maximum and declared size |
| `Tools/wire/schema/fields.tsv` | ordered fields, widths, rules, classification, and whether serialized |
| `Tools/wire/schema/vectors.tsv` | machine-readable inputs for frozen golden vectors |
| `Tools/wire/schema/framing.tsv` | capture layers the decoder can and cannot prove |
| `Tools/wire/schema/registry-history.tsv` | protocol version to registry fingerprint history |
| `Tools/wire/schema/config.tsv` | paths and declared Tarsiege framing constants |

`Tools/wire/schema.py` reads these tables strictly. Missing files, wrong headers, short
rows, duplicate keys, and missing required configuration exit 2 as `RULE COULD NOT RUN`.
They do not become a passing check.

### Packing

`struct_packed` and `rpc_param` are deliberately separate width models. Struct flag bits
share a byte in one contiguous run; an RPC bool occupies its own parameter byte. E1-009
rejects layouts whose separated sub-byte runs make “round each run” disagree with the A2
table's “sum and round once” model.

### Quantization

Every field names a rule. Fixed-point encoding rejects non-finite values and values outside
the rule's declared closed interval even when the resulting integer would happen to fit the
field width. Out-of-range values never wrap.

### Drift

The registry fingerprint covers layout-bearing data, excluding comments and notes. The
last row of `registry-history.tsv` must match the computed fingerprint and the current A2
protocol version. Golden vectors are read-only inputs to the validator; the tool never
rewrites them to make a changed schema pass.

## 2. Exit contract

| Exit | Meaning |
|---:|---|
| 0 | every applicable rule ran and passed / capture decoded with no findings |
| 1 | rules ran and produced findings / capture balanced but is malformed or incomplete |
| 2 | required input was missing, malformed, or unsupported, so the operation could not run |

Useful commands:

```sh
python3 Tools/wire/schema.py
python3 Tools/wire/schema.py --self-test
python3 Tools/wire/schema.py --print-fingerprint
python3 Tools/wire/schema.py --emit-view codec-sizes
python3 Tools/wire/schema.py --emit-view protocol-messages
python3 Tools/wire/decode.py capture.pcap --server-port 7777 --json
python3 Tools/wire/attribute.py capture.pcap --server-port 7777 --gate --json
python3 -m unittest discover -s Tools/wire -p 'test_*.py'
```

## 3. What the decoder proves

`decode.py` accepts classic pcap with a supported, declared link type. It validates record
bounds, timestamp resolution, snap length, link framing, IP lengths, fragmentation, UDP
lengths, the Tarsiege frame header, protocol version, record bounds, message id, and message
size.

Supported link layers are Ethernet (including VLAN tags), Linux cooked v1/v2, BSD null,
OpenBSD loop, raw IP, and explicit IPv4/IPv6 link types. IPv6 extension headers are not
implemented and therefore stop the decode rather than disappearing from the total.

Malformed or incomplete network lengths are residual bytes plus a finding. In particular,
the decoder never treats a partial IP or UDP body as a complete Tarsiege datagram. An
incomplete fragment set is retained until end of capture and then reported as
`fragment-incomplete`.

### What a current real Unity capture becomes

The current Unity/Netcode build does not emit `TarsiegeFrameHeader` and
`TarsiegeMessageRecord`. Published Ethernet/IP/UDP framing is accounted as overhead, but
the UDP payload is reported as `netcode-framing-unproven`.

This is intentional. Netcode message headers contain data-dependent bit-packed values, and
the numeric type map depends on runtime registration order. Without a type-map artifact
from the process that produced the capture, assigning those bytes to Tarsiege message names
would be fabricated attribution. The residual remains a measured number and is never
reported as zero by omission.

The declared Tarsiege frame is the target for Phase D integration. Until a build emits it,
only synthesized fixtures exercise per-message decoding.

## 4. Provenance and evidence refusal

A capture may be inspected without a provenance sidecar. It may not emit a gate verdict
without one. The sidecar is `<capture>.provenance.json` and must contain:

```json
{
  "schema": 1,
  "synthetic": false,
  "capture_file": "capture.pcap",
  "capture_sha256": "64 lowercase hex digits",
  "note": "how and where the capture was made"
}
```

The filename and SHA-256 bind the declaration to the bytes. A missing sidecar, malformed
sidecar, copied sidecar, changed capture, synthetic declaration, synthetic in-frame flag,
snaplen loss, unbalanced ledger, or any decoder finding refuses the verdict (exit 2 under
`--gate`). Synthetic pcaps remain legitimate test input and illegitimate evidence.

This provenance record is an integrity and declaration boundary, not authentication. It
does not prove who captured the file. Reference hardware, topology, sampling windows, and
quotability are separate requirements in `EVIDENCE_ENVELOPE.md`.

## 5. Attribution output

`attribute.py` reports:

- framing overhead by proven layer;
- gross, net, and retransmitted bytes by declared message type;
- unattributed bytes by reason;
- ingress, egress, and unknown-direction bytes;
- per-peer totals when `--server-port` makes direction provable;
- pcap original/captured sizes and snaplen loss;
- fragmentation and retransmission counts; and
- the exact reconciliation equation.

Retransmissions remain in gross wire bytes because they were sent. They are also broken out
and excluded from each message's `net_bytes`; the report never silently chooses one total
for both questions.

## 6. Honest limitations

1. No current Unity build emits the declared Tarsiege frame or runtime type map. Real
   Netcode UDP payloads therefore remain an explicit residual.
2. No checked-in capture is claimed as bandwidth evidence by this lane. Test captures are
   generated into temporary directories and carry two synthetic markers.
3. Classic pcapng is not implemented. Receiving it exits 2 instead of guessing a layout.
4. IPv6 extension headers are not implemented. The whole decode stops rather than skipping
   the packet.
5. Provenance is not a signature. A future evidence pipeline may sign manifests, but no
   cryptographic trust is claimed here.
