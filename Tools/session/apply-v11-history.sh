#!/bin/bash
# Operator-owned D-6 protocol freeze. This is intentionally staged by the executor and
# run only under the user's hand.
#
#   bash Tools/session/apply-v11-history.sh --check   # writes nothing
#   bash Tools/session/apply-v11-history.sh           # freezes v11
#
# After a successful freeze, use Unity MCP to compile and run
# Tarsiege.Tests.Simulation.D6GoldenVectorRoundTripTests. The required result is
# 6 passed, 0 failed, 0 skipped; the pre-freeze result is visibly 6 skipped.
set -u

ROOT="$(cd "$(dirname "$0")/../.." 2>/dev/null && pwd)" || ROOT=""
if [ -z "$ROOT" ] || [ ! -d "$ROOT/Tools/boundary/a2" ]; then
    echo '{"verdict":"tool-error","message":"repo root not found"}'
    exit 2
fi
cd "$ROOT" || exit 2

if [ "$#" -gt 1 ]; then
    echo '{"verdict":"usage","message":"apply-v11-history.sh [--check]"}' >&2
    exit 64
fi
MODE="${1:-}"
case "$MODE" in ''|--check) ;; *) echo '{"verdict":"usage","message":"unknown argument"}' >&2; exit 64 ;; esac

CHECKER="Tools/check-simulation-boundary.sh"
WIRE_CHECKER="Tools/wire/schema.py"
VER_SRC="Assets/Scripts/Simulation/SimulationPrimitives.cs"
PIN_TEST="Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs"
MSG="Tools/boundary/a2/protocol-messages.tsv"
BW="Tools/boundary/a2/bandwidth-budget.tsv"
GOLD="Tools/boundary/a2/golden/protocol-vectors.tsv"
HIST="Tools/boundary/a2/protocol-history.tsv"
CAND="Artifacts/protocol-goldens/state-vectors.tsv"

EXPECT_PRE_FP="d95fb88f2456e8b0"
EXPECT_POST_FP="ecd1edf1bf541ac5"
EXPECT_PRE_LINES=452
EXPECT_POST_LINES=451
EXPECT_PRE_GOLD_SHA="44dc8771a34bac67f18d1a7beeb5e4663227a120d122500e781d7350535671e7"
EXPECT_POST_GOLD_SHA="1d5a3098a6a8424db28e2cca888e59442c4c25b7ce37f83f8bbcb8435c56b8d7"
EXPECT_CAND_SHA="e3361efd6d69686d9ac9531b1f5520c9873f49c46e5932f800de4ba88a2bae36"

PINNED="57bbccd2736c12bbf547c6d331da18426e0a9192f1ba0c999e46eb30c4e19b40  Assets/Scripts/Simulation/SimulationPrimitives.cs
37cbedcde6662003cb15be2985d60e1958e240cbfcb85137a4e537317a5a5c2f  Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs
d87c70494993901376630c4dbaafc4a3da9c124cbd1fa142bed2d06a0e0993ff  Assets/Scripts/Simulation/AvatarBaselineState.cs
3591b337e1e2efec84b71d55a14b92a6f977cca36372c1b5a1815d44d5028c41  Assets/Scripts/Networking/Players/BaselineMessages.cs
933b45c04b6b19f240e849a46b2c2655bfc61e97f37bb2a9d72b99e48f8f3dce  Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs
0f0c0f36d7feecf2dd874185e818762e2693ace1fecb0fa6f963c485debfec50  Assets/Scripts/Editor/Build/ProtocolGoldenVectors.cs
bc0a7ffb9edf9310e7ccff770f9c95d54c6cbb554cd962109b1b15b141b080e0  Assets/Tests/EditMode/Simulation/D6GoldenVectorRoundTripTests.cs
f55035803971548157bf1c80ec3f9f767eb4766277ec294cd0006e03e5db8bb2  Tools/boundary/a2/config.tsv
101ee39acb05ae72ee8b10442de4adb8ca76920eaaf830d5272edc57fa6d191d  Tools/boundary/a2/codec-sizes.tsv
95588e6b3564c08f555233248e5a905d1336be68fb8c83006bff83507beedeec  Tools/boundary/a2/protocol-messages.tsv
20d7a805840f6fee14e493fe359fa87fa8acf59c8f817155bbd4c90683d805c9  Tools/boundary/a2/bandwidth-budget.tsv
44dc8771a34bac67f18d1a7beeb5e4663227a120d122500e781d7350535671e7  Tools/boundary/a2/golden/protocol-vectors.tsv
3a6d5cf654d97b14b2ef031eb13ee4e91b8174a7720774fbc03172f246971b14  Tools/boundary/a2/protocol-history.tsv
e3361efd6d69686d9ac9531b1f5520c9873f49c46e5932f800de4ba88a2bae36  Artifacts/protocol-goldens/state-vectors.tsv
b36653fdc432e1ec796240da9b85368200e9e98112feb8c43380c0a415d5ebaa  Tools/wire/schema.py
824494461cd93196bfd04b3d7a1b98372fa89f1db14de748a20ea3617098522e  Tools/wire/schema/config.tsv
cf68576193fa2fc86a9b06da4dcffd918f9f3b2191c10a84db72c4ebf5df8cb5  Tools/wire/schema/types.tsv
8e2d251227805a694f8d48993bbc21665969685043665e6ffa921b4b15b252f2  Tools/wire/schema/quantization.tsv
4c81a182082d6896119aa136a91271c3b508b652e550e5af6aac241a5ffe3644  Tools/wire/schema/messages.tsv
bdf93bc313133d12d64cea769dd54f9795ddba9e2c8f353baf1760530e55b3c6  Tools/wire/schema/fields.tsv
bb61829366b60f00349b442c9976adeef15d257e6d0d01c3de2446dd5d6c6abe  Tools/wire/schema/vectors.tsv
d27b0faa1cf56fdbed65254274db62adb0a449ed0883c219cbb9551107a3183b  Tools/wire/schema/registry-history.tsv
4b35a72566952d522192903150a8939ed5f7f2a95dc00fe0504e9b9d13ec3cf9  Tools/wire/test_schema.py"

void() {
    printf '{"verdict":"void","message":"%s"}\n' "$1"
    exit 2
}

sha() { shasum -a 256 "$1" | awk '{print $1}'; }

# Byte-for-byte freshness over every governed producer and registry input.
while read -r expected path; do
    [ -n "$path" ] || continue
    [ -f "$path" ] || void "missing pinned input: $path"
    actual="$(sha "$path")"
    [ "$actual" = "$expected" ] || void "pinned input moved: $path"
done <<EOF
$PINNED
EOF

[ "$(sha "$CAND")" = "$EXPECT_CAND_SHA" ] || void "D-6 candidate digest moved"
[ "$(sha "$GOLD")" = "$EXPECT_PRE_GOLD_SHA" ] || void "frozen golden digest moved"
grep -qxF '        public const ushort Version = 10;' "$VER_SRC" || void "SimulationProtocol.Version is not exactly 10"
grep -qxF '            Assert.That(TarsiegeProtocol.Version, Is.EqualTo(10));' "$PIN_TEST" || void "protocol pin test is not exactly 10"
[ "$(awk -F '\t' '$1==11{n++} END{print n+0}' "$HIST")" = 0 ] || void "history row 11 already exists"
[ "$(awk -F '\t' '$1==10{print $2}' "$HIST")" = c84c03cf571ad49e ] || void "history row 10 is not the frozen predecessor"

surface_file="$(mktemp)"
"$CHECKER" --print-surface > "$surface_file" || void "surface printer refused"
pre_lines="$(wc -l < "$surface_file" | tr -d ' ')"
pre_fp="$(shasum -a 256 "$surface_file" | awk '{print substr($1,1,16)}')"
[ "$pre_lines" = "$EXPECT_PRE_LINES" ] || void "pre-freeze surface line count moved"
[ "$pre_fp" = "$EXPECT_PRE_FP" ] || void "pre-freeze surface fingerprint moved"

gate_file="$(mktemp)"
"$CHECKER" > "$gate_file" 2>&1
gate_status=$?
[ "$gate_status" = 1 ] || void "pre-freeze A2 gate did not fail only on declared drift"
a2006="$(awk '$1=="A2-006"{print $(NF-1);exit}' "$gate_file")"
a2007="$(awk '$1=="A2-007"{print $(NF-1);exit}' "$gate_file")"
[ "$a2006" = 8 ] || void "expected exactly 8 pre-freeze A2-006 findings"
[ "$a2007" = 4 ] || void "expected exactly 4 pre-freeze A2-007 findings"
for rule in A2-001 A2-002 A2-003 A2-004 A2-005 A2-008 A2-009; do
    count="$(awk -v r="$rule" '$1==r{print $(NF-1);exit}' "$gate_file")"
    [ "$count" = 0 ] || void "$rule has an unrelated pre-freeze finding"
done

# The declarative E1 registry already describes the v11 candidate. Before the
# operator transaction, its only permitted disagreement with the frozen A2 v10
# tables is the exact staged set below. This makes the two histories advance as
# one transaction rather than allowing a partially frozen protocol.
wire_gate="$(mktemp)"
python3 "$WIRE_CHECKER" --json > "$wire_gate" 2>&1
wire_status=$?
[ "$wire_status" = 1 ] || void "pre-freeze E1 gate did not fail only on declared drift"
[ "$(grep -c '"code": "E1-007"' "$wire_gate")" = 7 ] || void "expected exactly 7 pre-freeze E1-007 findings"
[ "$(grep -c '"code": "E1-008"' "$wire_gate")" = 1 ] || void "expected exactly 1 pre-freeze E1-008 finding"
[ "$(grep -c '"code": "E1-010"' "$wire_gate")" = 4 ] || void "expected exactly 4 pre-freeze E1-010 findings"
grep -qx '  "unable": \[\]' "$wire_gate" || void "E1 has an unrelated unable finding"
wire_candidate="$(python3 "$WIRE_CHECKER" --print-fingerprint)" || void "wire fingerprint refused"
[ "$wire_candidate" = c1476b95fa28e0c2 ] || void "D-6 wire candidate fingerprint moved"

# The decoder below does not call a Tarsiege codec. It fixes every load-bearing offset
# independently with Python's little-endian struct reader before the candidate may land.
python3 - "$CAND" <<'PY' || void "independent D-6 candidate decode failed"
import struct, sys
rows = {}
for raw in open(sys.argv[1], encoding="utf-8"):
    if not raw.startswith("baseline-"):
        continue
    c = raw.rstrip("\n").split("\t")
    rows[c[0]] = (c[1], bytes.fromhex(c[2]))
expected = {
    "baseline-full-minimum", "baseline-full-four-weapon-extremes",
    "baseline-delta-movement", "baseline-delta-all",
    "baseline-control-request", "baseline-control-applied-ack"
}
assert set(rows) == expected
u16 = lambda b,o: struct.unpack_from("<H", b, o)[0]
u32 = lambda b,o: struct.unpack_from("<I", b, o)[0]
u64 = lambda b,o: struct.unpack_from("<Q", b, o)[0]
f32 = lambda b,o: struct.unpack_from("<f", b, o)[0]
minimum = rows["baseline-full-minimum"][1]
extreme = rows["baseline-full-four-weapon-extremes"][1]
assert rows["baseline-full-minimum"][0] == "AvatarBaselineFull"
assert len(minimum) == len(extreme) == 667 and u16(minimum,0) == 1
assert u64(minimum,2) == 1 and u32(minimum,14) == 1
assert minimum[30] == 0 and minimum[31:47] == bytes(16)
assert f32(minimum,47) == 0.0 and minimum[51] == 0x7f
assert u64(extreme,2) == 0xfffffffffffffffe
assert u32(extreme,10) == 0xfffffffe and u32(extreme,14) == 0xfffffffe
assert extreme[30] == 4
assert [u32(extreme,o) for o in (31,35,39,43)] == [1,2,0xfffffffe,0xffffffff]
assert f32(extreme,47) == 359.0 and extreme[51] == 0x7f
movement = rows["baseline-delta-movement"][1]
all_delta = rows["baseline-delta-all"][1]
assert rows["baseline-delta-movement"][0] == "AvatarStateDeltaSparse"
assert rows["baseline-delta-all"][0] == "AvatarStateDelta"
assert len(movement) == 114 and movement[34] == 0x01 and u16(movement,35) == 77
assert len(all_delta) == 652 and all_delta[34] == 0x7f and u16(all_delta,35) == 615
request = rows["baseline-control-request"][1]
ack = rows["baseline-control-applied-ack"][1]
assert len(request) == len(ack) == 19 and u16(request,0) == 1
assert request[2] == 1 and ack[2] == 2 and request[3:] == ack[3:]
assert u64(request,3) == 0xfffffffffffffffe
assert u32(request,11) == 0xfffffffe and u32(request,15) == 0xfffffffd
PY

if [ "$MODE" = "--check" ]; then
    printf '{"verdict":"ready","version":10,"pre_surface":"%s","pre_lines":%s,"a2_006":8,"a2_007":4,"e1_007":7,"e1_008":1,"e1_010":4,"wire_candidate":"%s","candidate":"%s"}\n' "$pre_fp" "$pre_lines" "$wire_candidate" "$EXPECT_CAND_SHA"
    exit 0
fi

backup="$(mktemp -d)"
FILES="$VER_SRC $PIN_TEST $MSG $BW $GOLD $HIST"
for file in $FILES; do
    key="$(printf '%s' "$file" | tr '/' '_')"
    cp "$file" "$backup/$key"
done
committed=0
rollback() {
    if [ "$committed" = 1 ]; then return; fi
    for file in $FILES; do
        key="$(printf '%s' "$file" | tr '/' '_')"
        cp "$backup/$key" "$file"
    done
    echo '{"verdict":"rolled-back","message":"v11 postcondition failed; all governed writes restored"}' >&2
}
trap rollback EXIT INT TERM

python3 - "$VER_SRC" "$PIN_TEST" "$MSG" "$BW" "$GOLD" "$HIST" "$CAND" <<'PY'
from pathlib import Path
import sys
ver, pin, msg, bw, gold, hist, cand = map(Path, sys.argv[1:])

def replace_once(path, old, new):
    text = path.read_text(encoding="utf-8")
    assert text.count(old) == 1, (path, old, text.count(old))
    path.write_text(text.replace(old, new), encoding="utf-8")

replace_once(ver, "        public const ushort Version = 10;",
                  "        public const ushort Version = 11;")
replace_once(pin, "            Assert.That(TarsiegeProtocol.Version, Is.EqualTo(10));",
                  "            Assert.That(TarsiegeProtocol.Version, Is.EqualTo(11));")

msg_lines = msg.read_text(encoding="utf-8").splitlines()
assert sum(line.startswith("4\t") for line in msg_lines) == 1
assert not any(line.startswith(("6\t", "7\t", "8\t")) for line in msg_lines)
msg_lines = [line for line in msg_lines if not line.startswith("4\t")]
msg_lines += [
    "6\tNetworkPlayerOwnership.BaselineFullRpc\t768\tReliable\tab9038d44b174151\tD-6 reliable full baseline, fixed 667-byte body; first relevance, config change and bounded recovery only.",
    "7\tNetworkPlayerOwnership.StateDeltaRpc\t768\tUnreliable\t7c313b753b9e1396\tD-6 replaceable sparse state delta, 37-byte header plus at most 615 component bytes.",
    "8\tNetworkPlayerOwnership.BaselineControlRpc\t96\tReliable\t76686b9faaecf78a\tD-6 bounded full-recovery request or applied acknowledgement, fixed 19-byte body."
]
msg.write_text("\n".join(msg_lines) + "\n", encoding="utf-8")

bw_lines = bw.read_text(encoding="utf-8").splitlines()
assert sum(line.startswith("message_type\t4\t") for line in bw_lines) == 1
assert not any(line.startswith(("message_type\t6\t", "message_type\t7\t", "message_type\t8\t")) for line in bw_lines)
bw_lines = [line for line in bw_lines if not line.startswith("message_type\t4\t")]
insert = next(i for i,line in enumerate(bw_lines) if line.startswith("message_type\t5\t")) + 1
bw_lines[insert:insert] = [
    "message_type\t6\tNetworkPlayerOwnership.BaselineFullRpc\tper_client_downstream\tnot-allocated\tnot-allocated\tnot-measured\tlate-join\tD-6 reliable full baseline; event rate is relevance/config/recovery driven and must be measured, never treated as the 30 Hz delta rate.",
    "message_type\t7\tNetworkPlayerOwnership.StateDeltaRpc\tper_client_downstream\tnot-allocated\t30\tnot-measured\ttraversal-64\tD-6 sparse replaceable state at the reviewed initial relevance tier of 30 Hz per visible entity; byte allocation awaits wire capture because the mask is data dependent.",
    "message_type\t8\tNetworkPlayerOwnership.BaselineControlRpc\tper_client_upstream\tnot-allocated\tnot-allocated\tnot-measured\tloss-recovery\tD-6 fixed 19-byte reliable recovery request/ack; the limiter bounds recovery requests and capture measures their actual rate."
]
bw.write_text("\n".join(bw_lines) + "\n", encoding="utf-8")

gold_lines = gold.read_text(encoding="utf-8").splitlines()
assert sum(line.startswith("NetworkPlayerOwnership._replicatedHealth\t") for line in gold_lines) == 1
gold_lines = [line for line in gold_lines if not line.startswith("NetworkPlayerOwnership._replicatedHealth\t")]
candidates = []
for line in cand.read_text(encoding="utf-8").splitlines():
    if line.startswith("baseline-"):
        candidates.append(line)
assert len(candidates) == 6
assert not any(line.split("\t",1)[0] in {c.split("\t",1)[0] for c in candidates}
               for line in gold_lines if "\t" in line)
gold_lines += candidates
gold_lines += [
    "NetworkPlayerOwnership.BaselineFullRpc\tProtocolMessageSchema\tab9038d44b174151\trpc|NetworkPlayerOwnership.BaselineFullRpc|sendto=SpecifiedInParams|delivery=Reliable|params=BaselineFullMessage;RpcParams",
    "NetworkPlayerOwnership.StateDeltaRpc\tProtocolMessageSchema\t7c313b753b9e1396\trpc|NetworkPlayerOwnership.StateDeltaRpc|sendto=SpecifiedInParams|delivery=Unreliable|params=StateDeltaMessage;RpcParams",
    "NetworkPlayerOwnership.BaselineControlRpc\tProtocolMessageSchema\t76686b9faaecf78a\trpc|NetworkPlayerOwnership.BaselineControlRpc|sendto=Server|delivery=Reliable|params=BaselineControlMessage;RpcParams"
]
gold.write_text("\n".join(gold_lines) + "\n", encoding="utf-8")

history = hist.read_text(encoding="utf-8")
assert not any(line.startswith("11\t") for line in history.splitlines())
note = (
    "D-6 baseline/state channel, 2026-08-14. SURFACE: THIRTY-NINE lines added and TWO removed, 414 -> 451. "
    "Added: BaselineControlOperation byte enum with RequestFull=1 and AppliedAck=2; six schema/size consts; "
    "the 13-field AvatarBaselineFull fixed at 667 bytes, 9-field AvatarStateDelta bounded at 652 bytes, and "
    "4-field BaselineControl fixed at 19 bytes; message IDs 6 BaselineFullRpc Reliable max 768, 7 StateDeltaRpc "
    "Unreliable max 768, and 8 BaselineControlRpc Reliable max 96; and SimulationProtocol.Version 10->11. "
    "Removed: the changed-in-place Version=10 line and retired message 4 _replicatedHealth. Player NetworkTransform, "
    "the health NetworkVariable and the client loadout mirror were deleted only after a dedicated-server plus two-client "
    "native proof observed owner full restore/reset and remote full/delta presentation with zero baseline rejections. "
    "Goldens replace the retired message-4 schema with six codec-emitted and independently decoded D-6 state vectors plus "
    "three derived message schemas. Pre surface d95fb88f2456e8b0 at v10; frozen surface ecd1edf1bf541ac5 at v11. "
    "This transaction unlocks message ID 9 for D-5/F2-B. Applied only by Tools/session/apply-v11-history.sh under the operator hand."
)
hist.write_text(history + "11\tecd1edf1bf541ac5\t1d5a3098a6a8424db28e2cca888e59442c4c25b7ce37f83f8bbcb8435c56b8d7\t" + note + "\n", encoding="utf-8")
PY
mutation_status=$?
[ "$mutation_status" = 0 ] || exit 1

post_surface="$(mktemp)"
"$CHECKER" --print-surface > "$post_surface" || exit 1
post_lines="$(wc -l < "$post_surface" | tr -d ' ')"
post_fp="$(shasum -a 256 "$post_surface" | awk '{print substr($1,1,16)}')"
[ "$post_lines" = "$EXPECT_POST_LINES" ] || exit 1
[ "$post_fp" = "$EXPECT_POST_FP" ] || exit 1
[ "$(sha "$GOLD")" = "$EXPECT_POST_GOLD_SHA" ] || exit 1

post_gate="$(mktemp)"
"$CHECKER" > "$post_gate" 2>&1 || { cat "$post_gate" >&2; exit 1; }
for rule in A2-001 A2-002 A2-003 A2-004 A2-005 A2-006 A2-007 A2-008 A2-009; do
    count="$(awk -v r="$rule" '$1==r{print $(NF-1);exit}' "$post_gate")"
    [ "$count" = 0 ] || exit 1
done

wire_post="$(mktemp)"
python3 "$WIRE_CHECKER" --json > "$wire_post" 2>&1 || { cat "$wire_post" >&2; exit 1; }
python3 -m unittest Tools.wire.test_schema || exit 1
[ "$(awk -F '\t' '$1==11{n++; fp=$2; sha=$3} END{print n ":" fp ":" sha}' "$HIST")" = "1:$EXPECT_POST_FP:$EXPECT_POST_GOLD_SHA" ] || exit 1

committed=1
trap - EXIT INT TERM
printf '{"verdict":"frozen","version":11,"surface":"%s","lines":%s,"golden_sha":"%s","next":"Unity MCP compile, then D6GoldenVectorRoundTripTests must be 6/6 live green"}\n' "$post_fp" "$post_lines" "$EXPECT_POST_GOLD_SHA"
