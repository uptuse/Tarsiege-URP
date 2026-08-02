"""Preview and silhouette rendering.

Two jobs:

  --mode beauty      three-quarter clay render under a three-point rig, for
                     looking at the form. Clay on purpose: at this stage the
                     question is whether the *geometry* reads, and colour hides
                     bad geometry.
  --mode silhouette  128 px black-on-white orthographic, three angles. This is
                     the AR-1 input, and it is deliberately tiny -- if a weapon
                     is not identifiable at 128 px it will not be identifiable
                     at 4.8 m in a chase cam either.

EEVEE is used rather than Cycles: these are shape-reading passes, and EEVEE is
roughly two orders of magnitude faster on a CPU-only machine. The Cycles path is
reserved for the high-to-low bakes where it is actually required.
"""

from __future__ import annotations

import argparse
import math
import os
import sys

import bpy
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)


TEXTURED = False


def _argv() -> list[str]:
    return sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []


def _scene_bounds(only_lod0: bool = True) -> tuple[Vector, Vector]:
    lo = Vector((1e9, 1e9, 1e9))
    hi = Vector((-1e9, -1e9, -1e9))
    for obj in bpy.data.objects:
        if obj.type != "MESH":
            continue
        if only_lod0 and not obj.name.endswith("_LOD0"):
            continue
        for corner in obj.bound_box:
            p = obj.matrix_world @ Vector(corner)
            for i in range(3):
                lo[i] = min(lo[i], p[i])
                hi[i] = max(hi[i], p[i])
    return lo, hi


def _hide_non_lod0() -> None:
    for obj in bpy.data.objects:
        if obj.type == "MESH" and not obj.name.endswith("_LOD0"):
            obj.hide_render = True


def _clay() -> bpy.types.Material:
    mat = bpy.data.materials.new("clay")
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (0.42, 0.44, 0.47, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.38
    if "Metallic" in bsdf.inputs:
        bsdf.inputs["Metallic"].default_value = 0.55
    return mat


def _flat_black() -> bpy.types.Material:
    mat = bpy.data.materials.new("sil")
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    emit = nt.nodes.new("ShaderNodeEmission")
    emit.inputs["Color"].default_value = (0, 0, 0, 1)
    emit.inputs["Strength"].default_value = 1.0
    nt.links.new(emit.outputs["Emission"], out.inputs["Surface"])
    return mat


def _assign(mat: bpy.types.Material) -> None:
    for obj in bpy.data.objects:
        if obj.type == "MESH":
            obj.data.materials.clear()
            obj.data.materials.append(mat)


def _camera(name: str, location: Vector, target: Vector, ortho_scale: float | None
            ) -> bpy.types.Object:
    cam_data = bpy.data.cameras.new(name)
    if ortho_scale is not None:
        cam_data.type = "ORTHO"
        cam_data.ortho_scale = ortho_scale
    else:
        cam_data.lens = 85.0
    cam = bpy.data.objects.new(name, cam_data)
    bpy.context.collection.objects.link(cam)
    cam.location = location
    direction = (target - location).normalized()
    cam.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
    return cam


def _three_point(centre: Vector, radius: float) -> None:
    for key, offset, energy, size in (
        ("key", Vector((1.1, -1.3, 1.0)), 900.0, 2.2),
        ("fill", Vector((-1.4, -0.6, 0.25)), 260.0, 3.2),
        ("rim", Vector((-0.5, 1.5, 0.9)), 620.0, 1.6),
    ):
        light = bpy.data.lights.new(key, type="AREA")
        light.energy = energy * max(radius, 0.4) ** 2
        light.size = size * max(radius, 0.4)
        obj = bpy.data.objects.new(key, light)
        bpy.context.collection.objects.link(obj)
        obj.location = centre + offset * radius * 2.6
        d = (centre - obj.location).normalized()
        obj.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()


def _render(path: str, cam: bpy.types.Object, res: int, transparent: bool = False,
            samples: int = 24) -> None:
    scene = bpy.context.scene
    scene.camera = cam
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = res
    scene.render.resolution_y = res
    scene.render.resolution_percentage = 100
    scene.render.film_transparent = transparent
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA" if transparent else "RGB"
    try:
        scene.eevee.taa_render_samples = samples
    except AttributeError:
        pass
    scene.render.filepath = path
    os.makedirs(os.path.dirname(path), exist_ok=True)
    bpy.ops.render.render(write_still=True)


def beauty(out_dir: str, res: int = 900) -> list[str]:
    _hide_non_lod0()
    _assign(_clay())
    lo, hi = _scene_bounds()
    centre = (lo + hi) * 0.5
    radius = max((hi - lo).length * 0.5, 0.25)

    world = bpy.data.worlds.new("w")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.06, 0.065, 0.075, 1)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.7
    bpy.context.scene.world = world
    _three_point(centre, radius)

    written = []
    views = {
        "hero": Vector((1.25, -1.55, 0.72)),
        "flank": Vector((1.9, 0.0, 0.18)),   # Blender +X == the 1P camera flank
        "top": Vector((0.35, -0.35, 2.0)),
    }
    # Frame on the bounding sphere with margin. A 1 m weapon at 85 mm needs real
    # standoff; too little and the ends walk out of frame, which reads as broken
    # geometry when it is only a bad camera.
    lens = 50.0
    fov = 2.0 * math.atan(18.0 / lens)          # 36 mm sensor, half-width 18
    distance = (radius * 1.28) / math.tan(fov * 0.5)
    for name, dirv in views.items():
        cam = _camera(f"cam_{name}", centre + dirv.normalized() * distance,
                      centre, None)
        cam.data.lens = lens
        path = os.path.join(out_dir, f"beauty_{name}.png")
        _render(path, cam, res)
        written.append(path)
    return written


def _pbr(cat: str, tex_dir: str, slug: str) -> bpy.types.Material:
    """Rebuild the generated PBR set as a Blender material.

    Mirrors what the Unity forge binds, so the preview is honest about what
    Stage D actually produced: mask R=metallic, G=AO, B=detail, A=smoothness,
    which means Blender roughness is 1 - alpha.
    """
    mat = bpy.data.materials.new(f"M_{slug}_{cat}")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]

    def load(suffix, non_color=False):
        path = os.path.join(tex_dir, f"{slug}_{cat}_{suffix}.png")
        if not os.path.exists(path):
            return None
        img = bpy.data.images.load(path, check_existing=True)
        if non_color:
            img.colorspace_settings.name = "Non-Color"
        node = nt.nodes.new("ShaderNodeTexImage")
        node.image = img
        return node

    base = load("basecolor")
    if base:
        nt.links.new(base.outputs["Color"], bsdf.inputs["Base Color"])

    mask = load("mask", non_color=True)
    if mask:
        sep = nt.nodes.new("ShaderNodeSeparateColor")
        nt.links.new(mask.outputs["Color"], sep.inputs["Color"])
        nt.links.new(sep.outputs["Red"], bsdf.inputs["Metallic"])
        inv = nt.nodes.new("ShaderNodeMath")
        inv.operation = "SUBTRACT"
        inv.inputs[0].default_value = 1.0
        nt.links.new(mask.outputs["Alpha"], inv.inputs[1])
        nt.links.new(inv.outputs["Value"], bsdf.inputs["Roughness"])

    nrm = load("normal", non_color=True)
    if nrm:
        nm = nt.nodes.new("ShaderNodeNormalMap")
        nm.inputs["Strength"].default_value = 0.85
        nt.links.new(nrm.outputs["Color"], nm.inputs["Color"])
        nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])

    em = load("emissive")
    if em and "Emission Color" in bsdf.inputs:
        nt.links.new(em.outputs["Color"], bsdf.inputs["Emission Color"])
        bsdf.inputs["Emission Strength"].default_value = 2.4
    return mat


def apply_textures(tex_dir: str, slug: str) -> int:
    n = 0
    for obj in bpy.data.objects:
        if obj.type != "MESH":
            continue
        parts = obj.name.split("_")
        if len(parts) < 3:
            continue
        cat = parts[-2]
        obj.data.materials.clear()
        obj.data.materials.append(_pbr(cat, tex_dir, slug))
        n += 1
    return n


def player_view(out_dir: str, width: int = 900, height: int = 560) -> list[str]:
    """THE view that matters: what the player sees from behind the weapon.

    Reconstructed from the project's real 1P rig rather than eyeballed --
    `FirstPersonRig` sits at Unity local (0.18, -0.38, 0.24) with a uniform 0.68
    scale, under a 75-degree FOV camera. Dividing that offset by the rig scale
    and converting Unity -> Blender (bx = -ux, by = uz, bz = uy) puts the eye
    behind, above and to one side of the weapon, which is exactly the three-
    quarter-from-behind read in the in-game reference.

    Every silhouette decision should be checked here first. A weapon can look
    correct in a hero orbit and still read as a blob from the one angle the
    player actually occupies for the entire match.
    """
    _hide_non_lod0()
    if not TEXTURED:
        _assign(_clay())
    lo, hi = _scene_bounds()
    centre = (lo + hi) * 0.5
    radius = max((hi - lo).length * 0.5, 0.25)

    world = bpy.data.worlds.new("wp")
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (0.075, 0.08, 0.09, 1)
    bg.inputs["Strength"].default_value = 0.85
    bpy.context.scene.world = world
    _three_point(centre, radius)

    rig_scale = 0.68
    eye = Vector((0.18 / rig_scale, -0.38 / rig_scale, 0.24 / rig_scale))  # Unity
    eye_b = Vector((-eye.x, eye.z, eye.y))                                 # Blender
    # Unity's rig offset moves the WEAPON relative to the camera, so invert it
    # to get the camera relative to the weapon.
    cam_pos = Vector((-eye_b.x, -eye_b.y, -eye_b.z))
    # Pull back along the same axis. The raw rig offset sits almost on top of the
    # butt, which frames the weapon as a wedge vanishing to a point and hides the
    # entire rear -- the part the player actually stares at. Backing off keeps the
    # angle honest while making the rear silhouette readable.
    # Flatten the look-down. The raw rig places the eye 0.38 m above the GRIP,
    # which is anatomically right but reads as looking down on the weapon from
    # above; the in-game reference sits much closer to the body's own height with
    # the weapon crossing the lower-right of frame. Keep the lateral and rear
    # offset honest, compress the vertical.
    cam_pos = Vector((cam_pos.x * 1.15, cam_pos.y * 1.05, cam_pos.z * 0.42))
    # Aim past and above the weapon so it sits low-right in frame, the way a
    # held viewmodel actually composes, rather than centred like a product shot.
    target = Vector((-0.13, hi.y * 0.42, centre.z + 0.05))

    written = []
    for name, pos in (("player", cam_pos),
                      ("player_high", cam_pos + Vector((0.0, -0.12, 0.20))),
                      ("rear", Vector((0.16, lo.y - 0.50, centre.z + 0.13)))):
        cam = _camera(f"cam_{name}", pos, target, None)
        cam.data.lens = 26.0          # ~70 degree horizontal FOV on 36 mm
        path = os.path.join(out_dir, f"{name}.png")
        _render(path, cam, width, samples=32)
        # _render forces square; set explicitly afterwards is not possible, so
        # re-render at the right aspect
        sc = bpy.context.scene
        sc.render.resolution_x, sc.render.resolution_y = width, height
        sc.render.filepath = path
        bpy.ops.render.render(write_still=True)
        written.append(path)
    return written


def turntable(out_dir: str, frames: int = 12, width: int = 640,
              height: int = 400) -> list[str]:
    """Orbit frames for the review viewer.

    JPEG at a modest size on purpose -- these get base64-embedded into a
    self-contained artifact page, so every kilobyte lands in the HTML.
    """
    _hide_non_lod0()
    if not TEXTURED:
        _assign(_clay())
    lo, hi = _scene_bounds()
    centre = (lo + hi) * 0.5
    radius = max((hi - lo).length * 0.5, 0.25)

    world = bpy.data.worlds.new("wt")
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (0.055, 0.06, 0.07, 1)
    bg.inputs["Strength"].default_value = 0.8
    bpy.context.scene.world = world
    _three_point(centre, radius)

    lens = 55.0
    fov = 2.0 * math.atan(18.0 / lens)
    distance = (radius * 1.16) / math.tan(fov * 0.5)

    scene = bpy.context.scene
    scene.render.image_settings.file_format = "JPEG"
    scene.render.image_settings.quality = 82

    written = []
    for i in range(frames):
        a = 2.0 * math.pi * i / frames
        offset = Vector((math.cos(a), math.sin(a), 0.42)).normalized() * distance
        cam = _camera(f"tt_{i}", centre + offset, centre, None)
        cam.data.lens = lens
        scene.camera = cam
        scene.render.engine = "BLENDER_EEVEE"
        scene.render.resolution_x = width
        scene.render.resolution_y = height
        scene.render.resolution_percentage = 100
        scene.render.film_transparent = False
        try:
            scene.eevee.taa_render_samples = 24
        except AttributeError:
            pass
        path = os.path.join(out_dir, f"tt_{i:02d}.jpg")
        os.makedirs(out_dir, exist_ok=True)
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        written.append(path)
    return written


def silhouette(out_dir: str, res: int = 128) -> list[str]:
    _hide_non_lod0()
    _assign(_flat_black())
    lo, hi = _scene_bounds()
    centre = (lo + hi) * 0.5
    extent = max((hi - lo).x, (hi - lo).y, (hi - lo).z) * 1.06

    world = bpy.data.worlds.new("wsil")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (1, 1, 1, 1)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 1.0
    bpy.context.scene.world = world

    written = []
    views = {
        "side": Vector((1.0, 0.0, 0.0)),
        "quarter": Vector((0.72, -0.66, 0.22)),
        "muzzle": Vector((0.0, 1.0, 0.0)),
    }
    for name, dirv in views.items():
        cam = _camera(f"sil_{name}", centre + dirv.normalized() * extent * 2.0,
                      centre, extent)
        path = os.path.join(out_dir, f"sil_{name}.png")
        _render(path, cam, res, samples=8)
        written.append(path)
    return written


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--blend", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--mode", default="beauty",
                    choices=["beauty", "silhouette", "turntable", "player", "both"])
    ap.add_argument("--res", type=int, default=0)
    ap.add_argument("--frames", type=int, default=12)
    ap.add_argument("--textures", default="", help="texture dir; enables PBR preview")
    ap.add_argument("--slug", default="")
    args = ap.parse_args(_argv())

    bpy.ops.wm.open_mainfile(filepath=args.blend)
    global TEXTURED
    if args.textures and os.path.isdir(args.textures):
        TEXTURED = True
        print('[render] textured:', apply_textures(args.textures, args.slug), 'meshes')
    written: list[str] = []
    if args.mode == "turntable":
        written += turntable(args.out, args.frames)
    if args.mode == "player":
        written += player_view(args.out)
    if args.mode in ("beauty", "both"):
        written += beauty(args.out, args.res or 900)
    if args.mode in ("silhouette", "both"):
        written += silhouette(args.out, args.res or 128 if args.mode != "both" else 128)
    for p in written:
        print("[render]", p)


if __name__ == "__main__":
    main()
