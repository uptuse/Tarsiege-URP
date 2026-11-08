#!/usr/bin/env -S blender --background --python
"""Remove Medium's circular ear modules and rebuild flush helmet shell patches."""

import hashlib
import math
import os
import shutil

import bmesh
import bpy
import numpy as np
from mathutils import Vector


REPO = "/Users/koshy/Tarsiege-URP"
SOURCE = os.path.join(
    REPO, "Tools", "blender", "generated", "official-armor",
    "OFFICIAL_Medium.blend")
OUTPUT = os.path.join(
    REPO, "Artifacts", "reviews", "medium-ear-deletion")
BACKUP = "/tmp/OFFICIAL_Medium_pre_ear_delete.blend"
BASE_OBJECT = "MEDIUM_BaseBody"
CY = -0.018
CZ = 1.686


def sha256(path):
    digest = hashlib.sha256()
    with open(path, "rb") as stream:
        while True:
            block = stream.read(1024 * 1024)
            if not block:
                break
            digest.update(block)
    return digest.hexdigest()


def in_ear_region(point):
    radius = math.sqrt(
        ((point.y - CY) / 0.071) ** 2 +
        ((point.z - CZ) / 0.080) ** 2)
    # Include the surrounding circular socket, while stopping short of the
    # approved eye band, jaw plate, and rear helmet seam.
    return abs(point.x) >= 0.065 and radius <= 1.00


def ear_radius(point):
    return math.sqrt(
        ((point.y - CY) / 0.071) ** 2 +
        ((point.z - CZ) / 0.080) ** 2)


def smoothstep(edge0, edge1, value):
    value = max(0.0, min(1.0, (value - edge0) / (edge1 - edge0)))
    return value * value * (3.0 - 2.0 * value)


def ordered_components(boundary_edges):
    adjacency = {}
    for edge in boundary_edges:
        a, b = edge.verts
        adjacency.setdefault(a, set()).add(b)
        adjacency.setdefault(b, set()).add(a)
    if any(len(neighbors) != 2 for neighbors in adjacency.values()):
        raise RuntimeError("Ear boundary is not composed of closed degree-two loops")

    components = []
    remaining = set(adjacency)
    while remaining:
        start = min(remaining, key=lambda vertex: vertex.index)
        ordered = [start]
        previous = None
        current = start
        while True:
            candidates = [v for v in adjacency[current] if v is not previous]
            next_vertex = candidates[0]
            if next_vertex is start:
                break
            if next_vertex in ordered:
                raise RuntimeError("Ear boundary self-intersects")
            ordered.append(next_vertex)
            previous, current = current, next_vertex
        components.append(ordered)
        remaining.difference_update(ordered)
    return components


def average_uv(vertex, uv_layer, deleted_faces):
    coordinates = [
        loop[uv_layer].uv.copy() for loop in vertex.link_loops
        if loop.face not in deleted_faces
    ]
    if not coordinates:
        coordinates = [loop[uv_layer].uv.copy() for loop in vertex.link_loops]
    if not coordinates:
        return Vector((0.5, 0.5))
    return sum(coordinates, Vector((0.0, 0.0))) / len(coordinates)


def shell_center(component, matrix_world):
    points = [matrix_world @ vertex.co for vertex in component]
    side = 1.0 if sum(point.x for point in points) >= 0.0 else -1.0
    center_y = sum(point.y for point in points) / len(points)
    center_z = sum(point.z for point in points) / len(points)
    return shell_surface(Vector((side * 0.1, center_y, center_z))), side


def shell_surface(point):
    """Project a side point onto the clean helmet's ellipsoidal shell."""
    side = 1.0 if point.x >= 0.0 else -1.0
    center_y = 0.020
    center_z = 1.710
    radius_x = 0.090
    radius_y = 0.140
    radius_z = 0.170
    remainder = max(
        0.08,
        1.0 - ((point.y - center_y) / radius_y) ** 2
        - ((point.z - center_z) / radius_z) ** 2,
    )
    return Vector((
        side * radius_x * math.sqrt(remainder),
        point.y,
        point.z,
    ))


def remove_ears(obj):
    mesh = obj.data
    before = {
        "vertices": len(mesh.vertices),
        "edges": len(mesh.edges),
        "faces": len(mesh.polygons),
    }
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.verts.ensure_lookup_table()
    bm.edges.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    matrix_world = obj.matrix_world.copy()

    deleted_faces = {
        face for face in bm.faces
        if all(in_ear_region(matrix_world @ vertex.co) for vertex in face.verts)
    }
    boundary_edges = [
        edge for edge in bm.edges
        if any(face in deleted_faces for face in edge.link_faces) and
        any(face not in deleted_faces for face in edge.link_faces)
    ]
    components = ordered_components(boundary_edges)
    if len(components) != 2 or any(len(component) != 29 for component in components):
        raise RuntimeError(
            f"Expected two 29-vertex shell loops; got {[len(c) for c in components]}")

    uv_layer = bm.loops.layers.uv.active
    deform_layer = bm.verts.layers.deform.active
    if uv_layer is None or deform_layer is None:
        raise RuntimeError("Expected active UV and deform layers on Medium base mesh")

    component_data = []
    inverse = matrix_world.inverted()
    # Blend a wider ring onto the same shell so the removed socket cannot leave
    # a circular crease or shadow at the patch boundary.
    blended_vertices = 0
    for vertex in bm.verts:
        point = matrix_world @ vertex.co
        radius = ear_radius(point)
        if abs(point.x) < 0.040 or radius >= 1.38 or point.z > 1.750:
            continue
        weight = 1.0 - smoothstep(1.00, 1.38, radius)
        target = shell_surface(point)
        point.x = point.x + (target.x - point.x) * weight
        vertex.co = inverse @ point
        blended_vertices += 1
    for component in components:
        # Rebuild the open side as a broad rear-swept shell transition. This
        # removes the circular socket silhouette without introducing an add-on.
        for vertex in component:
            point = matrix_world @ vertex.co
            dy = point.y - CY
            dz = point.z - CZ
            angle = math.atan2(dz / 0.064, dy / 0.060)
            cosine = math.cos(angle)
            sine = math.sin(angle)
            denominator = (
                abs(cosine) ** 4.0 + abs(sine) ** 4.0) ** (1.0 / 4.0)
            mapped_y = 0.052 * cosine / denominator
            mapped_z = 0.060 * sine / denominator
            point.y = CY + mapped_y + 0.32 * mapped_z
            point.z = CZ + mapped_z
            vertex.co = inverse @ shell_surface(point)
        points = [matrix_world @ vertex.co for vertex in component]
        side = 1.0 if sum(point.x for point in points) >= 0.0 else -1.0
        weights = {}
        for vertex in component:
            for group, weight in vertex[deform_layer].items():
                weights[group] = weights.get(group, 0.0) + weight / len(component)
        center_world, side = shell_center(component, matrix_world)
        component_data.append((component, points, weights, center_world, side))

    deleted_face_count = len(deleted_faces)
    bmesh.ops.delete(bm, geom=list(deleted_faces), context="FACES")
    loose = [vertex for vertex in bm.verts if not vertex.link_faces]
    if loose:
        bmesh.ops.delete(bm, geom=loose, context="VERTS")

    new_faces = []
    center_worlds = []
    for component, points, weights, center_world, side in component_data:
        center_y = sum(point.y for point in points) / len(points)
        center_z = sum(point.z for point in points) / len(points)
        center = bm.verts.new(inverse @ center_world)
        center_worlds.append(center_world)
        for group, weight in weights.items():
            if weight > 1.0e-6:
                center[deform_layer][group] = weight
        patch_faces = []
        for index, first in enumerate(component):
            second = component[(index + 1) % len(component)]
            face = bm.faces.new((first, second, center))
            face.normal_update()
            if face.normal.x * side < 0.0:
                face.normal_flip()
            patch_faces.append(face)

        # Sample the actual pale helmet-shell atlas island. This keeps the
        # approved material while eliminating the deleted disc's baked artwork.
        base_u = 0.8081697821617126
        base_v = 0.5163042545318604
        for face in patch_faces:
            face.smooth = True
            face.material_index = 0
            for loop in face.loops:
                point = matrix_world @ loop.vert.co
                loop[uv_layer].uv = (
                    base_u + (point.y - center_y) * 0.45,
                    base_v + (point.z - center_z) * 0.45,
                )
        new_faces.extend(patch_faces)

    # Remove the last baked ring artifact from the stretched socket transition.
    # Preserve the approved dark brow band above it.
    base_image = bpy.data.materials["PBR_Tactical_base"].node_tree.nodes[
        "Gale authored base color"].image
    image_width, image_height = map(int, base_image.size)
    image_pixels = np.empty(image_width * image_height * 4, dtype=np.float32)
    base_image.pixels.foreach_get(image_pixels)

    def sampled_luminance(face):
        uv = sum((loop[uv_layer].uv for loop in face.loops),
                 Vector((0.0, 0.0))) / len(face.loops)
        x = max(0, min(image_width - 1, int((uv.x % 1.0) * image_width)))
        y = max(0, min(image_height - 1, int((uv.y % 1.0) * image_height)))
        offset = (y * image_width + x) * 4
        return float(np.mean(image_pixels[offset:offset + 3]))

    shell_uv_faces = set(new_faces)
    for face in bm.faces:
        center = sum((matrix_world @ vertex.co for vertex in face.verts),
                     Vector((0.0, 0.0, 0.0))) / len(face.verts)
        if (abs(center.x) >= 0.040 and ear_radius(center) < 1.30 and
                center.z < 1.742 and sampled_luminance(face) < 0.43):
            shell_uv_faces.add(face)
    for face in shell_uv_faces:
        for loop in face.loops:
            point = matrix_world @ loop.vert.co
            loop[uv_layer].uv = (
                0.8081697821617126 + (point.y - CY) * 0.45,
                0.5163042545318604 + (point.z - CZ) * 0.45,
            )

    bmesh.ops.recalc_face_normals(bm, faces=new_faces)
    bm.normal_update()
    bm.verts.ensure_lookup_table()
    bm.edges.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    nonmanifold_local = sum(
        1 for edge in bm.edges
        if any(in_ear_region(matrix_world @ vertex.co) for vertex in edge.verts) and
        len(edge.link_faces) != 2)
    after = {
        "vertices": len(bm.verts),
        "edges": len(bm.edges),
        "faces": len(bm.faces),
    }
    patch_face_indices = [face.index for face in new_faces]
    bm.to_mesh(mesh)
    bm.free()
    mesh.update(calc_edges=True)

    # Imported custom split normals otherwise leave new triangles faceted. Keep
    # every existing corner normal and replace only the rebuilt patch corners
    # with a continuous ellipsoidal helmet-shell normal field.
    split_normals = [corner.vector.copy() for corner in mesh.corner_normals]
    normal_matrix = obj.matrix_world.to_3x3().transposed()
    patch_face_index_set = set(patch_face_indices)
    for polygon in mesh.polygons:
        for loop_index in polygon.loop_indices:
            vertex = mesh.vertices[mesh.loops[loop_index].vertex_index]
            point = obj.matrix_world @ vertex.co
            if polygon.index not in patch_face_index_set:
                radius = ear_radius(point)
                if abs(point.x) < 0.040 or radius >= 1.38:
                    continue
            world_normal = Vector((
                point.x / (0.090 ** 2),
                (point.y - 0.020) / (0.140 ** 2),
                (point.z - 1.710) / (0.170 ** 2),
            )).normalized()
            split_normals[loop_index] = (normal_matrix @ world_normal).normalized()
    mesh.normals_split_custom_set(split_normals)
    mesh.update()
    obj["ear_modules"] = "deleted"
    obj["ear_rebuild"] = "flush_shell_patch_v1"
    return {
        "before": before,
        "after": after,
        "deleted_faces": deleted_face_count,
        "new_patch_faces": len(new_faces),
        "boundary_loop_sizes": [len(component) for component in components],
        "new_center_world": [list(point) for point in center_worlds],
        "patch_topology": "shallow smooth shell fan",
        "patch_material": "existing PBR_Tactical_base shell atlas",
        "patch_normals": "continuous ellipsoidal shell field",
        "shell_blend_vertices": blended_vertices,
        "shell_uv_faces": len(shell_uv_faces),
        "local_nonmanifold_edges": nonmanifold_local,
        "added_geometry": False,
        "new_accessory_objects": 0,
    }


def look_at(obj, target):
    obj.rotation_euler = (
        Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


def setup_render():
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 720
    scene.render.resolution_y = 720
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    scene.view_settings.look = "AgX - Medium High Contrast"
    world = bpy.data.worlds.new("MediumEarDeleteWorld")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (
        0.004, 0.008, 0.013, 1.0)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.19
    scene.world = world

    def add_area(name, energy, size, color, location):
        data = bpy.data.lights.new(name, "AREA")
        data.energy = energy
        data.shape = "DISK"
        data.size = size
        data.color = color
        light = bpy.data.objects.new(name, data)
        scene.collection.objects.link(light)
        light.location = location
        look_at(light, (0.0, 0.0, 1.62))

    add_area("EarDeleteKey", 510, 2.2, (1.0, 0.82, 0.67), (-1.7, -2.4, 2.8))
    add_area("EarDeleteFill", 250, 2.4, (0.30, 0.62, 1.0), (1.8, -1.2, 2.3))
    add_area("EarDeleteRim", 600, 1.9, (0.22, 1.0, 0.62), (0.7, 2.0, 2.6))

    data = bpy.data.cameras.new("MediumEarDeleteCamera")
    data.type = "ORTHO"
    camera = bpy.data.objects.new("MediumEarDeleteCamera", data)
    scene.collection.objects.link(camera)
    scene.camera = camera
    return scene, camera


def render_views():
    os.makedirs(OUTPUT, exist_ok=True)
    scene, camera = setup_render()
    views = {
        "01_side": ((3.1, -0.10, 1.70), (0.0, -0.01, 1.69), 0.48),
        "02_front_three_quarter": ((1.72, -2.75, 1.72), (0.0, -0.005, 1.69), 0.50),
        "03_rear_three_quarter": ((1.72, 2.75, 1.75), (0.0, 0.00, 1.69), 0.50),
        "04_full_body": ((2.8, -5.0, 1.35), (0.0, 0.0, 0.96), 2.15),
    }
    paths = []
    for name, (location, target, scale) in views.items():
        camera.location = location
        camera.data.ortho_scale = scale
        look_at(camera, target)
        path = os.path.join(OUTPUT, f"{name}.png")
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        paths.append(path)
    return paths


def main(commit=False):
    source_hash_before = sha256(SOURCE)
    bpy.ops.wm.open_mainfile(filepath=SOURCE)
    obj = bpy.data.objects[BASE_OBJECT]
    audit = remove_ears(obj)
    scene = bpy.context.scene
    scene["approved_helmet_ears"] = "deleted_flush_shell"
    scene["approved_helmet_ears_revision"] = "v1_true_geometry_removal"
    scene["approved_helmet_ears_added_geometry"] = False
    scene["approved_helmet_ears_deleted_original_faces"] = audit["deleted_faces"]
    scene["official_revision"] = "Medium_v4_SizeMinus2_RazorSlit_PredatorBrow_EarsDeleted"
    scene["production_status"] = (
        "approved_review_source_not_exported" if commit else "review_only_not_saved")
    original_world = scene.world
    original_camera = scene.camera
    paths = render_views()

    saved = False
    if commit:
        for name in (
                "EarDeleteFill", "EarDeleteKey", "EarDeleteRim",
                "MediumEarDeleteCamera"):
            review_object = bpy.data.objects.get(name)
            if review_object is not None:
                bpy.data.objects.remove(review_object, do_unlink=True)
        scene.world = original_world
        scene.camera = original_camera
        review_world = bpy.data.worlds.get("MediumEarDeleteWorld")
        if review_world is not None:
            bpy.data.worlds.remove(review_world, do_unlink=True)
        shutil.copy2(SOURCE, BACKUP)
        bpy.ops.wm.save_as_mainfile(filepath=SOURCE)
        saved = True
    return {
        "source": SOURCE,
        "source_hash_before": source_hash_before,
        "source_hash_after": sha256(SOURCE),
        "saved": saved,
        "temporary_backup": BACKUP if saved else None,
        "audit": audit,
        "renders": paths,
        "unity_exported": False,
    }


if __name__ == "__main__":
    result = main(commit=False)
