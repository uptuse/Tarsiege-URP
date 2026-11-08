#!/usr/bin/env -S blender --background --python
"""Build a reversible component library from the current Light armor.

The accepted V12 meshes remain intact and hidden as source backups.  Each LOD
is partitioned face-for-face into semantic, independently removable objects.
No vertex positions, UV coordinates, skin weights, materials, or armature
bindings are intentionally changed.
"""

import collections
import json
from pathlib import Path

import bmesh
import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_PBRGate_OuterThighRoundV12.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_ComponentLibraryV1.blend"
ARTIFACT_DIR = REPO / "Artifacts/reviews/light-armor-component-library-v1"
METRICS = ARTIFACT_DIR / "component_manifest.json"
MANIFEST = ARTIFACT_DIR / "COMPONENT_MANIFEST.md"


ORDER = (
    "Helmet",
    "Chest",
    "Abdomen",
    "Shoulder_L", "Shoulder_R",
    "UpperArm_L", "UpperArm_R",
    "Forearm_L", "Forearm_R",
    "Hand_L", "Hand_R",
    "Pelvis",
    "Thigh_L", "Thigh_R",
    "Knee_L", "Knee_R",
    "ShinFront_L", "ShinFront_R",
    "CalfRear_L", "CalfRear_R",
    "Boot_L", "Boot_R",
)


def ensure_collection(name, parent=None):
    collection = bpy.data.collections.get(name)
    if collection is None:
        collection = bpy.data.collections.new(name)
    if parent is None:
        if collection.name not in bpy.context.scene.collection.children:
            bpy.context.scene.collection.children.link(collection)
    elif collection.name not in parent.children:
        parent.children.link(collection)
    return collection


def face_scores(obj, polygon):
    scores = collections.defaultdict(float)
    for vertex_index in polygon.vertices:
        vertex = obj.data.vertices[vertex_index]
        for assignment in vertex.groups:
            name = obj.vertex_groups[assignment.group].name
            if name.startswith(("hand.", "c_index", "c_middle", "c_pinky", "c_ring", "c_thumb")):
                category = "hand"
            elif name.startswith("forearm_"):
                category = "forearm"
            elif name.startswith(("arm_", "shoulder.")):
                category = "arm"
            elif name.startswith(("head.", "neck.", "c_subneck")):
                category = "head"
            elif name.startswith(("foot.", "toes_")):
                category = "boot"
            elif name.startswith("thigh_"):
                category = "thigh"
            elif name.startswith("leg_"):
                category = "leg"
            else:
                category = "torso"
            scores[category] += assignment.weight
    return scores


def classify_face(obj, polygon):
    center = obj.matrix_world @ polygon.center
    scores = face_scores(obj, polygon)
    major = max(scores, key=scores.get)
    side = "L" if center.x >= 0.0 else "R"

    if major == "head":
        return "Helmet"
    if major == "hand":
        return "Hand_" + side
    if major == "forearm":
        return "Forearm_" + side
    if major == "arm":
        shoulder_weight = 0.0
        for vertex_index in polygon.vertices:
            for assignment in obj.data.vertices[vertex_index].groups:
                if obj.vertex_groups[assignment.group].name.startswith("shoulder."):
                    shoulder_weight += assignment.weight
        return ("Shoulder_" if shoulder_weight > 0.80 else "UpperArm_") + side
    if major == "boot":
        return "Boot_" + side
    if major == "thigh":
        return ("Knee_" if center.z < 0.60 else "Thigh_") + side
    if major == "leg":
        if center.z > 0.49:
            return "Knee_" + side
        if center.z < 0.18:
            return "Boot_" + side
        return ("ShinFront_" if center.y < 0.015 else "CalfRear_") + side
    if center.z >= 1.24:
        return "Chest"
    if center.z >= 0.99:
        return "Abdomen"
    return "Pelvis"


def uv_face_islands(obj):
    """Return face islands bounded by authored UV seams."""
    mesh = obj.data
    uv_data = mesh.uv_layers.active.data
    edge_faces = collections.defaultdict(list)
    for polygon in mesh.polygons:
        loops = list(polygon.loop_indices)
        for offset, loop_index in enumerate(loops):
            next_loop_index = loops[(offset + 1) % len(loops)]
            vertex_a = mesh.loops[loop_index].vertex_index
            vertex_b = mesh.loops[next_loop_index].vertex_index
            edge_index = mesh.loops[loop_index].edge_index
            edge_faces[edge_index].append((polygon.index, {
                vertex_a: uv_data[loop_index].uv.copy(),
                vertex_b: uv_data[next_loop_index].uv.copy(),
            }))

    adjacency = [set() for unused in mesh.polygons]
    for records in edge_faces.values():
        if len(records) != 2:
            continue
        (face_a, uv_a), (face_b, uv_b) = records
        common = set(uv_a) & set(uv_b)
        if len(common) != 2:
            continue
        if all((uv_a[vertex] - uv_b[vertex]).length < 1e-5 for vertex in common):
            adjacency[face_a].add(face_b)
            adjacency[face_b].add(face_a)

    remaining = set(range(len(mesh.polygons)))
    islands = []
    while remaining:
        seed = remaining.pop()
        stack = [seed]
        island = {seed}
        while stack:
            face = stack.pop()
            linked = adjacency[face] & remaining
            remaining.difference_update(linked)
            island.update(linked)
            stack.extend(linked)
        islands.append(island)
    return islands


def isolate_faces(source, face_indices, name, collection):
    component = source.copy()
    component.data = source.data.copy()
    component.name = name
    component.data.name = name + "_Mesh"
    collection.objects.link(component)

    bm = bmesh.new()
    bm.from_mesh(component.data)
    bm.faces.ensure_lookup_table()
    keep = set(face_indices)
    remove = [face for face in bm.faces if face.index not in keep]
    bmesh.ops.delete(bm, geom=remove, context="FACES")
    bm.to_mesh(component.data)
    bm.free()
    component.data.update()
    return component


def build_manifest_markdown(report):
    lines = [
        "# Light Armor Component Library V1",
        "",
        "**Blender source:**",
        "`Tools/blender/generated/hunter/SK_Hunter_Light_ComponentLibraryV1.blend`",
        "",
        "The accepted V12 full-body meshes are retained, hidden, and untouched in",
        "`00_INTACT_SOURCE`. Component objects are independently removable and",
        "retain their original UVs, vertex groups, materials, and armature modifier.",
        "",
        "## Components",
        "",
        "| Component | LOD0 faces | LOD1 faces | LOD2 faces |",
        "|---|---:|---:|---:|",
    ]
    for category in ORDER:
        counts = [report["lods"]["LOD%d" % lod]["components"].get(category, {}).get("faces", 0)
                  for lod in range(3)]
        lines.append("| `%s` | %d | %d | %d |" % (category, *counts))
    lines += [
        "",
        "## Replacement workflow",
        "",
        "1. Duplicate the library file before experimentation.",
        "2. Hide or delete only the component being replaced.",
        "3. Fit donor geometry to the exposed boundary; do not edit the intact source.",
        "4. Transfer weights from the corresponding Light component.",
        "5. Review neutral and posed silhouettes before any Unity import.",
        "",
        "Medium geometry is an authorized donor for later shrink-wrapped upper-body styles.",
        "No component-library candidate has been imported into Unity.",
    ]
    return "\n".join(lines) + "\n"


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))

    root_collection = ensure_collection("LIGHT_COMPONENT_LIBRARY_V1")
    intact_collection = ensure_collection("00_INTACT_SOURCE", root_collection)
    lod_collections = {
        lod: ensure_collection("%02d_LOD%d_COMPONENTS" % (lod + 1, lod), root_collection)
        for lod in range(3)
    }

    report = {"source": str(SOURCE), "output": str(OUTPUT), "lods": {}}
    for lod in range(3):
        source = bpy.data.objects["Hunter_LOD%d" % lod]
        if intact_collection.objects.get(source.name) is None:
            intact_collection.objects.link(source)
        source.hide_render = True
        source.hide_viewport = True

        partition = collections.defaultdict(list)
        islands = uv_face_islands(source)
        for island in islands:
            torso_faces = []
            for face_index in island:
                polygon = source.data.polygons[face_index]
                major = max(face_scores(source, polygon), key=face_scores(source, polygon).get)
                if major == "torso":
                    raw_category = classify_face(source, polygon)
                    if raw_category == "Pelvis":
                        partition[raw_category].append(face_index)
                    else:
                        torso_faces.append(face_index)
                else:
                    # Bone-driven limb boundaries already follow articulation
                    # and stay face-exact.  Do not let a large UV island swallow
                    # a shoulder, pelvis, shin, or boot component.
                    partition[classify_face(source, polygon)].append(face_index)
            if torso_faces:
                votes = collections.Counter(
                    classify_face(source, source.data.polygons[face_index])
                    for face_index in torso_faces)
                category = sorted(
                    votes.items(), key=lambda item: (-item[1], ORDER.index(item[0])))[0][0]
                # Only the torso's chest/abdomen/pelvis cuts are promoted to
                # complete authored panel islands; this removes saw-tooth seams.
                partition[category].extend(torso_faces)

        lod_report = {
            "source_faces": len(source.data.polygons),
            "authored_uv_islands": len(islands),
            "components": {},
        }
        for category in ORDER:
            indices = partition.get(category, [])
            if not indices:
                continue
            name = "CMP_Light_LOD%d_%s" % (lod, category)
            component = isolate_faces(source, indices, name, lod_collections[lod])
            component.hide_render = lod != 0
            component.hide_viewport = lod != 0
            component["component_category"] = category
            component["source_revision"] = "OuterThighRoundV12"
            lod_report["components"][category] = {
                "object": name,
                "faces": len(component.data.polygons),
                "vertices": len(component.data.vertices),
                "unweighted_vertices": sum(1 for vertex in component.data.vertices if not vertex.groups),
            }
        lod_report["component_face_sum"] = sum(
            record["faces"] for record in lod_report["components"].values())
        lod_report["partition_exact"] = (
            lod_report["component_face_sum"] == lod_report["source_faces"])
        report["lods"]["LOD%d" % lod] = lod_report

    bpy.context.scene["hunter_revision"] = "LightComponentLibraryV1"
    bpy.context.scene["component_library_partition_exact"] = all(
        record["partition_exact"] for record in report["lods"].values())
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    METRICS.write_text(json.dumps(report, indent=2, sort_keys=True))
    MANIFEST.write_text(build_manifest_markdown(report))
    return report


if __name__ == "__main__":
    print("HUNTER_LIGHT_COMPONENT_LIBRARY_V1", json.dumps(main(), sort_keys=True))
