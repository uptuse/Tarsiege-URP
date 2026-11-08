#!/usr/bin/env -S blender --background --python
"""Segment the current Light legs face-for-face, without adding geometry.

The component library and the edited Light body retain identical authored UV
topology.  UV-loop signatures plus body side therefore provide an exact,
deterministic map from each component back to the current skinned mesh even
after proportion edits changed vertex positions.
"""

import collections
import json
from pathlib import Path

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneTorsoFoundationV1.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneSegmentedLegsV1.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-segmented-legs-v1"

REGIONS = {
    "Thigh_L": 1,
    "Thigh_R": 1,
    "Knee_L": 2,
    "Knee_R": 2,
    "ShinFront_L": 3,
    "ShinFront_R": 3,
    "CalfRear_L": 4,
    "CalfRear_R": 4,
    "Boot_L": 5,
    "Boot_R": 5,
}

ROLE_NAMES = (
    "Base flex",
    "Quad shell",
    "Knee articulation",
    "Front shin shell",
    "Rear calf flex",
    "Boot",
)


def uv_signature(obj, polygon):
    uv_data = obj.data.uv_layers.active.data
    side = 1 if (obj.matrix_world @ polygon.center).x >= 0.0 else -1
    loops = tuple(sorted(
        tuple(round(value, 6) for value in uv_data[index].uv)
        for index in polygon.loop_indices))
    return side, loops


def placeholder_material(name):
    material = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    material.diffuse_color = (.16, .18, .19, 1.0)
    return material


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))

    source = bpy.data.objects["Hunter_LOD0"]
    segmented = source.copy()
    segmented.data = source.data.copy()
    segmented.name = "Hunter_LOD0_SegmentedLegs"
    segmented.data.name = "Hunter_LOD0_SegmentedLegs_Mesh"
    source.users_collection[0].objects.link(segmented)

    segmented.data.materials.clear()
    for role in ROLE_NAMES:
        segmented.data.materials.append(placeholder_material("SEGMENT_ROLE_" + role.replace(" ", "_")))
    for polygon in segmented.data.polygons:
        polygon.material_index = 0

    host_faces = collections.defaultdict(list)
    for polygon in segmented.data.polygons:
        host_faces[uv_signature(segmented, polygon)].append(polygon.index)

    attribute = segmented.data.attributes.get("keystone_leg_region")
    if attribute is None:
        attribute = segmented.data.attributes.new("keystone_leg_region", "INT", "FACE")
    for datum in attribute.data:
        datum.value = 0

    report = {}
    assigned_faces = set()
    for component_name, material_index in REGIONS.items():
        component = bpy.data.objects["CMP_Light_LOD0_" + component_name]
        mapped = []
        ambiguous = 0
        missing = 0
        for polygon in component.data.polygons:
            matches = host_faces.get(uv_signature(component, polygon), ())
            if len(matches) == 1:
                mapped.append(matches[0])
            elif len(matches) > 1:
                ambiguous += 1
            else:
                missing += 1
        if ambiguous or missing or len(mapped) != len(component.data.polygons):
            raise RuntimeError(
                f"Non-exact mapping for {component_name}: "
                f"mapped={len(mapped)} ambiguous={ambiguous} missing={missing}")
        overlap = assigned_faces.intersection(mapped)
        if overlap:
            raise RuntimeError(f"Face overlap while mapping {component_name}: {len(overlap)}")
        assigned_faces.update(mapped)
        for face_index in mapped:
            segmented.data.polygons[face_index].material_index = material_index
            attribute.data[face_index].value = material_index
        report[component_name] = {
            "faces": len(mapped),
            "material_role": ROLE_NAMES[material_index],
            "mapping": "unique UV-loop signature + side",
        }

    segmented["construction"] = "Exact current mesh; face segmentation only"
    segmented["source_body"] = source.name
    segmented["geometry_added"] = False
    segmented["vertices_moved"] = False
    segmented["uvs_preserved"] = True
    segmented["weights_preserved"] = True
    segmented["region_attribute"] = "keystone_leg_region"

    source.hide_render = True
    source.hide_viewport = True
    segmented.hide_render = False
    segmented.hide_viewport = False
    bpy.context.scene["hunter_revision"] = "LightKeystoneSegmentedLegsV1"

    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    metrics = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "segmented_object": segmented.name,
        "source_backup": source.name,
        "regions": report,
        "assigned_leg_faces": len(assigned_faces),
        "host_face_count": len(segmented.data.polygons),
        "geometry_added": False,
        "vertices_moved": False,
        "exact_mapping": True,
        "editable_by_material_slot": True,
        "editable_by_face_attribute": "keystone_leg_region",
    }
    (ARTIFACT_DIR / "metrics.json").write_text(json.dumps(metrics, indent=2, sort_keys=True))
    return metrics


if __name__ == "__main__":
    print("HUNTER_KEYSTONE_SEGMENTED_LEGS_V1", json.dumps(main(), sort_keys=True))
