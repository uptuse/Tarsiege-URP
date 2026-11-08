#!/usr/bin/env -S blender --background --python
"""Build finalists 01 and 10 as exact face-derived Light torso shells.

Unlike the earlier sampled grids, these shells duplicate the accepted Light
torso's own front-facing polygons inside an authored footprint.  Each vertex is
then moved outward along its original surface normal.  The result cannot cross
or disappear into the host between samples because its topology is the host.
"""

import json
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_ComponentLibraryV1.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_UpperBodyFinalistsV4.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/upperbody-finalists-v4"


def ensure_collection(name, parent=None):
    collection = bpy.data.collections.get(name) or bpy.data.collections.new(name)
    if parent is None:
        if collection.name not in bpy.context.scene.collection.children:
            bpy.context.scene.collection.children.link(collection)
    elif collection.name not in parent.children:
        parent.children.link(collection)
    collection.hide_render = False
    return collection


def interpolate(z, rows):
    if z < rows[0][0] or z > rows[-1][0]:
        return None
    for first, second in zip(rows, rows[1:]):
        if first[0] <= z <= second[0]:
            span = second[0] - first[0]
            t = 0.0 if span == 0.0 else (z - first[0]) / span
            return tuple(first[i] + (second[i] - first[i]) * t
                         for i in range(1, len(first)))
    return tuple(rows[-1][1:])


def face_shell(name, source_name, rows, mode, collection, offset, thickness,
               side_sign=0):
    source = bpy.data.objects[source_name]
    matrix = source.matrix_world
    normal_matrix = matrix.to_3x3().inverted().transposed()
    selected = []
    for polygon in source.data.polygons:
        center = matrix @ polygon.center
        normal = (normal_matrix @ polygon.normal).normalized()
        if normal.y >= -0.15:
            continue
        bounds = interpolate(center.z, rows)
        if bounds is None:
            continue
        if mode == "central":
            keep = abs(center.x) <= bounds[0]
        else:
            inner, outer = bounds
            keep = inner <= abs(center.x) <= outer
            if side_sign:
                keep = keep and center.x * side_sign > 0.0
        if keep:
            selected.append(polygon)
    if not selected:
        raise RuntimeError("Empty footprint for " + name)

    used = sorted({index for polygon in selected for index in polygon.vertices})
    remap = {old: new for new, old in enumerate(used)}
    vertices = []
    for old in used:
        vertex = source.data.vertices[old]
        position = matrix @ vertex.co
        normal = (normal_matrix @ vertex.normal).normalized()
        vertices.append(tuple(position + normal * offset))
    faces = [tuple(remap[index] for index in polygon.vertices)
             for polygon in selected]

    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    for polygon in mesh.polygons:
        polygon.use_smooth = True
    solidify = obj.modifiers.new("Exact host-derived thickness", "SOLIDIFY")
    solidify.thickness = thickness
    solidify.offset = 1.0
    solidify.use_even_offset = True
    obj["construction"] = "Exact Light component faces offset along source normals"
    obj["source_component"] = source_name
    obj["host_offset_m"] = offset
    obj["selected_face_count"] = len(selected)
    return obj


def central(style, label, source, rows, collection, offset, thickness):
    return [face_shell("STYLE_%s_%s" % (style.upper(), label), source,
                       rows, "central", collection, offset, thickness)]


def sides(style, label, source, rows, collection, offset, thickness):
    return [
        face_shell("STYLE_%s_%s_L" % (style.upper(), label), source,
                   rows, "side", collection, offset, thickness, 1),
        face_shell("STYLE_%s_%s_R" % (style.upper(), label), source,
                   rows, "side", collection, offset, thickness, -1),
    ]


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    root = ensure_collection("LIGHT_UPPERBODY_FINALISTS_V4")
    made = {}

    style = "01_keystone"
    group = ensure_collection("STYLE_01_KEYSTONE", root)
    objects = []
    objects += central(style, "ChestKeystone", "CMP_Light_LOD0_Chest",
                       [(1.29, .095), (1.34, .160),
                        (1.42, .165), (1.475, .115)],
                       group, .0018, .0032)
    objects += central(style, "AbdomenKey", "CMP_Light_LOD0_Abdomen",
                       [(1.08, .045), (1.15, .070),
                        (1.23, .075), (1.27, .050)],
                       group, .0017, .0026)
    made[style] = objects

    style = "10_family_full"
    group = ensure_collection("STYLE_10_FAMILY_FULL", root)
    objects = []
    objects += central(style, "FamilyChest", "CMP_Light_LOD0_Chest",
                       [(1.30, .070), (1.35, .125),
                        (1.43, .145), (1.475, .100)],
                       group, .0022, .0030)
    objects += sides(style, "FamilyRibs", "CMP_Light_LOD0_Chest",
                     [(1.25, .070, .140), (1.31, .080, .150),
                      (1.36, .130, .165), (1.43, .148, .166)],
                     group, .0016, .0026)
    objects += central(style, "FamilyAbdomen", "CMP_Light_LOD0_Abdomen",
                       [(1.06, .035), (1.13, .065),
                        (1.21, .075), (1.27, .050)],
                       group, .0020, .0026)
    objects += sides(style, "FamilyWaist", "CMP_Light_LOD0_Abdomen",
                     [(1.04, .070, .105), (1.11, .080, .135),
                      (1.19, .090, .145)],
                     group, .0015, .0024)
    made[style] = objects

    for collection in bpy.data.collections:
        if collection.name.startswith("STYLE_"):
            collection.hide_render = False
    bpy.context.scene["hunter_revision"] = "LightUpperBodyFinalistsV4FaceDerived"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "method": "exact host-face derivation with source-normal offset",
        "styles": {
            style: [{"name": obj.name,
                     "faces": obj["selected_face_count"],
                     "offset_m": obj["host_offset_m"]}
                    for obj in objects]
            for style, objects in made.items()
        },
    }
    (ARTIFACT_DIR / "metrics.json").write_text(
        json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_UPPERBODY_FINALISTS_V4", json.dumps(main(), sort_keys=True))
