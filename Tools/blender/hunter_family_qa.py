#!/usr/bin/env -S blender --background --python
"""Read-only structural gate for the Light family candidate."""
from pathlib import Path
import json
import math
import statistics
import sys

import bpy
from mathutils.bvhtree import BVHTree

ROOT = Path("/Users/koshy/Tarsiege-URP")
OUTPUT = ROOT / "Artifacts/reviews/light-family-donor-v6/qa_report.json"
BODY = "Hunter_LOD0_BackWaistV1"
EXPECTED = ("DONORV6_01_ChestPlate", "DONORV6_04_SideShell_L", "DONORV6_05_SideShell_R")

def world_bvh(obj, depsgraph):
    evaluated = obj.evaluated_get(depsgraph)
    mesh = evaluated.to_mesh()
    vertices = [evaluated.matrix_world @ vertex.co for vertex in mesh.vertices]
    polygons = [tuple(polygon.vertices) for polygon in mesh.polygons]
    tree = BVHTree.FromPolygons(vertices, polygons, all_triangles=False)
    evaluated.to_mesh_clear()
    return tree

def evaluated_world_vertices(obj, depsgraph):
    evaluated = obj.evaluated_get(depsgraph)
    mesh = evaluated.to_mesh()
    result = [evaluated.matrix_world @ vertex.co for vertex in mesh.vertices]
    evaluated.to_mesh_clear()
    return result

def check(name, passed, **data):
    return {"name": name, "passed": bool(passed), **data}

def main():
    depsgraph = bpy.context.evaluated_depsgraph_get()
    body = bpy.data.objects.get(BODY)
    checks = []
    checks.append(check("required_objects", body is not None and all(bpy.data.objects.get(name) for name in EXPECTED)))
    if body is None:
        report = {"verdict": "fail", "checks": checks}
        OUTPUT.parent.mkdir(parents=True, exist_ok=True); OUTPUT.write_text(json.dumps(report, indent=2)); print(json.dumps(report)); return 1

    finite = True
    sane_bounds = True
    max_influences = 0
    stacks = {}
    for name in EXPECTED:
        obj = bpy.data.objects.get(name)
        if not obj:
            continue
        world = evaluated_world_vertices(obj, depsgraph)
        finite &= all(all(math.isfinite(value) for value in coordinate) for coordinate in world)
        dimensions = obj.evaluated_get(depsgraph).dimensions
        sane_bounds &= max(dimensions) < 1.0
        stacks[name] = [modifier.type for modifier in obj.modifiers]
        for vertex in obj.data.vertices:
            max_influences = max(max_influences, sum(1 for membership in vertex.groups if membership.weight > 1e-5))
    checks.append(check("finite_geometry", finite))
    checks.append(check("sane_world_bounds", sane_bounds))
    checks.append(check("modifier_order", all(stack[-1:] == ["ARMATURE"] and "SOLIDIFY" in stack and "BEVEL" in stack for stack in stacks.values()), stacks=stacks))
    checks.append(check("four_weight_limit", max_influences <= 4, maximum=max_influences))

    hidden = {name: bool(bpy.data.objects.get(name) and bpy.data.objects[name].hide_render)
              for name in ("FAMILYV3_Chest", "FAMILYV3_Abdomen")}
    checks.append(check("old_organic_torso_archived", all(hidden.values()), objects=hidden))

    left = bpy.data.objects.get("DONORV6_04_SideShell_L")
    right = bpy.data.objects.get("DONORV6_05_SideShell_R")
    mirror_error = abs(left.dimensions.x - right.dimensions.x) + abs(left.dimensions.y - right.dimensions.y) + abs(left.dimensions.z - right.dimensions.z)
    center_error = abs((left.location.x + right.location.x))
    checks.append(check("paired_shell_symmetry", mirror_error < 0.001 and center_error < 0.001,
                        dimension_error_m=mirror_error, center_error_m=center_error))

    keys = body.data.shape_keys
    helmet_delta = 0.0
    if keys and keys.key_blocks.get("FamilyFoundation_V6"):
        basis = keys.key_blocks["Basis"]
        family = keys.key_blocks["FamilyFoundation_V6"]
        helmet_delta = max(((family.data[i].co - basis.data[i].co).length
                            for i, point in enumerate(basis.data) if point.co.z >= 158.0), default=0.0)
    checks.append(check("original_helmet_untouched", helmet_delta < 1e-6, maximum_local_delta=helmet_delta))

    tree = world_bvh(body, depsgraph)
    gaps = {}
    gap_pass = True
    for name in EXPECTED:
        obj = bpy.data.objects[name]
        # Contact is defined by the authored footprint, not the outer
        # Solidify/bevel wall.
        points = [obj.matrix_world @ vertex.co for vertex in obj.data.vertices]
        distances = [tree.find_nearest(point)[3] for point in points if tree.find_nearest(point)[0] is not None]
        data = {"median_m": statistics.median(distances), "maximum_m": max(distances)} if distances else {"median_m": 999, "maximum_m": 999}
        gaps[name] = data
        gap_pass &= data["median_m"] <= 0.025 and data["maximum_m"] <= 0.07
    checks.append(check("shell_seating", gap_pass, objects=gaps))

    verdict = "pass" if all(item["passed"] for item in checks) else "fail"
    report = {"verdict": verdict, "checks": checks, "file": bpy.data.filepath}
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    OUTPUT.write_text(json.dumps(report, indent=2, sort_keys=True))
    print("HUNTER_FAMILY_QA", json.dumps(report, sort_keys=True))
    return 0 if verdict == "pass" else 1

if __name__ == "__main__":
    raise SystemExit(main())
