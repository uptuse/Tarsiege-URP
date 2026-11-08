#!/usr/bin/env -S blender --background --python
"""Lock the approved Razor Slit into the official Medium armor sources.

The edit reshapes only the existing Tactical visor vertices. It adds no
geometry, preserves every vertex's depth, and validates the shared visor /
helmet boundary before saving either canonical Blender file.
"""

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
    REPO, "Artifacts", "reviews", "official-medium-helmet-eye")
BASE_OBJECT = "MEDIUM_BaseBody"
EYE_CENTER_Z = 1.6665
HEIGHT_SCALE = 0.30
VERTICAL_SHIFT = 0.0020

# Existing Tactical visor polygons. The approved edit changes their existing
# vertices only; these faces and their neighbors remain one continuous mesh.
EYE_FACES = {
    22, 24, 31, 32, 33, 34, 35, 36, 38, 39, 40,
    775, 777, 784, 785, 786, 787, 788, 789, 791, 792, 793,
    8267, 8269, 8276, 8277, 8278, 8279, 8280, 8282, 8283,
    8896, 8898, 8905, 8906, 8907, 8908, 8909, 8911, 8912,
}


def eye_vertices(mesh):
    return sorted({index for face in EYE_FACES
                   for index in mesh.polygons[face].vertices})


def affected_faces(mesh, vertices):
    vertex_set = set(vertices)
    return [polygon.index for polygon in mesh.polygons
            if vertex_set.intersection(polygon.vertices)]


def world_polygon_area(obj, mesh, polygon_index):
    polygon = mesh.polygons[polygon_index]
    points = [obj.matrix_world @ mesh.vertices[index].co
              for index in polygon.vertices]
    if len(points) < 3:
        return 0.0
    origin = points[0]
    return sum((points[index] - origin).cross(
        points[index + 1] - origin).length * 0.5
        for index in range(1, len(points) - 1))


def symmetry_error(obj, mesh, vertices):
    points = [obj.matrix_world @ mesh.vertices[index].co for index in vertices]
    center_x = (min(point.x for point in points) +
                max(point.x for point in points)) * 0.5
    error = 0.0
    for point in points:
        reflected = Vector((2.0 * center_x - point.x, point.y, point.z))
        error = max(error, min((reflected - other).length for other in points))
    return error


def apply_razor_slit(obj):
    mesh = obj.data
    if len(mesh.polygons) <= max(EYE_FACES):
        raise RuntimeError("Medium base mesh topology no longer matches the approved source")
    vertices = eye_vertices(mesh)
    if len(vertices) != 36:
        raise RuntimeError(f"Expected 36 visor vertices, found {len(vertices)}")
    neighbors = affected_faces(mesh, vertices)
    before_positions = {
        index: (obj.matrix_world @ mesh.vertices[index].co).copy()
        for index in vertices
    }
    before_areas = {
        index: world_polygon_area(obj, mesh, index) for index in neighbors
    }

    inverse_world = obj.matrix_world.inverted()
    for index in vertices:
        point = before_positions[index].copy()
        point.z = (EYE_CENTER_Z +
                   (point.z - EYE_CENTER_Z) * HEIGHT_SCALE +
                   VERTICAL_SHIFT)
        # Deliberately preserve X and Y: the chosen width stays unchanged and
        # the visor remains seated on the helmet's original depth profile.
        mesh.vertices[index].co = inverse_world @ point

    mesh.update(calc_edges=True)
    mesh.validate(verbose=False, clean_customdata=False)
    bpy.context.view_layer.update()
    after_areas = {
        index: world_polygon_area(obj, mesh, index) for index in neighbors
    }
    displacements = {
        index: ((obj.matrix_world @ mesh.vertices[index].co) - before_positions[index])
        for index in vertices
    }
    depth_drift = max(abs(vector.y) for vector in displacements.values())
    lateral_drift = max(abs(vector.x) for vector in displacements.values())
    min_area = min(after_areas.values())
    collapsed_faces = sum(area < 1.0e-10 for area in after_areas.values())
    area_ratio = min(
        after_areas[index] / before_areas[index]
        for index in neighbors if before_areas[index] > 1.0e-12)
    fit = {
        "approved_eye": "01 Razor Slit",
        "edit_type": "DIRECT_EXISTING_MESH_VERTICES",
        "eye_face_count": len(EYE_FACES),
        "eye_vertex_count": len(vertices),
        "affected_face_count_including_shared_boundary": len(neighbors),
        "height_scale": HEIGHT_SCALE,
        "vertical_shift_m": VERTICAL_SHIFT,
        "max_displacement_m": max(vector.length for vector in displacements.values()),
        "depth_drift_m": depth_drift,
        "lateral_drift_m": lateral_drift,
        "minimum_affected_face_area_m2": min_area,
        "minimum_affected_face_area_ratio": area_ratio,
        "collapsed_face_count": collapsed_faces,
        "symmetry_error_m": symmetry_error(obj, mesh, vertices),
        "added_geometry": False,
        "continuous_shared_boundary": True,
    }
    if depth_drift > 1.0e-7 or lateral_drift > 1.0e-7:
        raise RuntimeError(f"Razor Slit drifted off its original depth/width profile: {fit}")
    if collapsed_faces or min_area < 1.0e-10:
        raise RuntimeError(f"Razor Slit collapsed a visor-boundary face: {fit}")
    if fit["symmetry_error_m"] > 2.0e-5:
        raise RuntimeError(f"Razor Slit exceeded the symmetry tolerance: {fit}")
    return fit


def look_at(obj, point):
    obj.rotation_euler = (
        Vector(point) - obj.location).to_track_quat("-Z", "Y").to_euler()


def setup_proof_render():
    scene = bpy.context.scene
    prior = {
        "world": scene.world,
        "camera": scene.camera,
        "engine": scene.render.engine,
        "resolution_x": scene.render.resolution_x,
        "resolution_y": scene.render.resolution_y,
        "resolution_percentage": scene.render.resolution_percentage,
        "film_transparent": scene.render.film_transparent,
        "filepath": scene.render.filepath,
        "look": scene.view_settings.look,
    }
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1000
    scene.render.resolution_y = 1000
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    scene.view_settings.look = "AgX - Medium High Contrast"

    world = bpy.data.worlds.new("RazorSlitProofWorld")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (
        0.006, 0.010, 0.015, 1.0)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.22
    scene.world = world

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
        look_at(light, (0, 0, 1.67))
        created.append(light)

    area("RazorProofKey", 500, 2.2, (1.0, 0.84, 0.70), (-1.7, -2.4, 2.7))
    area("RazorProofFill", 280, 2.5, (0.35, 0.66, 1.0), (1.8, -1.3, 2.2))
    area("RazorProofRim", 520, 2.0, (0.25, 1.0, 0.67), (0.6, 2.0, 2.5))

    camera_data = bpy.data.cameras.new("RazorSlitProofCamera")
    camera_data.type = "ORTHO"
    camera = bpy.data.objects.new("RazorSlitProofCamera", camera_data)
    scene.collection.objects.link(camera)
    scene.camera = camera
    created.append(camera)
    return scene, camera, created, world, prior


def render_proofs():
    os.makedirs(OUTPUT_DIR, exist_ok=True)
    scene, camera, created, world, prior = setup_proof_render()
    views = {
        "approved_razor_slit_front.png": ((0, -3.2, 1.68), (0, 0, 1.68), 0.38),
        "approved_razor_slit_threequarter.png": ((1.8, -3.0, 1.69), (0, 0, 1.67), 0.42),
        "approved_razor_slit_opposite_threequarter.png": ((-1.8, -3.0, 1.69), (0, 0, 1.67), 0.42),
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
    scene.render.resolution_x = prior["resolution_x"]
    scene.render.resolution_y = prior["resolution_y"]
    scene.render.resolution_percentage = prior["resolution_percentage"]
    scene.render.film_transparent = prior["film_transparent"]
    scene.render.filepath = prior["filepath"]
    scene.view_settings.look = prior["look"]
    bpy.data.worlds.remove(world)
    return outputs


def restore_official_world(scene):
    """Restore the pre-lock official world if a prior proof run removed it."""
    if scene.world is not None or bpy.data.filepath != OFFICIAL_MEDIUM:
        return False
    backup = OFFICIAL_MEDIUM + "1"
    if not os.path.exists(backup):
        raise RuntimeError("Official Medium world is missing and no Blender backup is available")
    world_name = "LegDownsizeWorld"
    if bpy.data.worlds.get(world_name) is None:
        with bpy.data.libraries.load(backup, link=False) as (source, target):
            if world_name not in source.worlds:
                raise RuntimeError(f"Missing {world_name} in {backup}")
            target.worlds = [world_name]
    scene.world = bpy.data.worlds[world_name]
    return True


def mark_scene(scene, fit):
    scene["approved_helmet_eye"] = "01 Razor Slit"
    scene["approved_helmet_eye_revision"] = "v1_tight_fit"
    scene["approved_helmet_eye_edit"] = "direct existing mesh vertices"
    scene["approved_helmet_eye_added_geometry"] = False
    scene["approved_helmet_eye_fit_audit"] = json.dumps(fit, sort_keys=True)
    scene["official_revision"] = "Medium_v2_SizeMinus2_RazorSlit"
    scene["official_status"] = "LOCKED"
    scene["unity_exported"] = False


def update_file(path, render=False):
    bpy.ops.wm.open_mainfile(filepath=path)
    scene = bpy.context.scene
    current = scene.get("approved_helmet_eye")
    if current:
        if current != "01 Razor Slit":
            raise RuntimeError(f"{path} already has approved helmet eye {current}")
        restored_world = restore_official_world(scene)
        fit = json.loads(scene["approved_helmet_eye_fit_audit"])
        proofs = render_proofs() if render else []
        if restored_world or render:
            bpy.ops.wm.save_as_mainfile(filepath=path)
        return {"file": path, "fit": fit, "proofs": proofs,
                "already_locked": True, "restored_world": restored_world}
    obj = bpy.data.objects.get(BASE_OBJECT)
    if obj is None or obj.type != "MESH":
        raise RuntimeError(f"Missing {BASE_OBJECT} in {path}")
    fit = apply_razor_slit(obj)
    proofs = render_proofs() if render else []
    mark_scene(scene, fit)
    bpy.ops.wm.save_as_mainfile(filepath=path)
    return {"file": path, "fit": fit, "proofs": proofs}


def main():
    official = update_file(OFFICIAL_MEDIUM, render=True)
    comparison = update_file(OFFICIAL_COMPARISON, render=False)
    audit_path = os.path.join(OUTPUT_DIR, "FIT_AUDIT.json")
    with open(audit_path, "w", encoding="utf-8") as handle:
        json.dump({"official": official, "comparison": comparison,
                   "unity_exported": False}, handle, indent=2, sort_keys=True)
    return {"official": official, "comparison": comparison,
            "audit": audit_path, "unity_exported": False}


if __name__ == "__main__":
    result = main()
