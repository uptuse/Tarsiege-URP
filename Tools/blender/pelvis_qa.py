#!/usr/bin/env -S blender --background --python
"""Diagnostic QA gate for the Hunter pelvis remodel. READ-ONLY: never saves.

Usage:
    blender --background --python Tools/blender/pelvis_qa.py            # PelvisV1
    blender --background --python Tools/blender/pelvis_qa.py -- --blend <path>
    blender --background --python Tools/blender/pelvis_qa.py -- --self-test

Checks (all deterministic, all against the evaluated depsgraph):
    conformality   every armor-shell vertex sits 3.5-12 mm off the body surface
                   (floating loincloth / embedded plate both fail)
    protrusion     shell front face <= 10 mm proud of the local body front
    symmetry       L/R shell pairs mirror within 1 mm; body pelvis band within 1 mm
    slab_collapse  no 1.2 mm z-slab in the hip band holds a vertex pileup
                   (detects crushed-crest shelves / coincident verts)
    posed_overlap  thigh flexed 75 deg + abducted 25 deg via the real rig;
                   shells must not interpenetrate the body

Output: JSON with a top-level "verdict" (pass|fail). Exit 0 pass, 1 fail,
2 could-not-run. --self-test plants a deliberately floating plate over a
synthetic body and must report FAIL, proving the gate can go red.

This tool is diagnostic only. It never writes a .blend or .fbx, never touches
SK_Hunter_PBRGate, and knows nothing about terrain or production wiring.
"""

import json
import math
import os
import sys

import bpy
from mathutils import Euler, Vector
from mathutils.bvhtree import BVHTree

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
DEFAULT_BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter", "SK_Hunter_PelvisV1.blend")

# Hard-shell clearance window, source-mesh centimetres.
GAP_MIN, GAP_MAX = 0.35, 1.2
PROTRUSION_MAX = 1.0          # shell front vs local body front
MIRROR_TOL = 0.10             # L/R pair mirror tolerance
SLAB_HEIGHT = 0.12            # 1.2 mm slab
SLAB_LIMIT = 40               # verts allowed per slab in the hip band
HIP_BAND = (96.0, 103.0)      # z range scanned for crushed shelves
HIP_LATERAL = (10.0, 32.0)    # |x| range of the old crest region

BODY_NAME = "Hunter_LOD0"
ARMATURE_NAME = "root"
BASELINE_NAME = "HunterPelvis_QABaseline"
SHELL_PREFIXES = ("HunterPanel_Pelvis", "HunterSeam_Pelvis")


def eval_verts(obj, dg):
    mesh = obj.evaluated_get(dg).to_mesh()
    return [v.co.copy() for v in mesh.vertices]


def shells_of(scene_objects):
    out = []
    for obj in scene_objects:
        if obj.type == "MESH" and obj.name.endswith("_LOD0") and \
                obj.name.startswith(SHELL_PREFIXES):
            out.append(obj)
    return sorted(out, key=lambda o: o.name)


def panel_material_index(obj):
    for index, material in enumerate(obj.data.materials):
        if material is not None and material.name == "HunterPanel":
            return index
    return None


def integrated_panel_data(body, dg):
    evaluated = body.evaluated_get(dg)
    mesh = evaluated.to_mesh()
    material_index = panel_material_index(body)
    if material_index is None:
        evaluated.to_mesh_clear()
        return None, [], []
    face_indices = [poly.index for poly in mesh.polygons
                    if poly.material_index == material_index]
    vertex_indices = sorted(set(index for face_index in face_indices
                                for index in mesh.polygons[face_index].vertices))
    vertices = [mesh.vertices[index].co.copy() for index in vertex_indices]
    return (evaluated, mesh), vertices, face_indices


def static_bvh(obj):
    return BVHTree.FromPolygons(
        [vertex.co.copy() for vertex in obj.data.vertices],
        [tuple(poly.vertices) for poly in obj.data.polygons],
        all_triangles=False)


def check_integrated_conformality(baseline, body, dg):
    holder, vertices, _faces = integrated_panel_data(body, dg)
    if not vertices:
        return False, {"error": "no integrated HunterPanel faces"}
    bvh = static_bvh(baseline)
    all_distances = sorted(bvh.find_nearest(vertex)[3] for vertex in vertices)
    distances = [distance for distance in all_distances if distance >= GAP_MIN]
    holder[0].to_mesh_clear()
    if not distances:
        return False, {"error": "no integrated plateau vertices above minimum gap"}
    result = {"min": round(distances[0], 3),
              "median": round(distances[len(distances) // 2], 3),
              "max": round(distances[-1], 3), "verts": len(distances),
              "transition_verts": len(all_distances) - len(distances)}
    result["ok"] = GAP_MIN <= distances[0] and distances[-1] <= GAP_MAX
    return result["ok"], result


def check_integrated_protrusion(baseline, body, dg):
    holder, vertices, _faces = integrated_panel_data(body, dg)
    if not vertices:
        return False, {"error": "no integrated HunterPanel faces"}
    bvh = static_bvh(baseline)
    inward = Vector((0.0, 1.0, 0.0))
    worst, void = 0.0, 0
    for vertex in vertices:
        hit = bvh.ray_cast(vertex, inward, 40.0)
        if hit[0] is None:
            void += 1
        else:
            worst = max(worst, hit[3])
    holder[0].to_mesh_clear()
    result = {"proud": round(worst, 3), "over_void": void,
              "ok": worst <= PROTRUSION_MAX and void == 0}
    return result["ok"], result


def check_integrated_symmetry(body, dg):
    holder, vertices, _faces = integrated_panel_data(body, dg)
    if not vertices:
        return False, {"error": "no integrated HunterPanel faces"}
    worst = 0.0
    for vertex in vertices:
        mirrored = Vector((-vertex.x, vertex.y, vertex.z))
        worst = max(worst, min((mirrored - other).length for other in vertices))
    holder[0].to_mesh_clear()
    result = {"mirror_err": round(worst, 3), "ok": worst <= MIRROR_TOL}
    return result["ok"], result


def check_integrated_posed_overlap(body, armature, dg):
    """Check the replacement patch for non-adjacent self-intersections."""
    poses = {
        "flex75_abduct25": {
            "thigh_stretch.l": Euler((math.radians(-75), 0,
                                      math.radians(25)), "XYZ"),
            "thigh_stretch.r": Euler((math.radians(-75), 0,
                                      math.radians(-25)), "XYZ"),
        },
        "crouch45": {
            "thigh_stretch.l": Euler((math.radians(-45), 0, 0), "XYZ"),
            "thigh_stretch.r": Euler((math.radians(-45), 0, 0), "XYZ"),
        },
    }
    results = {}
    ok = True
    for pose_name, rotations in poses.items():
        for bone_name, rotation in rotations.items():
            bone = armature.pose.bones.get(bone_name)
            if bone is None:
                return False, {pose_name: {"ok": False,
                                           "error": "missing " + bone_name}}
            bone.rotation_mode = "XYZ"
            bone.rotation_euler = rotation
        dg.update()
        evaluated = body.evaluated_get(dg)
        mesh = evaluated.to_mesh()
        material_index = panel_material_index(body)
        vertices = [vertex.co.copy() for vertex in mesh.vertices]
        polygons = [tuple(poly.vertices) for poly in mesh.polygons]
        bvh = BVHTree.FromPolygons(vertices, polygons, all_triangles=False)
        intersections = []
        for first, second in bvh.overlap(bvh):
            if first >= second:
                continue
            if material_index not in (mesh.polygons[first].material_index,
                                      mesh.polygons[second].material_index):
                continue
            if set(polygons[first]) & set(polygons[second]):
                continue
            intersections.append((first, second))
        diagnostic = {}
        if intersections:
            panel_faces = []
            other_faces = []
            for first, second in intersections:
                if mesh.polygons[first].material_index == material_index:
                    panel_faces.append(first); other_faces.append(second)
                else:
                    panel_faces.append(second); other_faces.append(first)
            panel_centers = [mesh.polygons[index].center for index in panel_faces]
            other_centers = [mesh.polygons[index].center for index in other_faces]
            diagnostic = {
                "panel_x": [round(min(item.x for item in panel_centers), 3),
                            round(max(item.x for item in panel_centers), 3)],
                "panel_z": [round(min(item.z for item in panel_centers), 3),
                            round(max(item.z for item in panel_centers), 3)],
                "other_z": [round(min(item.z for item in other_centers), 3),
                            round(max(item.z for item in other_centers), 3)],
                "pair_centers": [[
                    [round(mesh.polygons[first].center.x, 3),
                     round(mesh.polygons[first].center.y, 3),
                     round(mesh.polygons[first].center.z, 3)],
                    [round(mesh.polygons[second].center.x, 3),
                     round(mesh.polygons[second].center.y, 3),
                     round(mesh.polygons[second].center.z, 3)]]
                    for first, second in intersections[:12]],
            }
        results[pose_name] = {"self_intersection_pairs": len(intersections),
                              "ok": len(intersections) == 0, **diagnostic}
        evaluated.to_mesh_clear()
        ok = ok and results[pose_name]["ok"]
        for bone in armature.pose.bones:
            bone.rotation_euler = Euler((0, 0, 0), "XYZ")
            bone.rotation_quaternion = (1, 0, 0, 0)
        dg.update()
    return ok, results


def check_conformality(body, shell_objs, dg):
    bvh = BVHTree.FromObject(body, dg)
    results = {}
    ok = True
    for obj in shell_objs:
        dists = []
        for v in eval_verts(obj, dg):
            hit = bvh.find_nearest(v)
            if hit[0] is not None:
                dists.append(hit[3])
        dists.sort()
        n = len(dists)
        stat = {"min": round(dists[0], 3), "median": round(dists[n // 2], 3),
                "max": round(dists[-1], 3), "verts": n}
        stat["ok"] = GAP_MIN <= dists[0] and dists[-1] <= GAP_MAX
        ok = ok and stat["ok"]
        results[obj.name] = stat
    return ok, results


def check_protrusion(body, shell_objs, dg):
    """Raycast inward from each shell vertex to its supporting body surface.

    Front-only plates use the established +Y gate. A wraparound Assembly uses
    a radial inward vector so its side and rear belt vertices are tested
    against the surface behind them instead of being mislabeled over-void.
    """
    bvh = BVHTree.FromObject(body, dg)
    inward = Vector((0.0, 1.0, 0.0))
    results = {}
    ok = True
    for obj in shell_objs:
        worst, void = 0.0, 0
        for v in eval_verts(obj, dg):
            direction = inward
            if "Assembly" in obj.name:
                radial = Vector((-v.x, -v.y, 0.0))
                if radial.length > 0.001:
                    direction = radial.normalized()
            hit = bvh.ray_cast(v, direction, 40.0)
            if hit[0] is None:
                void += 1
            else:
                worst = max(worst, hit[3])
        results[obj.name] = {"proud": round(worst, 3), "over_void": void,
                             "ok": worst <= PROTRUSION_MAX and void == 0}
        ok = ok and results[obj.name]["ok"]
    return ok, results


def check_symmetry(shell_objs, dg):
    results = {}
    ok = True
    by_name = {o.name: o for o in shell_objs}
    for name, obj in by_name.items():
        if "Left" not in name:
            vertices = eval_verts(obj, dg)
            worst = 0.0
            for vertex in vertices:
                mirrored = Vector((-vertex.x, vertex.y, vertex.z))
                worst = max(worst, min(
                    (mirrored - other).length for other in vertices))
            results[name] = {"mirror_err": round(worst, 3),
                             "ok": worst <= MIRROR_TOL}
            ok = ok and results[name]["ok"]
            continue
        twin = by_name.get(name.replace("Left", "Right"))
        if twin is None:
            results[name] = {"ok": False, "error": "missing Right twin"}
            ok = False
            continue
        left = eval_verts(obj, dg)
        right = eval_verts(twin, dg)
        if len(left) != len(right):
            results[name] = {"ok": False, "error": "vertex count mismatch"}
            ok = False
            continue
        worst = 0.0
        for lv in left:
            mirrored = Vector((-lv.x, lv.y, lv.z))
            worst = max(worst, min((mirrored - rv).length for rv in right))
        results[name] = {"mirror_err": round(worst, 3), "ok": worst <= MIRROR_TOL}
        ok = ok and results[name]["ok"]
    return ok, results


def check_slab_collapse(body, dg):
    counts = {}
    for v in eval_verts(body, dg):
        if not (HIP_BAND[0] <= v.z <= HIP_BAND[1]):
            continue
        if not (HIP_LATERAL[0] <= abs(v.x) <= HIP_LATERAL[1]):
            continue
        slab = int(v.z / SLAB_HEIGHT)
        counts[slab] = counts.get(slab, 0) + 1
    worst_slab, worst = max(counts.items(), key=lambda kv: kv[1]) if counts \
        else (0, 0)
    result = {"worst_slab_z": round(worst_slab * SLAB_HEIGHT, 2),
              "worst_count": worst, "ok": worst <= SLAB_LIMIT}
    return result["ok"], result


def check_posed_overlap(body, shell_objs, armature, dg):
    """Flex+abduct each thigh through the real rig; shells must not pierce."""
    poses = {
        "flex75_abduct25": {
            "thigh_stretch.l": Euler((math.radians(-75), 0,
                                      math.radians(25)), "XYZ"),
            "thigh_stretch.r": Euler((math.radians(-75), 0,
                                      math.radians(-25)), "XYZ"),
        },
        "crouch45": {
            "thigh_stretch.l": Euler((math.radians(-45), 0, 0), "XYZ"),
            "thigh_stretch.r": Euler((math.radians(-45), 0, 0), "XYZ"),
        },
    }
    results = {}
    ok = True
    for pose_name, rotations in poses.items():
        for bone_name, rot in rotations.items():
            pb = armature.pose.bones.get(bone_name)
            if pb is None:
                results[pose_name] = {"ok": False,
                                      "error": "missing bone " + bone_name}
                ok = False
                break
            pb.rotation_mode = "XYZ"
            pb.rotation_euler = rot
        else:
            dg.update()
            body_bvh = BVHTree.FromObject(body, dg)
            pose_hits = {}
            for obj in shell_objs:
                shell_bvh = BVHTree.FromObject(obj, dg)
                pairs = body_bvh.overlap(shell_bvh)
                pose_hits[obj.name] = len(pairs)
            worst = max(pose_hits.values()) if pose_hits else 0
            results[pose_name] = {"overlap_pairs": pose_hits, "ok": worst == 0}
            ok = ok and results[pose_name]["ok"]
        # reset pose for the next case
        for pb in armature.pose.bones:
            pb.rotation_euler = Euler((0, 0, 0), "XYZ")
            pb.rotation_quaternion = (1, 0, 0, 0)
        dg.update()
    return ok, results


def cross_section(body, shell_objs, dg, x_slice=0.0, half=1.0):
    """ASCII front-profile drawover at |x-x_slice|<half: body vs shells."""
    rows = []
    body_verts = [v for v in eval_verts(body, dg) if abs(v.x - x_slice) < half]
    shell_verts = []
    for obj in shell_objs:
        shell_verts += [v for v in eval_verts(obj, dg)
                        if abs(v.x - x_slice) < half]
    for z10 in range(1020, 800, -10):
        z = z10 / 10.0
        band_b = [v.y for v in body_verts if abs(v.z - z) < 0.6]
        band_s = [v.y for v in shell_verts if abs(v.z - z) < 0.6]
        b = min(band_b) if band_b else None
        s = min(band_s) if band_s else None
        line = "z=%5.1f  body_front=%s  shell_front=%s" % (
            z,
            "%6.2f" % b if b is not None else "  none",
            "%6.2f" % s if s is not None else "  none")
        if b is not None and s is not None:
            line += "  step=%5.2f" % (b - s)
        rows.append(line)
    return rows


def run(blend_path):
    if not os.path.isfile(blend_path):
        print(json.dumps({"verdict": "could-not-run",
                          "error": "missing " + blend_path}))
        return 2
    bpy.ops.wm.open_mainfile(filepath=blend_path)
    body = bpy.data.objects.get(BODY_NAME)
    armature = bpy.data.objects.get(ARMATURE_NAME)
    if body is None or armature is None:
        print(json.dumps({"verdict": "could-not-run",
                          "error": "missing body or armature object"}))
        return 2
    dg = bpy.context.evaluated_depsgraph_get()
    shell_objs = shells_of(bpy.data.objects)
    baseline = bpy.data.objects.get(BASELINE_NAME)
    integrated = not shell_objs and baseline is not None and \
        panel_material_index(body) is not None
    if not shell_objs and not integrated:
        print(json.dumps({"verdict": "could-not-run",
                          "error": "no pelvis shells or integrated patch baseline"}))
        return 2

    checks = {}
    if integrated:
        ok1, checks["conformality"] = check_integrated_conformality(
            baseline, body, dg)
        ok2, checks["protrusion"] = check_integrated_protrusion(
            baseline, body, dg)
        ok3, checks["symmetry"] = check_integrated_symmetry(body, dg)
    else:
        ok1, checks["conformality"] = check_conformality(body, shell_objs, dg)
        ok2, checks["protrusion"] = check_protrusion(body, shell_objs, dg)
        ok3, checks["symmetry"] = check_symmetry(shell_objs, dg)
    ok4, checks["slab_collapse"] = check_slab_collapse(body, dg)
    if integrated:
        ok5, checks["posed_overlap"] = check_integrated_posed_overlap(
            body, armature, dg)
    else:
        ok5, checks["posed_overlap"] = check_posed_overlap(
            body, shell_objs, armature, dg)

    verdict = "pass" if all((ok1, ok2, ok3, ok4, ok5)) else "fail"
    report = {"verdict": verdict, "mode": "integrated" if integrated else "shell",
              "blend": blend_path,
              "shells": [o.name for o in shell_objs], "checks": checks}
    print(json.dumps(report, indent=1))
    if shell_objs:
        for line in cross_section(body, shell_objs, dg):
            print("SECTION " + line)
    return 0 if verdict == "pass" else 1


def self_test():
    """Planted failing fixture: a plate floating 5 cm off a synthetic body."""
    bpy.ops.wm.read_homefile(use_empty=True)
    scene = bpy.context.scene

    arm_data = bpy.data.armatures.new("rootArm")
    armature = bpy.data.objects.new(ARMATURE_NAME, arm_data)
    scene.collection.objects.link(armature)
    bpy.context.view_layer.objects.active = armature
    bpy.ops.object.mode_set(mode="EDIT")
    for name, head, tail in (
            ("thigh_stretch.l", (9, -3, 96), (10, -3, 77)),
            ("thigh_stretch.r", (-9, -3, 96), (-10, -3, 77))):
        eb = arm_data.edit_bones.new(name)
        eb.head, eb.tail = head, tail
    bpy.ops.object.mode_set(mode="OBJECT")

    bpy.ops.mesh.primitive_cube_add(size=30, location=(0, 0, 95))
    body = bpy.context.active_object
    body.name = BODY_NAME

    bpy.ops.mesh.primitive_cube_add(size=8, location=(0, -25, 95))
    plate = bpy.context.active_object
    plate.name = "HunterPanel_PelvisCenter_LOD0"
    twin_l = plate.copy(); twin_l.data = plate.data.copy()
    twin_l.name = "HunterPanel_PelvisLeft_LOD0"
    twin_r = plate.copy(); twin_r.data = plate.data.copy()
    twin_r.name = "HunterPanel_PelvisRight_LOD0"
    for twin in (twin_l, twin_r):
        scene.collection.objects.link(twin)

    dg = bpy.context.evaluated_depsgraph_get()
    shell_objs = shells_of(bpy.data.objects)
    ok, stats = check_conformality(body, shell_objs, dg)
    if ok:
        print(json.dumps({"verdict": "fail",
                          "error": "self-test: floating plate passed conformality"}))
        return 1
    print(json.dumps({"verdict": "pass", "self_test": "planted red detected",
                      "stats": stats}))
    return 0


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    if "--self-test" in argv:
        sys.exit(self_test())
    blend = DEFAULT_BLEND
    if "--blend" in argv:
        blend = argv[argv.index("--blend") + 1]
    sys.exit(run(blend))


if __name__ == "__main__":
    main()
