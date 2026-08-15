#!/usr/bin/env python3
#
# test_schema.py — E1.
#
# Run:  python3 -m unittest discover -s Tools/wire -t Tools/wire -v
#   or: python3 Tools/wire/test_schema.py
#
# The load-bearing tests are the ones that hold the registry against something it did
# not write: the frozen goldens in Tools/boundary/a2, the C# constant
# PlayerMovementStateCodec.ByteSize, and the A2 tables the registry is to become the
# source of. A registry checked only against itself is the failure A2-003 shipped with
# and had to be rewritten for.

from __future__ import annotations

import shutil
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

import schema  # noqa: E402
from schema import EXIT_CANNOT_RUN, EXIT_FINDINGS, EXIT_OK, Registry  # noqa: E402

TOOL_DIR = Path(__file__).resolve().parent
REPO_ROOT = TOOL_DIR.parents[1]
FIXTURES = TOOL_DIR / "fixtures"


class TempRegistry:
    """A copy of the fixture `valid` tree that a test may edit before loading."""

    def __init__(self):
        self.root = Path(tempfile.mkdtemp(prefix="wire-test-"))
        shutil.copytree(FIXTURES / "valid", self.root, dirs_exist_ok=True)

    def __enter__(self) -> "TempRegistry":
        return self

    def __exit__(self, *exc) -> None:
        shutil.rmtree(self.root, ignore_errors=True)

    def path(self, relative: str) -> Path:
        return self.root / relative

    def edit(self, relative: str, old: str, new: str) -> None:
        target = self.path(relative)
        text = target.read_text(encoding="utf-8")
        if old not in text:
            raise AssertionError(f"{relative}: {old!r} not present")
        target.write_text(text.replace(old, new, 1), encoding="utf-8")

    def run(self):
        return schema.run(self.root)

    def codes(self) -> set[str]:
        _, findings, unable = self.run()
        return {f.code for f in findings} | {code for code, _ in unable}


class RegistryLoads(unittest.TestCase):
    def test_the_repository_registry_passes_every_rule(self):
        status, findings, unable = schema.run(REPO_ROOT)
        self.assertEqual(
            (status, [f"{f.code} {f.message}" for f in findings],
             [f"{c} {m}" for c, m in unable]),
            (EXIT_OK, [], []))

    def test_fixture_registry_passes_every_rule(self):
        status, findings, unable = schema.run(FIXTURES / "valid")
        self.assertEqual((status, findings, unable), (EXIT_OK, [], []))


class Widths(unittest.TestCase):
    """E1-002. A width is declared, and it agrees with its type."""

    def test_movement_state_bits_round_to_the_csharp_byte_size(self):
        registry = Registry.load(REPO_ROOT)
        total_bits = sum(registry.field_bits(f)
                         for f in registry.wire_fields("PlayerMovementState"))
        self.assertEqual(total_bits, 613)
        self.assertEqual(registry.layout_bytes("PlayerMovementState"), 77)
        self.assertEqual(registry.round_once_bytes("PlayerMovementState"), 77)

    def test_nested_command_and_movement_widths_match_the_deployed_codecs(self):
        registry = Registry.load(REPO_ROOT)
        self.assertEqual(registry.type_bits("bool", "struct_packed", "E1-002"), 1)
        self.assertEqual(registry.type_bits("bool", "rpc_param", "E1-002"), 8)
        # PlayerMovementState's five flags share its final byte. SubmitInputRpc now
        # carries the fixed four-command packet introduced at protocol v8.
        self.assertEqual(registry.layout_bytes("PlayerCommand"), 14)
        self.assertEqual(registry.layout_bytes("PlayerCommandPacket"), 61)
        self.assertEqual(registry.layout_bytes(
            "NetworkPlayerOwnership.SubmitInputRpc"), 61)

    def test_a_field_with_no_width_is_a_finding_naming_the_line(self):
        with TempRegistry() as tree:
            tree.edit("Tools/wire/schema/fields.tsv",
                      "FixtureState\t1\ttick\tuint\t32\t",
                      "FixtureState\t1\ttick\tuint\t\t")
            status, findings, _ = tree.run()
            self.assertEqual(status, EXIT_FINDINGS)
            widths = [f for f in findings if f.code == "E1-002"]
            self.assertTrue(widths, "a field with no width must be reported")
            self.assertIn("FixtureState.tick", widths[0].message)

    def test_a_width_that_disagrees_with_its_type_is_a_finding(self):
        with TempRegistry() as tree:
            tree.edit("Tools/wire/schema/fields.tsv",
                      "FixtureState\t1\ttick\tuint\t32\t",
                      "FixtureState\t1\ttick\tuint\t16\t")
            self.assertIn("E1-002", tree.codes())

    def test_a_zero_width_wire_field_is_a_finding_not_a_free_field(self):
        with TempRegistry() as tree:
            tree.edit("Tools/wire/schema/types.tsv",
                      "uint\tu32\t32\t32\t", "uint\tu32\t0\t0\t")
            self.assertIn("E1-002", tree.codes())

    def test_an_unknown_type_stops_the_rule_rather_than_sizing_it_at_zero(self):
        with TempRegistry() as tree:
            tree.edit("Tools/wire/schema/fields.tsv",
                      "FixtureState\t2\tyaw\tAngle16\t",
                      "FixtureState\t2\tyaw\tAngle32\t")
            status, _, unable = tree.run()
            self.assertEqual(status, EXIT_CANNOT_RUN)
            self.assertTrue(any(code == "E1-002" for code, _ in unable))
            self.assertIn("unknown type", " ".join(m for _, m in unable))


class Quantization(unittest.TestCase):
    """E1-003. Every field's bits MEAN something, and the arithmetic closes."""

    def test_every_field_in_the_repository_names_a_declared_rule(self):
        registry = Registry.load(REPO_ROOT)
        for name in registry.messages:
            for field in registry.ordered_fields(name):
                self.assertIn(field.quantization, registry.quantization,
                              f"{field.key} names an undeclared rule")

    def test_every_current_rule_is_identity_because_nothing_is_quantized_yet(self):
        registry = Registry.load(REPO_ROOT)
        kinds = {row["kind"] for row in registry.quant_rows}
        self.assertEqual(kinds, {"identity"},
                         "§C16 asks for quantized input; the code sends raw float32. "
                         "If this fails, a quantized field landed — check that "
                         "registry-history.tsv got a new row with it.")

    def test_a_rule_whose_range_does_not_fit_its_bits_is_a_finding(self):
        with TempRegistry() as tree:
            tree.edit("Tools/wire/schema/quantization.tsv",
                      "angle_q16\tfixed_point\t16\t0.0\t360.0\t0.01",
                      "angle_q16\tfixed_point\t16\t0.0\t360.0\t0.001")
            status, findings, _ = tree.run()
            self.assertEqual(status, EXIT_FINDINGS)
            message = " ".join(f.message for f in findings if f.code == "E1-003")
            self.assertIn("needs 19 bits", message)

    def test_a_field_whose_width_disagrees_with_its_rule_is_a_finding(self):
        with TempRegistry() as tree:
            tree.edit("Tools/wire/schema/quantization.tsv",
                      "raw_u32\tidentity\t32", "raw_u32\tidentity\t24")
            self.assertIn("E1-003", tree.codes())

    def test_fixed_point_round_trips_through_encode_and_decode(self):
        registry = Registry.load(FIXTURES / "valid")
        encoded = registry.encode("FixtureState", {
            "tick": 7, "yaw": 12.34, "flagA": True, "flagB": False})
        self.assertEqual(encoded.hex(), "07000000d20401")
        decoded = registry.decode("FixtureState", encoded)
        self.assertEqual(decoded["tick"], 7)
        self.assertAlmostEqual(decoded["yaw"], 12.34, places=6)
        self.assertEqual((decoded["flagA"], decoded["flagB"]), (True, False))

    def test_a_value_outside_a_quantized_range_is_an_error_not_a_wrap(self):
        registry = Registry.load(FIXTURES / "valid")
        with self.assertRaises(schema.CannotRun) as raised:
            registry.encode("FixtureState", {
                "tick": 0, "yaw": 400.0, "flagA": False, "flagB": False})
        self.assertIn("outside the declared range", raised.exception.message)

    def test_noncanonical_boolean_inputs_and_padding_are_rejected(self):
        registry = Registry.load(FIXTURES / "valid")
        encoded = bytearray(registry.encode("FixtureState", {
            "tick": 7, "yaw": 12.34, "flagA": True, "flagB": False}))
        encoded[-1] |= 0x80
        with self.assertRaises(schema.CannotRun) as caught:
            registry.decode("FixtureState", bytes(encoded))
        self.assertIn("nonzero padding", caught.exception.message)

    def test_movement_state_rejects_nonzero_flag_padding(self):
        registry = Registry.load(REPO_ROOT)
        name, values = registry.vectors()["mv-default"]
        encoded = bytearray(registry.encode(name, values))
        encoded[-1] |= 0x80
        with self.assertRaises(schema.CannotRun) as caught:
            registry.decode(name, bytes(encoded))
        self.assertIn("nonzero padding", caught.exception.message)

    def test_fixed_byte_payload_codec_round_trips_and_rejects_wrong_length(self):
        registry = Registry.load(REPO_ROOT)
        name, values = registry.vectors()["baseline-full-minimum"]
        encoded = registry.encode(name, values)
        decoded = registry.decode(name, encoded)
        self.assertEqual(decoded["ComponentPayloads"],
                         values["ComponentPayloads"])

        invalid = dict(values)
        invalid["ComponentPayloads"] = values["ComponentPayloads"][:-1]
        with self.assertRaises(schema.CannotRun) as caught:
            registry.encode(name, invalid)
        self.assertIn("requires exactly 615 bytes", caught.exception.message)

    def test_hex_vector_value_is_bytes_and_invalid_hex_fails_closed(self):
        self.assertEqual(schema.parse_value("hex:0001ff"), b"\x00\x01\xff")
        with self.assertRaises(schema.CannotRun):
            schema.parse_value("hex:0")


class Goldens(unittest.TestCase):
    """E1-007. The gate §E1 names: reproduce the goldens from declarations alone."""

    def setUp(self):
        self.registry = Registry.load(REPO_ROOT)
        self.golden = schema.read_table(
            self.registry.path("a2_golden_vectors", "E1-007"),
            ["id", "type", "hex", "inputs"], "E1-007")

    def test_all_declared_state_vectors_reproduce_byte_for_byte(self):
        vectors = self.registry.vectors()
        reproduced: set[str] = set()
        for row in self.golden:
            if row["id"] not in vectors:
                continue
            message, values = vectors[row["id"]]
            self.assertEqual(self.registry.encode(message, values).hex(), row["hex"],
                             f"{row['id']} does not reproduce")
            reproduced.add(row["id"])
        expected = {
            row["id"] for row in self.golden
            if row["type"] not in
               {"ProtocolMessageSchema", "SimulationConfigLayout"}
        }
        self.assertEqual(reproduced, expected,
                         "every frozen state golden needs machine-readable inputs")

    def test_message_fingerprints_are_derived_and_match_three_places(self):
        a2 = schema.read_table(
            self.registry.path("a2_protocol_messages", "E1-010"),
            ["message_id", "member", "max_size_bytes", "delivery",
             "schema_fingerprint", "note"], "E1-010")
        by_member = {row["member"]: row["schema_fingerprint"] for row in a2}
        expected = 0
        for row in self.golden:
            if row["type"] != "ProtocolMessageSchema":
                continue
            expected += 1
            derived = self.registry.schema_fingerprint(row["id"])
            self.assertEqual(derived, row["hex"], f"{row['id']} golden")
            self.assertEqual(derived, by_member[row["id"]], f"{row['id']} A2 table")
            self.assertEqual(self.registry.signature(row["id"]), row["inputs"])
        self.assertGreaterEqual(expected, 5)

    def test_simulation_config_layout_fingerprint_is_derived_not_transcribed(self):
        rows = [r for r in self.golden if r["type"] == "SimulationConfigLayout"]
        self.assertTrue(rows, "the SimulationConfigLayout golden row is gone")
        for row in rows:
            self.assertEqual(self.registry.schema_fingerprint(row["id"]), row["hex"])
            self.assertEqual(self.registry.signature(row["id"]), row["inputs"])

    def test_a_signature_only_layout_declares_no_byte_size(self):
        message = self.registry.messages["SimulationConfig"]
        self.assertEqual(message.declared_size_bytes, "-")
        self.assertIn(message.kind, schema.SIGNATURE_ONLY_KINDS)

    def test_a_hand_edited_golden_fails_without_a_registry_change(self):
        with TempRegistry() as tree:
            tree.edit("Tools/boundary/a2/golden/protocol-vectors.tsv",
                      "fx-state\tFixtureState\t07000000d20401",
                      "fx-state\tFixtureState\t07000000d30401")
            status, findings, _ = tree.run()
            self.assertEqual(status, EXIT_FINDINGS)
            self.assertEqual({f.code for f in findings}, {"E1-007"})

    def test_a_vector_with_a_missing_field_value_refuses_to_encode(self):
        registry = Registry.load(REPO_ROOT)
        with self.assertRaises(schema.CannotRun) as raised:
            registry.encode("PlayerMovementState", {"Position": [0.0, 0.0, 0.0]})
        self.assertIn("no value supplied", raised.exception.message)


class DeclaredSizes(unittest.TestCase):
    """E1-004 and E1-006."""

    def test_declared_codec_size_must_equal_the_field_sum(self):
        with TempRegistry() as tree:
            tree.edit("Tools/wire/schema/messages.tsv",
                      "-\tFixtureState\tstate_codec\tstruct_packed\t-\t-\t-\t7\t1",
                      "-\tFixtureState\tstate_codec\tstruct_packed\t-\t-\t-\t8\t1")
            self.assertIn("E1-004", tree.codes())

    def test_max_size_must_cover_payload_plus_the_a2_framing_allowance(self):
        registry = Registry.load(REPO_ROOT)
        for name, message in registry.messages.items():
            if message.kind not in schema.WIRE_KINDS:
                continue
            required = registry.layout_bytes(name) + registry.framing_allowance
            self.assertGreaterEqual(int(message.max_size_bytes), required, name)
            self.assertLessEqual(int(message.max_size_bytes), registry.size_ceiling)

    def test_the_ceiling_is_read_from_the_a2_config_not_restated_here(self):
        registry = Registry.load(REPO_ROOT)
        a2 = schema.read_a2_config_keyvalues(
            REPO_ROOT / "Tools/boundary/a2/config.tsv", "E1-006")
        self.assertEqual(registry.size_ceiling,
                         int(a2["message_max_size_ceiling_bytes"]))
        self.assertEqual(registry.framing_allowance,
                         int(a2["rpc_framing_allowance_bytes"]))

    def test_a_zero_maximum_is_a_finding(self):
        with TempRegistry() as tree:
            tree.edit("Tools/wire/schema/messages.tsv",
                      "Server\tUnreliable\t64\t-\t1", "Server\tUnreliable\t0\t-\t1")
            self.assertIn("E1-006", tree.codes())


class Identity(unittest.TestCase):
    """E1-005 and E1-009."""

    def test_message_ids_are_unique_and_only_wire_kinds_carry_one(self):
        registry = Registry.load(REPO_ROOT)
        ids = [m.wire_id for m in registry.messages.values() if m.wire_id is not None]
        self.assertEqual(sorted(ids), sorted(set(ids)))
        for message in registry.messages.values():
            if message.wire_id is not None:
                self.assertIn(message.kind, schema.WIRE_KINDS)

    def test_field_orders_are_contiguous_from_one(self):
        registry = Registry.load(REPO_ROOT)
        for name in registry.messages:
            orders = [int(f.order) for f in registry.ordered_fields(name)]
            self.assertEqual(orders, list(range(1, len(orders) + 1)), name)

    def test_a_gap_in_field_order_is_a_finding(self):
        with TempRegistry() as tree:
            tree.edit("Tools/wire/schema/fields.tsv",
                      "FixtureState\t4\tflagB", "FixtureState\t5\tflagB")
            self.assertIn("E1-005", tree.codes())

    def test_interleaved_bit_fields_are_refused_rather_than_silently_resized(self):
        with TempRegistry() as tree:
            # bool, byte, bool -> two bit runs. The run model says 3 bytes; A2's
            # sum-and-round-once model says 2. E1-009 refuses the divergence.
            tree.edit("Tools/wire/schema/messages.tsv",
                      "-\tFixtureState\tstate_codec\tstruct_packed\t-\t-\t-\t7\t1",
                      "-\tFixtureState\tstate_codec\tstruct_packed\t-\t-\t-\t7\t1\tx\n"
                      "-\tSplitRun\tstate_codec\tstruct_packed\t-\t-\t-\t3\t1")
            fields = tree.path("Tools/wire/schema/fields.tsv")
            fields.write_text(
                fields.read_text(encoding="utf-8")
                + "SplitRun\t1\ta\tbool\t1\tbool_bit\t-\t1\tfirst run\n"
                + "SplitRun\t2\tb\tbyte\t8\traw_u8\t-\t1\tbreaks the run\n"
                + "SplitRun\t3\tc\tbool\t1\tbool_bit\t-\t1\tsecond run\n",
                encoding="utf-8")
            self.assertIn("E1-009", tree.codes())

    def test_the_repository_layout_agrees_under_both_size_models(self):
        registry = Registry.load(REPO_ROOT)
        for name, message in registry.messages.items():
            if message.kind in schema.SIGNATURE_ONLY_KINDS:
                continue
            self.assertEqual(registry.layout_bytes(name),
                             registry.round_once_bytes(name), name)


class ProtocolDrift(unittest.TestCase):
    """E1-008. The registry cannot move without a protocol version bump."""

    def test_the_recorded_fingerprint_matches_the_registry_as_written(self):
        registry = Registry.load(REPO_ROOT)
        self.assertEqual(registry.history_rows[-1]["registry_fingerprint"],
                         registry.fingerprint())

    def test_a_quantization_step_change_without_a_bump_fails(self):
        with TempRegistry() as tree:
            tree.edit("Tools/wire/schema/quantization.tsv",
                      "angle_q16\tfixed_point\t16\t0.0\t360.0\t0.01",
                      "angle_q16\tfixed_point\t16\t0.0\t360.0\t0.02")
            status, findings, _ = tree.run()
            self.assertEqual(status, EXIT_FINDINGS)
            self.assertEqual({f.code for f in findings}, {"E1-007", "E1-008"},
                             "a step change moves both the goldens and the "
                             "fingerprint, and §E1 requires the second")

    def test_reordering_two_fields_moves_the_fingerprint(self):
        before = Registry.load(REPO_ROOT).fingerprint()
        with TempRegistry() as tree:
            tree.edit("Tools/wire/schema/fields.tsv",
                      "FixtureState\t3\tflagA", "FixtureState\t9\tflagA")
            after = Registry.load(tree.root).fingerprint()
        self.assertNotEqual(before, after)

    def test_a_note_edit_does_not_move_the_fingerprint(self):
        with TempRegistry() as tree:
            before = Registry.load(tree.root).fingerprint()
            tree.edit("Tools/wire/schema/fields.tsv",
                      "the command sequence.", "the command sequence (typo fixed).")
            self.assertEqual(Registry.load(tree.root).fingerprint(), before,
                             "a fingerprint that moves on a note edit gets bumped "
                             "without being read")

    def test_the_two_histories_may_not_disagree_about_the_current_version(self):
        with TempRegistry() as tree:
            tree.edit("Tools/boundary/a2/protocol-history.tsv",
                      "\n1\t0000000000000000\t",
                      "\n2\t0000000000000000\t")
            status, findings, _ = tree.run()
            self.assertEqual(status, EXIT_FINDINGS)
            message = " ".join(f.message for f in findings if f.code == "E1-008")
            self.assertIn("cannot disagree", message)

    def test_an_empty_history_stops_the_rule(self):
        with TempRegistry() as tree:
            history = tree.path("Tools/wire/schema/registry-history.tsv")
            history.write_text(
                "protocol_version\tregistry_fingerprint\tnote\n", encoding="utf-8")
            status, _, unable = tree.run()
            self.assertEqual(status, EXIT_CANNOT_RUN)
            self.assertTrue(any(code == "E1-008" for code, _ in unable))


class GeneratedViews(unittest.TestCase):
    """E1-010. The A2 tables become views of this registry, and must match first."""

    def test_codec_sizes_view_reproduces_the_a2_table(self):
        registry = Registry.load(REPO_ROOT)
        generated = {row[0]: (row[1], row[2])
                     for row in schema.emit_codec_sizes(registry)}
        a2 = schema.read_table(REPO_ROOT / "Tools/boundary/a2/codec-sizes.tsv",
                               ["type", "bytes", "bitpacked", "note"], "E1-010")
        for row in a2:
            self.assertIn(row["type"], generated)
            self.assertEqual(generated[row["type"]],
                             (row["bytes"], row["bitpacked"]), row["type"])

    def test_protocol_messages_view_reproduces_the_a2_table(self):
        registry = Registry.load(REPO_ROOT)
        generated = {row[1]: row for row in schema.emit_protocol_messages(registry)}
        a2 = schema.read_table(REPO_ROOT / "Tools/boundary/a2/protocol-messages.tsv",
                               ["message_id", "member", "max_size_bytes", "delivery",
                                "schema_fingerprint", "note"], "E1-010")
        self.assertEqual(set(generated), {row["member"] for row in a2})
        for row in a2:
            wanted = generated[row["member"]]
            self.assertEqual(
                (row["message_id"], row["max_size_bytes"], row["delivery"],
                 row["schema_fingerprint"]),
                (wanted[0], wanted[2], wanted[3], wanted[4]), row["member"])

    def test_a_view_the_a2_table_contradicts_is_a_finding(self):
        with TempRegistry() as tree:
            tree.edit("Tools/boundary/a2/codec-sizes.tsv",
                      "uint\t4\t0", "uint\t2\t0")
            status, findings, _ = tree.run()
            self.assertEqual(status, EXIT_FINDINGS)
            self.assertEqual({f.code for f in findings}, {"E1-010"})

    def test_a_type_the_two_column_view_cannot_represent_is_refused(self):
        with TempRegistry() as tree:
            tree.edit("Tools/wire/schema/types.tsv",
                      "RpcParams\tnone\t0\t0\t",
                      "Nibble4\tbit\t4\t8\tfour bits\nRpcParams\tnone\t0\t0\t")
            status, findings, _ = tree.run()
            self.assertEqual(status, EXIT_FINDINGS)
            message = " ".join(f.message for f in findings if f.code == "E1-010")
            self.assertIn("cannot represent", message)

    def test_the_rendered_view_is_marked_generated(self):
        registry = Registry.load(REPO_ROOT)
        for view in ("codec-sizes", "protocol-messages"):
            text = schema.render_view(registry, view)
            self.assertIn("# GENERATED by Tools/wire/schema.py", text)
            self.assertIn("Do not hand-edit", text)


class MalformedInput(unittest.TestCase):
    """Fail-closed: a rule that cannot run is not a rule that passed."""

    def test_a_missing_table_exits_two(self):
        with TempRegistry() as tree:
            tree.path("Tools/wire/schema/types.tsv").unlink()
            status, _, unable = tree.run()
            self.assertEqual(status, EXIT_CANNOT_RUN)
            self.assertTrue(unable)

    def test_a_wrong_header_exits_two(self):
        with TempRegistry() as tree:
            tree.edit("Tools/wire/schema/types.tsv",
                      "type\tcodec\tbits_struct", "type\tcodec\tbits")
            status, _, unable = tree.run()
            self.assertEqual(status, EXIT_CANNOT_RUN)
            self.assertIn("header is", " ".join(m for _, m in unable))

    def test_a_wrong_column_count_exits_two(self):
        with TempRegistry() as tree:
            tree.edit("Tools/wire/schema/types.tsv",
                      "byte\tu8\t8\t8\tunsigned 8-bit", "byte\tu8\t8\t8")
            status, _, unable = tree.run()
            self.assertEqual(status, EXIT_CANNOT_RUN)
            self.assertIn("columns, expected", " ".join(m for _, m in unable))

    def test_a_header_only_table_exits_two(self):
        with TempRegistry() as tree:
            target = tree.path("Tools/wire/schema/quantization.tsv")
            target.write_text("rule\tkind\tbits\tmin\tmax\tstep\tnote\n",
                              encoding="utf-8")
            status, _, unable = tree.run()
            self.assertEqual(status, EXIT_CANNOT_RUN)
            self.assertIn("header only", " ".join(m for _, m in unable))

    def test_a_duplicate_key_exits_two(self):
        with TempRegistry() as tree:
            target = tree.path("Tools/wire/schema/types.tsv")
            target.write_text(target.read_text(encoding="utf-8")
                              + "byte\tu8\t8\t8\tduplicate\n", encoding="utf-8")
            status, _, unable = tree.run()
            self.assertEqual(status, EXIT_CANNOT_RUN)
            self.assertIn("duplicate type", " ".join(m for _, m in unable))

    def test_a_missing_config_key_exits_two(self):
        with TempRegistry() as tree:
            tree.edit("Tools/wire/schema/config.tsv",
                      "a2_config\tTools/boundary/a2/config.tsv\n", "")
            status, _, unable = tree.run()
            self.assertEqual(status, EXIT_CANNOT_RUN)
            self.assertIn("a2_config", " ".join(m for _, m in unable))

    def test_a_field_naming_an_undeclared_message_exits_two(self):
        with TempRegistry() as tree:
            target = tree.path("Tools/wire/schema/fields.tsv")
            target.write_text(target.read_text(encoding="utf-8")
                              + "Ghost\t1\tx\tuint\t32\traw_u32\t-\t1\tno message\n",
                              encoding="utf-8")
            status, _, unable = tree.run()
            self.assertEqual(status, EXIT_CANNOT_RUN)
            self.assertIn("which messages.tsv does not declare",
                          " ".join(m for _, m in unable))


class FixtureSuite(unittest.TestCase):
    """The rule-* / unable-* trees, run as the A2 gate runs its own."""

    def test_every_fixture_behaves_as_it_declares(self):
        self.assertEqual(schema.self_test(FIXTURES), [])

    def test_the_suite_covers_both_halves(self):
        names = {p.name for p in FIXTURES.iterdir() if p.is_dir()}
        self.assertGreaterEqual(len({n for n in names if n.startswith("rule-")}), 10)
        self.assertGreaterEqual(len({n for n in names if n.startswith("unable-")}), 6)

    def test_every_rule_code_the_tool_can_emit_has_a_fixture(self):
        declared = set()
        for overlay in FIXTURES.iterdir():
            expect = overlay / "EXPECT"
            if expect.is_file():
                declared |= {line.strip() for line
                             in expect.read_text(encoding="utf-8").split("\n")
                             if line.strip()}
        emitted = {code for code, _ in schema.RULES}
        self.assertEqual(emitted - declared, set(),
                         "a rule with no fixture is a rule nothing proves runs")


if __name__ == "__main__":
    unittest.main(verbosity=2)
