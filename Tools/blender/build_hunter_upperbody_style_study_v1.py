#!/usr/bin/env -S blender --background --python
"""Create ten restrained Medium-family upper-body studies for the Light armor.

Each direction uses real OFFICIAL_Medium surface components.  The donor
footprints are proportionally fitted, shrink-wrapped to the accepted Light V12
body, and given only a thin live shell.  The Light component library and its
intact source remain unchanged.
"""

import json
from pathlib import Path

import bmesh
import bpy
from mathutils import Matrix
from mathutils.bvhtree import BVHTree


REPO = Path("/Users/koshy/Tarsiege-URP")
SOURCE = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_ComponentLibraryV1.blend"
DONOR = REPO / "Tools/blender/generated/official-armor/OFFICIAL_Medium.blend"
OUTPUT = REPO / "Tools/blender/generated/hunter/SK_Hunter_Light_UpperBodyStyleStudyV1.blend"
ARTIFACT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/upperbody-style-study-v1"
METRICS = ARTIFACT_DIR / "metrics.json"


DONORS = {
    "C": "MEDIUM_01_ChestPlate",
    "SL": "MEDIUM_02_SideShell_L",
    "SR": "MEDIUM_03_SideShell_R",
    "IL": "MEDIUM_04_SideShell_L",
    "IR": "MEDIUM_05_SideShell_R",
    "AL": "MEDIUM_08_AbdomenShell_L",
    "AR": "MEDIUM_09_AbdomenShell_R",
    "SHL": "MEDIUM_06_ShoulderShell_L",
    "SHR": "MEDIUM_07_ShoulderShell_R",
}


# key, sx, sy, sz, dz, thickness.  Every direction is intentionally symmetric.
STYLES = (
    ("01_keystone", (
        ("C", .68, .90, .62, .015, .0032),
        ("AL", .65, .90, .70, -.005, .0028), ("AR", .65, .90, .70, -.005, .0028),
    )),
    ("02_rib_sweep", (
        ("SL", .52, .90, .72, -.010, .0028), ("SR", .52, .90, .72, -.010, .0028),
        ("AL", .58, .90, .62, -.010, .0026), ("AR", .58, .90, .62, -.010, .0026),
    )),
    ("03_compact_cuirass", (
        ("C", .58, .90, .55, .020, .0030),
        ("SL", .48, .90, .60, -.015, .0025), ("SR", .48, .90, .60, -.015, .0025),
    )),
    ("04_double_rib", (
        ("SL", .56, .90, .72, -.005, .0026), ("SR", .56, .90, .72, -.005, .0026),
        ("IL", .42, .90, .50, -.025, .0023), ("IR", .42, .90, .50, -.025, .0023),
    )),
    ("05_shoulder_bridge", (
        ("C", .62, .90, .50, .040, .0028),
        ("SHL", .58, .90, .58, -.005, .0028), ("SHR", .58, .90, .58, -.005, .0028),
    )),
    ("06_abdominal_spine", (
        ("C", .42, .90, .42, .045, .0025),
        ("AL", .78, .90, .86, -.005, .0032), ("AR", .78, .90, .86, -.005, .0032),
    )),
    ("07_high_mantle", (
        ("SL", .52, .90, .52, .045, .0025), ("SR", .52, .90, .52, .045, .0025),
        ("SHL", .52, .90, .52, .015, .0027), ("SHR", .52, .90, .52, .015, .0027),
    )),
    ("08_low_bastion", (
        ("C", .56, .90, .52, -.025, .0028),
        ("IL", .50, .90, .48, -.050, .0025), ("IR", .50, .90, .48, -.050, .0025),
        ("AL", .60, .90, .64, -.025, .0026), ("AR", .60, .90, .64, -.025, .0026),
    )),
    ("09_three_tier", (
        ("C", .60, .90, .52, .030, .0027),
        ("IL", .46, .90, .46, -.005, .0023), ("IR", .46, .90, .46, -.005, .0023),
        ("AL", .58, .90, .58, -.030, .0024), ("AR", .58, .90, .58, -.030, .0024),
    )),
    ("10_family_full", (
        ("C", .64, .90, .58, .025, .0030),
        ("SL", .52, .90, .58, .000, .0024), ("SR", .52, .90, .58, .000, .0024),
        ("IL", .40, .90, .42, -.025, .0022), ("IR", .40, .90, .42, -.025, .0022),
        ("AL", .62, .90, .62, -.020, .0025), ("AR", .62, .90, .62, -.020, .0025),
        ("SHL", .48, .90, .46, .005, .0025), ("SHR", .48, .90, .46, .005, .0025),
    )),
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


def load_donors():
    with bpy.data.libraries.load(str(DONOR), link=False) as (source, target):
        target.objects = [name for name in DONORS.values() if name in source.objects]
    loaded = {obj.name: obj for obj in target.objects if obj is not None}
    missing = sorted(set(DONORS.values()) - set(loaded))
    if missing:
        raise RuntimeError("Missing Medium donor objects: " + ", ".join(missing))
    return {key: loaded[name] for key, name in DONORS.items()}


def evaluated_world_vertices(obj):
    world = obj.matrix_world.copy()
    return [world @ vertex.co for vertex in obj.data.vertices]


def make_conform_target(name, sources, collection):
    vertices = []
    faces = []
    for source in sources:
        offset = len(vertices)
        world = source.matrix_world
        vertices.extend(tuple(world @ vertex.co) for vertex in source.data.vertices)
        faces.extend(tuple(offset + index for index in polygon.vertices)
                     for polygon in source.data.polygons)
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    target = bpy.data.objects.new(name, mesh)
    collection.objects.link(target)
    target.hide_render = True
    target.hide_viewport = True
    return target


def fit_instance(source, target_body, collection, style_name, index, settings):
    key, sx, sy, sz, dz, thickness = settings
    instance = source.copy()
    instance.data = source.data.copy()
    instance.name = "STYLE_%s_%02d_%s" % (style_name.upper(), index, key)
    instance.data.name = instance.name + "_Mesh"
    collection.objects.link(instance)

    for modifier in list(instance.modifiers):
        instance.modifiers.remove(modifier)
    instance.parent = None
    instance.matrix_world = Matrix.Identity(4)

    source_points = [vertex.co * 0.01 for vertex in instance.data.vertices]
    minimum = [min(point[axis] for point in source_points) for axis in range(3)]
    maximum = [max(point[axis] for point in source_points) for axis in range(3)]
    center = [(minimum[axis] + maximum[axis]) * 0.5 for axis in range(3)]
    mapped_center = (
        center[0] * 0.88,
        center[1] * 0.82,
        1.240 + (center[2] - 1.240) * 0.93,
    )

    # Bring Medium proportions into the Light envelope before conforming.
    for vertex in instance.data.vertices:
        # Official Medium geometry is authored in centimetres beneath a 0.01
        # rig scale.  Appending only the mesh object omits that parent scale.
        point = vertex.co * 0.01
        point.x = mapped_center[0] + (point.x - center[0]) * sx
        point.y = mapped_center[1] + (point.y - center[1]) * sy
        point.z = mapped_center[2] + (point.z - center[2]) * sz + dz
        vertex.co = point
    instance.data.update()

    shrink = instance.modifiers.new("Light host conform", "SHRINKWRAP")
    shrink.target = target_body
    shrink.wrap_method = "NEAREST_SURFACEPOINT"
    shrink.wrap_mode = "OUTSIDE_SURFACE"
    shrink.offset = 0.0008
    bpy.context.view_layer.objects.active = instance
    instance.select_set(True)
    bpy.ops.object.modifier_apply(modifier=shrink.name)
    instance.select_set(False)

    bm = bmesh.new()
    bm.from_mesh(instance.data)
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    bm.to_mesh(instance.data)
    bm.free()
    for polygon in instance.data.polygons:
        polygon.use_smooth = True
    instance.data.update()

    solidify = instance.modifiers.new("Family shell thickness", "SOLIDIFY")
    solidify.thickness = thickness
    solidify.offset = 1.0
    solidify.use_even_offset = True
    bevel = instance.modifiers.new("Family edge softness", "BEVEL")
    bevel.width = min(0.0012, thickness * 0.24)
    bevel.segments = 2
    instance["donor_source"] = source.name
    instance["fit_method"] = "Medium footprint prefit + nearest-surface shrinkwrap"
    instance["host_offset_m"] = 0.0008
    return instance


def nearest_gap_metrics(obj, target_bvh):
    points = evaluated_world_vertices(obj)
    distances = []
    for point in points:
        hit = target_bvh.find_nearest(point)
        if hit is not None:
            distances.append((point - hit[0]).length)
    return {
        "vertices": len(points),
        "mean_surface_distance_m": sum(distances) / len(distances) if distances else None,
        "max_surface_distance_m": max(distances) if distances else None,
    }


def main():
    if Path(bpy.data.filepath).resolve() != SOURCE.resolve():
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))

    intact_target = bpy.data.objects["Hunter_LOD0"]
    root = ensure_collection("LIGHT_UPPERBODY_STYLE_STUDY_V1")
    donor_source_collection = ensure_collection("00_MEDIUM_DONOR_SOURCE", root)
    # The intact Light mesh is likewise authored in centimetres.  Its parent
    # inverse hides the rig's 0.01 scale in object.matrix_world, so create a
    # dedicated, modifier-free metre-space conform target.
    target = intact_target.copy()
    target.data = intact_target.data.copy()
    target.name = "LightV12_ConformTarget"
    target.data.name = "LightV12_ConformTarget_Mesh"
    target.parent = None
    target.matrix_world = Matrix.Scale(0.01, 4)
    for modifier in list(target.modifiers):
        target.modifiers.remove(modifier)
    target.hide_render = True
    target.hide_viewport = True
    donor_source_collection.objects.link(target)
    torso_target = make_conform_target(
        "LightV12_TorsoConformTarget",
        [bpy.data.objects["CMP_Light_LOD0_Chest"],
         bpy.data.objects["CMP_Light_LOD0_Abdomen"]],
        donor_source_collection)
    chest_target = make_conform_target(
        "LightV12_ChestConformTarget",
        [bpy.data.objects["CMP_Light_LOD0_Chest"]], donor_source_collection)
    abdomen_target = make_conform_target(
        "LightV12_AbdomenConformTarget",
        [bpy.data.objects["CMP_Light_LOD0_Abdomen"]], donor_source_collection)
    shoulder_negative_target = make_conform_target(
        "LightV12_ShoulderNegativeConformTarget",
        [bpy.data.objects["CMP_Light_LOD0_Shoulder_R"]], donor_source_collection)
    shoulder_positive_target = make_conform_target(
        "LightV12_ShoulderPositiveConformTarget",
        [bpy.data.objects["CMP_Light_LOD0_Shoulder_L"]], donor_source_collection)
    fit_targets = {
        "C": chest_target,
        "SL": torso_target, "SR": torso_target,
        "IL": torso_target, "IR": torso_target,
        "AL": abdomen_target, "AR": abdomen_target,
        "SHL": shoulder_negative_target, "SHR": shoulder_positive_target,
    }
    target_points = [torso_target.matrix_world @ vertex.co for vertex in torso_target.data.vertices]
    target_faces = [tuple(polygon.vertices) for polygon in torso_target.data.polygons]
    target_bvh = BVHTree.FromPolygons(target_points, target_faces)

    donors = load_donors()
    for donor in donors.values():
        donor_source_collection.objects.link(donor)
        donor.hide_render = True
        donor.hide_viewport = True

    report = {
        "source": str(SOURCE),
        "donor": str(DONOR),
        "output": str(OUTPUT),
        "intent": "slight Light tweaks using Medium/Heavy family construction language",
        "styles": {},
    }
    for style_name, pieces in STYLES:
        collection = ensure_collection("STYLE_" + style_name.upper(), root)
        collection.hide_render = style_name != STYLES[0][0]
        style_report = {"pieces": []}
        for index, settings in enumerate(pieces, start=1):
            key = settings[0]
            instance = fit_instance(
                donors[key], fit_targets[key], collection, style_name, index, settings)
            metrics = nearest_gap_metrics(instance, target_bvh)
            metrics.update({
                "object": instance.name,
                "donor_key": key,
                "scale_xyz": settings[1:4],
                "z_offset_m": settings[4],
                "thickness_m": settings[5],
            })
            style_report["pieces"].append(metrics)
        style_report["piece_count"] = len(style_report["pieces"])
        style_report["max_host_distance_m"] = max(
            piece["max_surface_distance_m"] for piece in style_report["pieces"])
        report["styles"][style_name] = style_report

    bpy.context.scene["hunter_revision"] = "LightUpperBodyStyleStudyV1"
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    ARTIFACT_DIR.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT))
    METRICS.write_text(json.dumps(report, indent=2, sort_keys=True))
    return report


if __name__ == "__main__":
    print("HUNTER_UPPERBODY_STYLE_STUDY_V1", json.dumps(main(), sort_keys=True))
