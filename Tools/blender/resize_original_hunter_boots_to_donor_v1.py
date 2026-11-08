#!/usr/bin/env -S blender --background --python
"""Resize only the original Hunter boot islands to the V11 donor footprint.

The Hunter boots are two disconnected mesh islands.  Their height, UVs, skin
weights, materials, and all non-boot vertices remain unchanged.  The target is
measured from the donor mesh over the same floor-to-boot-top height band.
"""

from collections import defaultdict
import json
from pathlib import Path

import bpy
from mathutils import Vector


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_PBRGate.blend"
DONOR = REPO / "Tools/blender/generated/hunter/SK_Kite_Roamer80_SurfaceAuthoredV11.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_PBRGate_BootDonorSizeV1.blend"
METRICS = REPO / "Artifacts/concepts/light-hunter-rescue/pbrgate-boots-donor-size-v1/metrics.json"
BODY_NAME = "Hunter_LOD0"
DONOR_NAME = "Kite_Roamer_Donor_PelvisAndLegs"


def bounds(points):
    return {
        "min": [min(point[axis] for point in points) for axis in range(3)],
        "max": [max(point[axis] for point in points) for axis in range(3)],
    }


def dimensions(box):
    return [box["max"][axis] - box["min"][axis] for axis in range(3)]


def connected_components(mesh):
    adjacency = defaultdict(set)
    for edge in mesh.edges:
        a, b = edge.vertices
        adjacency[a].add(b)
        adjacency[b].add(a)
    seen = set()
    components = []
    for vertex in mesh.vertices:
        if vertex.index in seen:
            continue
        stack = [vertex.index]
        seen.add(vertex.index)
        component = []
        while stack:
            index = stack.pop()
            component.append(index)
            for neighbor in adjacency[index]:
                if neighbor not in seen:
                    seen.add(neighbor)
                    stack.append(neighbor)
        components.append(component)
    return components


def donor_footprint(side, top_z):
    with bpy.data.libraries.load(str(DONOR), link=False) as (source, target):
        if DONOR_NAME not in source.objects:
            raise RuntimeError("Missing donor object: " + DONOR_NAME)
        target.objects = [DONOR_NAME]
    donor = target.objects[0]
    # Library-loaded child objects do not evaluate their unloaded armature's
    # inherited 0.01 transform. Recover the authored metre scale explicitly.
    raw_points = [vertex.co.copy() for vertex in donor.data.vertices]
    unit_scale = .01 if max(point.z for point in raw_points) > 10.0 else 1.0
    points = [point * unit_scale for point in raw_points]
    selected = [point for point in points
                if point.z <= top_z + 1e-5 and
                ((side == "left" and point.x > 0.0) or
                 (side == "right" and point.x < 0.0))]
    if len(selected) < 500:
        raise RuntimeError("Donor footprint selection is unexpectedly small")
    return bounds(selected)


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    body = bpy.data.objects[BODY_NAME]
    world = body.matrix_world
    inverse = world.inverted()

    candidates = []
    for component in connected_components(body.data):
        points = [world @ body.data.vertices[index].co for index in component]
        box = bounds(points)
        if (len(component) >= 500 and box["min"][2] <= .002 and
                box["max"][2] <= .18):
            candidates.append((component, box))
    if len(candidates) != 2:
        raise RuntimeError("Expected two disconnected boot islands, got %d" % len(candidates))

    report = {"source": str(SOURCE), "donor": str(DONOR), "boots": {}}
    for component, source_box in candidates:
        source_center_x = (source_box["min"][0] + source_box["max"][0]) * .5
        side = "left" if source_center_x > 0.0 else "right"
        top_z = source_box["max"][2]
        target_box = donor_footprint(side, top_z)
        source_size = dimensions(source_box)
        target_size = dimensions(target_box)
        scale_x = target_size[0] / source_size[0]
        scale_y = target_size[1] / source_size[1]
        heel_y = source_box["max"][1]

        # Preserve height and ankle placement. Width scales about the existing
        # foot center; length grows forward from the fixed rear/heel plane.
        for index in component:
            point = world @ body.data.vertices[index].co
            point.x = source_center_x + (point.x - source_center_x) * scale_x
            point.y = heel_y + (point.y - heel_y) * scale_y
            body.data.vertices[index].co = inverse @ point
        body.data.update()

        edited_points = [world @ body.data.vertices[index].co for index in component]
        edited_box = bounds(edited_points)
        report["boots"][side] = {
            "vertex_count": len(component),
            "source_bounds_m": source_box,
            "donor_reference_bounds_m": target_box,
            "result_bounds_m": edited_box,
            "source_dimensions_m": source_size,
            "donor_reference_dimensions_m": target_size,
            "result_dimensions_m": dimensions(edited_box),
            "scale_xyz": [scale_x, scale_y, 1.0],
            "anchor": "existing boot center X; existing heel Y; floor Z",
        }

    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    METRICS.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    METRICS.write_text(json.dumps(report, indent=2, sort_keys=True))
    print("ORIGINAL_BOOT_DONOR_SIZE_V1", json.dumps(report, sort_keys=True))


if __name__ == "__main__":
    main()
