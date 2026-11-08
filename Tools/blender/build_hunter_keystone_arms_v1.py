#!/usr/bin/env -S blender --background --python
"""Add a conformal Keystone arm set to the accepted Light V3 body."""

import json
from pathlib import Path

import bpy
from mathutils import Vector


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneBeltCrotchV3.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_KeystoneArmsV1.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/keystone-arms-v1"


def ensure_collection(name):
    collection = bpy.data.collections.get(name) or bpy.data.collections.new(name)
    if collection.name not in bpy.context.scene.collection.children:
        bpy.context.scene.collection.children.link(collection)
    collection.hide_render = False
    return collection


def extract_shell(source_name, target_name, collection, predicate,
                  thickness=.0020, bevel_width=.0006):
    source = bpy.data.objects[source_name]
    matrix = source.matrix_world
    normal_matrix = matrix.to_3x3().inverted().transposed()
    chosen = []
    for polygon in source.data.polygons:
        center = matrix @ polygon.center
        normal = (normal_matrix @ polygon.normal).normalized()
        if predicate(center, normal):
            chosen.append(polygon)
    if not chosen:
        raise RuntimeError("No faces selected for " + target_name)

    old_indices = sorted({index for polygon in chosen for index in polygon.vertices})
    remap = {old: new for new, old in enumerate(old_indices)}
    vertices = [tuple(source.data.vertices[index].co) for index in old_indices]
    faces = [tuple(remap[index] for index in polygon.vertices)
             for polygon in chosen]
    mesh = bpy.data.meshes.new(target_name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(target_name, mesh)
    collection.objects.link(obj)
    obj.matrix_world = matrix.copy()
    for polygon in mesh.polygons:
        polygon.use_smooth = True

    # Preserve the donor's exact deformation data on the extracted footprint.
    groups = {}
    for source_group in source.vertex_groups:
        groups[source_group.index] = obj.vertex_groups.new(name=source_group.name)
    for new_index, old_index in enumerate(old_indices):
        for membership in source.data.vertices[old_index].groups:
            groups[membership.group].add(
                [new_index], membership.weight, "REPLACE")
    armature_source = next(
        (modifier for modifier in source.modifiers if modifier.type == "ARMATURE"),
        None)
    if armature_source:
        armature = obj.modifiers.new("Inherited armature", "ARMATURE")
        armature.object = armature_source.object
        armature.use_deform_preserve_volume = (
            armature_source.use_deform_preserve_volume)

    solidify = obj.modifiers.new("Conformal armor thickness", "SOLIDIFY")
    solidify.thickness = thickness
    solidify.offset = 1.0
    solidify.use_even_offset = True
    solidify.use_quality_normals = True
    bevel = obj.modifiers.new("Seated edge rolloff", "BEVEL")
    bevel.width = bevel_width
    bevel.segments = 2
    obj["construction"] = "Exact Light surface footprint with inherited weights"
    obj["source_component"] = source_name
    obj["selected_faces"] = len(chosen)
    obj["host_gap_m"] = 0.0
    return obj


def shoulder_predicate(side):
    def choose(center, normal):
        lateral = side * center.x
        # Broad cap with a restrained lower edge; it follows the existing
        # shoulder curvature and stops before the axillary flex zone.
        lower = 1.385 + .10 * max(0.0, center.y - .035)
        return (
            lateral > .138 and
            center.z > lower and
            (side * normal.x > -.42 or normal.z > .12)
        )
    return choose


def upper_arm_predicate(side):
    def choose(center, normal):
        lateral = side * center.x
        # A single diagonal rail on the front/lateral arm.  Its ends stop well
        # clear of both shoulder and elbow deformation rings.
        centerline = .235 + (1.455 - center.z) * .88
        return (
            1.285 < center.z < 1.445 and
            lateral > centerline - .030 and
            lateral < centerline + .075 and
            (normal.y < -.08 or side * normal.x > .30)
        )
    return choose


def forearm_predicate(side):
    def choose(center, normal):
        lateral = side * center.x
        centerline = .420 + (1.285 - center.z) * .67
        # Long bracer, open on the inner forearm for silhouette and motion.
        return (
            1.085 < center.z < 1.285 and
            lateral > centerline - .045 and
            lateral < centerline + .070 and
            (normal.y < -.04 or side * normal.x > .28)
        )
    return choose


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    collection = ensure_collection("STYLE_01_KEYSTONE_ARMS_V1")
    created = []
    for suffix, side in (("L", 1.0), ("R", -1.0)):
        created.append(extract_shell(
            "CMP_Light_LOD0_Shoulder_" + suffix,
            "STYLE_01_KEYSTONE_ShoulderPlate_" + suffix,
            collection, shoulder_predicate(side), .0022, .0007))
        created.append(extract_shell(
            "CMP_Light_LOD0_UpperArm_" + suffix,
            "STYLE_01_KEYSTONE_UpperArmRail_" + suffix,
            collection, upper_arm_predicate(side), .0018, .00055))
        created.append(extract_shell(
            "CMP_Light_LOD0_Forearm_" + suffix,
            "STYLE_01_KEYSTONE_ForearmBracer_" + suffix,
            collection, forearm_predicate(side), .0020, .00065))

    bpy.context.scene["hunter_revision"] = "LightKeystoneArmsV1"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    report = {
        "source": str(SOURCE),
        "output": str(OUTPUT),
        "objects": [{
            "name": obj.name,
            "source": obj["source_component"],
            "selected_faces": obj["selected_faces"],
            "host_gap_m": obj["host_gap_m"],
        } for obj in created],
        "separate_removable_components": True,
        "weights_inherited": True,
        "v3_body_untouched": True,
    }
    (ARTIFACT_DIR / "metrics.json").write_text(
        json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_KEYSTONE_ARMS_V1", json.dumps(main(), sort_keys=True))
