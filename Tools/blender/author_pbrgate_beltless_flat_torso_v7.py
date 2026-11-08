#!/usr/bin/env -S blender --background --python
"""Remove Hunter's utility belt and flatten the lower-chest V.

The approved MediumBootV6 file is treated as immutable input.  This revision
deletes only the separate HunterBelt LOD objects and compresses the pointed
lower-chest notch into a shallow, nearly horizontal armor hem.  The abdomen,
waist, pelvis, back, limbs, boots, UVs, materials, skin weights, and topology
remain untouched.
"""

import json
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_PBRGate_AnklePlus30_MediumBootV6.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_PBRGate_BeltlessFlatTorsoV7.blend"
METRICS = REPO / "Artifacts/concepts/light-hunter-rescue/pbrgate-beltless-flat-torso-v7/metrics.json"


def clamp01(value):
    return max(0.0, min(1.0, value))


def smoothstep(value):
    value = clamp01(value)
    return value * value * (3.0 - 2.0 * value)


def flatten_chest_v(obj):
    """Compress the front lower-chest V around a shallow horizontal hem.

    World-space limits are intentional: the rigged meshes use different object
    scales and LOD topology, but share the same rest-pose dimensions.  The
    deformation is symmetric and compact; it does not reach the abdomen or
    outer rib plates.  Both high and low points converge softly, avoiding the
    squared ledge created by lifting only the V's bottom vertices.
    """
    world = obj.matrix_world.copy()
    inverse = world.inverted()
    edits = []
    for vertex in obj.data.vertices:
        point = world @ vertex.co
        before = point.copy()
        ax = abs(point.x)
        if ax >= 0.165 or not (1.285 < point.z < 1.375) or point.y >= -0.105:
            continue

        x_weight = 1.0 - smoothstep((ax - 0.040) / 0.120)
        lower_weight = smoothstep((point.z - 1.285) / 0.020)
        upper_weight = 1.0 - smoothstep((point.z - 1.355) / 0.020)
        front_weight = smoothstep((-point.y - 0.105) / 0.040)
        weight = 0.92 * x_weight * lower_weight * upper_weight * front_weight
        if weight <= 1e-6:
            continue

        target_z = 1.333 - 0.002 * smoothstep(ax / 0.165)
        point.z += (target_z - point.z) * weight
        displacement = (point - before).length
        if displacement <= 1e-7:
            continue
        vertex.co = inverse @ point
        edits.append({
            "vertex": vertex.index,
            "before_m": [before.x, before.y, before.z],
            "after_m": [point.x, point.y, point.z],
            "vertical_change_m": point.z - before.z,
            "displacement_m": displacement,
        })

    obj.data.update()
    return edits


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))

    before_topology = {
        obj.name: {
            "vertices": len(obj.data.vertices),
            "edges": len(obj.data.edges),
            "polygons": len(obj.data.polygons),
        }
        for obj in bpy.data.objects
        if obj.type == "MESH" and obj.name.startswith("Hunter_LOD")
    }

    removed_belts = []
    for obj in list(bpy.data.objects):
        if obj.name.startswith("HunterBelt_LOD"):
            removed_belts.append(obj.name)
            bpy.data.objects.remove(obj, do_unlink=True)

    edit_report = {}
    for lod_name in ("Hunter_LOD0", "Hunter_LOD1", "Hunter_LOD2"):
        obj = bpy.data.objects.get(lod_name)
        if obj is None:
            continue
        edits = flatten_chest_v(obj)
        edit_report[lod_name] = {
            "changed_vertices": len(edits),
            "maximum_displacement_m": max((item["displacement_m"] for item in edits), default=0.0),
            "mean_displacement_m": (
                sum(item["displacement_m"] for item in edits) / len(edits)
                if edits else 0.0
            ),
            "maximum_vertical_change_m": max((abs(item["vertical_change_m"]) for item in edits), default=0.0),
            "indices": [item["vertex"] for item in edits],
        }
        obj["torso_revision"] = "BeltlessFlatTorsoV7"

    after_topology = {
        obj.name: {
            "vertices": len(obj.data.vertices),
            "edges": len(obj.data.edges),
            "polygons": len(obj.data.polygons),
        }
        for obj in bpy.data.objects
        if obj.type == "MESH" and obj.name.startswith("Hunter_LOD")
    }

    remaining_belts = [
        obj.name for obj in bpy.data.objects
        if obj.name.startswith("HunterBelt_LOD")
    ]
    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "removed_belt_objects": removed_belts,
        "remaining_belt_objects": remaining_belts,
        "torso_edits": edit_report,
        "topology_before": before_topology,
        "topology_after": after_topology,
        "topology_unchanged": before_topology == after_topology,
        "protected_regions": [
            "abdomen below z=1.285m",
            "waist, pelvis, and anatomical crotch",
            "back torso",
            "arms and legs",
            "MediumBootV6 boots and +30% ankles",
            "UVs, materials, vertex groups, and skin weights",
        ],
    }

    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    METRICS.parent.mkdir(parents=True, exist_ok=True)
    bpy.context.scene["hunter_revision"] = "BeltlessFlatTorsoV7"
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    METRICS.write_text(json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("PBRGATE_BELTLESS_FLAT_TORSO_V7", json.dumps(main(), sort_keys=True))
