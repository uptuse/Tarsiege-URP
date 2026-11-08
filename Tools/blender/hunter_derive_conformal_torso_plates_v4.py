"""Replace marked torso pillow meshes with shells derived from the body surface."""

from pathlib import Path

import bpy
from mathutils import Matrix, Vector


REPO = Path("/Users/koshy/Tarsiege-URP")
OUT_BLEND = REPO / "Tools/blender/generated/hunter/SK_Kite_Roamer80_UpperUnified_DerivedTorsoV4.blend"
OUT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/roamer80-derived-torso-v4"
BODY_NAME = "HunterOriginalHead_Body"
RIG_NAME = "root"

# Bounds follow the approved silhouettes of the four marked pieces, but the
# actual surface, curvature, normals and skin weights come from the body.
REGIONS = {
    "HunterParity_Plate_Chest_L": (0.020, 0.245, 1.315, 1.465, Vector((0.0, -1.0, 0.0))),
    "HunterParity_Plate_Chest_R": (-0.245, -0.020, 1.315, 1.465, Vector((0.0, -1.0, 0.0))),
    "HunterParity_Plate_Rib_L": (0.030, 0.160, 1.205, 1.315, Vector((0.30, -1.0, 0.0)).normalized()),
    "HunterParity_Plate_Rib_R": (-0.160, -0.030, 1.205, 1.315, Vector((-0.30, -1.0, 0.0)).normalized()),
}
OUTER_OFFSET_LOCAL = 0.35  # centimeters under the shared root = 3.5 mm world


body = bpy.data.objects[BODY_NAME]
rig = bpy.data.objects[RIG_NAME]
normal_matrix = body.matrix_world.to_3x3().inverted().transposed()
source_uv = body.data.uv_layers.active
plate_material = body.data.materials[0]

archive = bpy.data.collections.get("Hunter_Conform_Archive")
if archive is None:
    archive = bpy.data.collections.new("Hunter_Conform_Archive")
    bpy.context.scene.collection.children.link(archive)


def archive_original(name):
    original = bpy.data.objects[name]
    for collection in list(original.users_collection):
        collection.objects.unlink(original)
    archive.objects.link(original)
    original.name = f"{name}_PreDerivedArchive"
    original.hide_render = True
    original.hide_viewport = True
    original["archive_role"] = "Superseded non-conformal pillow plate"


def create_body_derived_plate(name, region):
    xmin, xmax, zmin, zmax, outward = region
    selected = []
    for polygon in body.data.polygons:
        center = body.matrix_world @ polygon.center
        normal = (normal_matrix @ polygon.normal).normalized()
        if xmin <= center.x <= xmax and zmin <= center.z <= zmax and normal.dot(outward) > 0.18:
            selected.append(polygon)
    if not selected:
        raise RuntimeError(f"No body faces selected for {name}")

    source_indices = sorted({index for polygon in selected for index in polygon.vertices})
    remap = {source: target for target, source in enumerate(source_indices)}
    vertices = []
    for source_index in source_indices:
        vertex = body.data.vertices[source_index]
        vertices.append(vertex.co + vertex.normal.normalized() * OUTER_OFFSET_LOCAL)
    faces = [tuple(remap[index] for index in polygon.vertices) for polygon in selected]

    mesh = bpy.data.meshes.new(f"{name}_BodyDerivedMesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    plate = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(plate)
    plate.parent = body.parent
    plate.matrix_parent_inverse = body.matrix_parent_inverse.copy()
    plate.matrix_basis = body.matrix_basis.copy()

    # Preserve the body UV map so the approved PBR/etching detail stays aligned.
    if source_uv is not None:
        target_uv = mesh.uv_layers.new(name=source_uv.name)
        for target_polygon, source_polygon in zip(mesh.polygons, selected):
            for target_loop, source_loop_index in zip(target_polygon.loop_indices, source_polygon.loop_indices):
                target_uv.data[target_loop].uv = source_uv.data[source_loop_index].uv

    mesh.materials.append(plate_material)
    for polygon in mesh.polygons:
        polygon.use_smooth = True

    # Copy source body weights vertex-for-vertex, then use the same single rig.
    target_groups = {group.index: plate.vertex_groups.new(name=group.name) for group in body.vertex_groups}
    for target_index, source_index in enumerate(source_indices):
        for membership in body.data.vertices[source_index].groups:
            target_groups[membership.group].add([target_index], membership.weight, "REPLACE")
    armature = plate.modifiers.new("Kite shared rig", "ARMATURE")
    armature.object = rig
    solidify = plate.modifiers.new("Derived plate thickness", "SOLIDIFY")
    solidify.thickness = 0.20  # 2 mm world, directed inward
    solidify.offset = -1.0
    solidify.use_even_offset = True
    bevel = plate.modifiers.new("Derived plate edge roll", "BEVEL")
    bevel.width = 0.06  # 0.6 mm world
    bevel.segments = 2

    plate["construction"] = "Body-derived conformal shell"
    plate["outer_offset_mm"] = 3.5
    plate["thickness_mm"] = 2.0
    plate["source_face_count"] = len(selected)
    return plate, len(selected), len(vertices)


report = {}
for name, region in REGIONS.items():
    archive_original(name)
    _plate, face_count, vertex_count = create_body_derived_plate(name, region)
    report[name] = {"faces": face_count, "vertices": vertex_count, "outer_offset_mm": 3.5, "thickness_mm": 2.0}


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


scene = bpy.context.scene
camera = bpy.data.objects["HybridReviewCamera"]
scene.camera = camera
scene.render.engine = "BLENDER_EEVEE"
scene.render.image_settings.file_format = "PNG"
scene.render.resolution_percentage = 100
OUT_DIR.mkdir(parents=True, exist_ok=True)
OUT_BLEND.parent.mkdir(parents=True, exist_ok=True)

views = {
    "front": ((0.0, -3.4, 0.82), (0.0, 0.0, 0.82), 1.86, (760, 980)),
    "threequarter": ((2.1, -3.0, 0.83), (0.0, 0.0, 0.83), 1.88, (760, 980)),
    "side": ((3.6, 0.0, 0.83), (0.0, 0.0, 0.83), 1.88, (760, 980)),
    "back": ((0.0, 3.4, 0.82), (0.0, 0.0, 0.82), 1.86, (760, 980)),
    "torso_front": ((0.0, -2.7, 1.34), (0.0, 0.0, 1.34), 0.82, (900, 900)),
    "torso_threequarter": ((1.75, -2.45, 1.34), (0.0, 0.0, 1.34), 0.84, (900, 900)),
    "torso_side": ((2.8, 0.0, 1.34), (0.0, 0.0, 1.34), 0.84, (900, 900)),
}
for name, (location, target, scale, resolution) in views.items():
    camera.location = location
    camera.data.ortho_scale = scale
    look_at(camera, target)
    scene.render.resolution_x, scene.render.resolution_y = resolution
    scene.render.filepath = str(OUT_DIR / f"{name}.png")
    bpy.ops.render.render(write_still=True)

bpy.ops.wm.save_as_mainfile(filepath=str(OUT_BLEND))
result = {"output_blend": str(OUT_BLEND), "render_dir": str(OUT_DIR), "derived_plate_report": report}
