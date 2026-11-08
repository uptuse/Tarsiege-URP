#!/usr/bin/env -S blender --background --python
"""Depress and round the Hunter's outer quadriceps silhouette.

V12 starts from V11.  It edits only the lateral half of each thigh, using the
real hip-to-knee rig axis as its center.  The inner thigh gap, knee axis, calves,
ankles, boots, height, topology, UVs, materials, and weights remain unchanged.
"""

import json
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_PBRGate_LegSlimV11.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_PBRGate_OuterThighRoundV12.blend"
METRICS = REPO / "Artifacts/concepts/light-hunter-rescue/pbrgate-outer-thigh-round-v12/metrics.json"


OUTER_PROFILE = (
    # z, maximum lateral distance from the leg axis in metres.
    (0.520, 0.048),
    (0.575, 0.050),
    (0.635, 0.054),
    (0.695, 0.061),
    (0.755, 0.069),
    (0.815, 0.074),
    (0.855, 0.072),
    (0.895, 0.065),
    (0.930, 0.052),
    (0.950, 0.047),
)


def clamp01(value):
    return max(0.0, min(1.0, value))


def smoothstep(value):
    value = clamp01(value)
    return value * value * (3.0 - 2.0 * value)


def profile_limit(z):
    if z <= OUTER_PROFILE[0][0]:
        return OUTER_PROFILE[0][1]
    if z >= OUTER_PROFILE[-1][0]:
        return OUTER_PROFILE[-1][1]
    for (z0, r0), (z1, r1) in zip(OUTER_PROFILE, OUTER_PROFILE[1:]):
        if z0 <= z <= z1:
            t = smoothstep((z - z0) / (z1 - z0))
            return r0 + (r1 - r0) * t
    return OUTER_PROFILE[-1][1]


def thigh_weight(obj, vertex, side):
    prefixes = (
        "thigh_stretch." + side,
        "thigh_twist." + side,
        "thigh_twist_2." + side,
    )
    total = 0.0
    for assignment in vertex.groups:
        name = obj.vertex_groups[assignment.group].name
        if any(name.startswith(prefix) for prefix in prefixes):
            total += assignment.weight
    return min(1.0, total)


def axis_at(z, hip, knee):
    t = clamp01((hip.z - z) / (hip.z - knee.z))
    return hip.lerp(knee, t)


def depress_and_round(obj, axes):
    world = obj.matrix_world.copy()
    inverse = world.inverted()
    original = [world @ vertex.co for vertex in obj.data.vertices]
    current = [point.copy() for point in original]
    neighbors = [[] for unused in obj.data.vertices]
    for edge in obj.data.edges:
        first, second = edge.vertices
        neighbors[first].append(second)
        neighbors[second].append(first)

    compressed = []
    influences = []
    for index, (vertex, point) in enumerate(zip(obj.data.vertices, current)):
        side = "l" if point.x >= 0.0 else "r"
        direction = 1.0 if side == "l" else -1.0
        center = axis_at(point.z, *axes[side])
        outer = direction * (point.x - center.x)
        weight = thigh_weight(obj, vertex, side)
        vertical = smoothstep((point.z - 0.515) / 0.035) * (
            1.0 - smoothstep((point.z - 0.950) / 0.020))
        lateral = smoothstep((outer - 0.008) / 0.040)
        influence = weight * vertical * lateral
        influences.append(influence)
        limit = profile_limit(point.z)
        excess = max(0.0, outer - limit)
        if influence > 0.0 and excess > 0.0:
            reduction = excess * influence
            point.x -= direction * reduction
            compressed.append((index, reduction))

    # A narrow adjacency relaxation removes the polygonal ridge without
    # softening the inner thigh, knee guard, or surrounding armor language.
    if obj.name.endswith("LOD2"):
        iterations, factors = 2, (0.08, 0.025, 0.006)
    elif obj.name.endswith("LOD1"):
        iterations, factors = 8, (0.14, 0.045, 0.010)
    else:
        iterations, factors = 12, (0.16, 0.055, 0.012)

    for unused_iteration in range(iterations):
        updated = [point.copy() for point in current]
        for index, point in enumerate(current):
            influence = influences[index]
            linked = neighbors[index]
            if influence <= 1e-6 or not linked:
                continue
            average = sum((current[n] for n in linked), point.copy() * 0.0) / len(linked)
            updated[index].x += (average.x - point.x) * factors[0] * influence
            updated[index].y += (average.y - point.y) * factors[1] * influence
            updated[index].z += (average.z - point.z) * factors[2] * influence
        current = updated

    # Enforce the smooth silhouette after relaxation so no angular vertex can
    # rebuild the old outer bulge.
    for index, point in enumerate(current):
        source = original[index]
        if not (0.520 <= source.z <= 0.950):
            continue
        side = "l" if source.x >= 0.0 else "r"
        direction = 1.0 if side == "l" else -1.0
        center = axis_at(source.z, *axes[side])
        outer = direction * (point.x - center.x)
        limit = profile_limit(source.z)
        if outer > limit and influences[index] > 0.10:
            point.x -= direction * (outer - limit) * influences[index]

    edits = []
    for vertex, before, after in zip(obj.data.vertices, original, current):
        displacement = (after - before).length
        if displacement <= 1e-7:
            continue
        vertex.co = inverse @ after
        edits.append((vertex.index, displacement))
    obj.data.update()
    return compressed, edits


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))

    armature = bpy.data.objects["root"]
    axes = {}
    for side in ("l", "r"):
        hip = armature.matrix_world @ armature.data.bones["thigh_stretch." + side].head_local
        knee = armature.matrix_world @ armature.data.bones["leg_stretch." + side].head_local
        axes[side] = (hip, knee)

    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "outer_profile": OUTER_PROFILE,
        "reference_only_medium_components": True,
        "preserved": [
            "inner thigh gap", "knee axes", "calves", "ankles", "boots",
            "height", "stance", "topology", "UVs", "materials", "weights",
        ],
        "lods": {},
    }
    for name in ("Hunter_LOD0", "Hunter_LOD1", "Hunter_LOD2"):
        obj = bpy.data.objects[name]
        topology = (len(obj.data.vertices), len(obj.data.edges), len(obj.data.polygons))
        compressed, edits = depress_and_round(obj, axes)
        report["lods"][name] = {
            "topology": topology,
            "compressed_vertices": len(compressed),
            "rounded_vertices": len(edits),
            "maximum_inward_compression_m": max(
                (amount for unused, amount in compressed), default=0.0),
            "maximum_total_displacement_m": max(
                (amount for unused, amount in edits), default=0.0),
            "unweighted_vertices": sum(1 for vertex in obj.data.vertices if not vertex.groups),
        }
        obj["proportion_revision"] = "OuterThighRoundV12"

    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    METRICS.parent.mkdir(parents=True, exist_ok=True)
    bpy.context.scene["hunter_revision"] = "OuterThighRoundV12"
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    METRICS.write_text(json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("PBRGATE_OUTER_THIGH_ROUND_V12", json.dumps(main(), sort_keys=True))
