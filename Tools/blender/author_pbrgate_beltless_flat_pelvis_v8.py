#!/usr/bin/env -S blender --background --python
"""Remove Hunter's belt and flatten the raised front-pelvis V completely.

The approved MediumBootV6 file is immutable input.  The rejected V7 chest edit
is not used.  This revision removes the separate belt LODs and projects the
raised V-shaped pelvis crest into the surrounding torso surface. The operation
is bounded to the crest corridor and leaves the chest, legs, boots, UVs,
materials, skin weights, and topology intact.
"""

import json
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_PBRGate_AnklePlus30_MediumBootV6.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_PBRGate_BeltlessFlatPelvisV8.blend"
METRICS = REPO / "Artifacts/concepts/light-hunter-rescue/pbrgate-beltless-flat-pelvis-v8/metrics.json"


def clamp01(value):
    return max(0.0, min(1.0, value))


def smoothstep(value):
    value = clamp01(value)
    return value * value * (3.0 - 2.0 * value)


def flatten_pelvis_crest(obj):
    """Erase the raised V with a bounded surface-relaxation patch.

    Only a narrow measured corridor following the diagonal V ridge is relaxed
    against its unchanged perimeter. Front-to-back relief receives the strongest
    smoothing; very small lateral and vertical relaxation removes the tube's
    hard shoulders without erasing the surrounding pelvis construction.
    """
    world = obj.matrix_world.copy()
    inverse = world.inverted()
    original = [world @ vertex.co for vertex in obj.data.vertices]
    current = [point.copy() for point in original]
    neighbors = [[] for unused in obj.data.vertices]
    for edge in obj.data.edges:
        first, second = edge.vertices
        neighbors[first].append(second)
        neighbors[second].append(first)

    influences = []
    for point in original:
        z = point.z
        ax = abs(point.x)
        vertical_t = clamp01((z - 0.890) / 0.170)
        path_x = 0.030 + 0.150 * smoothstep(vertical_t)
        corridor = 1.0 - smoothstep((abs(ax - path_x) - 0.030) / 0.045)
        bottom = smoothstep((z - 0.875) / 0.030)
        top = 1.0 - smoothstep((z - 1.055) / 0.030)
        front = 1.0 - smoothstep((point.y + 0.005) / 0.060)
        influences.append(max(0.0, corridor * bottom * top * front))

    if obj.name.endswith("LOD2"):
        iterations, factors = 8, (0.015, 0.12, 0.02)
    elif obj.name.endswith("LOD1"):
        iterations, factors = 60, (0.06, 0.60, 0.09)
    else:
        iterations, factors = 72, (0.08, 0.82, 0.12)

    for unused_iteration in range(iterations):
        updated = [point.copy() for point in current]
        for index, point in enumerate(current):
            influence = influences[index]
            linked = neighbors[index]
            if influence <= 1e-6 or not linked:
                continue
            average = sum((current[neighbor] for neighbor in linked),
                          current[index].copy() * 0.0) / len(linked)
            updated[index].x += (average.x - point.x) * factors[0] * influence
            updated[index].y += (average.y - point.y) * factors[1] * influence
            updated[index].z += (average.z - point.z) * factors[2] * influence
        current = updated

    edits = []
    for vertex, before, point in zip(obj.data.vertices, original, current):
        displacement = (point - before).length
        if displacement <= 1e-7:
            continue
        vertex.co = inverse @ point
        edits.append({
            "vertex": vertex.index,
            "before_m": [before.x, before.y, before.z],
            "after_m": [point.x, point.y, point.z],
            "displacement_m": displacement,
            "vertical_change_m": point.z - before.z,
        })

    obj.data.update()
    return edits


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))

    body_names = ("Hunter_LOD0", "Hunter_LOD1", "Hunter_LOD2")
    before_topology = {
        name: {
            "vertices": len(bpy.data.objects[name].data.vertices),
            "edges": len(bpy.data.objects[name].data.edges),
            "polygons": len(bpy.data.objects[name].data.polygons),
        }
        for name in body_names if name in bpy.data.objects
    }

    removed_belts = []
    for obj in list(bpy.data.objects):
        if obj.name.startswith("HunterBelt_LOD"):
            removed_belts.append(obj.name)
            bpy.data.objects.remove(obj, do_unlink=True)

    edit_report = {}
    for name in body_names:
        obj = bpy.data.objects.get(name)
        if obj is None:
            continue
        edits = flatten_pelvis_crest(obj)
        edit_report[name] = {
            "changed_vertices": len(edits),
            "maximum_displacement_m": max(
                (item["displacement_m"] for item in edits), default=0.0),
            "mean_displacement_m": (
                sum(item["displacement_m"] for item in edits) / len(edits)
                if edits else 0.0),
            "maximum_vertical_change_m": max(
                (abs(item["vertical_change_m"]) for item in edits), default=0.0),
            "indices": [item["vertex"] for item in edits],
        }
        obj["torso_revision"] = "BeltlessFlatPelvisV8"

    after_topology = {
        name: {
            "vertices": len(bpy.data.objects[name].data.vertices),
            "edges": len(bpy.data.objects[name].data.edges),
            "polygons": len(bpy.data.objects[name].data.polygons),
        }
        for name in body_names if name in bpy.data.objects
    }
    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "rejected_revision_not_used": "BeltlessFlatTorsoV7",
        "removed_belt_objects": removed_belts,
        "remaining_belt_objects": [
            obj.name for obj in bpy.data.objects
            if obj.name.startswith("HunterBelt_LOD")],
        "pelvis_edits": edit_report,
        "topology_before": before_topology,
        "topology_after": after_topology,
        "topology_unchanged": before_topology == after_topology,
        "protected_regions": [
            "original chest geometry",
            "upper abdomen above the pelvis transition",
            "rear torso above the pelvis transition",
            "arms and legs",
            "MediumBootV6 boots and +30% ankles",
            "UVs, materials, vertex groups, and skin weights",
        ],
    }

    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    METRICS.parent.mkdir(parents=True, exist_ok=True)
    bpy.context.scene["hunter_revision"] = "BeltlessFlatPelvisV8"
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    METRICS.write_text(json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("PBRGATE_BELTLESS_FLAT_PELVIS_V8", json.dumps(main(), sort_keys=True))
