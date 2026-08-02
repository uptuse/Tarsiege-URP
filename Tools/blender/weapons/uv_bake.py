"""Stage C -- UV unwrap and bake.

Runs on a built .blend and writes, per material category, the two masks the
texture stage needs:

    <cat>_ao.png          ambient occlusion  -> drives cavity grime
    <cat>_curv.png        curvature          -> drives edge wear

SIMPLIFICATION, STATED PLAINLY
------------------------------
The plan calls for a high-poly to low-poly normal bake. This does NOT do that.
It bakes both maps from the low-poly onto itself.

That is a real reduction, and here is why it is still worth having: the bevel
pass already put genuine chamfer geometry on every hard edge, so a self-bake of
curvature finds those chamfers and produces an edge-wear mask that follows the
actual form. What is lost is the ability to carry detail that exists ONLY in a
high-poly -- screw threads, fine panel chamfers, surface damage. Adding that
means building a second, denser mesh per part and caging the bake, which is a
Stage B change, not a Stage C one.

Cycles is required for baking (EEVEE cannot). This machine has no GPU compute
device configured, so bakes are CPU and sample counts are kept low deliberately.
"""

from __future__ import annotations

import argparse
import os
import sys

import bpy

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)


def _argv() -> list[str]:
    return sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []


def lod0_objects() -> list[bpy.types.Object]:
    return [o for o in bpy.data.objects
            if o.type == "MESH" and o.name.endswith("_LOD0")]


def category_of(name: str) -> str:
    # "{Variant}_{Category}_LOD0"
    parts = name.split("_")
    return parts[-2] if len(parts) >= 3 else "Misc"


def unwrap(obj: bpy.types.Object, angle: float = 66.0, margin: float = 0.004) -> None:
    """Smart UV project.

    Angle-based rather than seam-driven: these meshes are unions of many small
    lofted parts with no authored seams, and a 66 degree limit lands islands on
    the panel and chamfer boundaries the bevel pass created.
    """
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    if not obj.data.uv_layers:
        obj.data.uv_layers.new(name="UVMap")
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=angle * 3.14159265 / 180.0,
                             island_margin=margin, scale_to_bounds=False)
    bpy.ops.object.mode_set(mode="OBJECT")


def _bake_material(name: str, mode: str) -> bpy.types.Material:
    """A material whose emission is the quantity we want to bake.

    Baking EMIT of a Pointiness-driven ramp is the cheapest way to get a real
    curvature map out of Cycles -- far cheaper than a cavity bake and it needs no
    second mesh.
    """
    mat = bpy.data.materials.new(f"bake_{mode}_{name}")
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    if mode == "curv":
        geo = nt.nodes.new("ShaderNodeNewGeometry")
        ramp = nt.nodes.new("ShaderNodeValToRGB")
        ramp.color_ramp.elements[0].position = 0.42
        ramp.color_ramp.elements[1].position = 0.58
        emit = nt.nodes.new("ShaderNodeEmission")
        nt.links.new(geo.outputs["Pointiness"], ramp.inputs["Fac"])
        nt.links.new(ramp.outputs["Color"], emit.inputs["Color"])
        nt.links.new(emit.outputs["Emission"], out.inputs["Surface"])
    else:
        diff = nt.nodes.new("ShaderNodeBsdfDiffuse")
        nt.links.new(diff.outputs["BSDF"], out.inputs["Surface"])
    return mat


def bake(obj: bpy.types.Object, out_dir: str, size: int, samples: int) -> dict:
    cat = category_of(obj.name)
    written = {}
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = samples
    scene.cycles.use_denoising = False
    scene.render.bake.use_selected_to_active = False
    scene.render.bake.margin = max(4, size // 128)

    for mode, bake_type in (("ao", "AO"), ("curv", "EMIT")):
        img = bpy.data.images.new(f"{cat}_{mode}", size, size)
        mat = _bake_material(cat, mode)
        tex = mat.node_tree.nodes.new("ShaderNodeTexImage")
        tex.image = img
        mat.node_tree.nodes.active = tex

        obj.data.materials.clear()
        obj.data.materials.append(mat)

        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        try:
            bpy.ops.object.bake(type=bake_type)
        except RuntimeError as exc:
            print(f"[bake] {cat}/{mode} failed: {exc}", file=sys.stderr)
            continue

        path = os.path.join(out_dir, f"{cat}_{mode}.png")
        os.makedirs(out_dir, exist_ok=True)
        img.filepath_raw = path
        img.file_format = "PNG"
        img.save()
        written[mode] = path
        print(f"[bake] {cat}/{mode} -> {path}")
    return written


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--blend", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--size", type=int, default=1024)
    ap.add_argument("--samples", type=int, default=12)
    args = ap.parse_args(_argv())

    bpy.ops.wm.open_mainfile(filepath=args.blend)

    # bake only LOD0; the lower rungs share its UVs and maps
    objs = lod0_objects()
    if not objs:
        raise SystemExit("no *_LOD0 meshes in the blend")

    for obj in objs:
        obj.hide_render = False
        unwrap(obj)
        bake(obj, args.out, args.size, args.samples)

    # keep the unwrapped result so the exporter can reuse the UVs
    bpy.ops.wm.save_as_mainfile(filepath=args.blend)
    print(f"[uv_bake] {len(objs)} categories baked, UVs written back to {args.blend}")


if __name__ == "__main__":
    main()
