"""Build Blender-only Citadel/terrain split candidates.

Run this inside a Blender process that has opened
ObsidianCitadel_HighPoly_Inspection.blend.  The script deliberately writes only
under Tools/blender/generated; Unity Assets and scenes are not touched.
"""

from __future__ import annotations

import json
import math
import os
import struct
import zlib
from pathlib import Path

import bmesh
import bpy
import numpy as np
from mathutils import Vector


ROOT = Path("/Users/koshy/Tarsiege-URP")
OUT = ROOT / "Tools/blender/generated/obsidian-citadel/terrain_split"
CANDIDATES = OUT / "Candidates"
PREVIEWS = OUT / "Previews"
HEIGHTMAP_SIZE = 513
PROXY_SIZE = 257
TARGET_TRIS = 500_000

SOURCE_NAME = "ObsidianCitadel_HIGH_POLY_INSPECTION"


def triangle_count(obj: bpy.types.Object) -> int:
    return sum(max(1, len(poly.vertices) - 2) for poly in obj.data.polygons)


def distance_to_segment(x, y, ax, ay, bx, by):
    vx, vy = bx - ax, by - ay
    wx, wy = x - ax, y - ay
    denominator = vx * vx + vy * vy
    t = 0.0 if denominator == 0.0 else max(
        0.0, min(1.0, (wx * vx + wy * vy) / denominator)
    )
    qx, qy = ax + t * vx, ay + t * vy
    return math.hypot(x - qx, y - qy)


def distance_to_rect(x, y, x0, x1, y0, y1):
    dx = max(x0 - x, 0.0, x - x1)
    dy = max(y0 - y, 0.0, y - y1)
    return math.hypot(dx, dy)


# Broad central envelope keeps every structural face.  Outer mountain faces are
# replaced by the common heightfield.  Margins below expand the retained collar.
RECTS = [
    # The high Y extent includes the full twin-spire silhouette and the rock
    # saddle trapped between it, preventing the terrain proxy from occluding
    # the tower after the mountain is peeled away.
    (-0.50, 0.69, -0.46, 0.96),
    (-0.67, -0.22, -0.15, 0.38),
]
ROADS = [
    (0.00, -0.96, 0.00, -0.23, 0.21),
    (0.42, -0.97, 0.40, -0.10, 0.18),
    (-0.55, -0.83, -0.24, -0.33, 0.19),
    (-0.80, -0.30, -0.44, 0.19, 0.19),
]
OPTIONS = [
    # A small positive margin is required because faces inside a rectangular
    # footprint have distance 0.0.  A negative margin removes the structure
    # itself instead of only peeling the surrounding mountain.
    ("TerrainDominant", 0.015),
    ("RestrainedCollar", 0.09),
    ("HeroCliffs", 0.22),
]


def footprint_distance(x, y):
    distances = [distance_to_rect(x, y, *rect) for rect in RECTS]
    distances.extend(
        distance_to_segment(x, y, ax, ay, bx, by) - radius
        for ax, ay, bx, by, radius in ROADS
    )
    return min(distances)


def ensure_dirs():
    for path in (OUT, CANDIDATES, PREVIEWS):
        path.mkdir(parents=True, exist_ok=True)


def remove_generated_objects():
    prefixes = (
        "Citadel500K_",
        "CitadelCandidate_",
        "TerrainHeightfieldProxy",
    )
    for obj in list(bpy.data.objects):
        if obj.name.startswith(prefixes):
            bpy.data.objects.remove(obj, do_unlink=True)


def make_terrain_material():
    material = bpy.data.materials.get("M_PREVIEW_TerrainHeightfield")
    if material is None:
        material = bpy.data.materials.new("M_PREVIEW_TerrainHeightfield")
    material.use_nodes = True
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    nodes.clear()
    output = nodes.new("ShaderNodeOutputMaterial")
    principled = nodes.new("ShaderNodeBsdfPrincipled")
    texcoord = nodes.new("ShaderNodeTexCoord")
    noise = nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = 5.5
    noise.inputs["Detail"].default_value = 5.0
    noise.inputs["Roughness"].default_value = 0.72
    ramp = nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.elements[0].position = 0.22
    ramp.color_ramp.elements[0].color = (0.035, 0.028, 0.020, 1.0)
    ramp.color_ramp.elements[1].position = 0.82
    ramp.color_ramp.elements[1].color = (0.18, 0.16, 0.095, 1.0)
    middle = ramp.color_ramp.elements.new(0.52)
    middle.color = (0.085, 0.075, 0.042, 1.0)
    bump = nodes.new("ShaderNodeBump")
    bump.inputs["Strength"].default_value = 0.22
    bump.inputs["Distance"].default_value = 0.055
    principled.inputs["Roughness"].default_value = 0.92
    links.new(texcoord.outputs["Generated"], noise.inputs["Vector"])
    links.new(noise.outputs["Fac"], ramp.inputs["Fac"])
    links.new(ramp.outputs["Color"], principled.inputs["Base Color"])
    links.new(noise.outputs["Fac"], bump.inputs["Height"])
    links.new(bump.outputs["Normal"], principled.inputs["Normal"])
    links.new(principled.outputs["BSDF"], output.inputs["Surface"])
    return material


def make_edge_guard_source(source):
    candidate = source.copy()
    candidate.data = source.data.copy()
    bpy.context.collection.objects.link(candidate)
    candidate.name = "Citadel500K_EdgeGuardSource"
    candidate.data.name = "Citadel500K_EdgeGuardSource_Mesh"
    current = triangle_count(candidate)
    modifier = candidate.modifiers.new("EdgeGuard500K", "DECIMATE")
    modifier.decimate_type = "COLLAPSE"
    modifier.ratio = TARGET_TRIS / current
    modifier.use_collapse_triangulate = True
    modifier.delimit = {"NORMAL", "SHARP", "UV"}
    bpy.context.view_layer.objects.active = candidate
    candidate.select_set(True)
    bpy.ops.object.modifier_apply(modifier=modifier.name)
    candidate.select_set(False)
    if triangle_count(candidate) != TARGET_TRIS - 1:
        raise RuntimeError(
            f"Unexpected EdgeGuard count: {triangle_count(candidate):,}"
        )
    return candidate


def peel_candidate(source, face_distances, label, margin):
    candidate = source.copy()
    candidate.data = source.data.copy()
    bpy.context.collection.objects.link(candidate)
    candidate.name = f"CitadelCandidate_{label}"
    candidate.data.name = f"CitadelCandidate_{label}_Mesh"

    bm = bmesh.new()
    bm.from_mesh(candidate.data)
    bm.faces.ensure_lookup_table()
    remove_faces = [
        face for face, distance in zip(bm.faces, face_distances)
        if distance > margin
    ]
    bmesh.ops.delete(bm, geom=remove_faces, context="FACES")
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(candidate.data)
    bm.free()
    candidate.data.update()
    return candidate


def export_fbx(obj, path):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(
        filepath=str(path),
        use_selection=True,
        object_types={"MESH"},
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_UNITS",
        add_leaf_bones=False,
        bake_anim=False,
        path_mode="STRIP",
        mesh_smooth_type="FACE",
        use_triangles=True,
    )
    obj.select_set(False)


def fill_heightfield(height):
    filled = height.copy()
    # Anchor the border to the lowest known mountain elevation so propagation
    # cannot manufacture a raised wall at the stamp perimeter.
    finite = np.isfinite(filled)
    floor = float(np.nanmin(filled))
    filled[0, :] = floor
    filled[-1, :] = floor
    filled[:, 0] = floor
    filled[:, -1] = floor

    for _ in range(HEIGHTMAP_SIZE):
        missing = ~np.isfinite(filled)
        if not missing.any():
            break
        sums = np.zeros_like(filled)
        counts = np.zeros_like(filled, dtype=np.int16)
        for shifted in (
            np.roll(filled, 1, axis=0),
            np.roll(filled, -1, axis=0),
            np.roll(filled, 1, axis=1),
            np.roll(filled, -1, axis=1),
        ):
            valid = np.isfinite(shifted)
            sums[valid] += shifted[valid]
            counts[valid] += 1
        can_fill = missing & (counts > 0)
        filled[can_fill] = sums[can_fill] / counts[can_fill]
    if not np.isfinite(filled).all():
        raise RuntimeError("Heightfield hole filling did not converge")
    return filled


def smooth_heightfield(height, passes=2):
    result = height.copy()
    for _ in range(passes):
        result = (
            result * 4.0
            + np.roll(result, 1, 0)
            + np.roll(result, -1, 0)
            + np.roll(result, 1, 1)
            + np.roll(result, -1, 1)
        ) / 8.0
    return result


def build_heightfield(source, face_distances):
    mesh = source.data
    vertices = np.asarray([vertex.co[:] for vertex in mesh.vertices], dtype=np.float64)
    triangles = np.asarray(
        [tuple(poly.vertices) for poly in mesh.polygons], dtype=np.int32
    )
    # Sample the complete top surface, not only the faces being replaced.  The
    # latter leaves a large unsampled center that nearest-neighbour filling
    # turns into a false plateau.  Structural elevations are removed later by
    # the feathered foundation mask.
    triangle_centers = vertices[triangles].mean(axis=1)
    samples = np.vstack((vertices, triangle_centers))

    mins = vertices.min(axis=0)
    maxs = vertices.max(axis=0)
    x = np.clip(
        np.rint((samples[:, 0] - mins[0]) / (maxs[0] - mins[0])
                * (HEIGHTMAP_SIZE - 1)).astype(np.int32),
        0, HEIGHTMAP_SIZE - 1,
    )
    y = np.clip(
        np.rint((samples[:, 1] - mins[1]) / (maxs[1] - mins[1])
                * (HEIGHTMAP_SIZE - 1)).astype(np.int32),
        0, HEIGHTMAP_SIZE - 1,
    )
    flat = y * HEIGHTMAP_SIZE + x
    height_flat = np.full(HEIGHTMAP_SIZE * HEIGHTMAP_SIZE, -np.inf)
    np.maximum.at(height_flat, flat, samples[:, 2])
    height = height_flat.reshape((HEIGHTMAP_SIZE, HEIGHTMAP_SIZE))
    height[~np.isfinite(height)] = np.nan
    height = fill_heightfield(height)
    height = smooth_heightfield(height, passes=2)

    # Lower terrain beneath retained architecture and feather it into the
    # natural mountain.  The retained collar covers this overlap in every
    # candidate, preventing clipping at roads and entrances.
    xs = np.linspace(mins[0], maxs[0], HEIGHTMAP_SIZE)
    ys = np.linspace(mins[1], maxs[1], HEIGHTMAP_SIZE)
    distance_grid = np.empty_like(height)
    for row, yy in enumerate(ys):
        distance_grid[row, :] = [footprint_distance(xx, yy) for xx in xs]
    foundation = -0.36
    inner = 0.02
    outer = 0.16
    blend = np.clip((distance_grid - inner) / (outer - inner), 0.0, 1.0)
    lowered = np.minimum(height, foundation)
    height = lowered * (1.0 - blend) + height * blend
    height = smooth_heightfield(height, passes=1)
    return height, mins, maxs


def write_heightmap(height, mins, maxs):
    normalized = np.clip((height - mins[2]) / (maxs[2] - mins[2]), 0.0, 1.0)
    raw_values = np.rint(np.flipud(normalized) * 65535.0).astype("<u2")
    raw_path = OUT / f"ObsidianCitadel_Heightmap_{HEIGHTMAP_SIZE}.raw"
    raw_values.tofile(raw_path)

    # Write a standards-compliant 16-bit grayscale PNG directly.  Blender's
    # save_render path applies view transforms to generated float images and
    # can turn a valid height range into a nearly white preview.
    png_path = OUT / f"ObsidianCitadel_Heightmap_{HEIGHTMAP_SIZE}.png"
    png_values = np.rint(np.flipud(normalized) * 65535.0).astype(">u2")
    scanlines = b"".join(
        b"\x00" + png_values[row].tobytes()
        for row in range(HEIGHTMAP_SIZE)
    )

    def chunk(kind, payload):
        return (
            struct.pack(">I", len(payload))
            + kind
            + payload
            + struct.pack(">I", zlib.crc32(kind + payload) & 0xFFFFFFFF)
        )

    with png_path.open("wb") as stream:
        stream.write(b"\x89PNG\r\n\x1a\n")
        stream.write(
            chunk(
                b"IHDR",
                struct.pack(
                    ">IIBBBBB",
                    HEIGHTMAP_SIZE,
                    HEIGHTMAP_SIZE,
                    16,
                    0,
                    0,
                    0,
                    0,
                ),
            )
        )
        stream.write(chunk(b"IDAT", zlib.compress(scanlines, level=9)))
        stream.write(chunk(b"IEND", b""))

    metadata = {
        "resolution": [HEIGHTMAP_SIZE, HEIGHTMAP_SIZE],
        "format": "little-endian unsigned 16-bit RAW",
        "row_order": "first row is Blender +Y / Unity terrain far edge",
        "blender_bounds_min": [float(value) for value in mins],
        "blender_bounds_max": [float(value) for value in maxs],
        "blender_horizontal_axes": ["X", "Y"],
        "blender_height_axis": "Z",
        "sampled_height_min": float(height.min()),
        "sampled_height_max": float(height.max()),
        "unity_note": (
            "Import as a local terrain stamp only after positioning is measured "
            "through Unity MCP. Do not apply as a whole-terrain replacement."
        ),
    }
    metadata_path = OUT / "ObsidianCitadel_Heightmap_Metadata.json"
    metadata_path.write_text(json.dumps(metadata, indent=2) + "\n")
    return raw_path, png_path, metadata_path


def create_heightfield_proxy(height, mins, maxs, material):
    indices = np.linspace(0, HEIGHTMAP_SIZE - 1, PROXY_SIZE).astype(np.int32)
    sampled = height[np.ix_(indices, indices)] - 0.004
    xs = np.linspace(mins[0], maxs[0], PROXY_SIZE)
    ys = np.linspace(mins[1], maxs[1], PROXY_SIZE)
    vertices = [
        (float(xx), float(yy), float(sampled[row, col]))
        for row, yy in enumerate(ys)
        for col, xx in enumerate(xs)
    ]
    faces = []
    for row in range(PROXY_SIZE - 1):
        for col in range(PROXY_SIZE - 1):
            a = row * PROXY_SIZE + col
            b = a + 1
            c = a + PROXY_SIZE + 1
            d = a + PROXY_SIZE
            faces.append((a, b, c, d))
    mesh = bpy.data.meshes.new("TerrainHeightfieldProxy_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    proxy = bpy.data.objects.new("TerrainHeightfieldProxy", mesh)
    bpy.context.collection.objects.link(proxy)
    proxy.data.materials.append(material)
    return proxy


def render_candidates(candidates, source, edge_source, terrain_proxy):
    scene = bpy.context.scene
    camera = bpy.data.objects.get("PREVIEW_Camera")
    if camera is None:
        camera_data = bpy.data.cameras.new("PREVIEW_CameraData")
        camera = bpy.data.objects.new("PREVIEW_Camera", camera_data)
        bpy.context.collection.objects.link(camera)
        camera.data.type = "ORTHO"
    scene.camera = camera
    scene.render.resolution_x = 1600
    scene.render.resolution_y = 1100
    scene.render.resolution_percentage = 100
    source.hide_render = True
    edge_source.hide_render = True
    outputs = []
    views = [
        ("front", (2.6, -3.2, 2.1), (0.0, 0.0, 0.01), 2.9),
        ("top", (0.0, -0.01, 5.0), (0.0, 0.0, 0.0), 2.5),
    ]
    for label, candidate in candidates.items():
        for other in candidates.values():
            other.hide_render = other is not candidate
        for view_name, position, target, ortho_scale in views:
            camera.location = position
            camera.rotation_euler = (
                Vector(target) - camera.location
            ).to_track_quat("-Z", "Y").to_euler()
            camera.data.type = "ORTHO"
            camera.data.ortho_scale = ortho_scale
            output = PREVIEWS / f"ObsidianCitadel_{label}_{view_name}.png"
            scene.render.filepath = str(output)
            bpy.ops.render.render(write_still=True)
            outputs.append(output)
    # Recommended candidate remains visible in the saved Blender handoff.
    for label, candidate in candidates.items():
        candidate.hide_render = label != "RestrainedCollar"
        candidate.hide_viewport = label != "RestrainedCollar"
    terrain_proxy.hide_render = False
    terrain_proxy.hide_viewport = False
    return outputs


def main():
    ensure_dirs()
    remove_generated_objects()
    source = bpy.data.objects.get(SOURCE_NAME)
    if source is None or source.type != "MESH":
        raise RuntimeError(f"Missing source object: {SOURCE_NAME}")

    terrain_material = make_terrain_material()
    edge_source = make_edge_guard_source(source)
    face_distances = [
        footprint_distance(poly.center.x, poly.center.y)
        for poly in edge_source.data.polygons
    ]
    height, mins, maxs = build_heightfield(edge_source, face_distances)
    raw_path, png_path, metadata_path = write_heightmap(height, mins, maxs)
    terrain_proxy = create_heightfield_proxy(
        height, mins, maxs, terrain_material
    )

    candidates = {}
    stats = {}
    for label, margin in OPTIONS:
        candidate = peel_candidate(
            edge_source, face_distances, label, margin
        )
        candidates[label] = candidate
        stats[label] = {
            "margin": margin,
            "vertices": len(candidate.data.vertices),
            "polygons": len(candidate.data.polygons),
            "triangles": triangle_count(candidate),
        }
        export_fbx(
            candidate,
            CANDIDATES / f"ObsidianCitadel_{label}_500KSource.fbx",
        )

    previews = render_candidates(
        candidates, source, edge_source, terrain_proxy
    )
    source.hide_viewport = True
    source.hide_render = True
    edge_source.hide_viewport = True
    edge_source.hide_render = True
    blend_path = OUT / "ObsidianCitadel_TerrainSplit_Candidates.blend"
    bpy.ops.wm.save_as_mainfile(filepath=str(blend_path))

    result.update(
        {
            "blend": str(blend_path),
            "heightmap_raw": str(raw_path),
            "heightmap_png": str(png_path),
            "heightmap_metadata": str(metadata_path),
            "candidate_stats": stats,
            "candidate_fbx": {
                label: str(
                    CANDIDATES
                    / f"ObsidianCitadel_{label}_500KSource.fbx"
                )
                for label, _margin in OPTIONS
            },
            "previews": [str(path) for path in previews],
        }
    )


result = {}
main()
