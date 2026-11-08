#!/usr/bin/env -S blender --background --python
"""Slim the Hunter legs to meet the reduced V10 pelvis proportionally.

The operation scales each skinned leg radially around its real rig axis.  It
does not change height, stance, joint centers, the approved ankle treatment, or
the boots.  A continuous profile narrows the quadriceps and calf bellies while
retaining enough knee mass for articulation.
"""

import json
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_PBRGate_HipEdgeBlendV10.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_PBRGate_LegSlimV11.blend"
METRICS = REPO / "Artifacts/concepts/light-hunter-rescue/pbrgate-leg-slim-v11/metrics.json"


PROFILE = (
    # z, radial scale.  Z/height is never scaled.
    (0.180, 1.00),
    (0.225, 0.97),
    (0.300, 0.88),
    (0.385, 0.84),
    (0.470, 0.88),
    (0.535, 0.94),
    (0.610, 0.90),
    (0.735, 0.86),
    (0.855, 0.88),
    (0.915, 0.94),
    (0.945, 1.00),
)


def clamp01(value):
    return max(0.0, min(1.0, value))


def smoothstep(value):
    value = clamp01(value)
    return value * value * (3.0 - 2.0 * value)


def profile_scale(z):
    if z <= PROFILE[0][0] or z >= PROFILE[-1][0]:
        return 1.0
    for (z0, s0), (z1, s1) in zip(PROFILE, PROFILE[1:]):
        if z0 <= z <= z1:
            t = smoothstep((z - z0) / (z1 - z0))
            return s0 + (s1 - s0) * t
    return 1.0


def leg_weight(obj, vertex, side):
    prefixes = (
        "thigh_stretch." + side,
        "thigh_twist." + side,
        "thigh_twist_2." + side,
        "leg_stretch." + side,
        "leg_twist." + side,
        "leg_twist_2." + side,
    )
    weight = 0.0
    for assignment in vertex.groups:
        name = obj.vertex_groups[assignment.group].name
        if any(name.startswith(prefix) for prefix in prefixes):
            weight += assignment.weight
    return min(1.0, weight)


def lerp(a, b, t):
    return a + (b - a) * t


def axis_at(z, landmarks):
    hip, knee, ankle = landmarks
    if z >= knee.z:
        t = clamp01((hip.z - z) / (hip.z - knee.z))
        return lerp(hip, knee, t)
    t = clamp01((knee.z - z) / (knee.z - ankle.z))
    return lerp(knee, ankle, t)


def slim_mesh(obj, axes):
    world = obj.matrix_world.copy()
    inverse = world.inverted()
    edits = []
    zone_counts = {"thigh": 0, "knee": 0, "calf": 0}

    for vertex in obj.data.vertices:
        point = world @ vertex.co
        if point.z <= PROFILE[0][0] or point.z >= PROFILE[-1][0]:
            continue
        if abs(point.x) > 0.31:
            continue
        side = "l" if point.x >= 0.0 else "r"
        weight = leg_weight(obj, vertex, side)
        if weight <= 0.05:
            continue

        target = profile_scale(point.z)
        scale = 1.0 - (1.0 - target) * weight
        if scale >= 0.99999:
            continue
        center = axis_at(point.z, axes[side])
        before = point.copy()
        point.x = center.x + (point.x - center.x) * scale
        point.y = center.y + (point.y - center.y) * scale
        vertex.co = inverse @ point
        displacement = (point - before).length
        edits.append((vertex.index, displacement, scale))
        if point.z > 0.57:
            zone_counts["thigh"] += 1
        elif point.z > 0.49:
            zone_counts["knee"] += 1
        else:
            zone_counts["calf"] += 1

    obj.data.update()
    return edits, zone_counts


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))

    armature = bpy.data.objects["root"]
    axes = {}
    for side in ("l", "r"):
        hip = armature.matrix_world @ armature.data.bones["thigh_stretch." + side].head_local
        knee = armature.matrix_world @ armature.data.bones["leg_stretch." + side].head_local
        ankle = armature.matrix_world @ armature.data.bones["foot." + side].head_local
        axes[side] = (hip, knee, ankle)

    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "profile": PROFILE,
        "preserved": [
            "mesh height", "stance width", "rig joint centers",
            "ankle treatment below z=0.18m", "boots", "topology", "UVs",
            "materials", "skin weights",
        ],
        "lods": {},
    }
    for name in ("Hunter_LOD0", "Hunter_LOD1", "Hunter_LOD2"):
        obj = bpy.data.objects[name]
        topology = (len(obj.data.vertices), len(obj.data.edges), len(obj.data.polygons))
        edits, zones = slim_mesh(obj, axes)
        report["lods"][name] = {
            "topology": topology,
            "edited_vertices": len(edits),
            "zone_vertex_counts": zones,
            "minimum_applied_scale": min((scale for unused, unused2, scale in edits), default=1.0),
            "maximum_displacement_m": max((amount for unused, amount, unused2 in edits), default=0.0),
            "unweighted_vertices": sum(1 for vertex in obj.data.vertices if not vertex.groups),
        }
        obj["proportion_revision"] = "LegSlimV11"

    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    METRICS.parent.mkdir(parents=True, exist_ok=True)
    bpy.context.scene["hunter_revision"] = "LegSlimV11"
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    METRICS.write_text(json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("PBRGATE_LEG_SLIM_V11", json.dumps(main(), sort_keys=True))
