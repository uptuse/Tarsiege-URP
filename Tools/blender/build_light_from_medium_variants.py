"""Build five rigged Light candidates from the segmented official Medium armor.

Run inside the primary Blender MCP session. The source file is never saved over;
all authored data is written to a new master .blend and five candidate FBXs.
"""

import json
import math
import os
import shutil

import bpy
import bmesh
from mathutils import Vector


ROOT = "/Users/koshy/Tarsiege-URP"
SOURCE = os.path.join(
    ROOT, "Tools/blender/generated/official-armor/OFFICIAL_Medium.blend")
HUNTER_HEAD_SOURCE = os.path.join(
    ROOT, "Tools/blender/generated/hunter/SK_Hunter_OriginalTarget_TrueHead.blend")
HUNTER_HEAD_OBJECT = "HunterOriginalSource_Helmet"
WORK_DIR = os.path.join(ROOT, "Tools/blender/generated/light-from-medium")
ASSET_DIR = os.path.join(
    ROOT, "Assets/Meshes/Character/Candidates/LightFromMedium")
ARTIFACT_DIR = os.path.join(
    ROOT, "Artifacts/concepts/light-from-medium")
MASTER = os.path.join(WORK_DIR, "LIGHT_FROM_MEDIUM_5_VARIANTS.blend")
EXTRA_SKINNY_PASS = .95
BASELINE_MAP_DIR = os.path.join(
    ROOT, "Assets/Resources/Textures/Character/TeamArmor/LightFromMediumBaseline")
TACTICAL_TEXTURE_DIR = os.path.join(
    ROOT, "Assets/FaxLab3D/SciFiRobotCharactersPack/Textures")
TEAM_TEXTURE_DIR = os.path.join(
    ROOT, "Assets/Resources/Textures/Character/TeamArmor")
BASELINE_MAPS = {
    "T_Tactical_BaseColor_GalePaint.png": "T_LFM_Baseline_BaseColor_Gale.png",
    "T_Tactical_RoughMetAO.png": "T_LFM_Baseline_RoughMetAO.png",
    "T_Tactical_NormalGL.png": "T_LFM_Baseline_NormalGL.png",
    "T_Tactical_Emissive.png": "T_LFM_Baseline_Emissive.png",
}
HEAD_BASELINE_MAPS = {
    "T_Tactical_BaseColor_GalePaint.png": "T_LFM_HeadBaseline_BaseColor_Gale.png",
    "T_Tactical_RoughMetAO.png": "T_LFM_HeadBaseline_RoughMetAO.png",
    "T_Tactical_NormalGL.png": "T_LFM_HeadBaseline_NormalGL.png",
    "T_Tactical_Emissive.png": "T_LFM_HeadBaseline_Emissive.png",
}
HUNTER_HEAD_GREEN_BLACK = os.path.join(
    BASELINE_MAP_DIR, "T_LFM_HunterHead_BaseColor_GreenBlack.png")
HUNTER_HEAD_CLEAN_NORMAL = os.path.join(
    ROOT,
    "Assets/FaxLab3D/SciFiRobotCharactersPack/Textures/T_Hunter_NormalGL.png")


VARIANTS = [
    {
        "id": "V1", "slug": "Scout", "label": "V1 Scout",
        "factors": {"torso": .90, "head": .94, "arms": .90,
                    "pelvis": .92, "legs": .91, "shell": .88},
        "keep": ["ChestPlate", "KneeGuard_L", "KneeGuard_R"],
        "pouches": 2,
        "description": "Cloth-led scout with a compact chest yoke and knee protection.",
    },
    {
        "id": "V2", "slug": "Runner", "label": "V2 Runner",
        "factors": {"torso": .86, "head": .92, "arms": .88,
                    "pelvis": .88, "legs": .84, "shell": .82},
        "keep": ["ChestPlate", "ShinFront_L", "ShinFront_R"],
        "pouches": 2,
        "description": "Cloth-led runner with a cropped chest yoke and shin protection.",
    },
    {
        "id": "V3", "slug": "Recon", "label": "V3 Recon",
        "factors": {"torso": .88, "head": .93, "arms": .86,
                    "pelvis": .90, "legs": .88, "shell": .82},
        "keep": ["ChestPlate", "KneeGuard_L", "ShinFront_R"],
        "pouches": 3,
        "description": "Cloth-led asymmetric recon with a diagonal knee-to-shin armor rhythm.",
    },
    {
        "id": "V4", "slug": "Duelist", "label": "V4 Duelist",
        "factors": {"torso": .89, "head": .93, "arms": .87,
                    "pelvis": .91, "legs": .89, "shell": .80},
        "keep": ["ChestPlate", "KneeGuard_L", "KneeGuard_R",
                 "ShinFront_L", "ShinFront_R"],
        "pouches": 2,
        "description": "Cloth-led duelist with a compact central yoke and protected lead lines.",
    },
    {
        "id": "V5", "slug": "Infiltrator", "label": "V5 Infiltrator",
        "factors": {"torso": .83, "head": .89, "arms": .84,
                    "pelvis": .85, "legs": .84, "shell": .76},
        "keep": ["ShinFront_L", "ShinFront_R"],
        "pouches": 3,
        "description": "Minimum-plating cloth-dominant infiltration silhouette.",
    },
]


def ensure_dirs():
    for path in (WORK_DIR, ASSET_DIR, ARTIFACT_DIR, BASELINE_MAP_DIR):
        os.makedirs(path, exist_ok=True)
    for source_name, target_name in BASELINE_MAPS.items():
        source_dir = TEAM_TEXTURE_DIR if "BaseColor" in source_name else TACTICAL_TEXTURE_DIR
        source = os.path.join(source_dir, source_name)
        target = os.path.join(BASELINE_MAP_DIR, target_name)
        shutil.copy2(source, target)
    for source_name, target_name in HEAD_BASELINE_MAPS.items():
        source_dir = TEAM_TEXTURE_DIR if "BaseColor" in source_name else TACTICAL_TEXTURE_DIR
        source = os.path.join(source_dir, source_name)
        target = os.path.join(BASELINE_MAP_DIR, target_name)
        if not os.path.exists(target):
            shutil.copy2(source, target)


def clean_generated():
    for collection in list(bpy.data.collections):
        if collection.name.startswith("LFM_"):
            for obj in list(collection.objects):
                bpy.data.objects.remove(obj, do_unlink=True)
            bpy.data.collections.remove(collection)
    for obj in list(bpy.data.objects):
        if obj.name.startswith("LFM_Review"):
            bpy.data.objects.remove(obj, do_unlink=True)
    for material in list(bpy.data.materials):
        if material.name.startswith("LFM_"):
            bpy.data.materials.remove(material, do_unlink=True)


def classify_group(name):
    n = name.lower()
    if any(k in n for k in ("head", "neck", "jaw")):
        return "head"
    if any(k in n for k in ("clavicle", "shoulder", "arm", "elbow",
                            "forearm", "wrist", "hand", "finger", "thumb")):
        return "arms"
    if any(k in n for k in ("thigh", "knee", "leg", "calf", "ankle",
                            "foot", "toe")):
        return "legs"
    if any(k in n for k in ("hip", "pelvis", "root", "spine_01")):
        return "pelvis"
    return "torso"


def closest_on_segment(point, head, tail):
    axis = tail - head
    length_squared = axis.length_squared
    if length_squared < 1.0e-9:
        return head.copy()
    t = max(0.0, min(1.0, (point - head).dot(axis) / length_squared))
    return head + axis * t


def dominant_deform_group(obj, vertex, rig):
    weighted = []
    for item in vertex.groups:
        if item.group >= len(obj.vertex_groups):
            continue
        name = obj.vertex_groups[item.group].name
        bone = rig.data.bones.get(name)
        if bone is not None:
            weighted.append((item.weight, name, bone))
    return max(weighted, default=(0.0, "root.x", rig.data.bones[0]),
               key=lambda item: item[0])


def slim_mesh(obj, rig, factors, shell=False):
    object_to_armature = rig.matrix_world.inverted() @ obj.matrix_world
    armature_to_object = object_to_armature.inverted()
    for vertex in obj.data.vertices:
        point = object_to_armature @ vertex.co
        blended = Vector()
        total_weight = 0.0
        for item in vertex.groups:
            if item.group >= len(obj.vertex_groups) or item.weight <= 1.0e-5:
                continue
            group_name = obj.vertex_groups[item.group].name
            bone = rig.data.bones.get(group_name)
            if bone is None:
                continue
            category = classify_group(group_name)
            multiplier = factors[category] * EXTRA_SKINNY_PASS
            axis_point = closest_on_segment(
                point, bone.head_local, bone.tail_local)
            target = axis_point + (point - axis_point) * multiplier
            blended += target * item.weight
            total_weight += item.weight
        if total_weight > 1.0e-6:
            vertex.co = armature_to_object @ (blended / total_weight)


def smoothstep(edge0, edge1, value):
    if edge1 <= edge0:
        return 1.0 if value >= edge1 else 0.0
    t = max(0.0, min(1.0, (value - edge0) / (edge1 - edge0)))
    return t * t * (3.0 - 2.0 * t)


def smooth_hunter_unintended_lumps(head):
    """Relax accidental crown/rear-shell lumps while preserving design breaks.

    This works directly on the connected Hunter shell.  Region weights keep
    the strongest relaxation on the paired upper-crown bulbs, a lighter pass
    on the rear skull and only a trace elsewhere.  High-dihedral edges retain
    most of their shape so the visor, jaw and neck rim do not melt.
    """
    bm = bmesh.new()
    bm.from_mesh(head.data)
    bm.verts.ensure_lookup_table()
    bm.edges.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    bm.normal_update()

    for _ in range(5):
        updates = {}
        for vertex in bm.verts:
            point = vertex.co
            neighbors = [edge.other_vert(vertex) for edge in vertex.link_edges]
            if len(neighbors) < 3:
                continue

            abs_x = abs(point.x)
            crown = smoothstep(166.8, 170.0, point.z)
            horn_band = (smoothstep(2.1, 3.6, abs_x) *
                         (1.0 - smoothstep(7.0, 8.35, abs_x)))
            paired_bulbs = crown * horn_band
            rear_shell = (smoothstep(-1.5, 4.8, point.y) *
                          smoothstep(162.5, 168.5, point.z))
            forehead_roll = ((1.0 - smoothstep(-10.0, -8.2, point.y)) *
                             smoothstep(165.0, 167.7, point.z) *
                             (1.0 - smoothstep(170.0, 172.0, point.z)))
            jaw_relax = ((1.0 - smoothstep(-9.8, -8.1, point.y)) *
                         (1.0 - smoothstep(159.0, 161.0, point.z)) *
                         smoothstep(2.2, 4.8, abs_x) *
                         (1.0 - smoothstep(6.0, 7.0, abs_x)))
            region = max(.72 * paired_bulbs,
                         .42 * crown,
                         .34 * rear_shell,
                         .32 * forehead_roll,
                         .22 * jaw_relax)
            if region <= 1.0e-5:
                continue

            face_angles = [edge.calc_face_angle(0.0)
                           for edge in vertex.link_edges
                           if len(edge.link_faces) == 2]
            sharpest = max(face_angles, default=0.0)
            # Preserve deliberate hard-surface creases.  Crown bulbs remain
            # eligible because their cleanup weight is intentionally strong.
            crease_preservation = 1.0 - .72 * smoothstep(
                math.radians(34.0), math.radians(68.0), sharpest)
            if paired_bulbs > .20:
                crease_preservation = max(crease_preservation, .54)

            average = sum((neighbor.co for neighbor in neighbors), Vector())
            average /= len(neighbors)
            delta = average - point
            if delta.length > .24:
                delta.normalize()
                delta *= .24
            updates[vertex] = point + delta * region * crease_preservation

        for vertex, position in updates.items():
            vertex.co = position
        bm.normal_update()

    bmesh.ops.recalc_face_normals(
        bm, faces=[face for face in bm.faces if face.is_valid])
    bm.to_mesh(head.data)
    bm.free()
    head.data.update()


def reshape_hunter_marked_silhouette(head):
    """Conform the clay-review problem areas to one clean profile curve."""
    crown_controls = [
        (-14.6, 168.4),
        (-11.2, 171.0),
        (-6.2, 174.0),
        (-1.2, 175.65),
        (2.3, 174.2),
        (4.5, 171.0),
    ]

    def profile_height(y):
        if y <= crown_controls[0][0]:
            return crown_controls[0][1]
        if y >= crown_controls[-1][0]:
            return crown_controls[-1][1]
        for index in range(len(crown_controls) - 1):
            y0, z0 = crown_controls[index]
            y1, z1 = crown_controls[index + 1]
            if y0 <= y <= y1:
                t = smoothstep(y0, y1, y)
                return z0 + (z1 - z0) * t
        return crown_controls[-1][1]

    # Fit only the exterior crown band to a smooth ellipsoidal envelope.  The
    # x falloff removes the paired side bulbs while retaining a subtle center
    # crest instead of flattening the helmet into a cylinder.
    for vertex in head.data.vertices:
        point = vertex.co
        if point.z < 167.0 or not (-14.9 < point.y < 4.8):
            continue
        target_z = profile_height(point.y) - .068 * point.x * point.x
        surface_mask = smoothstep(target_z - 2.1, target_z - .15, point.z)
        if surface_mask > 0.0:
            point.z += (target_z - point.z) * .84 * surface_mask

        # Ease the back wall forward as it approaches the crown so the rear
        # notch joins the same arc rather than forming a second horn.
        rear_height = smoothstep(168.0, 175.2, point.z)
        rear_limit = 4.45 - .46 * max(0.0, point.z - 170.2)
        if point.y > rear_limit:
            point.y += (rear_limit - point.y) * .76 * rear_height

    # Follow the lower orange markup with a rising chin-to-neck curve.  This
    # affects only the underside rows, leaving the mouth plane and cheek rails
    # available as intentional hard-surface landmarks.
    for vertex in head.data.vertices:
        point = vertex.co
        abs_x = abs(point.x)
        if not (point.y < -7.6 and point.z < 157.0 and abs_x < 5.8):
            continue
        depth_t = max(0.0, min(1.0, (point.y + 15.9) / 8.3))
        target_z = (154.02 + 2.38 * smoothstep(0.0, 1.0, depth_t) +
                    .055 * abs_x * abs_x)
        underside_mask = ((1.0 - smoothstep(156.25, 157.05, point.z)) *
                           (1.0 - smoothstep(4.8, 5.8, abs_x)))
        point.z += (target_z - point.z) * .72 * underside_mask

    head.data.update()


def reshape_light_shoulders(base):
    """Turn the molded Medium shoulder dome into a lower Light silhouette.

    The official base body contains the rounded cap in the same connected mesh
    as the armpit.  Pulling only the upper, shoulder-weighted surface toward a
    descending anatomical line preserves topology, UVs and skinning while
    removing the floating-pad read.
    """
    for vertex in base.data.vertices:
        point = vertex.co
        abs_x = abs(point.x)
        if not (20.0 < abs_x < 45.0 and 133.0 < point.z < 158.5):
            continue
        shoulder_weight = max(
            exact_group_weight(base, vertex, "shoulder.l"),
            exact_group_weight(base, vertex, "shoulder.r"),
            exact_group_weight(base, vertex, "arm_stretch.l"),
            exact_group_weight(base, vertex, "arm_stretch.r"),
        )
        if shoulder_weight <= .02:
            continue

        lateral_mask = (smoothstep(20.0, 25.0, abs_x) *
                        (1.0 - smoothstep(42.0, 45.0, abs_x)))
        target_top = 149.4 - max(0.0, abs_x - 22.0) * .52
        excess = max(0.0, point.z - target_top)
        cap_mask = smoothstep(0.0, 3.0, excess) * lateral_mask
        influence = min(1.0, shoulder_weight * 1.55) * cap_mask
        point.z -= excess * .88 * influence

        # Narrow the old cap around the actual shoulder joint.  This removes
        # its lateral shelf while keeping enough volume for deformation.
        side = 1.0 if point.x >= 0.0 else -1.0
        joint_x = 21.5
        narrowed_x = joint_x + (abs_x - joint_x) * .90
        point.x += (side * narrowed_x - point.x) * .72 * influence

        # The dome is also too deep front-to-back.  Compress it gently around
        # the shoulder joint so the armpit transitions into one clean plane.
        depth_mask = smoothstep(138.0, 146.0, point.z) * lateral_mask
        depth_influence = min(1.0, shoulder_weight * 1.35) * depth_mask
        shoulder_center_y = 5.2
        point.y = (shoulder_center_y +
                   (point.y - shoulder_center_y) *
                   (1.0 - .20 * depth_influence))

        # The inner front armpit was overly concave after the skinny pass.
        # A small forward relaxation restores a continuous torso-to-arm plane
        # without rebuilding or inflating the arm itself.
        inner_mask = ((1.0 - smoothstep(30.0, 35.0, abs_x)) *
                      smoothstep(120.0, 129.0, point.z) *
                      (1.0 - smoothstep(142.0, 148.0, point.z)))
        if point.y < 6.0:
            point.y -= .85 * inner_mask * min(1.0, shoulder_weight * 1.4)


def remove_medium_head(base):
    """Remove the fully head-weighted Medium helmet, retaining its neck seal."""
    remove_indices = {
        vertex.index for vertex in base.data.vertices
        if vertex.co.z > 151.8 and
        exact_group_weight(base, vertex, "head.x") > .45
    }
    bm = bmesh.new()
    bm.from_mesh(base.data)
    bm.verts.ensure_lookup_table()
    doomed = [vertex for vertex in bm.verts if vertex.index in remove_indices]
    if doomed:
        bmesh.ops.delete(bm, geom=doomed, context="VERTS")
    bm.to_mesh(base.data)
    bm.free()
    base.data.update()


def load_hunter_head_template():
    """Append and clean the authentic Hunter helmet donor once per build."""
    with bpy.data.libraries.load(HUNTER_HEAD_SOURCE, link=False) as (source, target):
        if HUNTER_HEAD_OBJECT not in source.objects:
            raise RuntimeError("Missing Hunter head donor: " + HUNTER_HEAD_OBJECT)
        target.objects = [HUNTER_HEAD_OBJECT]
    template = target.objects[0]
    template.name = "LFM_HunterHeadTemplate"
    if not template.users_collection:
        bpy.context.scene.collection.objects.link(template)
    template.data = template.data.copy()
    template.data.name = "LFM_HunterHeadTemplate_Mesh"

    # The donor object contains the helmet, an obsolete rear collar and two
    # extraction fragments.  Keep only the authentic connected helmet shell;
    # the retained Medium neck seal now supplies the cleaner visible neck.
    bm = bmesh.new()
    bm.from_mesh(template.data)
    bm.verts.ensure_lookup_table()
    seen = set()
    components = []
    for seed in bm.verts:
        if seed.index in seen:
            continue
        stack = [seed]
        seen.add(seed.index)
        component = []
        while stack:
            vertex = stack.pop()
            component.append(vertex)
            for edge in vertex.link_edges:
                neighbor = edge.other_vert(vertex)
                if neighbor.index not in seen:
                    seen.add(neighbor.index)
                    stack.append(neighbor)
        components.append(component)
    largest_component = max(components, key=len)
    discard = [vertex for component in components
               if component is not largest_component
               for vertex in component]
    if discard:
        bmesh.ops.delete(bm, geom=discard, context="VERTS")

    # Extend the open front rim into an attached under-chin bridge.  The old
    # boundary is pulled forward/down to become the helmet underside; its
    # extruded duplicate stays at the neck opening, creating a new continuous
    # strip of topology between chin and neck rather than a floating insert.
    bm.verts.ensure_lookup_table()
    bm.edges.ensure_lookup_table()
    front_rim_edges = [
        edge for edge in bm.edges
        if len(edge.link_faces) == 1 and
        all(vertex.co.y < -3.0 for vertex in edge.verts)
    ]
    front_rim_vertices = set(
        vertex for edge in front_rim_edges for vertex in edge.verts)
    if front_rim_edges:
        extrusion = bmesh.ops.extrude_edge_only(
            bm, edges=front_rim_edges, use_select_history=False)
        new_faces = [item for item in extrusion["geom"]
                     if isinstance(item, bmesh.types.BMFace)]
        new_vertices = {
            item for item in extrusion["geom"]
            if isinstance(item, bmesh.types.BMVert)
        }
        for vertex in front_rim_vertices:
            center = 1.0 - smoothstep(2.7, 4.3, abs(vertex.co.x))
            vertex.co.y -= 1.25 + 1.45 * center
            vertex.co.z -= .42 + .78 * center

        # One long quad from the chin rim to the neck still reads as a hard
        # folded shelf in profile.  Add three cross-sections to that same
        # connected strip, then redistribute them with smoothstep so both ends
        # have a shallow tangent.  This creates the missing rounded throat
        # volume without layering another object under the helmet.
        rail_edges = []
        rail_samples = []
        for face in new_faces:
            for edge in face.edges:
                old = [v for v in edge.verts if v in front_rim_vertices]
                new = [v for v in edge.verts if v in new_vertices]
                if len(old) == 1 and len(new) == 1 and edge not in rail_edges:
                    rail_edges.append(edge)
                    rail_samples.append((old[0].co.copy(), new[0].co.copy()))
        if rail_edges:
            subdivided = bmesh.ops.subdivide_edges(
                bm, edges=rail_edges, cuts=3, use_grid_fill=True)
            inner_vertices = [
                item for item in subdivided.get("geom_inner", [])
                if isinstance(item, bmesh.types.BMVert)
            ]
            for vertex in inner_vertices:
                best = None
                for chin, neck in rail_samples:
                    delta = neck - chin
                    length_squared = delta.length_squared
                    if length_squared <= 1.0e-8:
                        continue
                    t = max(0.0, min(1.0,
                        (vertex.co - chin).dot(delta) / length_squared))
                    projected = chin + delta * t
                    distance = (vertex.co - projected).length_squared
                    if best is None or distance < best[0]:
                        best = (distance, chin, neck, t)
                if best is not None:
                    _, chin, neck, t = best
                    eased = smoothstep(0.0, 1.0, t)
                    vertex.co = chin.lerp(neck, eased)
        if new_faces:
            bmesh.ops.recalc_face_normals(
                bm, faces=[face for face in bm.faces if face.is_valid])
    bm.to_mesh(template.data)
    bm.free()
    template.data.update()

    # The appended armature uses the same bone contract, but each candidate
    # must point at its own Medium-derived rig.  Construction smooth modifiers
    # from the donor working file are intentionally not carried over.
    for modifier in list(template.modifiers):
        template.modifiers.remove(modifier)

    if not os.path.exists(HUNTER_HEAD_GREEN_BLACK):
        raise RuntimeError(
            "Missing authored Hunter green/black map: " +
            HUNTER_HEAD_GREEN_BLACK)
    hunter_base = bpy.data.images.load(
        HUNTER_HEAD_GREEN_BLACK, check_existing=True)
    hunter_normal = bpy.data.images.load(
        HUNTER_HEAD_CLEAN_NORMAL, check_existing=True)
    for slot in template.material_slots:
        material = slot.material
        if material is None or not material.use_nodes:
            continue
        material.name = "LFM_HunterHead_GreenBlack_PBR"
        for node in material.node_tree.nodes:
            if node.bl_idname != "ShaderNodeTexImage" or node.image is None:
                continue
            filename = os.path.basename(bpy.path.abspath(node.image.filepath))
            if (node.name == "Approved Gale paint" or
                    filename == "T_Hunter_BaseColor_GalePaint_AuthoredV2.png"):
                node.image = hunter_base
            if (node.name == "Authored Gale etching" or
                    filename == "T_Hunter_NormalGL_GaleTattoo.png"):
                node.name = "Clean unetched normal"
                node.label = "Clean unetched normal"
                node.image = hunter_normal
        emission_mix = material.node_tree.nodes.get("Mix (Legacy).003")
        if emission_mix is not None and "Color2" in emission_mix.inputs:
            emission_mix.inputs["Color2"].default_value = (
                .05, 1.0, .55, 1.0)
        material["palette_family"] = "Tactical Gale green + graphite"
        material["base_color_map"] = HUNTER_HEAD_GREEN_BLACK
    template.hide_render = True
    template.hide_set(True)
    return template


def make_hunter_head(template, collection, rig, spec):
    head = duplicate_object(template, collection, rig)
    head.name = "LFM_{}_{}_HunterHead".format(spec["id"], spec["slug"])
    head.data.name = head.name + "_Mesh"
    head.hide_render = False
    head.hide_set(False)
    original_positions = [vertex.co.copy() for vertex in head.data.vertices]

    # Replace the Hunter's pointed, downward-reading chin with a projected,
    # boxy jaw using only its existing vertices.  The broader lower face and
    # horizontal mouth break keep the helmet from reading as a serpent mask.
    for vertex in head.data.vertices:
        point = vertex.co
        original = original_positions[vertex.index]
        abs_x = abs(point.x)

        if point.y < -7.0 and point.z < 155.0:
            center_mask = 1.0 - smoothstep(2.0, 6.0, abs_x)
            low_mask = 1.0 - smoothstep(149.0, 155.0, point.z)
            jaw_mask = center_mask * low_mask
            # Preserve the donor's full vertical face length.  The prior
            # 151.3 cm floor shortened the mask into a half-face; this lower
            # curved floor retains the available mouth/chin topology.
            box_floor = 148.58 + .20 * min(abs_x, 4.8)
            if point.z < box_floor:
                point.z += (box_floor - point.z) * .96 * center_mask
            # A real chin needs to sit ahead of both the neck and mouth plane,
            # not taper back into them.  The strong projection is deliberate:
            # the Hunter engravings otherwise overpower subtler sculpture.
            target_front = -15.75 + .035 * abs_x
            if original.y <= -12.0 and point.y > target_front:
                point.y += (target_front - point.y) * .96 * jaw_mask
            if abs_x > .15:
                point.x *= 1.0 + .24 * jaw_mask

        jaw_wall_zone = ((1.0 - smoothstep(5.5, 7.0, abs_x)) *
                         smoothstep(150.8, 152.0, point.z) *
                         (1.0 - smoothstep(158.0, 159.2, point.z)))
        if point.y < -7.0 and abs_x > .2:
            point.x *= 1.0 + .14 * jaw_wall_zone

        # Establish one broad lower-face plane behind the lip geometry.  This
        # turns the decorative Hunter channels into cheek/jaw framing instead
        # of letting them converge into a reptilian snout.
        mouth_zone = ((1.0 - smoothstep(5.2, 7.0, abs_x)) *
                      smoothstep(152.8, 153.7, point.z) *
                      (1.0 - smoothstep(156.8, 157.7, point.z)))
        if point.y < -8.0 and mouth_zone > 0.0:
            mouth_plane_y = -14.85 + .035 * abs_x
            if point.y > mouth_plane_y:
                point.y += (mouth_plane_y - point.y) * .86 * mouth_zone
            if abs_x > .12:
                point.x *= 1.0 + .055 * mouth_zone

            # Recess a restrained horizontal mouth seam, then let the lower
            # lip/chin plane project beneath it.  Both are sculpted surfaces;
            # no overlay strip or extra geometry is introduced.
            seam_distance = abs(point.z - 154.70)
            seam_mask = max(0.0, 1.0 - seam_distance / .58) * mouth_zone
            point.y += .86 * seam_mask
            lower_lip_distance = abs(point.z - 153.82)
            lower_lip_mask = max(0.0, 1.0 - lower_lip_distance / .62) * mouth_zone
            point.y -= .30 * lower_lip_mask

    # Final silhouette pass: form the hand-drawn reference's broad U-shaped
    # jaw.  The cheek rails stay nearly vertical, the corners remain higher,
    # and the center chin rounds down between them instead of ending in a V.
    for vertex in head.data.vertices:
        point = vertex.co
        original = original_positions[vertex.index]
        abs_x = abs(point.x)
        if point.y >= -7.0 or point.z >= 155.8:
            continue
        lower_zone = 1.0 - smoothstep(153.0, 155.8, point.z)
        side_zone = smoothstep(.35, 3.2, abs_x) * (1.0 - smoothstep(5.8, 7.0, abs_x))
        if abs_x > .18:
            point.x *= 1.0 + .20 * lower_zone * side_zone

        bottom_zone = 1.0 - smoothstep(150.4, 152.8, point.z)
        u_floor = 148.48 + .245 * min(abs(point.x), 4.6)
        point.z += (u_floor - point.z) * .88 * bottom_zone

        # Keep the new chin contour projected ahead of the mouth and neck all
        # the way around the rounded bottom, not only at its center seam.
        chin_front = -15.70 + .045 * min(abs(point.x), 4.8)
        if original.y <= -12.0 and point.y > chin_front:
            point.y += (chin_front - point.y) * .88 * bottom_zone

        # Relax the outermost projected corner into the side rail.  Without
        # this, one sparse Hunter loop reads as a triangular fin in 3/4 view.
        corner_mask = (smoothstep(4.55, 5.65, abs(point.x)) *
                       (1.0 - smoothstep(153.0, 155.2, point.z)))
        if corner_mask > 0.0:
            side = 1.0 if point.x >= 0.0 else -1.0
            target_abs_x = min(abs(point.x), 5.35)
            point.x += (side * target_abs_x - point.x) * .86 * corner_mask
            target_corner_y = -14.35
            if point.y < target_corner_y:
                point.y += (target_corner_y - point.y) * .72 * corner_mask

    # Build the missing sub-chin/throat transition from the helmet's existing
    # underside rows.  Their original depth identifies them separately from
    # the projected face: ease them from the chin tip back into the neck loop
    # with flat tangents at both ends, eliminating the single hard angle.
    for vertex in head.data.vertices:
        point = vertex.co
        original = original_positions[vertex.index]
        abs_x = abs(original.x)
        if not (-12.05 < original.y < -6.35 and
                original.z < 152.8 and abs_x < 4.6):
            continue
        depth_t = (original.y + 12.05) / 5.70
        depth_ease = smoothstep(0.0, 1.0, depth_t)
        side_falloff = 1.0 - smoothstep(3.5, 4.6, abs_x)
        target_y = -15.45 + 8.85 * depth_ease
        chin_z = 148.56 + .20 * min(abs_x, 4.4)
        neck_z = 151.72 + .07 * min(abs_x, 4.4)
        target_z = chin_z + (neck_z - chin_z) * depth_ease
        influence = .88 * side_falloff
        point.y += (target_y - point.y) * influence
        point.z += (target_z - point.z) * influence

    # Human proportion correction.  The completed mouth/chin proved too tall
    # once viewed in profile, and the donor crown carried too much brow-to-rear
    # depth for this slimmer body.  Compress the lower face upward as one mass,
    # retract its tip slightly, then shorten only the upper cranial shell.  The
    # visor and neck loop remain the visual anchors.
    for vertex in head.data.vertices:
        point = vertex.co
        abs_x = abs(point.x)

        lower_face_mask = ((1.0 - smoothstep(6.2, 7.4, abs_x)) *
                           (1.0 - smoothstep(-10.0, -8.2, point.y)) *
                           (1.0 - smoothstep(159.4, 160.7, point.z)))
        if lower_face_mask > 0.0:
            point.z += ((160.25 - point.z) * .24 * lower_face_mask)
            chin_tip_mask = (1.0 - smoothstep(156.4, 159.1, point.z))
            point.y += 1.0 * chin_tip_mask * lower_face_mask

        crown_height = smoothstep(162.2, 166.2, point.z)
        if crown_height > 0.0:
            rear_mask = smoothstep(-1.0, 4.8, point.y) * crown_height
            forehead_mask = ((1.0 - smoothstep(-10.0, -8.1, point.y)) *
                             smoothstep(164.0, 168.0, point.z))
            point.y -= 2.15 * rear_mask
            point.y += .68 * forehead_mask
            point.z -= .48 * rear_mask * smoothstep(166.0, 170.0, point.z)

    # Lift the helmet to expose the retained Medium neck seal, then pitch the
    # entire authentic Hunter shell upward around the base of the skull.
    pivot = Vector((0.0, 4.8, 153.2))
    pitch = math.radians(-4.5)
    cosine = math.cos(pitch)
    sine = math.sin(pitch)
    for vertex in head.data.vertices:
        point = vertex.co - pivot
        rotated_y = point.y * cosine - point.z * sine
        rotated_z = point.y * sine + point.z * cosine
        vertex.co = Vector((point.x, rotated_y, rotated_z)) + pivot
        vertex.co.z += 1.65

    # Restore an anatomical forehead after the cranial depth correction.  The
    # visor previously flowed straight into a long receding crown, leaving no
    # brow/forehead read in profile.  Pull only the short front-center band
    # above the slit into a near-upright plane, then taper it into the dome.
    for vertex in head.data.vertices:
        point = vertex.co
        abs_x = abs(point.x)
        height_mask = (smoothstep(164.35, 166.15, point.z) *
                       (1.0 - smoothstep(169.45, 171.15, point.z)))
        width_mask = 1.0 - smoothstep(6.2, 7.8, abs_x)
        front_mask = 1.0 - smoothstep(-10.2, -8.4, point.y)
        influence = height_mask * width_mask * front_mask
        if influence <= 0.0:
            continue
        target_forehead_y = -14.55 + .14 * (point.z - 166.2)
        if point.y > target_forehead_y:
            point.y += ((target_forehead_y - point.y) *
                        .92 * influence)
    head.data.update()
    smooth_hunter_unintended_lumps(head)
    reshape_hunter_marked_silhouette(head)

    armature = head.modifiers.new("Armature", "ARMATURE")
    armature.object = rig
    head["source_head"] = HUNTER_HEAD_OBJECT
    head["head_family"] = "Hunter"
    head["head_pitch_degrees"] = -4.5
    head["neck_reveal_cm"] = 1.65
    head["boxy_chin_sculpt"] = True
    head["projected_chin_cm"] = 2.7
    head["sculpted_mouth_plane"] = True
    head["u_jaw_reference_sculpt"] = True
    head["rounded_subchin_transition"] = True
    head["human_head_proportion_pass"] = True
    head["lower_face_vertical_compression"] = .24
    head["crown_depth_reduction_cm"] = 2.83
    head["upright_forehead_plane"] = True
    head["forehead_plane_z_cm"] = [164.35, 171.15]
    head["selective_surface_cleanup"] = True
    head["selective_surface_cleanup_iterations"] = 5
    head["marked_profile_silhouette_cleanup"] = True
    return head


def piece_matches(obj, tokens):
    region = str(obj.get("isolation_region", ""))
    role = str(obj.get("approved_mouth_role", ""))
    return any(token in obj.name or token == region or token == role
               for token in tokens)


def duplicate_object(source, collection, rig=None):
    copy = source.copy()
    if source.data is not None:
        copy.data = source.data.copy()
    collection.objects.link(copy)
    if rig is not None:
        copy.parent = rig
        for modifier in copy.modifiers:
            if modifier.type == "ARMATURE":
                modifier.object = rig
    return copy


def textured_pbr_material(name, base_color, secondary_color, metallic,
                          roughness, noise_scale, bump_strength,
                          emission=None):
    """Create a reproducible procedural PBR surface with FBX-safe defaults."""
    material = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    material.use_nodes = True
    material.diffuse_color = (*base_color, 1.0)
    material.metallic = metallic
    material.roughness = roughness

    nodes = material.node_tree.nodes
    links = material.node_tree.links
    nodes.clear()
    output = nodes.new("ShaderNodeOutputMaterial")
    output.location = (660, 0)
    principled = nodes.new("ShaderNodeBsdfPrincipled")
    principled.location = (390, 0)
    principled.inputs["Base Color"].default_value = (*base_color, 1.0)
    principled.inputs["Metallic"].default_value = metallic
    principled.inputs["Roughness"].default_value = roughness
    if "Coat Weight" in principled.inputs:
        principled.inputs["Coat Weight"].default_value = .16 if metallic > .3 else .03
        principled.inputs["Coat Roughness"].default_value = min(.48, roughness + .06)

    coordinates = nodes.new("ShaderNodeTexCoord")
    coordinates.location = (-760, 10)
    noise = nodes.new("ShaderNodeTexNoise")
    noise.location = (-520, 40)
    noise.inputs["Scale"].default_value = noise_scale
    noise.inputs["Detail"].default_value = 3.6
    noise.inputs["Roughness"].default_value = .72
    ramp = nodes.new("ShaderNodeValToRGB")
    ramp.location = (-230, 80)
    ramp.color_ramp.elements[0].position = .24
    ramp.color_ramp.elements[0].color = (*base_color, 1.0)
    ramp.color_ramp.elements[1].position = .78
    ramp.color_ramp.elements[1].color = (*secondary_color, 1.0)
    bump = nodes.new("ShaderNodeBump")
    bump.location = (120, -180)
    bump.inputs["Strength"].default_value = bump_strength
    bump.inputs["Distance"].default_value = .055 if metallic < .2 else .022

    links.new(coordinates.outputs["Generated"], noise.inputs["Vector"])
    links.new(noise.outputs["Fac"], ramp.inputs["Fac"])
    links.new(ramp.outputs["Color"], principled.inputs["Base Color"])
    links.new(noise.outputs["Fac"], bump.inputs["Height"])
    links.new(bump.outputs["Normal"], principled.inputs["Normal"])
    links.new(principled.outputs["BSDF"], output.inputs["Surface"])

    if emission is not None:
        color, strength = emission
        if "Emission Color" in principled.inputs:
            principled.inputs["Emission Color"].default_value = (*color, 1.0)
            principled.inputs["Emission Strength"].default_value = strength
        elif "Emission" in principled.inputs:
            principled.inputs["Emission"].default_value = (*color, 1.0)
            principled.inputs["Emission Strength"].default_value = strength
    return material


def clone_medium_pbr_material(source_name, target_name,
                              map_overrides=BASELINE_MAPS):
    """Clone the exact Medium graph and remap it to the Light baseline maps."""
    existing = bpy.data.materials.get(target_name)
    if existing is not None:
        return existing
    source = bpy.data.materials.get(source_name)
    if source is None:
        raise RuntimeError("Missing Medium donor material: " + source_name)
    material = source.copy()
    material.name = target_name
    if material.use_nodes and material.node_tree is not None:
        for node in material.node_tree.nodes:
            if node.bl_idname != "ShaderNodeTexImage" or node.image is None:
                continue
            source_filename = os.path.basename(bpy.path.abspath(node.image.filepath))
            target_filename = map_overrides.get(source_filename)
            if target_filename is None:
                continue
            target_path = os.path.join(BASELINE_MAP_DIR, target_filename)
            node.image = bpy.data.images.load(target_path, check_existing=True)
            if "BaseColor" not in target_filename:
                node.image.colorspace_settings.name = "Non-Color"
    material["pbr_baseline"] = "Official Medium Tactical 4K"
    material["map_set"] = "LightFromMediumBaseline"
    return material


def undersuit_material(spec):
    name = "LFM_{}_{}_Undersuit".format(spec["id"], spec["slug"])
    return clone_medium_pbr_material("PBR_Tactical_base", name)


def light_helmet_material(spec):
    """Exact Tactical baseline graph; the sculpt shares the body's UV map."""
    name = "LFM_{}_{}_LightHelmetPBR".format(spec["id"], spec["slug"])
    return clone_medium_pbr_material(
        "PBR_Tactical_base", name, HEAD_BASELINE_MAPS)


def armor_graphite_material(spec):
    name = "LFM_{}_{}_ArmorGraphite".format(spec["id"], spec["slug"])
    return textured_pbr_material(
        name, (.014, .023, .029), (.065, .083, .092), .78, .27,
        64.0, .018)


def bloody_crimson_material(spec, textile=False):
    suffix = "CrimsonTextile" if textile else "BloodyCrimson"
    name = "LFM_{}_{}_{}".format(spec["id"], spec["slug"], suffix)
    if textile:
        return textured_pbr_material(
            name, (.055, .0025, .004), (.34, .012, .008), .02, .88,
            46.0, .04)
    return textured_pbr_material(
        name, (.11, .0025, .004), (.48, .016, .009), .52, .31,
        42.0, .018)


def armor_trim_material(spec):
    name = "LFM_{}_{}_ArmorTrim".format(spec["id"], spec["slug"])
    return textured_pbr_material(
        name, (.08, .10, .11), (.26, .31, .31), .82, .24,
        72.0, .012)


def light_visor_material(spec):
    name = "LFM_{}_{}_LightVisorEmission".format(spec["id"], spec["slug"])
    material = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    material.use_nodes = True
    material.diffuse_color = (.015, .34, .56, 1.0)
    principled = material.node_tree.nodes.get("Principled BSDF")
    if principled is not None:
        principled.inputs["Base Color"].default_value = (.005, .055, .11, 1.0)
        principled.inputs["Metallic"].default_value = .12
        principled.inputs["Roughness"].default_value = .18
        if "Emission Color" in principled.inputs:
            principled.inputs["Emission Color"].default_value = (
                .005, .20, .72, 1.0)
            principled.inputs["Emission Strength"].default_value = 3.2
        elif "Emission" in principled.inputs:
            principled.inputs["Emission"].default_value = (.005, .20, .72, 1.0)
            principled.inputs["Emission Strength"].default_value = 3.2
    return material


def exact_group_weight(obj, vertex, group_name):
    group_index = obj.vertex_groups.find(group_name)
    if group_index < 0:
        return 0.0
    for item in vertex.groups:
        if item.group == group_index:
            return item.weight
    return 0.0


def style_light_helmet(base, spec):
    """Sculpt the inherited Medium head into a lower, slit-eyed Light shell.

    No overlay geometry is used: the crown, eye recess, lower face and jaw are
    all formed by moving vertices that already belong to the base head.
    """
    # The head uses a dedicated copy of the same official Medium graph. Its UV
    # islands overlap unrelated armor pieces in the shared Tactical map, so a
    # separate but calibrated map set is required for sculpt-specific edits.
    material = light_helmet_material(spec)
    base.data.materials.append(material)
    helmet_slot = len(base.data.materials) - 1

    for vertex in base.data.vertices:
        weight = exact_group_weight(base, vertex, "head.x")
        if weight <= 1.0e-5:
            continue
        point = vertex.co
        # Lower the tall Medium crown without disturbing the neck seal.
        if point.z > 168.0:
            lowered = 168.0 + (point.z - 168.0) * .86
            point.z += (lowered - point.z) * weight
            crown = min(1.0, max(0.0, (point.z - 168.0) / 11.0))
            point.x *= 1.0 - (.035 + .025 * crown) * weight
            point.y = -1.10 + (point.y + 1.10) * (1.0 - .035 * weight)
        # A small jaw taper keeps the face from reading as the Medium grille.
        if point.z < 164.5:
            point.x *= 1.0 - .055 * weight

        if point.y < -6.0:
            # Erase the inherited mouth/nozzle forms by pulling their peaks
            # into one gently rounded lower-face surface.
            lower_center = 159.2
            lower_distance = abs(point.z - lower_center)
            lower_mask = max(0.0, min(1.0,
                                     (6.8 - lower_distance) / 1.8))
            target_y = -12.35 + .115 * abs(point.x) + .025 * lower_distance
            if point.y < target_y:
                point.y += (target_y - point.y) * lower_mask * weight

            # Carve a continuous eye slit into the original helmet surface.
            # The ends rise slightly, echoing the reference without adding a
            # separate illuminated strip or visor object.
            x_fraction = min(1.0, abs(point.x) / 7.8)
            slit_center_z = 167.15 + .58 * math.pow(x_fraction, 1.7)
            z_distance = abs(point.z - slit_center_z)
            z_mask = max(0.0, 1.0 - z_distance / 1.05)
            x_mask = max(0.0, min(1.0, (8.4 - abs(point.x)) / .9))
            front_mask = max(0.0, min(1.0, (-point.y - 6.0) / 7.0))
            recess = z_mask * x_mask * front_mask * weight
            point.y += .92 * recess

            # A very small raised brow above the recess lets the slit catch a
            # readable shadow at gameplay distance; it is the same mesh.
            brow_distance = abs(point.z - (slit_center_z + 1.10))
            brow_mask = max(0.0, 1.0 - brow_distance / .72)
            point.y -= .18 * brow_mask * x_mask * front_mask * weight

    # Relax only the depth coordinate across the lower-face vertex loops. This
    # removes the last nozzle ridges while preserving the original topology,
    # UVs, weights and silhouette edges.
    neighbors = {vertex.index: [] for vertex in base.data.vertices}
    for edge in base.data.edges:
        a, b = edge.vertices
        neighbors[a].append(b)
        neighbors[b].append(a)
    for _ in range(4):
        updates = {}
        for vertex in base.data.vertices:
            weight = exact_group_weight(base, vertex, "head.x")
            point = vertex.co
            if (weight <= .20 or point.y >= -6.0 or
                    point.z <= 152.7 or point.z >= 165.4):
                continue
            linked = neighbors[vertex.index]
            if not linked:
                continue
            average_y = sum(base.data.vertices[index].co.y
                            for index in linked) / len(linked)
            edge_distance = min(point.z - 152.7, 165.4 - point.z)
            mask = max(0.0, min(1.0, edge_distance / 1.8))
            updates[vertex.index] = point.y + (
                average_y - point.y) * .48 * mask * weight
        for index, value in updates.items():
            base.data.vertices[index].co.y = value

    sculpt_group = base.vertex_groups.new(name="LFM_LowerFaceSculpt")
    for vertex in base.data.vertices:
        head_weight = exact_group_weight(base, vertex, "head.x")
        point = vertex.co
        if (head_weight <= .20 or point.y >= -6.0 or
                point.z <= 152.7 or point.z >= 165.4):
            continue
        z_edge = min(point.z - 152.7, 165.4 - point.z)
        z_mask = max(0.0, min(1.0, z_edge / 2.0))
        front_mask = max(0.0, min(1.0, (-point.y - 6.0) / 6.0))
        mask = head_weight * z_mask * front_mask
        if mask > .01:
            sculpt_group.add([vertex.index], mask, "REPLACE")
    sculpt_group_name = sculpt_group.name
    smooth = base.modifiers.new("LFM_LowerFaceSculpt", "SMOOTH")
    smooth.vertex_group = sculpt_group_name
    smooth.factor = .42
    smooth.iterations = 7
    smooth.use_x = True
    smooth.use_y = True
    smooth.use_z = True
    apply_shell_modifiers(base)
    remaining_group = base.vertex_groups.get(sculpt_group_name)
    if remaining_group is not None:
        base.vertex_groups.remove(remaining_group)

    # Reshape the same lower-face surface into a compact cheek/mouth/jaw flow.
    # The profile pinches through the middle, opens only slightly at the jaw,
    # and lifts the lower corners so it cannot read as a long rectangular slab.
    for vertex in base.data.vertices:
        head_weight = exact_group_weight(base, vertex, "head.x")
        point = vertex.co
        if (head_weight <= .20 or point.y >= -8.7 or
                point.z <= 153.0 or point.z >= 165.0):
            continue
        downward = max(0.0, min(1.0, (164.7 - point.z) / 10.7))
        surface_mask = max(0.0, min(1.0, (-point.y - 8.7) / 3.0))
        abs_x = abs(point.x)
        silhouette_gate = max(0.0, min(1.0, (abs_x - 2.15) / 2.35))
        mid_pinch = math.sin(math.pi * downward)
        target_half_width = 5.42 - .66 * mid_pinch + .18 * downward
        correction = ((target_half_width - abs_x) *
                      silhouette_gate * .92 * head_weight)
        if point.x > 0.0:
            point.x += correction
        elif point.x < 0.0:
            point.x -= correction

        # Establish a shallow center ridge with cheek planes that turn away.
        # A small lower-center projection suggests a mouth zone, but remains
        # entirely part of the inherited head surface.
        center_mask = max(0.0, min(1.0, 1.0 - abs(point.x) / 5.8))
        mouth_zone = max(0.0, 1.0 - abs(point.z - 157.4) / 2.35)
        target_y = (-11.82 - .68 * center_mask - .16 * mid_pinch +
                    .085 * abs(point.x) -
                    .28 * mouth_zone * (.35 + .65 * center_mask))
        plane_strength = .86 * surface_mask * head_weight
        point.y += (target_y - point.y) * plane_strength

        # Shorten the face and bevel the bottom silhouette by lifting the
        # outer corners more than the center of the chin.
        lower_mask = max(0.0, min(1.0, (159.6 - point.z) / 6.3))
        corner_mask = max(0.0, min(1.0, (abs(point.x) - 2.7) / 2.7))
        point.z += ((1.05 + .72 * corner_mask) * lower_mask *
                    (.45 + .55 * surface_mask) * head_weight)

    # Carry option 03's faceted material language into the actual shell.
    # This remains a pure vertex sculpt: a broad central face plane, narrow
    # cheek bevels, an angular brow deck, and a chamfered jaw baseline.
    for vertex in base.data.vertices:
        head_weight = exact_group_weight(base, vertex, "head.x")
        if head_weight <= .20:
            continue
        point = vertex.co
        abs_x = abs(point.x)

        # Make the lower face read as one central trapezoid with two real
        # turning planes rather than a continuously rounded mask.
        if point.y < -8.7 and 154.0 < point.z < 165.0:
            front_mask = max(0.0, min(1.0, (-point.y - 8.7) / 3.1))
            cheek_t = max(0.0, min(1.0, (abs_x - 3.05) / 2.45))
            target_y = (-12.58 + 1.52 * cheek_t +
                        .026 * (point.z - 160.0))
            # Recede the very bottom into a short chin bevel.
            chin_bevel = max(0.0, min(1.0, (157.2 - point.z) / 2.8))
            target_y += .34 * chin_bevel
            strength = (.97 * (.35 + .65 * front_mask) * head_weight)
            point.y += (target_y - point.y) * strength
            # Recess the line between the central face and cheek plane.
            cheek_seam = max(0.0, 1.0 - abs(abs_x - 3.18) / .34)
            point.y += (.38 * cheek_seam * front_mask * head_weight)

            # Convert the remaining round chin arc into a short chamfered
            # baseline like the option 03 concept.
            chin_target_z = 155.55 + .12 * min(abs_x, 3.4)
            if point.z < chin_target_z:
                point.z += ((chin_target_z - point.z) * .78 *
                            (.45 + .55 * front_mask) * head_weight)

        # Flatten the brow into a shallow angular deck above the slit.
        if (point.y < -10.0 and 168.2 < point.z < 175.5 and
                abs_x < 6.0):
            brow_side = max(0.0, min(1.0, abs_x / 5.8))
            brow_target_y = (-15.52 + 1.08 * math.pow(brow_side, 1.35) +
                             .12 * (point.z - 170.0))
            brow_mask = max(0.0, min(1.0, (-point.y - 10.0) / 4.0))
            point.y += ((brow_target_y - point.y) * .86 * brow_mask *
                        head_weight)

        # A restrained central brow ridge gives the painted crimson keyline
        # from option 03 an actual structural anchor.
        if (point.y < -12.0 and 166.4 < point.z < 170.7 and
                abs_x < 1.75):
            ridge_x = 1.0 - abs_x / 1.75
            ridge_z = max(0.0, 1.0 - abs(point.z - 168.6) / 2.15)
            point.y -= .24 * ridge_x * ridge_z * head_weight

    base.data.update()

    for polygon in base.data.polygons:
        weight = sum(exact_group_weight(
            base, base.data.vertices[index], "head.x")
            for index in polygon.vertices) / len(polygon.vertices)
        if weight >= .28:
            polygon.material_index = helmet_slot
            # Preserve continuous shading over the authored planes. Their
            # depth comes from the sculpted turning surfaces, not exposed
            # triangulation.
            polygon.use_smooth = True
    base.data.update()


def make_light_visor(base, collection, rig, spec):
    """Build the thin curved eye slit that distinguishes the Light helmet."""
    head_vertices = [vertex for vertex in base.data.vertices
                     if exact_group_weight(base, vertex, "head.x") > .30]
    x_limit = min(8.7, max(abs(vertex.co.x) for vertex in head_vertices) * .88)
    xs = [-x_limit, -x_limit * .68, -x_limit * .34, 0.0,
          x_limit * .34, x_limit * .68, x_limit]
    columns = []
    for x in xs:
        center_z = 167.8 + .72 * math.pow(abs(x) / x_limit, 1.65)
        nearby = [vertex.co.y for vertex in head_vertices
                  if abs(vertex.co.x - x) < 2.6 and
                  abs(vertex.co.z - center_z) < 3.2]
        surface_y = min(nearby) if nearby else min(
            vertex.co.y for vertex in head_vertices)
        columns.append((x, surface_y - .28, center_z))

    vertices = []
    half_height = .62
    depth = .48
    for x, front_y, center_z in columns:
        vertices.extend([
            (x, front_y, center_z + half_height),
            (x, front_y, center_z - half_height),
            (x, front_y + depth, center_z + half_height),
            (x, front_y + depth, center_z - half_height),
        ])
    faces = []
    for index in range(len(columns) - 1):
        a = index * 4
        b = (index + 1) * 4
        faces.extend([
            (a, b, b + 1, a + 1),
            (a + 2, a + 3, b + 3, b + 2),
            (a, a + 2, b + 2, b),
            (a + 1, b + 1, b + 3, a + 3),
        ])
    faces.extend([(0, 1, 3, 2),
                  ((len(columns) - 1) * 4,
                   (len(columns) - 1) * 4 + 2,
                   (len(columns) - 1) * 4 + 3,
                   (len(columns) - 1) * 4 + 1)])

    name = "LFM_{}_{}_LightVisorSlit".format(spec["id"], spec["slug"])
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.materials.append(light_visor_material(spec))
    for polygon in mesh.polygons:
        polygon.use_smooth = True
    visor = bpy.data.objects.new(name, mesh)
    collection.objects.link(visor)
    visor.parent = rig
    group = visor.vertex_groups.new(name="head.x")
    group.add(list(range(len(vertices))), 1.0, "REPLACE")
    bevel = visor.modifiers.new("LFM_VisorEdge", "BEVEL")
    bevel.width = .20
    bevel.segments = 3
    armature = visor.modifiers.new("Armature", "ARMATURE")
    armature.object = rig
    apply_shell_modifiers(visor)
    return visor


def make_light_faceplate(base, collection, rig, spec):
    """Cover the inherited vertical mouth vent with a shallow tapered shell."""
    head_vertices = [vertex for vertex in base.data.vertices
                     if exact_group_weight(base, vertex, "head.x") > .30]
    rows = [
        ((-7.0, 164.6), (0.0, 164.2), (7.0, 164.6)),
        ((-6.5, 159.3), (0.0, 158.8), (6.5, 159.3)),
        ((-3.5, 154.6), (0.0, 153.8), (3.5, 154.6)),
    ]
    front = []
    for row in rows:
        for x, z in row:
            nearby = [vertex.co.y for vertex in head_vertices
                      if abs(vertex.co.x - x) < 2.7 and
                      abs(vertex.co.z - z) < 2.8]
            surface_y = min(nearby) if nearby else min(
                vertex.co.y for vertex in head_vertices)
            front.append((x, surface_y - .38, z))
    depth = .42
    vertices = front + [(x, y + depth, z) for x, y, z in front]
    faces = [
        (0, 1, 4, 3), (1, 2, 5, 4),
        (3, 4, 7, 6), (4, 5, 8, 7),
        (9, 12, 13, 10), (10, 13, 14, 11),
        (12, 15, 16, 13), (13, 16, 17, 14),
        (0, 9, 10, 1), (1, 10, 11, 2),
        (2, 11, 14, 5), (5, 14, 17, 8),
        (8, 17, 16, 7), (7, 16, 15, 6),
        (6, 15, 12, 3), (3, 12, 9, 0),
    ]
    name = "LFM_{}_{}_LightFaceplate".format(spec["id"], spec["slug"])
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.materials.append(light_helmet_material(spec))
    for polygon in mesh.polygons:
        polygon.use_smooth = True
    plate = bpy.data.objects.new(name, mesh)
    collection.objects.link(plate)
    plate.parent = rig
    group = plate.vertex_groups.new(name="head.x")
    group.add(list(range(len(vertices))), 1.0, "REPLACE")
    bevel = plate.modifiers.new("LFM_FaceplateEdge", "BEVEL")
    bevel.width = .52
    bevel.segments = 4
    armature = plate.modifiers.new("Armature", "ARMATURE")
    armature.object = rig
    apply_shell_modifiers(plate)
    return plate


def cloth_material(spec):
    """Medium-family black pathway using the same four-map PBR contract."""
    name = "LFM_{}_{}_Cloth".format(spec["id"], spec["slug"])
    return clone_medium_pbr_material("PBR_Tactical_black", name)


def webbing_material(spec):
    name = "LFM_{}_{}_Webbing".format(spec["id"], spec["slug"])
    return clone_medium_pbr_material("PBR_Tactical_black", name)


CLOTH_BONE_TOKENS = (
    "root.x", "spine_01.x", "spine_02.x", "spine_03.x", "spine_04.x",
    "spine_05.x",
    "shoulder.", "arm_stretch.", "arm_twist.", "arm_twist_2.",
    "thigh_stretch.", "thigh_twist.", "thigh_twist_2.",
)


def cloth_weight(obj, vertex):
    total = 0.0
    for item in vertex.groups:
        if item.group >= len(obj.vertex_groups):
            continue
        name = obj.vertex_groups[item.group].name
        if any(name == token or name.startswith(token)
               for token in CLOTH_BONE_TOKENS):
            total += item.weight
    return total


def make_cloth_proxy(base, collection, rig, spec):
    """Extract skinned body zones and soften them into a cloth-like overshell.

    The source character has armor anatomy molded into its base surface.  A
    smoothed, slightly offset surface proxy erases that hard segmentation while
    retaining the original skin weights and animation compatibility.
    """
    proxy = duplicate_object(base, collection, rig)
    proxy.name = "LFM_{}_{}_ClothProxy".format(spec["id"], spec["slug"])
    selected_faces = set()
    for polygon in proxy.data.polygons:
        center = sum((proxy.data.vertices[index].co
                      for index in polygon.vertices), Vector()) / len(polygon.vertices)
        # Do not stack a second skinned surface inside the shoulder joint.  It
        # was the source of the dark pinched band visible below the old dome.
        upper_arm_joint = (abs(center.x) > 15.0 and
                           116.0 < center.z < 160.0)
        if upper_arm_joint:
            continue
        score = sum(cloth_weight(proxy, proxy.data.vertices[index])
                    for index in polygon.vertices) / len(polygon.vertices)
        if score >= .20:
            selected_faces.add(polygon.index)

    mesh = proxy.data
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.faces.ensure_lookup_table()
    discard = [face for face in bm.faces if face.index not in selected_faces]
    bmesh.ops.delete(bm, geom=discard, context="FACES")
    loose = [vert for vert in bm.verts if not vert.link_faces]
    if loose:
        bmesh.ops.delete(bm, geom=loose, context="VERTS")
    bm.to_mesh(mesh)
    bm.free()
    mesh.update()

    mesh.materials.clear()
    mesh.materials.append(cloth_material(spec))
    for polygon in mesh.polygons:
        polygon.material_index = 0

    smooth = proxy.modifiers.new("LFM_ClothSurface", "SMOOTH")
    smooth.iterations = 4
    smooth.factor = .18
    apply_shell_modifiers(proxy)

    mesh.update()
    for vertex in mesh.vertices:
        point = vertex.co
        joint_falloff = (smoothstep(17.0, 29.0, abs(point.x)) *
                         (1.0 - smoothstep(35.0, 43.0, abs(point.x))) *
                         smoothstep(116.0, 130.0, point.z) *
                         (1.0 - smoothstep(146.0, 153.0, point.z)))
        offset = .18 - .10 * joint_falloff
        vertex.co += vertex.normal * offset

    solidify = proxy.modifiers.new("LFM_ClothThickness", "SOLIDIFY")
    solidify.thickness = .22
    solidify.offset = 0.0
    solidify.use_even_offset = True
    bevel = proxy.modifiers.new("LFM_ClothEdge", "BEVEL")
    bevel.width = .12
    bevel.segments = 2
    bevel.limit_method = "ANGLE"
    apply_shell_modifiers(proxy)
    return proxy


def make_skinned_box(name, collection, rig, center, dimensions,
                     bone_name, material, bevel=.55):
    cx, cy, cz = center
    hx, hy, hz = (value * .5 for value in dimensions)
    vertices = [
        (cx - hx, cy - hy, cz - hz), (cx + hx, cy - hy, cz - hz),
        (cx + hx, cy + hy, cz - hz), (cx - hx, cy + hy, cz - hz),
        (cx - hx, cy - hy, cz + hz), (cx + hx, cy - hy, cz + hz),
        (cx + hx, cy + hy, cz + hz), (cx - hx, cy + hy, cz + hz),
    ]
    faces = [(0, 1, 2, 3), (4, 7, 6, 5), (0, 4, 5, 1),
             (1, 5, 6, 2), (2, 6, 7, 3), (4, 0, 3, 7)]
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    uv_layer = mesh.uv_layers.new(name="UVMap")
    face_uvs = ((0.08, 0.08), (0.92, 0.08),
                (0.92, 0.92), (0.08, 0.92))
    for polygon in mesh.polygons:
        for loop_index, uv in zip(polygon.loop_indices, face_uvs):
            uv_layer.data[loop_index].uv = uv
    mesh.materials.append(material)
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    obj.parent = rig
    group = obj.vertex_groups.new(name=bone_name)
    group.add(list(range(len(vertices))), 1.0, "REPLACE")
    armature = obj.modifiers.new("Armature", "ARMATURE")
    armature.object = rig
    edge = obj.modifiers.new("LFM_WebbingEdge", "BEVEL")
    edge.width = bevel
    edge.segments = 3
    apply_shell_modifiers(obj)
    return obj


def make_webbing(collection, rig, spec):
    """Add shallow pouches and thigh straps to create a textile/tactical read."""
    material = webbing_material(spec)
    objects = []
    pouch_count = spec.get("pouches", 2)
    pouch_x = {2: (-6.7, 6.7), 3: (-9.0, 0.0, 9.0)}[pouch_count]
    pouch_width = 10.8 if pouch_count == 2 else 7.8
    for index, x in enumerate(pouch_x):
        objects.append(make_skinned_box(
            "LFM_{}_{}_BeltPouch_{:02d}".format(
                spec["id"], spec["slug"], index + 1),
            collection, rig, (x, -18.7, 104.8),
            (pouch_width, 4.1, 9.0), "spine_01.x", material, .75))

    # Low-profile thigh webbing replaces the visual mass of inherited hip and
    # thigh plates while preserving a readable equipment silhouette.
    for side, x in (("L", 15.0), ("R", -15.0)):
        bone = "thigh_stretch.l" if side == "L" else "thigh_stretch.r"
        objects.append(make_skinned_box(
            "LFM_{}_{}_ThighStrap_{}".format(spec["id"], spec["slug"], side),
            collection, rig, (x, -14.2, 78.5),
            (11.8, 2.2, 3.2), bone, material, .38))
    return objects


def soften_light_shell(obj):
    """Reduce plate depth and round the inherited Medium shell treatment."""
    for modifier in obj.modifiers:
        if modifier.type == "SOLIDIFY":
            modifier.thickness *= .68
        elif modifier.type == "BEVEL":
            modifier.width *= 1.22
            modifier.segments = max(3, modifier.segments)


def remap_piece_to_baseline_maps(obj, spec):
    """Preserve Medium material roles while giving Light its own map paths."""
    for index, slot in enumerate(obj.material_slots):
        source = slot.material
        if source is None:
            continue
        target_name = "LFM_{}_{}_{}".format(
            spec["id"], spec["slug"], source.name)
        obj.material_slots[index].material = clone_medium_pbr_material(
            source.name, target_name)


def texture_light_shell(obj, spec):
    """Apply the graphite/crimson/bright-edge full-body armor language."""
    graphite = armor_graphite_material(spec)
    crimson = bloody_crimson_material(spec)
    trim = armor_trim_material(spec)
    original_indices = [polygon.material_index for polygon in obj.data.polygons]
    obj.data.materials.clear()
    obj.data.materials.append(graphite)
    obj.data.materials.append(crimson)
    obj.data.materials.append(trim)

    for polygon, original_index in zip(obj.data.polygons, original_indices):
        if original_index == 1:
            polygon.material_index = 2
        else:
            # The official armor is already segmented into clean shell pieces.
            # Coloring the piece rather than arbitrary triangles preserves the
            # designed silhouette and produces a stable FBX material boundary.
            is_team_plate = any(token in obj.name for token in (
                "ChestPlate", "KneeGuard", "ShinFront"))
            polygon.material_index = 1 if is_team_plate else 0
        polygon.use_smooth = True
    obj.data.update()


def apply_shell_modifiers(obj):
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    modifier_names = [modifier.name for modifier in obj.modifiers
                      if modifier.type != "ARMATURE"]
    for modifier_name in modifier_names:
        modifier = obj.modifiers.get(modifier_name)
        if modifier is not None:
            # Construction modifiers must evaluate in rest/object space.  Some
            # source objects place Armature first; move each authored modifier
            # ahead of it before applying to avoid stack-dependent distortion.
            modifier_index = obj.modifiers.find(modifier.name)
            armature_indices = [index for index, candidate
                                in enumerate(obj.modifiers)
                                if candidate.type == "ARMATURE"]
            if armature_indices and modifier_index > min(armature_indices):
                obj.modifiers.move(modifier_index, min(armature_indices))
            try:
                with bpy.context.temp_override(
                        active_object=obj, object=obj,
                        selected_objects=[obj],
                        selected_editable_objects=[obj]):
                    bpy.ops.object.modifier_apply(modifier=modifier.name)
            except RuntimeError:
                pass
    obj.select_set(False)


def join_meshes(meshes, active, name, rig):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in meshes:
        obj.hide_viewport = False
        obj.hide_set(False)
        obj.select_set(True)
    active.hide_viewport = False
    active.hide_set(False)
    bpy.context.view_layer.objects.active = active
    bpy.context.view_layer.update()
    # Explicit override keeps batch rebuilds reliable when the source .blend
    # was opened from an MCP execution context.
    with bpy.context.temp_override(active_object=active,
                                   object=active,
                                   selected_objects=meshes,
                                   selected_editable_objects=meshes):
        bpy.ops.object.join()
    active.name = name
    active.data.name = name + "_Mesh"
    active.parent = rig
    armature_modifiers = [m for m in active.modifiers if m.type == "ARMATURE"]
    if armature_modifiers:
        armature_modifiers[0].object = rig
        for extra in armature_modifiers[1:]:
            active.modifiers.remove(extra)
    else:
        modifier = active.modifiers.new("Armature", "ARMATURE")
        modifier.object = rig
    return active


def decimated_copy(source, collection, rig, name, ratio):
    copy = duplicate_object(source, collection, rig)
    copy.name = name
    copy.data.name = name + "_Mesh"
    modifier = copy.modifiers.new("LFM_LOD_Decimate", "DECIMATE")
    modifier.ratio = ratio
    modifier.use_collapse_triangulate = True
    apply_shell_modifiers(copy)
    return copy


def build_variant(spec, hunter_head_template):
    key = spec["id"] + "_" + spec["slug"]
    collection = bpy.data.collections.new("LFM_" + key)
    bpy.context.scene.collection.children.link(collection)

    source_rig = bpy.data.objects["OFFICIAL_MEDIUM_RIG"]
    rig = duplicate_object(source_rig, collection)
    rig.data = source_rig.data.copy()
    rig.name = "LFM_" + key + "_Rig"
    rig.data.name = rig.name + "_Armature"
    rig["candidate_id"] = spec["id"]
    rig["candidate_name"] = spec["slug"]
    rig["source"] = SOURCE

    base_source = bpy.data.objects["MEDIUM_BaseBody"]
    base = duplicate_object(base_source, collection, rig)
    base.name = "LFM_" + key + "_Base"
    base.data.materials.clear()
    base.data.materials.append(undersuit_material(spec))
    slim_mesh(base, rig, spec["factors"], shell=False)
    reshape_light_shoulders(base)
    remove_medium_head(base)
    hunter_head = make_hunter_head(
        hunter_head_template, collection, rig, spec)
    cloth = make_cloth_proxy(base, collection, rig, spec)
    webbing = make_webbing(collection, rig, spec)

    retained = []
    for source in bpy.data.objects:
        if source.type != "MESH" or not source.name.startswith("MEDIUM_"):
            continue
        if (source.name == "MEDIUM_BaseBody" or
                "ShoulderShell" in source.name or
                not piece_matches(source, spec["keep"])):
            continue
        piece = duplicate_object(source, collection, rig)
        piece.name = "LFM_" + key + "_" + source.name.replace("MEDIUM_", "")
        remap_piece_to_baseline_maps(piece, spec)
        slim_mesh(piece, rig, spec["factors"], shell=True)
        # Reduce plate coverage and depth, then broaden the inherited bevel.
        # This keeps the family resemblance without retaining Medium's blocky
        # slab proportions.
        center = sum((v.co for v in piece.data.vertices), Vector()) / len(piece.data.vertices)
        coverage_scale = .86 if spec["id"] != "V5" else .80
        for vertex in piece.data.vertices:
            delta = vertex.co - center
            vertex.co = center + delta * coverage_scale
        if spec["id"] == "V3":
            # Controlled asymmetry: protected left shoulder/high flank and
            # opposite lower-body guard remain visually dominant.
            side_boost = 1.08 if ("_L" in piece.name and
                                  "Side" in piece.name) else .94
            for vertex in piece.data.vertices:
                vertex.co = center + (vertex.co - center) * side_boost
        soften_light_shell(piece)
        apply_shell_modifiers(piece)
        retained.append(piece)

    lod0_name = "LFM_" + key + "_LOD0"
    lod0 = join_meshes([base, hunter_head, cloth] + webbing + retained,
                       base, lod0_name, rig)
    lod0["armor_variant"] = spec["label"]
    lod0["design_description"] = spec["description"]
    lod0["retained_shell_groups"] = len(retained)
    lod0["cloth_proxy"] = True
    lod0["light_helmet_sculpt_only"] = False
    lod0["hunter_head_swap"] = True
    lod0["shoulder_cap_reshaped"] = True
    lod0["armpit_proxy_relief"] = True
    lod0["tactical_webbing_pieces"] = len(webbing)
    lod1 = decimated_copy(lod0, collection, rig,
                          "LFM_" + key + "_LOD1", .58)
    lod2 = decimated_copy(lod0, collection, rig,
                          "LFM_" + key + "_LOD2", .24)
    lod0.hide_render = False
    lod0.hide_set(False)
    lod1.hide_render = True
    lod1.hide_set(True)
    lod2.hide_render = True
    lod2.hide_set(True)

    return {"spec": spec, "collection": collection, "rig": rig,
            "lod0": lod0, "lod1": lod1, "lod2": lod2}


def mesh_metrics(obj):
    points = [obj.matrix_world @ v.co for v in obj.data.vertices]
    return {
        "vertices": len(obj.data.vertices),
        "triangles": sum(max(1, len(p.vertices) - 2) for p in obj.data.polygons),
        "bounds_min": [min(p[i] for p in points) for i in range(3)],
        "bounds_max": [max(p[i] for p in points) for i in range(3)],
    }


def export_head_uv_regions(obj):
    """Export sculpt-aware UV masks used to rebuild the Light head maps."""
    mesh = obj.data
    uv_layer = mesh.uv_layers.active
    if uv_layer is None:
        raise RuntimeError("Light LOD0 has no active UV layer")
    triangles = []
    for polygon in mesh.polygons:
        head_weight = sum(exact_group_weight(
            obj, mesh.vertices[index], "head.x")
            for index in polygon.vertices) / len(polygon.vertices)
        if head_weight < .28:
            continue
        loops = list(polygon.loop_indices)
        if len(loops) < 3:
            continue
        center = sum((mesh.vertices[mesh.loops[index].vertex_index].co
                      for index in loops), Vector()) / len(loops)
        abs_x = abs(center.x)
        lower_face = (center.y < -8.7 and 153.5 < center.z < 165.3)
        x_fraction = min(1.0, abs_x / 7.8)
        slit_center_z = 167.15 + .58 * math.pow(x_fraction, 1.7)
        slit = (center.y < -10.0 and abs_x < 8.25 and
                abs(center.z - slit_center_z) < .82)
        for offset in range(1, len(loops) - 1):
            tri_loops = (loops[0], loops[offset], loops[offset + 1])
            triangles.append({
                "uv": [[float(uv_layer.data[index].uv.x),
                        float(uv_layer.data[index].uv.y)]
                       for index in tri_loops],
                "co": [[float(mesh.vertices[
                            mesh.loops[index].vertex_index].co.x),
                        float(mesh.vertices[
                            mesh.loops[index].vertex_index].co.y),
                        float(mesh.vertices[
                            mesh.loops[index].vertex_index].co.z)]
                       for index in tri_loops],
                "lower_face": lower_face,
                "slit": slit,
            })
    path = os.path.join(ARTIFACT_DIR, "head_uv_regions.json")
    with open(path, "w") as stream:
        json.dump({
            "schema": "lfm-head-uv-regions-v1",
            "source_object": obj.name,
            "triangles": triangles,
        }, stream)
    return path


def export_variant(build):
    spec = build["spec"]
    path = os.path.join(
        ASSET_DIR, "SK_LightFromMedium_{}_{}.fbx".format(spec["id"], spec["slug"]))
    bpy.ops.object.select_all(action="DESELECT")
    for obj in (build["rig"], build["lod0"], build["lod1"], build["lod2"]):
        obj.hide_set(False)
        obj.hide_viewport = False
        obj.select_set(True)
    bpy.context.view_layer.objects.active = build["rig"]
    export_objects = [build["rig"], build["lod0"], build["lod1"], build["lod2"]]
    with bpy.context.temp_override(
            active_object=build["rig"], object=build["rig"],
            selected_objects=export_objects,
            selected_editable_objects=export_objects):
        bpy.ops.export_scene.fbx(
            filepath=path,
            use_selection=True,
            object_types={"ARMATURE", "MESH"},
            apply_unit_scale=True,
            apply_scale_options="FBX_SCALE_ALL",
            use_space_transform=True,
            bake_space_transform=False,
            add_leaf_bones=False,
            use_armature_deform_only=True,
            armature_nodetype="NULL",
            bake_anim=False,
            mesh_smooth_type="FACE",
            use_mesh_modifiers=True,
            path_mode="AUTO",
        )
    build["lod1"].hide_render = True
    build["lod1"].hide_set(True)
    build["lod2"].hide_render = True
    build["lod2"].hide_set(True)
    return path


def point_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


def setup_review_scene():
    scene = bpy.context.scene
    try:
        scene.render.engine = "BLENDER_EEVEE_NEXT"
    except TypeError:
        scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 620
    scene.render.resolution_y = 820
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    scene.render.image_settings.color_mode = "RGBA"
    scene.view_settings.look = "AgX - Medium High Contrast"
    scene.world.color = (.004, .007, .012)
    if scene.world.use_nodes:
        background = scene.world.node_tree.nodes.get("Background")
        background.inputs["Color"].default_value = (.004, .007, .012, 1)
        background.inputs["Strength"].default_value = .20

    camera_data = bpy.data.cameras.new("LFM_ReviewCamera")
    camera = bpy.data.objects.new("LFM_ReviewCamera", camera_data)
    bpy.context.scene.collection.objects.link(camera)
    camera.data.type = "ORTHO"
    camera.data.ortho_scale = 2.08
    scene.camera = camera

    def area(name, location, energy, size, color):
        data = bpy.data.lights.new(name, "AREA")
        data.energy = energy
        data.shape = "DISK"
        data.size = size
        data.color = color
        obj = bpy.data.objects.new(name, data)
        bpy.context.scene.collection.objects.link(obj)
        obj.location = location
        point_at(obj, (0, 0, 1.0))

    area("LFM_ReviewKey", (-3.5, -4.5, 4.8), 1050, 4.0, (.82, .94, 1.0))
    area("LFM_ReviewFill", (4.0, -2.0, 2.6), 620, 3.0, (.48, .68, 1.0))
    area("LFM_ReviewRim", (1.5, 3.0, 4.0), 1250, 3.0, (.48, 1.0, .82))

    floor_mat = bpy.data.materials.get("LFM_ReviewFloorMat") or \
        bpy.data.materials.new("LFM_ReviewFloorMat")
    floor_mat.diffuse_color = (.015, .022, .028, 1)
    floor_mesh = bpy.data.meshes.new("LFM_ReviewFloor_Mesh")
    floor_mesh.from_pydata(
        [(-10, -10, 0), (10, -10, 0), (10, 10, 0), (-10, 10, 0)],
        [], [(0, 1, 2, 3)])
    floor = bpy.data.objects.new("LFM_ReviewFloor", floor_mesh)
    bpy.context.scene.collection.objects.link(floor)
    floor.location = (0, 0, -.012)
    floor.name = "LFM_ReviewFloor"
    floor.data.materials.append(floor_mat)
    return camera


def render_variants(builds):
    camera = setup_review_scene()
    # The official source collections remain in the master file as rollback
    # reference, but must not render over the candidates.
    for obj in bpy.data.objects:
        if obj.type == "MESH" and not obj.name.startswith("LFM_"):
            obj.hide_render = True
    views = {
        "front": ((0, -6.0, 1.0), (0, 0, .93)),
        "threequarter": ((3.8, -4.6, 1.15), (0, 0, .96)),
        "back": ((0, 6.0, 1.0), (0, 0, .93)),
    }
    for build in builds:
        for candidate in builds:
            candidate["lod0"].hide_render = candidate is not build
            candidate["lod0"].hide_set(candidate is not build)
            candidate["lod1"].hide_render = True
            candidate["lod2"].hide_render = True
        for view_name, (location, target) in views.items():
            camera.location = location
            point_at(camera, target)
            bpy.context.scene.render.filepath = os.path.join(
                ARTIFACT_DIR,
                "{}_{}_{}.png".format(build["spec"]["id"],
                                      build["spec"]["slug"].lower(), view_name))
            bpy.ops.render.render(write_still=True)


def main():
    ensure_dirs()
    if os.path.abspath(bpy.data.filepath) != os.path.abspath(SOURCE):
        bpy.ops.wm.open_mainfile(filepath=SOURCE)
    clean_generated()
    hunter_head_template = load_hunter_head_template()
    builds = [build_variant(spec, hunter_head_template) for spec in VARIANTS]
    donor_rig = hunter_head_template.parent
    bpy.data.objects.remove(hunter_head_template, do_unlink=True)
    if donor_rig is not None and donor_rig.name != "OFFICIAL_MEDIUM_RIG":
        bpy.data.objects.remove(donor_rig, do_unlink=True)
    head_uv_regions = export_head_uv_regions(builds[2]["lod0"])
    exports = [export_variant(build) for build in builds]
    render_variants(builds)

    metrics = []
    for build, export in zip(builds, exports):
        metrics.append({
            "id": build["spec"]["id"],
            "name": build["spec"]["slug"],
            "description": build["spec"]["description"],
            "retained_shell_groups": int(build["lod0"]["retained_shell_groups"]),
            "fbx": export,
            "lod0": mesh_metrics(build["lod0"]),
            "lod1": mesh_metrics(build["lod1"]),
            "lod2": mesh_metrics(build["lod2"]),
        })
    with open(os.path.join(ARTIFACT_DIR, "metrics.json"), "w") as stream:
        json.dump(metrics, stream, indent=2)

    for build in builds:
        build["lod0"].hide_render = False
        build["lod0"].hide_set(False)
        build["lod1"].hide_render = True
        build["lod1"].hide_set(True)
        build["lod2"].hide_render = True
        build["lod2"].hide_set(True)
    bpy.ops.wm.save_as_mainfile(filepath=MASTER)
    print(json.dumps({"master": MASTER, "exports": exports,
                      "artifact_dir": ARTIFACT_DIR,
                      "head_uv_regions": head_uv_regions,
                      "metrics": metrics}))


main()
