#!/usr/bin/env -S blender --background --python
"""Lock the approved Heavy panel-depth candidate and refresh canonical comparisons."""

import math
import os

import bpy
from mathutils import Vector


REPO = "/Users/koshy/Tarsiege-URP"
CANDIDATE = os.path.join(
    REPO, "Tools", "blender", "generated", "official-armor",
    "REVIEW_Heavy_PanelDepthCandidate.blend")
OFFICIAL_HEAVY = os.path.join(
    REPO, "Tools", "blender", "generated", "official-armor",
    "OFFICIAL_Heavy.blend")
OFFICIAL_COMPARISON = os.path.join(
    REPO, "Tools", "blender", "generated", "official-armor",
    "OFFICIAL_Medium_vs_Heavy.blend")
OUTPUT_DIR = os.path.join(
    REPO, "Artifacts", "reviews", "official-medium-heavy")
REVISION = "Heavy_v2_PanelDepth"


def look_at(obj, target):
    obj.rotation_euler = (
        Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


def panel_groups(obj):
    result = {}
    for group in obj.vertex_groups:
        if not group.name.startswith("PANEL_DEPTH_"):
            continue
        weights = {}
        for vertex in obj.data.vertices:
            for assignment in vertex.groups:
                if assignment.group == group.index:
                    weights[vertex.index] = assignment.weight
                    break
        result[group.name] = weights
    return result


def snapshot_heavy():
    snapshots = {}
    for level in ("LOD0", "LOD1", "LOD2"):
        obj = next(
            (candidate for candidate in bpy.context.scene.objects
             if candidate.type == "MESH" and level in candidate.name), None)
        if obj is None:
            raise RuntimeError(f"Candidate lacks {level}")
        snapshots[level] = {
            "coordinates": [tuple(vertex.co) for vertex in obj.data.vertices],
            "topology": (
                len(obj.data.vertices), len(obj.data.edges),
                len(obj.data.polygons)),
            "panel_groups": panel_groups(obj),
            "custom": {
                key: obj.get(key) for key in obj.keys()
                if key.startswith("panel_depth_")
            },
        }
    return snapshots


def mark_locked(scene):
    scene["official_status"] = "LOCKED"
    scene["canonical_for_ai"] = True
    scene["official_reference"] = True
    scene["official_revision"] = REVISION
    scene["approved_panel_depth"] = "Selective existing-mesh plate lift"
    scene["approved_panel_depth_regions"] = (
        "front chest, rear torso, shoulders, outer thighs, knees")
    scene["approved_panel_depth_range_mm"] = "8.0-15.5"
    scene["approved_panel_depth_added_geometry"] = False
    scene["approved_panel_depth_topology_changed"] = False
    scene["approved_panel_depth_lods"] = "LOD0 LOD1 LOD2"
    scene["approval_date"] = "2026-08-23"
    scene["unity_exported"] = False


def apply_snapshot_to_comparison(snapshots):
    for level, snapshot in snapshots.items():
        obj = next(
            (candidate for candidate in bpy.context.scene.objects
             if candidate.type == "MESH" and level in candidate.name), None)
        if obj is None:
            raise RuntimeError(f"Official comparison lacks Heavy {level}")
        topology = (
            len(obj.data.vertices), len(obj.data.edges),
            len(obj.data.polygons))
        if topology != snapshot["topology"]:
            raise RuntimeError(
                f"Heavy {level} comparison topology mismatch: {topology}")
        for vertex, coordinate in zip(
                obj.data.vertices, snapshot["coordinates"]):
            vertex.co = coordinate
        for name, weights in snapshot["panel_groups"].items():
            existing = obj.vertex_groups.get(name)
            if existing is not None:
                obj.vertex_groups.remove(existing)
            group = obj.vertex_groups.new(name=name)
            for index, weight in weights.items():
                group.add([index], weight, "REPLACE")
        for key, value in snapshot["custom"].items():
            obj[key] = value
        obj.data.update()


def render_comparison(scene):
    os.makedirs(OUTPUT_DIR, exist_ok=True)
    camera = scene.camera
    if camera is None:
        raise RuntimeError("Official comparison has no camera")
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1600
    scene.render.resolution_y = 1050
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.look = "AgX - Medium High Contrast"
    camera.data.type = "ORTHO"

    medium_pivot = bpy.data.objects["Official_Medium_Comparison_Pivot"]
    heavy_pivot = bpy.data.objects["Heavy_Comparison_Pivot"]
    medium_x = abs(medium_pivot.location.x)
    heavy_x = abs(heavy_pivot.location.x)
    views = {
        # Both comparison pivots rotate the imported characters 180 degrees,
        # so their true front is viewed from world +Y.
        "front": ((0.0, 5.0, 1.08), (0.0, 0.0, 1.08), 3.55, True),
        "threequarter": ((3.55, 5.0, 1.34), (0.0, 0.0, 1.08), 3.72, True),
        "back": ((0.0, -5.0, 1.08), (0.0, 0.0, 1.08), 3.55, False),
    }
    outputs = {}
    for name, (position, target, scale, front_facing) in views.items():
        # Camera handedness reverses screen-left between front and back. Swap
        # the review pivots for front-facing views so Medium remains visually
        # left and Heavy visually right in every canonical image.
        if front_facing:
            medium_pivot.location.x = medium_x
            heavy_pivot.location.x = -heavy_x
        else:
            medium_pivot.location.x = -medium_x
            heavy_pivot.location.x = heavy_x
        camera.location = position
        camera.data.ortho_scale = scale
        look_at(camera, target)
        path = os.path.join(
            OUTPUT_DIR, f"medium_left_heavy_right_{name}.png")
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        outputs[name] = path

    # Leave the canonical blend in its predictable front-review state.
    medium_pivot.location.x = medium_x
    heavy_pivot.location.x = -heavy_x
    camera.location = views["front"][0]
    camera.data.ortho_scale = views["front"][2]
    look_at(camera, views["front"][1])
    scene.render.filepath = outputs["front"]
    return outputs


def main():
    bpy.ops.wm.open_mainfile(filepath=CANDIDATE)
    scene = bpy.context.scene
    if scene.get("official_status") != "REVIEW CANDIDATE - NOT OFFICIAL":
        raise RuntimeError("Heavy panel-depth candidate status is unexpected")
    snapshots = snapshot_heavy()
    mark_locked(scene)
    bpy.ops.wm.save_as_mainfile(filepath=OFFICIAL_HEAVY, relative_remap=False)

    bpy.ops.wm.open_mainfile(filepath=OFFICIAL_COMPARISON)
    comparison_scene = bpy.context.scene
    apply_snapshot_to_comparison(snapshots)
    mark_locked(comparison_scene)
    comparison_scene["comparison_heavy"] = (
        f"OFFICIAL_Heavy.blend / {REVISION}")
    comparison_scene["comparison_medium"] = (
        "OFFICIAL_Medium.blend / Predator Brow")
    comparison_scene["comparison_scale"] = (
        "production relative heights 1.83m vs 2.15m")
    outputs = render_comparison(comparison_scene)
    bpy.ops.wm.save_as_mainfile(
        filepath=OFFICIAL_COMPARISON, relative_remap=False)
    return {
        "official_heavy": OFFICIAL_HEAVY,
        "official_comparison": OFFICIAL_COMPARISON,
        "revision": REVISION,
        "renders": outputs,
        "unity_exported": False,
    }


if __name__ == "__main__":
    result = main()
