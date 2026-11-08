"""Render six orthographic axis views of an FBX for orientation/topology auditing.

Usage:
  blender --background --factory-startup --python render_fbx_axis_audit.py -- \
      /absolute/input.fbx /absolute/output_directory
"""

from __future__ import annotations

import math
import os
import sys
from pathlib import Path

import bpy
from mathutils import Vector


def look_at(obj: bpy.types.Object, target: Vector) -> None:
    obj.rotation_euler = (target - obj.location).to_track_quat("-Z", "Y").to_euler()


def make_material(name: str, color: tuple[float, float, float, float]) -> bpy.types.Material:
    material = bpy.data.materials.new(name)
    material.diffuse_color = color
    material.use_nodes = True
    principled = material.node_tree.nodes.get("Principled BSDF")
    principled.inputs["Base Color"].default_value = color
    principled.inputs["Metallic"].default_value = 0.18
    principled.inputs["Roughness"].default_value = 0.42
    return material


def main() -> None:
    argv = sys.argv[sys.argv.index("--") + 1 :]
    source = Path(argv[0]).resolve()
    output = Path(argv[1]).resolve()
    output.mkdir(parents=True, exist_ok=True)

    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    bpy.ops.import_scene.fbx(filepath=str(source), use_anim=False)

    meshes = [obj for obj in bpy.context.scene.objects if obj.type == "MESH"]
    if not meshes:
        raise RuntimeError(f"No mesh objects found in {source}")

    clay = make_material("AuditClay", (0.16, 0.19, 0.22, 1.0))
    for obj in meshes:
        obj.data.materials.clear()
        obj.data.materials.append(clay)

    points = [obj.matrix_world @ Vector(corner) for obj in meshes for corner in obj.bound_box]
    mins = Vector(tuple(min(point[i] for point in points) for i in range(3)))
    maxs = Vector(tuple(max(point[i] for point in points) for i in range(3)))
    center = (mins + maxs) * 0.5
    size = maxs - mins
    radius = max(size) * 0.72

    world = bpy.context.scene.world
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.008, 0.011, 0.016, 1.0)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.22

    camera_data = bpy.data.cameras.new("AuditCamera")
    camera = bpy.data.objects.new("AuditCamera", camera_data)
    bpy.context.scene.collection.objects.link(camera)
    camera.data.type = "ORTHO"
    camera.data.ortho_scale = max(size) * 1.22
    bpy.context.scene.camera = camera

    key_data = bpy.data.lights.new("Key", "AREA")
    key = bpy.data.objects.new("Key", key_data)
    bpy.context.scene.collection.objects.link(key)
    key.location = center + Vector((radius * 2.0, -radius * 2.0, radius * 2.5))
    key.data.energy = 900
    key.data.shape = "DISK"
    key.data.size = radius * 2.0
    look_at(key, center)

    rim_data = bpy.data.lights.new("Rim", "AREA")
    rim = bpy.data.objects.new("Rim", rim_data)
    bpy.context.scene.collection.objects.link(rim)
    rim.location = center + Vector((-radius * 2.0, radius * 1.7, radius * 1.2))
    rim.data.energy = 650
    rim.data.color = (0.2, 0.65, 0.42)
    rim.data.size = radius * 1.5
    look_at(rim, center)

    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 800
    scene.render.resolution_y = 800
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False

    views = {
        "plus_x": Vector((1, 0, 0)),
        "minus_x": Vector((-1, 0, 0)),
        "plus_y": Vector((0, 1, 0)),
        "minus_y": Vector((0, -1, 0)),
        "plus_z": Vector((0, 0, 1)),
        "minus_z": Vector((0, 0, -1)),
    }
    for name, direction in views.items():
        camera.location = center + direction * radius * 3.1
        look_at(camera, center)
        scene.render.filepath = str(output / f"{name}.png")
        bpy.ops.render.render(write_still=True)

    print(
        "AXIS_AUDIT "
        f"source={source} meshes={len(meshes)} bounds_min={tuple(round(v, 5) for v in mins)} "
        f"bounds_max={tuple(round(v, 5) for v in maxs)}"
    )


if __name__ == "__main__":
    main()
