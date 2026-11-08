#!/usr/bin/env -S blender --background --python
"""Blend the remaining Hunter lateral hip fins into the body silhouette.

V10 starts from the approved V9 pelvis.  It compresses only the two sharp
lateral hip ridges into a measured waist/hip envelope, then relaxes the local
surface so the transition reads as one continuous form.  The central pelvis,
thigh joints, stance, chest, boots, topology, UVs, materials, and weights are
left intact.
"""

import json
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_PBRGate_PelvisBlendV9.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_PBRGate_HipEdgeBlendV10.blend"
METRICS = REPO / "Artifacts/concepts/light-hunter-rescue/pbrgate-hip-edge-blend-v10/metrics.json"


def clamp01(value):
    return max(0.0, min(1.0, value))


def smoothstep(value):
    value = clamp01(value)
    return value * value * (3.0 - 2.0 * value)


def envelope_at(z):
    """Desired half-width of the continuous waist/hip silhouette in metres."""
    controls = (
        (0.905, 0.134),
        (0.930, 0.140),
        (0.960, 0.148),
        (0.985, 0.150),
        (1.020, 0.148),
        (1.040, 0.140),
        (1.060, 0.128),
        (1.085, 0.107),
        (1.105, 0.085),
    )
    if z <= controls[0][0]:
        return controls[0][1]
    if z >= controls[-1][0]:
        return controls[-1][1]
    for (z0, x0), (z1, x1) in zip(controls, controls[1:]):
        if z0 <= z <= z1:
            t = smoothstep((z - z0) / (z1 - z0))
            return x0 + (x1 - x0) * t
    raise AssertionError("unreachable")


def compress_and_blend(obj):
    world = obj.matrix_world.copy()
    inverse = world.inverted()
    original = [world @ vertex.co for vertex in obj.data.vertices]
    current = [point.copy() for point in original]

    neighbors = [[] for unused in obj.data.vertices]
    for edge in obj.data.edges:
        first, second = edge.vertices
        neighbors[first].append(second)
        neighbors[second].append(first)

    # First seat the protruding ridge inside the measured silhouette.  Retain a
    # tiny fraction of the excess so this is a compression, not a hard clamp.
    compressed = []
    for index, point in enumerate(current):
        vertical = smoothstep((point.z - 0.900) / 0.015) * (
            1.0 - smoothstep((point.z - 1.105) / 0.020))
        # The x ceiling excludes arms/hands that cross the same height band.
        lateral = smoothstep((abs(point.x) - 0.118) / 0.030) * (
            1.0 - smoothstep((abs(point.x) - 0.205) / 0.020))
        influence = vertical * lateral
        limit = envelope_at(point.z)
        excess = max(0.0, abs(point.x) - limit)
        if influence > 0.0 and excess > 0.0:
            residual = 0.0
            reduction = excess * (1.0 - residual) * influence
            point.x -= (1.0 if point.x > 0.0 else -1.0) * reduction
            compressed.append((index, reduction))

    # Relax only the immediate outer band.  X receives the strongest blend to
    # remove the pointed silhouette; Y receives enough blend to prevent a
    # folded ridge from surviving in three-quarter view.  Z is almost locked.
    if obj.name.endswith("LOD2"):
        iterations, factors = 2, (0.08, 0.08, 0.008)
    elif obj.name.endswith("LOD1"):
        iterations, factors = 10, (0.14, 0.17, 0.012)
    else:
        iterations, factors = 15, (0.16, 0.20, 0.015)

    for unused_iteration in range(iterations):
        updated = [point.copy() for point in current]
        for index, point in enumerate(current):
            linked = neighbors[index]
            if not linked:
                continue
            source_point = original[index]
            vertical = smoothstep((source_point.z - 0.905) / 0.030) * (
                1.0 - smoothstep((source_point.z - 1.105) / 0.025))
            inner = smoothstep((abs(source_point.x) - 0.112) / 0.032)
            outer = 1.0 - smoothstep((abs(source_point.x) - 0.190) / 0.025)
            influence = vertical * inner * outer
            if influence <= 1e-6:
                continue
            average = sum((current[n] for n in linked), point.copy() * 0.0) / len(linked)
            updated[index].x += (average.x - point.x) * factors[0] * influence
            updated[index].y += (average.y - point.y) * factors[1] * influence
            updated[index].z += (average.z - point.z) * factors[2] * influence
        current = updated

    # Seat the relaxed result one final time.  This prevents adjacency averaging
    # from rebuilding a smaller point after the initial compression.
    for index, point in enumerate(current):
        source_point = original[index]
        if not (0.905 <= source_point.z <= 1.105 and abs(source_point.x) < 0.225):
            continue
        limit = envelope_at(source_point.z)
        if abs(point.x) > limit:
            point.x = (1.0 if point.x > 0.0 else -1.0) * limit

    edits = []
    for vertex, before, after in zip(obj.data.vertices, original, current):
        displacement = (after - before).length
        if displacement <= 1e-7:
            continue
        vertex.co = inverse @ after
        edits.append((vertex.index, displacement))
    obj.data.update()
    return compressed, edits


def silhouette_samples(obj):
    world = obj.matrix_world
    rows = []
    for z0 in (0.91, 0.93, 0.95, 0.97, 0.99, 1.01, 1.03, 1.05, 1.07, 1.09):
        z1 = z0 + 0.02
        points = [world @ vertex.co for vertex in obj.data.vertices]
        points = [point for point in points if z0 <= point.z < z1 and abs(point.x) < 0.28]
        if points:
            rows.append({
                "z_mid": round((z0 + z1) * 0.5, 4),
                "max_abs_x": round(max(abs(point.x) for point in points), 6),
            })
    return rows


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))

    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "lods": {},
        "preserved": [
            "central pelvis", "thigh joint centers", "stance", "chest",
            "boots", "topology", "UVs", "materials", "skin weights",
        ],
    }
    for name in ("Hunter_LOD0", "Hunter_LOD1", "Hunter_LOD2"):
        obj = bpy.data.objects[name]
        topology = (len(obj.data.vertices), len(obj.data.edges), len(obj.data.polygons))
        before = silhouette_samples(obj)
        compressed, edits = compress_and_blend(obj)
        report["lods"][name] = {
            "topology": topology,
            "compressed_vertices": len(compressed),
            "max_compression_m": max((amount for unused, amount in compressed), default=0.0),
            "blended_vertices": len(edits),
            "max_total_displacement_m": max((amount for unused, amount in edits), default=0.0),
            "silhouette_before": before,
            "silhouette_after": silhouette_samples(obj),
            "unweighted_vertices": sum(1 for vertex in obj.data.vertices if not vertex.groups),
        }
        obj["torso_revision"] = "HipEdgeBlendV10"

    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    METRICS.parent.mkdir(parents=True, exist_ok=True)
    bpy.context.scene["hunter_revision"] = "HipEdgeBlendV10"
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    METRICS.write_text(json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("PBRGATE_HIP_EDGE_BLEND_V10", json.dumps(main(), sort_keys=True))
