"""Build the production Kite Predator helmet from the supplied Meshy FBX.

The source contains three disconnected reconstructions (front, three-quarter,
and profile) plus floor debris. This script keeps the front reconstruction,
fits it to the approved Kite Light bind pose, gives it a short neck opening,
adds a clean split visor, and exports a single Unity-ready static head FBX.

The FBX is intentionally exported in the approved character's bind-pose world
coordinates. Unity parents the instantiated model under ``head.x`` while
preserving world space, so it follows the existing rig without duplicating or
changing the skeleton.
"""

from __future__ import annotations

import json
import math
import os
from pathlib import Path

import bpy
import bmesh
from mathutils import Vector


REPO = Path(__file__).resolve().parents[2]
SOURCE = Path("/Users/koshy/Downloads/Scifi Helmet Topology.fbx")
OUTPUT = REPO / "Assets/Meshes/Character/Approved/Light/SK_Kite_Light_PredatorHead_v1.fbx"
AUDIT = REPO / "Artifacts/reviews/light-predator-head/BUILD_AUDIT.json"

SOURCE_FRONT_CENTER_X = -0.3657
SCALE = Vector((0.72, 0.72, 0.80))
Z_OFFSET = 1.667
NECK_CUT_Z = 1.585


def reset_scene() -> None:
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)


def world_bounds(obj: bpy.types.Object) -> tuple[Vector, Vector]:
    points = [obj.matrix_world @ Vector(corner) for corner in obj.bound_box]
    return (
        Vector(tuple(min(point[i] for point in points) for i in range(3))),
        Vector(tuple(max(point[i] for point in points) for i in range(3))),
    )


def split_source() -> list[bpy.types.Object]:
    bpy.ops.import_scene.fbx(filepath=str(SOURCE), use_anim=False)
    source_meshes = [obj for obj in bpy.context.scene.objects if obj.type == "MESH"]
    if len(source_meshes) != 1:
        raise RuntimeError(f"Expected one source mesh, found {len(source_meshes)}")
    source = source_meshes[0]
    bpy.ops.object.select_all(action="DESELECT")
    source.select_set(True)
    bpy.context.view_layer.objects.active = source
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.separate(type="LOOSE")
    bpy.ops.object.mode_set(mode="OBJECT")
    return [obj for obj in bpy.context.selected_objects if obj.type == "MESH"]


def keep_front_reconstruction(parts: list[bpy.types.Object]) -> bpy.types.Object:
    keep: list[bpy.types.Object] = []
    for part in parts:
        minimum, maximum = world_bounds(part)
        center = (minimum + maximum) * 0.5
        # The front reconstruction is the leftmost source cluster. Its useful
        # shell/side pieces sit above the thin scan-floor fragments.
        if center.x < -0.20 and center.z > -0.12:
            keep.append(part)

    if not keep:
        raise RuntimeError("Could not isolate the front helmet reconstruction")

    bpy.ops.object.select_all(action="DESELECT")
    for part in keep:
        part.select_set(True)
    bpy.context.view_layer.objects.active = max(keep, key=lambda obj: len(obj.data.vertices))
    bpy.ops.object.join()
    helmet = bpy.context.view_layer.objects.active
    helmet.name = "KiteLightPredator_Helmet"
    helmet.data.name = "KiteLightPredator_Helmet_Mesh"

    # Fit the chosen reconstruction to the approved Kite Light bind pose.
    for vertex in helmet.data.vertices:
        source = vertex.co.copy()
        vertex.co = Vector(
            (
                (source.x - SOURCE_FRONT_CENTER_X) * SCALE.x,
                source.y * SCALE.y,
                source.z * SCALE.z + Z_OFFSET,
            )
        )

    # Remove the remaining long scan-neck. The body already provides a clean
    # neck seal; an open helmet boundary avoids the old turtle-neck silhouette.
    bm = bmesh.new()
    bm.from_mesh(helmet.data)
    remove = [vertex for vertex in bm.verts if vertex.co.z < NECK_CUT_Z]
    bmesh.ops.delete(bm, geom=remove, context="VERTS")
    bm.to_mesh(helmet.data)
    bm.free()
    helmet.data.update()

    # Smooth the scanned triangles while retaining the modeled silhouette.
    for polygon in helmet.data.polygons:
        polygon.use_smooth = True
    bpy.ops.object.select_all(action="DESELECT")
    helmet.select_set(True)
    bpy.context.view_layer.objects.active = helmet
    bpy.ops.object.shade_smooth_by_angle()
    return helmet


def embedded_material(name: str, rgba: tuple[float, float, float, float], metallic: float, roughness: float) -> bpy.types.Material:
    material = bpy.data.materials.new(name)
    material.diffuse_color = rgba
    material.metallic = metallic
    material.roughness = roughness
    return material


def assign_shell_regions(helmet: bpy.types.Object) -> list[bpy.types.Material]:
    shell = embedded_material("KitePredator_Shell", (0.075, 0.09, 0.10, 1.0), 0.42, 0.40)
    brow = embedded_material("KitePredator_Brow", (0.012, 0.016, 0.019, 1.0), 0.30, 0.34)
    face = embedded_material("KitePredator_Face", (0.12, 0.145, 0.16, 1.0), 0.72, 0.31)
    helmet.data.materials.clear()
    for material in (shell, brow, face):
        helmet.data.materials.append(material)

    for polygon in helmet.data.polygons:
        center = polygon.center
        # One broad, menacing brow mass instead of decorative stripes.
        if center.z > 1.700 and center.y < 0.035:
            polygon.material_index = 1
        # Gunmetal mouth/cheek housing anchors the lighter shell breakup.
        elif center.y < -0.052 and center.z < 1.680:
            polygon.material_index = 2
        else:
            polygon.material_index = 0
    return [shell, brow, face]


def prism_from_quad(name: str, front: list[Vector], depth: float, material: bpy.types.Material) -> bpy.types.Object:
    back = [Vector((point.x, point.y + depth, point.z)) for point in front]
    vertices = front + back
    faces = [
        (0, 1, 2, 3),
        (7, 6, 5, 4),
        (0, 4, 5, 1),
        (1, 5, 6, 2),
        (2, 6, 7, 3),
        (3, 7, 4, 0),
    ]
    mesh = bpy.data.meshes.new(f"{name}_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.materials.append(material)
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    bevel = obj.modifiers.new("ControlledEdge", "BEVEL")
    bevel.width = 0.0018
    bevel.segments = 2
    return obj


def build_visor() -> tuple[bpy.types.Object, bpy.types.Object]:
    visor = embedded_material("KitePredator_Visor", (0.025, 0.80, 0.30, 1.0), 0.20, 0.18)
    # Split predatory slits: outer corners high, inner corners low. They are
    # intentionally narrow and separate, matching the selected concept.
    left = prism_from_quad(
        "KiteLightPredator_Visor_L",
        [
            Vector((-0.048, -0.142, 1.711)),
            Vector((-0.010, -0.146, 1.701)),
            Vector((-0.010, -0.146, 1.690)),
            Vector((-0.048, -0.142, 1.701)),
        ],
        0.003,
        visor,
    )
    right = prism_from_quad(
        "KiteLightPredator_Visor_R",
        [
            Vector((0.010, -0.146, 1.701)),
            Vector((0.048, -0.142, 1.711)),
            Vector((0.048, -0.142, 1.701)),
            Vector((0.010, -0.146, 1.690)),
        ],
        0.003,
        visor,
    )
    return left, right


def export_fbx(objects: list[bpy.types.Object]) -> None:
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    for obj in objects:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = objects[0]
    bpy.ops.export_scene.fbx(
        filepath=str(OUTPUT),
        use_selection=True,
        object_types={"MESH"},
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_ALL",
        use_mesh_modifiers=True,
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
        bake_anim=False,
        path_mode="AUTO",
        axis_forward="-Z",
        axis_up="Y",
    )


def main() -> None:
    reset_scene()
    parts = split_source()
    helmet = keep_front_reconstruction(parts)
    assign_shell_regions(helmet)
    visor_left, visor_right = build_visor()

    # Remove every unused source reconstruction and scan fragment.
    keep = {helmet, visor_left, visor_right}
    for obj in list(bpy.context.scene.objects):
        if obj.type == "MESH" and obj not in keep:
            bpy.data.objects.remove(obj, do_unlink=True)

    export_fbx([helmet, visor_left, visor_right])

    minimum, maximum = world_bounds(helmet)
    audit = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "selection": "front reconstruction",
        "helmet_vertices": len(helmet.data.vertices),
        "helmet_triangles": sum(len(poly.vertices) - 2 for poly in helmet.data.polygons),
        "objects": [obj.name for obj in (helmet, visor_left, visor_right)],
        "materials": [material.name for material in helmet.data.materials] + ["KitePredator_Visor"],
        "bounds_min": [round(value, 6) for value in minimum],
        "bounds_max": [round(value, 6) for value in maximum],
        "neck_cut_world_z": NECK_CUT_Z,
        "rig_strategy": "rigid child of existing head.x; world-space bind pose preserved",
    }
    AUDIT.parent.mkdir(parents=True, exist_ok=True)
    AUDIT.write_text(json.dumps(audit, indent=2) + "\n")
    print("KITE_PREDATOR_AUDIT=" + json.dumps(audit))


if __name__ == "__main__":
    main()
