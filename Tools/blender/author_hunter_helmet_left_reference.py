"""Build a Hunter helmet matching the supplied red left-helmet reference."""

import bpy
import os
import runpy
from mathutils import Matrix


REPO = "/Users/koshy/Tarsiege-URP"
FRESH_SCRIPT = os.path.join(REPO, "Tools", "blender",
                            "author_hunter_helmet_fresh.py")
OUTPUT_BLEND = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter",
    "SK_Hunter_FullBodyParityReview_LeftHelmet.blend")
PREFIX = "HunterLeft_Helmet_"
BODY_NAME = "HunterLeft_Body"


def clear_left():
    for obj in list(bpy.data.objects):
        if (obj.name == BODY_NAME or obj.name.startswith(PREFIX) or
                obj.get("left_reference", False)):
            bpy.data.objects.remove(obj, do_unlink=True)


def mirror_outline(points):
    return [(-x, z) for x, z in reversed(points)]


def crest_prism(name, x_center, half_width, profile, armature, mat, rig_helper):
    vertices = []
    for x in (x_center - half_width, x_center + half_width):
        vertices.extend((x, y, z) for y, z in profile)
    count = len(profile)
    faces = []
    for side in (0, 1):
        base = side * count
        if side == 0:
            faces.append(tuple(base + index for index in range(count)))
        else:
            faces.append(tuple(base + index for index in reversed(range(count))))
    for index in range(count):
        nxt = (index + 1) % count
        faces.append((index, nxt, count + nxt, count + index))
    mesh = bpy.data.meshes.new(PREFIX + name + "_Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(PREFIX + name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.data.materials.append(mat)
    for polygon in obj.data.polygons:
        polygon.use_smooth = False
    rig_helper(obj, armature)
    bevel = obj.modifiers.new("Crest edge bevel", "BEVEL")
    bevel.width = .10
    bevel.segments = 2
    return obj


def main():
    helpers = runpy.run_path(FRESH_SCRIPT)
    helper_globals = helpers["build_shell"].__globals__
    helper_globals["PREFIX"] = PREFIX
    helper_globals["RINGS"] = (
        (152.8, 6.2, 4.80, .35),
        (154.8, 7.4, 5.90, .45),
        (158.2, 8.65, 7.05, .55),
        (162.8, 9.45, 7.85, .65),
        (167.2, 9.65, 8.05, .70),
        (171.0, 8.75, 7.55, .55),
        (174.2, 6.80, 6.45, .35),
        (176.25, 4.35, 4.30, .20),
        (177.0, 1.90, 2.05, .10),
    )
    clear_left()
    source_body = bpy.data.objects.get("HunterFresh_Body")
    armature = bpy.data.objects.get("root")
    if source_body is None or armature is None:
        raise RuntimeError("Fresh body branch and root armature must be loaded")
    body = source_body.copy()
    body.data = source_body.data.copy()
    body.name = BODY_NAME
    body.data.name = BODY_NAME + "_Mesh"
    bpy.context.scene.collection.objects.link(body)
    body.hide_viewport = False
    body.hide_render = False

    make_material = helpers["material"]
    gunmetal = make_material("LeftRef_Gunmetal", (.045, .055, .060), .62, .31)
    dark = make_material("LeftRef_Dark", (.012, .016, .018), .28, .42)
    red = make_material("LeftRef_RedArmor", (.40, .055, .028), .48, .32)
    red_dark = make_material("LeftRef_RedDark", (.20, .025, .016), .44, .37)
    steel = make_material("LeftRef_Steel", (.34, .36, .34), .70, .25)
    amber = make_material("LeftRef_AmberLens", (1.0, .31, .025), .22, .12)

    build_shell = helpers["build_shell"]
    build_panel = helpers["build_faceplate"]
    shell = build_shell(armature, red_dark, red_dark)
    pieces = [shell]

    pieces.append(build_panel(
        armature, red, name="CrownPlate",
        outline=[
            (-7.7, 167.1), (-6.8, 172.0), (-4.2, 175.2),
            (-1.8, 176.7), (0.0, 176.9), (1.8, 176.7),
            (4.2, 175.2), (6.8, 172.0), (7.7, 167.1),
        ], proud=.30, burial=.82))

    eye_frame_left = [
        (-8.0, 167.15), (-1.0, 166.72), (-1.18, 162.72),
        (-4.5, 162.15), (-7.55, 163.25), (-8.20, 165.25),
    ]
    for suffix, outline in (("L", eye_frame_left),
                            ("R", mirror_outline(eye_frame_left))):
        pieces.append(build_panel(armature, red_dark,
                                  name="EyeFrame_" + suffix,
                                  outline=outline, proud=.43, burial=.82))

    lens_left = [
        (-7.15, 166.10), (-1.72, 165.76), (-1.84, 163.98),
        (-4.35, 163.50), (-6.68, 164.12), (-7.28, 165.08),
    ]
    for suffix, outline in (("L", lens_left),
                            ("R", mirror_outline(lens_left))):
        pieces.append(build_panel(armature, amber,
                                  name="Lens_" + suffix,
                                  outline=outline, proud=.57, burial=.70))

    cheek_left = [
        (-7.65, 163.15), (-3.05, 161.15), (-2.55, 157.10),
        (-4.65, 154.05), (-6.75, 155.05), (-8.00, 158.35),
    ]
    for suffix, outline in (("L", cheek_left),
                            ("R", mirror_outline(cheek_left))):
        pieces.append(build_panel(armature, steel,
                                  name="Cheek_" + suffix,
                                  outline=outline, proud=.38, burial=.86))

    pieces.append(build_panel(
        armature, steel, name="NoseBridge",
        outline=[(-1.05, 167.0), (1.05, 167.0), (1.50, 161.0),
                 (0.0, 158.85), (-1.50, 161.0)],
        proud=.54, burial=.76))
    pieces.append(build_panel(
        armature, dark, name="Respirator",
        outline=[(-2.45, 160.30), (2.45, 160.30), (2.85, 156.15),
                 (1.55, 153.65), (-1.55, 153.65), (-2.85, 156.15)],
        proud=.48, burial=.82))
    pieces.append(build_panel(
        armature, red, name="Chin",
        outline=[(-2.70, 156.1), (2.70, 156.1), (2.05, 153.25),
                 (0.0, 152.85), (-2.05, 153.25)],
        proud=.61, burial=.68))

    # Four deterministic respirator slots; their spacing and widths are paired.
    for index, (left, right) in enumerate(((-1.65, -1.05), (-.80, -.20),
                                           (.20, .80), (1.05, 1.65))):
        pieces.append(build_panel(
            armature, gunmetal, name="Vent_%02d" % index,
            outline=[(left, 159.15), (right, 159.15),
                     (right - .08, 155.25), (left + .08, 155.25)],
            proud=.62, burial=.62))

    pieces.append(build_panel(
        armature, steel, name="CrownSpine",
        outline=[(-.62, 176.75), (.62, 176.75), (1.02, 168.0),
                 (0.0, 166.9), (-1.02, 168.0)],
        proud=.52, burial=.65))

    rig_helper = helpers["add_head_rig"]
    pieces.append(crest_prism(
        "CenterCrest", 0.0, .58,
        [(-6.2, 172.6), (-4.5, 177.1), (-.5, 178.35),
         (3.6, 176.4), (4.8, 173.4)],
        armature, red, rig_helper))
    for side in (-1.0, 1.0):
        pieces.append(crest_prism(
            "CrownRail_" + ("L" if side < 0 else "R"),
            side * 2.15, .24,
            [(-5.3, 172.0), (-3.4, 175.4), (.2, 176.1),
             (3.2, 174.6), (4.0, 172.8)],
            armature, steel, rig_helper))

    for piece in pieces:
        piece["left_reference"] = True

    source_body.hide_viewport = True
    source_body.hide_render = True
    for obj in bpy.data.objects:
        if obj.name.startswith("HunterFresh_Helmet_"):
            obj.hide_viewport = True
            obj.hide_render = True
    bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)
    return {"blend": OUTPUT_BLEND, "body": body.name,
            "pieces": [piece.name for piece in pieces]}


if __name__ == "__main__":
    print(main())
