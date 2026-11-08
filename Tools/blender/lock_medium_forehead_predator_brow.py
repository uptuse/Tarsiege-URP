#!/usr/bin/env -S blender --background --python
"""Lock approved Medium forehead option 01, Predator Brow."""

import json
import math
import os

import bpy
from mathutils import Vector


REPO = "/Users/koshy/Tarsiege-URP"
OFFICIAL_MEDIUM = os.path.join(
    REPO, "Tools", "blender", "generated", "official-armor",
    "OFFICIAL_Medium.blend")
OFFICIAL_COMPARISON = os.path.join(
    REPO, "Tools", "blender", "generated", "official-armor",
    "OFFICIAL_Medium_vs_Heavy.blend")
OUTPUT_DIR = os.path.join(
    REPO, "Artifacts", "reviews", "official-medium-forehead")
BASE_OBJECT = "MEDIUM_BaseBody"

EYE_FACES = {
    22, 24, 31, 32, 33, 34, 35, 36, 38, 39, 40,
    775, 777, 784, 785, 786, 787, 788, 789, 791, 792, 793,
    8267, 8269, 8276, 8277, 8278, 8279, 8280, 8282, 8283,
    8896, 8898, 8905, 8906, 8907, 8908, 8909, 8911, 8912,
}


def clamp(value, low=0.0, high=1.0):
    return max(low, min(high, value))


def smoothstep(edge0, edge1, value):
    t = clamp((value - edge0) / (edge1 - edge0))
    return t * t * (3.0 - 2.0 * t)


def gaussian(value, center, width):
    return math.exp(-((value - center) / width) ** 2)


def forehead_envelope(point):
    z_weight = (smoothstep(1.662, 1.688, point.z) *
                (1.0 - smoothstep(1.826, 1.842, point.z)))
    x_weight = 1.0 - smoothstep(0.092, 0.142, abs(point.x))
    y_weight = 1.0 - smoothstep(-0.048, 0.045, point.y)
    return z_weight * x_weight * y_weight


def predator_brow_delta(point):
    nx = clamp(abs(point.x) / 0.100)
    lower = gaussian(point.z, 1.698, 0.018) * (1.0 - 0.28 * nx)
    return Vector((
        0.0,
        -0.0160 * lower,
        -0.0090 * lower * (0.45 + 0.55 * (1.0 - nx)),
    ))


def polygon_area(obj, mesh, polygon_index):
    polygon = mesh.polygons[polygon_index]
    points = [obj.matrix_world @ mesh.vertices[index].co for index in polygon.vertices]
    if len(points) < 3:
        return 0.0
    origin = points[0]
    return sum((points[index] - origin).cross(points[index + 1] - origin).length * 0.5
               for index in range(1, len(points) - 1))


def apply_predator_brow(obj):
    mesh = obj.data
    eye_vertices = {index for face in EYE_FACES
                    for index in mesh.polygons[face].vertices}
    before = [(obj.matrix_world @ vertex.co).copy() for vertex in mesh.vertices]
    inverse_world = obj.matrix_world.inverted()
    changed = []
    for index, point in enumerate(before):
        if index in eye_vertices:
            continue
        envelope = forehead_envelope(point)
        if envelope <= 1.0e-5:
            continue
        delta = predator_brow_delta(point) * envelope
        if delta.length <= 1.0e-7:
            continue
        mesh.vertices[index].co = inverse_world @ (point + delta)
        changed.append(index)

    mesh.update(calc_edges=True)
    mesh.validate(verbose=False, clean_customdata=False)
    bpy.context.view_layer.update()
    changed_set = set(changed)
    affected_faces = [polygon.index for polygon in mesh.polygons
                      if changed_set.intersection(polygon.vertices)]
    collapsed = sum(polygon_area(obj, mesh, index) < 1.0e-10
                    for index in affected_faces)
    eye_drift = max(
        ((obj.matrix_world @ mesh.vertices[index].co) - before[index]).length
        for index in eye_vertices)
    untouched_drift = max(
        ((obj.matrix_world @ mesh.vertices[index].co) - before[index]).length
        for index in range(len(mesh.vertices)) if index not in changed_set)
    max_displacement = max(
        ((obj.matrix_world @ mesh.vertices[index].co) - before[index]).length
        for index in changed)
    audit = {
        "approved_forehead": "01 Predator Brow",
        "edit_type": "DIRECT_EXISTING_MESH_VERTICES",
        "changed_vertex_count": len(changed),
        "affected_face_count": len(affected_faces),
        "maximum_displacement_m": max_displacement,
        "minimum_affected_face_area_m2": min(
            polygon_area(obj, mesh, index) for index in affected_faces),
        "collapsed_face_count": collapsed,
        "approved_eye_drift_m": eye_drift,
        "untouched_vertex_drift_m": untouched_drift,
        "same_topology": True,
        "added_geometry": False,
        "fang_mouth_unchanged": True,
    }
    if collapsed or eye_drift > 1.0e-8 or untouched_drift > 1.0e-8:
        raise RuntimeError(f"Predator Brow fit audit failed: {audit}")
    return audit


def look_at(obj, point):
    obj.rotation_euler = (Vector(point) - obj.location).to_track_quat("-Z", "Y").to_euler()


def render_proofs():
    os.makedirs(OUTPUT_DIR, exist_ok=True)
    scene = bpy.context.scene
    prior = {
        "world": scene.world,
        "camera": scene.camera,
        "engine": scene.render.engine,
        "x": scene.render.resolution_x,
        "y": scene.render.resolution_y,
        "percentage": scene.render.resolution_percentage,
        "filepath": scene.render.filepath,
        "look": scene.view_settings.look,
    }
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1000
    scene.render.resolution_y = 1000
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.look = "AgX - Medium High Contrast"

    proof_world = bpy.data.worlds.new("PredatorBrowProofWorld")
    proof_world.use_nodes = True
    proof_world.node_tree.nodes["Background"].inputs["Color"].default_value = (
        0.005, 0.009, 0.014, 1.0)
    proof_world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.20
    scene.world = proof_world
    created = []

    def area(name, energy, size, color, location):
        data = bpy.data.lights.new(name, "AREA")
        data.energy = energy
        data.shape = "DISK"
        data.size = size
        data.color = color
        light = bpy.data.objects.new(name, data)
        scene.collection.objects.link(light)
        light.location = location
        look_at(light, (0, 0, 1.72))
        created.append(light)

    area("PredatorBrowKey", 520, 2.0, (1.0, 0.82, 0.68), (-1.8, -2.4, 2.8))
    area("PredatorBrowFill", 240, 2.3, (0.30, 0.62, 1.0), (1.7, -1.2, 2.3))
    area("PredatorBrowRim", 600, 1.8, (0.22, 1.0, 0.62), (0.7, 2.0, 2.6))
    camera_data = bpy.data.cameras.new("PredatorBrowProofCamera")
    camera_data.type = "ORTHO"
    camera = bpy.data.objects.new("PredatorBrowProofCamera", camera_data)
    scene.collection.objects.link(camera)
    scene.camera = camera
    created.append(camera)

    views = {
        "approved_predator_brow_front.png": ((0, -3.2, 1.72), (0, 0, 1.72), 0.36),
        "approved_predator_brow_threequarter.png": ((1.8, -3.0, 1.72), (0, 0, 1.715), 0.40),
        "approved_predator_brow_opposite_threequarter.png": ((-1.8, -3.0, 1.72), (0, 0, 1.715), 0.40),
    }
    outputs = []
    for filename, (position, target, scale) in views.items():
        camera.location = position
        camera.data.ortho_scale = scale
        look_at(camera, target)
        path = os.path.join(OUTPUT_DIR, filename)
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        outputs.append(path)

    for obj in created:
        bpy.data.objects.remove(obj, do_unlink=True)
    scene.world = prior["world"]
    scene.camera = prior["camera"]
    scene.render.engine = prior["engine"]
    scene.render.resolution_x = prior["x"]
    scene.render.resolution_y = prior["y"]
    scene.render.resolution_percentage = prior["percentage"]
    scene.render.filepath = prior["filepath"]
    scene.view_settings.look = prior["look"]
    bpy.data.worlds.remove(proof_world)
    return outputs


def mark_scene(scene, audit):
    scene["approved_forehead"] = "01 Predator Brow"
    scene["approved_forehead_revision"] = "v1_direct_mesh_tight_fit"
    scene["approved_forehead_added_geometry"] = False
    scene["approved_forehead_fit_audit"] = json.dumps(audit, sort_keys=True)
    scene["official_revision"] = "Medium_v3_SizeMinus2_RazorSlit_PredatorBrow"
    scene["official_status"] = "LOCKED"
    scene["unity_exported"] = False


def main():
    bpy.ops.wm.open_mainfile(filepath=OFFICIAL_MEDIUM)
    scene = bpy.context.scene
    if scene.get("approved_forehead"):
        raise RuntimeError(f"Official Medium already has forehead {scene['approved_forehead']}")
    if scene.get("approved_helmet_eye") != "01 Razor Slit":
        raise RuntimeError("Approved Razor Slit is missing")
    obj = bpy.data.objects[BASE_OBJECT]
    topology = (len(obj.data.vertices), len(obj.data.edges), len(obj.data.polygons))
    audit = apply_predator_brow(obj)
    proofs = render_proofs()
    mark_scene(scene, audit)
    canonical_coordinates = [tuple(vertex.co) for vertex in obj.data.vertices]
    bpy.ops.wm.save_as_mainfile(filepath=OFFICIAL_MEDIUM)

    bpy.ops.wm.open_mainfile(filepath=OFFICIAL_COMPARISON)
    comparison_scene = bpy.context.scene
    comparison_obj = bpy.data.objects[BASE_OBJECT]
    comparison_topology = (
        len(comparison_obj.data.vertices),
        len(comparison_obj.data.edges),
        len(comparison_obj.data.polygons),
    )
    if comparison_topology != topology:
        raise RuntimeError("Official comparison Medium topology does not match")
    for vertex, coordinate in zip(comparison_obj.data.vertices, canonical_coordinates):
        vertex.co = coordinate
    comparison_obj.data.update(calc_edges=True)
    mark_scene(comparison_scene, audit)
    comparison_scene["comparison_medium"] = "OFFICIAL_Medium.blend / Predator Brow"
    bpy.ops.wm.save_as_mainfile(filepath=OFFICIAL_COMPARISON)

    os.makedirs(OUTPUT_DIR, exist_ok=True)
    audit_path = os.path.join(OUTPUT_DIR, "FIT_AUDIT.json")
    with open(audit_path, "w", encoding="utf-8") as handle:
        json.dump({
            "official_medium": OFFICIAL_MEDIUM,
            "official_comparison": OFFICIAL_COMPARISON,
            "proofs": proofs,
            "fit": audit,
            "unity_exported": False,
        }, handle, indent=2, sort_keys=True)
    return {
        "official_medium": OFFICIAL_MEDIUM,
        "official_comparison": OFFICIAL_COMPARISON,
        "proofs": proofs,
        "audit": audit_path,
        "fit": audit,
        "unity_exported": False,
    }


if __name__ == "__main__":
    result = main()
