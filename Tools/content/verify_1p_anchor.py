#!/usr/bin/env python3
"""Verify the per-weapon first-person anchors landed in the arms prefab.

LockedGunForge poses the complete arms rig so every weapon's Grip_R lands at its
own camera-space anchor. Different depths preserve apparent bulk across radically
different gun lengths; every solve must still use a unit rig scale. This reads the
emitted prefab rather than the forge log.

  python3 Tools/content/verify_1p_anchor.py [--self-test]

Exit 0 pass / 1 fail / 2 could-not-run.
"""

import argparse
import json
import os
import re
import sys

PREFAB = "Assets/Resources/Prefabs/Character/TerraformerArms_1P.prefab"
EXPECTED_PRESENTATIONS = 30
TOLERANCE = 5e-4

# Each core anchor appears once per armor tier. The fallback appears for three
# utility weapons on all three tiers.
EXPECTED_ANCHORS = {
    (0.267, -0.221, 0.080): 3,
    (0.292, -0.211, 0.080): 3,
    (0.224, -0.242, 0.090): 3,
    (0.313, -0.248, 0.090): 3,
    (0.330, -0.257, 0.090): 3,
    (0.341, -0.2595, 0.070): 3,
    (0.168, -0.196, 0.140): 3,
    (0.162, -0.070, 0.100): 9,
}
EXPECTED_EULER = (356.0024, 357.9951, 0.1398)

DRIVER_ID = "Tarsiege.Runtime::Tarsiege.FirstPersonArmPresentation"
DRIVER_ANCHOR = "anchorPosition: {x: 0.162, y: -0.07, z: 0.1}"
DRIVER_ROTATION = "anchorRotation: {x: -0.03489418, y: -0.01744177, z: 0.00060908, w: 0.9992386}"
DRIVER_WEAPON_ONLY = "weaponOnlyPhase: 1"

VECTOR = r"\{x: (-?[\d.eE+-]+), y: (-?[\d.eE+-]+), z: (-?[\d.eE+-]+)\}"


def poses(text):
    """Every (position, euler, scale) triple authored by WeaponPresentation."""
    pattern = re.compile(
        r"firstPersonRigPosition: " + VECTOR +
        r"\s*\n\s*firstPersonRigEuler: " + VECTOR +
        r"\s*\n\s*firstPersonRigScale: " + VECTOR)
    found = []
    for match in pattern.finditer(text):
        numbers = [float(value) for value in match.groups()]
        found.append((tuple(numbers[0:3]), tuple(numbers[3:6]), tuple(numbers[6:9])))
    return found


def anchors(text):
    pattern = re.compile(r"firstPersonAnchorPosition: " + VECTOR)
    return [tuple(float(value) for value in match.groups())
            for match in pattern.finditer(text)]


def close(a, b):
    return all(abs(x - y) <= TOLERANCE for x, y in zip(a, b))


def angles_close(a, b):
    return all(min(abs(x - y), 360 - abs(x - y)) <= TOLERANCE * 1000 for x, y in zip(a, b))


def check(text):
    findings = []
    driver_count = text.count(DRIVER_ID)
    if driver_count != 3:
        findings.append("expected one reviewer arm-pose driver per tier, found %d" % driver_count)
    if text.count(DRIVER_ANCHOR) != 3:
        findings.append("reviewer arm-pose drivers do not share the approved position anchor")
    if text.count(DRIVER_ROTATION) != 3:
        findings.append("reviewer arm-pose drivers do not share the mirrored THREE.XYZ rotation")
    if text.count(DRIVER_WEAPON_ONLY) != 3:
        findings.append("Phase 1 must keep all three arm rigs in weapon-only mode")
    found = poses(text)
    if not found:
        return ["no WeaponPresentation first-person poses found in the prefab"], 0
    found_anchors = anchors(text)
    if len(found) != EXPECTED_PRESENTATIONS:
        findings.append("expected %d WeaponPresentation poses, found %d" %
                        (EXPECTED_PRESENTATIONS, len(found)))
    if len(found_anchors) != len(found):
        findings.append("found %d anchors for %d poses" %
                        (len(found_anchors), len(found)))

    for position, euler, scale in found:
        if not close(scale, (1.0, 1.0, 1.0)):
            findings.append("rig scale %s is not unit; the anchor solve sets scale 1" % (scale,))
    unmatched = list(found_anchors)
    for want, want_count in EXPECTED_ANCHORS.items():
        matched = [value for value in unmatched if close(value, want)]
        if len(matched) != want_count:
            findings.append("anchor %s appears %d times, expected %d" %
                            (want, len(matched), want_count))
        for value in matched:
            unmatched.remove(value)
    if unmatched:
        findings.append("unexpected camera anchors: %s" % sorted(unmatched))
    return findings, len(found)


def self_test():
    """A planted failure must be caught, or a green verdict means nothing."""
    def block(anchor, position="{x: 0, y: 0, z: 0}",
              euler="{x: 356.0024, y: 357.9951, z: 0.1398}",
              scale="{x: 1, y: 1, z: 1}"):
        return ("  firstPersonAnchorPosition: %s\n"
                "  firstPersonRigPosition: %s\n  firstPersonRigEuler: %s\n"
                "  firstPersonRigScale: %s\n" % (anchor, position, euler, scale))

    good = ""
    for anchor, count in EXPECTED_ANCHORS.items():
        anchor_text = "{x: %s, y: %s, z: %s}" % anchor
        for _ in range(count):
            good += block(anchor_text)
    good += (("  m_EditorClassIdentifier: %s\n  %s\n  %s\n  %s\n" %
              (DRIVER_ID, DRIVER_ANCHOR, DRIVER_ROTATION, DRIVER_WEAPON_ONLY)) * 3)
    first = next(iter(EXPECTED_ANCHORS))
    first_text = "{x: %s, y: %s, z: %s}" % first
    drifted_text = "{x: %s, y: %s, z: %s}" % (first[0] + 0.2, first[1], first[2])
    drifted = good.replace(first_text, drifted_text, 1)
    assert drifted != good, "self-test could not plant a drift; EXPECTED formatting changed"
    cases = [
        ("clean tree passes", good, True),
        ("drifted weapon anchor caught", drifted, False),
        ("non-unit rig scale caught",
         good.replace("{x: 1, y: 1, z: 1}", "{x: 0.68, y: 0.68, z: 0.68}", 1), False),
        ("extra presentation caught",
         good + block("{x: 0.162, y: -0.07, z: 0.1}"), False),
        ("empty tree caught", "", False),
    ]
    failures = 0
    for name, text, want_pass in cases:
        findings, _ = check(text)
        passed = not findings
        ok = passed == want_pass
        failures += 0 if ok else 1
        print("  %s %s" % ("ok  " if ok else "FAIL", name))
    print(json.dumps({"verdict": "pass" if not failures else "fail",
                      "self_test_failures": failures}))
    return 0 if not failures else 1


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--self-test", action="store_true")
    parser.add_argument("--prefab", default=PREFAB)
    args = parser.parse_args()
    if args.self_test:
        return self_test()

    if not os.path.exists(args.prefab):
        print(json.dumps({"verdict": "could-not-run", "reason": "missing " + args.prefab}))
        return 2
    with open(args.prefab, encoding="utf-8", errors="replace") as handle:
        findings, count = check(handle.read())
    print(json.dumps({"verdict": "pass" if not findings else "fail",
                      "poses_examined": count, "findings": findings}, indent=2))
    return 0 if not findings else 1


if __name__ == "__main__":
    sys.exit(main())
