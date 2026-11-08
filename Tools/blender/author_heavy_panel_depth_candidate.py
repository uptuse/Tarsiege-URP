#!/usr/bin/env -S blender --background --python
"""Build a review-only Heavy armor panel-depth candidate.

The edit displaces existing vertices along their normals. It does not add armor
pieces. Symmetric spatial masks and surface orientation target major hard-surface
plates while protecting articulation zones. Texture wear never drives geometry.
"""

import os

import bpy


REPO = "/Users/koshy/Tarsiege-URP"
SOURCE = os.path.join(
    REPO, "Tools", "blender", "generated", "official-armor",
    "OFFICIAL_Heavy.blend")
OUTPUT = os.path.join(
    REPO, "Tools", "blender", "generated", "official-armor",
    "REVIEW_Heavy_PanelDepthCandidate.blend")


def smoothstep(edge0, edge1, value):
    if edge0 == edge1:
        return 1.0 if value >= edge1 else 0.0
    value = max(0.0, min(1.0, (value - edge0) / (edge1 - edge0)))
    return value * value * (3.0 - 2.0 * value)


def plateau(value, outer_low, inner_low, inner_high, outer_high):
    return (
        smoothstep(outer_low, inner_low, value)
        * (1.0 - smoothstep(inner_high, outer_high, value))
    )


def region_depths(vertex):
    x, y, z = vertex.co
    nx, ny, nz = vertex.normal
    ax = abs(x)
    side_normal = nx if x >= 0.0 else -nx
    chest_front = (
        1.55
        * plateau(z, 121.0, 128.0, 150.0, 154.0)
        * (1.0 - smoothstep(29.0, 37.0, ax))
        * smoothstep(6.0, 15.0, -y)
        * smoothstep(0.10, 0.58, -ny)
    )
    chest_back = (
        0.85
        * plateau(z, 120.0, 126.0, 158.0, 165.0)
        * (1.0 - smoothstep(32.0, 40.0, ax))
        * smoothstep(6.0, 14.0, y)
        * smoothstep(0.10, 0.54, ny)
    )
    shoulder_orientation = max(side_normal, -ny, ny * 0.45, nz * 0.35)
    shoulders = (
        1.25
        * plateau(ax, 27.0, 32.0, 45.0, 51.0)
        * plateau(z, 139.0, 146.0, 168.0, 175.0)
        * smoothstep(0.05, 0.55, shoulder_orientation)
    )
    thigh_orientation = max(side_normal, -ny, ny * 0.35)
    thighs = (
        1.05
        * plateau(ax, 11.0, 15.0, 28.0, 35.0)
        * plateau(z, 51.0, 58.0, 92.0, 101.0)
        * smoothstep(0.12, 0.56, thigh_orientation)
    )
    knees = (
        0.80
        * plateau(ax, 10.0, 14.0, 25.0, 30.0)
        * plateau(z, 31.0, 38.0, 56.0, 64.0)
        * smoothstep(1.0, 9.0, -y)
        * smoothstep(0.05, 0.50, -ny)
    )
    return {
        "CHEST_FRONT": chest_front,
        "CHEST_BACK": chest_back,
        "SHOULDERS": shoulders,
        "OUTER_THIGHS": thighs,
        "KNEES": knees,
    }


def replace_group(obj, name):
    existing = obj.vertex_groups.get(name)
    if existing is not None:
        obj.vertex_groups.remove(existing)
    return obj.vertex_groups.new(name=name)


def apply_depth_hierarchy(obj):
    region_groups = {
        name: replace_group(obj, f"PANEL_DEPTH_{name}")
        for name in (
            "CHEST_FRONT", "CHEST_BACK", "SHOULDERS", "OUTER_THIGHS",
            "KNEES")
    }
    master_group = replace_group(obj, "PANEL_DEPTH_MASTER")
    counts = {name: 0 for name in region_groups}
    max_depth = {name: 0.0 for name in region_groups}
    affected = 0
    max_applied = 0.0

    # Normals must be read before any coordinates are changed.
    normals = [vertex.normal.copy() for vertex in obj.data.vertices]
    weights = []
    for vertex in obj.data.vertices:
        depths = region_depths(vertex)
        region, depth = max(depths.items(), key=lambda item: item[1])
        weights.append((region, depth))
        if depth > 0.01:
            counts[region] += 1
            max_depth[region] = max(max_depth[region], depth)

    for vertex, normal, (region, depth) in zip(obj.data.vertices, normals, weights):
        if depth <= 0.01:
            continue
        vertex.co += normal * depth
        region_groups[region].add([vertex.index], depth / 1.55, "REPLACE")
        master_group.add([vertex.index], depth / 1.55, "REPLACE")
        affected += 1
        max_applied = max(max_applied, depth)

    obj.data.update()
    obj["panel_depth_method"] = "Existing vertices displaced along normals"
    obj["panel_depth_mask_policy"] = "Symmetric geometry and surface normals; texture-independent"
    obj["panel_depth_max_local_cm"] = max_applied
    obj["panel_depth_articulation_exclusions"] = "waist armpits elbows inner thighs groin"
    return {
        "object": obj.name,
        "affected_vertices": affected,
        "total_vertices": len(obj.data.vertices),
        "max_depth_local_cm": round(max_applied, 4),
        "region_counts": counts,
        "region_max_depth_local_cm": {
            key: round(value, 4) for key, value in max_depth.items()
        },
    }


def main():
    if os.path.abspath(bpy.data.filepath) != os.path.abspath(SOURCE):
        bpy.ops.wm.open_mainfile(filepath=SOURCE)
    reports = []
    for level in ("Exterminator_LOD0", "Exterminator_LOD1", "Exterminator_LOD2"):
        obj = bpy.data.objects.get(level)
        if obj is None:
            raise RuntimeError(f"Missing Heavy mesh {level}")
        reports.append(apply_depth_hierarchy(obj))

    scene = bpy.context.scene
    scene["official_status"] = "REVIEW CANDIDATE - NOT OFFICIAL"
    scene["canonical_for_ai"] = False
    scene["official_revision"] = "Heavy_PanelDepthCandidate_v1"
    scene["panel_depth_policy"] = (
        "Existing geometry only; symmetric major plates 8-15.5 mm, secondary plates 5.5-8.5 mm"
    )
    scene["unity_exported"] = False
    bpy.ops.wm.save_as_mainfile(filepath=OUTPUT, relative_remap=False)
    return {
        "source_unchanged": SOURCE,
        "candidate": OUTPUT,
        "reports": reports,
        "official_modified": False,
        "unity_exported": False,
    }


if __name__ == "__main__":
    result = main()
