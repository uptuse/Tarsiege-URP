#!/usr/bin/env python3
"""Export authored, surface-projected decal paths for the V11 donor UV atlas.

Run with Blender after opening SK_Kite_Roamer80_SurfaceAuthoredV11.blend.  The
paths are deliberately specified against anatomical/armor landmarks in world
space, then ray-cast onto the real donor mesh.  That keeps every stroke glued to
an existing plate and avoids tiled or random texture placement.
"""

import json
import math
from pathlib import Path

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree
from mathutils.geometry import barycentric_transform


REPO = Path(__file__).resolve().parents[2]
OUT = REPO / "Artifacts/concepts/light-hunter-rescue/material-audit/donor_uv_paths.json"
DONOR = "Kite_Roamer_Donor_PelvisAndLegs"


def ellipse(cx, cz, rx, rz, start=0.0, end=360.0, count=96):
    return [
        (cx + rx * math.cos(math.radians(a)),
         cz + rz * math.sin(math.radians(a)))
        for a in [start + (end - start) * i / (count - 1) for i in range(count)]
    ]


def poly(points, closed=False):
    result = list(points)
    if closed and result and result[0] != result[-1]:
        result.append(result[0])
    return result


def mirrored_front_path(points):
    return [points, [(-x, z) for x, z in points]]


def build_authored_paths():
    gale_front = []
    gale_back = []
    forge_front = []
    forge_back = []

    # GALE: concentric, flowing and deliberately broken circular language.
    for sign in (-1, 1):
        cx = sign * .112
        gale_front += [
            ellipse(cx, .735, .052, .078, 24, 326),
            ellipse(cx, .735, .031, .047, 38, 300),
            ellipse(cx, .505, .035, .038, 12, 310),
            ellipse(cx, .335, .041, .076, 38, 316),
            ellipse(cx, .335, .024, .048, 52, 284),
            ellipse(cx, .095, .058, .035, 18, 166),
        ]
        gale_back += [
            ellipse(sign * .074, .940, .052, .066, 210 if sign < 0 else -30,
                    505 if sign < 0 else 265),
            ellipse(cx, .718, .043, .070, 42, 308),
            ellipse(cx, .330, .034, .068, 44, 304),
        ]

    gale_front += [
        ellipse(0.0, .965, .063, .057, 18, 342),
        ellipse(0.0, .965, .038, .034, 30, 322),
        poly([(-.066, .995), (-.038, 1.020), (0.0, 1.028),
              (.038, 1.020), (.066, .995)]),
    ]
    gale_back += [
        poly([(-.142, 1.018), (-.090, 1.040), (0.0, 1.047),
              (.090, 1.040), (.142, 1.018)]),
        poly([(-.116, .875), (-.074, .896), (0.0, .906),
              (.074, .896), (.116, .875)]),
    ]

    # FORGE: segmented hexes, rails and offset chevrons.  No crotch V.
    for sign in (-1, 1):
        cx = sign * .112
        forge_front += [
            poly([(cx-.045, .790), (cx-.055, .735), (cx-.034, .670),
                  (cx+.022, .654), (cx+.052, .708), (cx+.045, .774)], True),
            poly([(cx-.026, .768), (cx-.033, .724), (cx-.015, .690),
                  (cx+.025, .696), (cx+.032, .741), (cx+.014, .766)], True),
            poly([(cx-.037, .537), (cx-.043, .500), (cx-.020, .472),
                  (cx+.026, .478), (cx+.041, .512), (cx+.020, .539)], True),
            poly([(cx-.035, .410), (cx-.046, .336), (cx-.026, .264),
                  (cx+.026, .247), (cx+.044, .318), (cx+.032, .395)]),
            poly([(cx-.018, .397), (cx-.026, .332), (cx-.012, .285),
                  (cx+.018, .274), (cx+.026, .335), (cx+.016, .382)]),
            poly([(cx-.055, .120), (cx-.028, .144), (cx+.030, .144),
                  (cx+.057, .118)]),
        ]
        forge_back += [
            poly([(sign*.025, .985), (sign*.070, 1.014), (sign*.124, .988),
                  (sign*.128, .930), (sign*.084, .892), (sign*.036, .914)], True),
            poly([(cx-.038, .785), (cx-.048, .724), (cx-.026, .663),
                  (cx+.032, .658), (cx+.046, .718), (cx+.032, .776)], True),
            poly([(cx-.032, .400), (cx-.043, .332), (cx-.025, .270),
                  (cx+.025, .258), (cx+.039, .327), (cx+.029, .390)]),
        ]

    forge_front += [
        poly([(-.136, 1.018), (-.086, 1.041), (-.030, 1.041),
              (0.0, 1.027), (.030, 1.041), (.086, 1.041), (.136, 1.018)]),
        poly([(-.122, .950), (-.078, .972), (-.032, .972)]),
        poly([(.032, .972), (.078, .972), (.122, .950)]),
    ]
    forge_back += [
        poly([(-.142, 1.020), (-.090, 1.046), (-.028, 1.046)]),
        poly([(.028, 1.046), (.090, 1.046), (.142, 1.020)]),
    ]

    return {
        "Gale": {"front": gale_front, "back": gale_back},
        "Forge": {"front": forge_front, "back": forge_back},
    }


def main():
    obj = bpy.data.objects[DONOR]
    mesh = obj.data
    mesh.calc_loop_triangles()
    uv_layer = mesh.uv_layers.active.data
    world = obj.matrix_world
    inv = world.inverted()

    vertices = [world @ vertex.co for vertex in mesh.vertices]
    triangles = [tuple(tri.vertices) for tri in mesh.loop_triangles]
    bvh = BVHTree.FromPolygons(vertices, triangles, all_triangles=True)

    def project(x, z, view):
        if view == "front":
            origin, direction = Vector((x, -1.0, z)), Vector((0, 1, 0))
        else:
            origin, direction = Vector((x, 1.0, z)), Vector((0, -1, 0))
        location, _normal, tri_index, _distance = bvh.ray_cast(origin, direction, 2.0)
        if location is None:
            return None
        tri = mesh.loop_triangles[tri_index]
        coords = [vertices[index] for index in tri.vertices]
        uvs = [Vector((*uv_layer[loop].uv, 0.0)) for loop in tri.loops]
        uv = barycentric_transform(location, *coords, *uvs)
        return [float(uv.x), float(uv.y)]

    back_glute = []
    front_flex = []
    for tri in mesh.loop_triangles:
        coords = [vertices[index] for index in tri.vertices]
        center = sum(coords, Vector()) / 3.0
        normal = (coords[1] - coords[0]).cross(coords[2] - coords[0]).normalized()
        if (.865 <= center.z <= 1.015 and center.y >= .035 and
                abs(center.x) <= .155 and normal.y >= .12):
            back_glute.append([
                [float(uv_layer[loop].uv.x), float(uv_layer[loop].uv.y)]
                for loop in tri.loops
            ])

        # Flexible undersuit bridge below the rigid waist yoke.  The footprint
        # widens smoothly toward the hips but terminates before the small upper
        # pelvic shell, preventing team paint from turning the crotch into a
        # long metallic codpiece.  This is selected from the real donor surface
        # and exported through its native UVs; no screen-space paint is used.
        flex_half_width = .052 + max(0.0, center.z - .805) * .46
        if (.805 <= center.z <= .935 and center.y <= -.025 and
                abs(center.x) <= flex_half_width and normal.y <= -.12):
            front_flex.append([
                [float(uv_layer[loop].uv.x), float(uv_layer[loop].uv.y)]
                for loop in tri.loops
            ])

    exported = {
        "atlas_size": 4096,
        "regions": {
            "back_glute": back_glute,
            "front_flex": front_flex,
        },
        "teams": {},
    }
    for team, views in build_authored_paths().items():
        exported["teams"][team] = {}
        for view, paths in views.items():
            projected_paths = []
            for path in paths:
                current = []
                for x, z in path:
                    uv = project(x, z, view)
                    if uv is None:
                        if len(current) >= 2:
                            projected_paths.append(current)
                        current = []
                        continue
                    if current and (abs(uv[0] - current[-1][0]) > .08 or
                                    abs(uv[1] - current[-1][1]) > .08):
                        if len(current) >= 2:
                            projected_paths.append(current)
                        current = []
                    current.append(uv)
                if len(current) >= 2:
                    projected_paths.append(current)
            exported["teams"][team][view] = projected_paths

    OUT.parent.mkdir(parents=True, exist_ok=True)
    OUT.write_text(json.dumps(exported, indent=2))
    print("[KiteDonorUV] wrote", OUT)
    for team, views in exported["teams"].items():
        print(team, {view: len(paths) for view, paths in views.items()})
    print("regions", {name: len(tris) for name, tris in exported["regions"].items()})


if __name__ == "__main__":
    main()
