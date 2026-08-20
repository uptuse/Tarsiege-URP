"""Extract one authored cartridge body from the chaingun donor as a static FBX.

Run with Blender, not system Python:
  blender -b --python Tools/blender/extract_chaingun_casing.py -- INPUT.fbx OUTPUT.fbx
"""

import os
import sys

import bpy
from mathutils import Vector


CASING_COMPONENT = 135
EXPECTED_VERTEX_COUNT = 52


def connected_components(mesh):
    adjacency = {vertex.index: [] for vertex in mesh.vertices}
    for edge in mesh.edges:
        a, b = edge.vertices
        adjacency[a].append(b)
        adjacency[b].append(a)

    seen = set()
    result = []
    for vertex in mesh.vertices:
        if vertex.index in seen:
            continue
        stack = [vertex.index]
        seen.add(vertex.index)
        component = []
        while stack:
            current = stack.pop()
            component.append(current)
            for neighbor in adjacency[current]:
                if neighbor not in seen:
                    seen.add(neighbor)
                    stack.append(neighbor)
        result.append(component)
    return result


def main(source, output):
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    bpy.ops.import_scene.fbx(filepath=os.path.abspath(source))

    donor = next(
        (obj for obj in bpy.context.scene.objects
         if obj.type == "MESH" and obj.name == "Object_2"),
        None,
    )
    if donor is None:
        raise RuntimeError("Chaingun donor mesh Object_2 was not found")

    components = connected_components(donor.data)
    source_vertices = components[CASING_COMPONENT]
    if len(source_vertices) != EXPECTED_VERTEX_COUNT:
        raise RuntimeError(
            "Chaingun topology changed; component %d expected %d vertices, got %d"
            % (CASING_COMPONENT, EXPECTED_VERTEX_COUNT, len(source_vertices))
        )

    selected = set(source_vertices)
    mapping = {old: new for new, old in enumerate(source_vertices)}
    vertices = [donor.data.vertices[index].co.copy() for index in source_vertices]
    faces = [
        [mapping[index] for index in polygon.vertices]
        for polygon in donor.data.polygons
        if all(index in selected for index in polygon.vertices)
    ]
    if not faces:
        raise RuntimeError("Authored casing component contains no faces")

    low = Vector((min(p.x for p in vertices), min(p.y for p in vertices),
                  min(p.z for p in vertices)))
    high = Vector((max(p.x for p in vertices), max(p.y for p in vertices),
                   max(p.z for p in vertices)))
    center = (low + high) * .5
    vertices = [point - center for point in vertices]

    mesh = bpy.data.meshes.new("ChaingunCasing_Authored")
    mesh.from_pydata(vertices, [], faces)
    mesh.update(calc_edges=True)
    casing = bpy.data.objects.new("ChaingunCasing_Authored", mesh)
    bpy.context.collection.objects.link(casing)

    for obj in list(bpy.context.scene.objects):
        if obj != casing:
            bpy.data.objects.remove(obj, do_unlink=True)

    casing.select_set(True)
    bpy.context.view_layer.objects.active = casing
    bpy.ops.export_scene.fbx(
        filepath=os.path.abspath(output),
        use_selection=True,
        object_types={"MESH"},
        apply_unit_scale=True,
        add_leaf_bones=False,
        bake_anim=False,
        path_mode="AUTO",
    )
    print("Extracted authored casing: %d vertices, %d faces, size %s -> %s" %
          (len(vertices), len(faces), tuple(high - low), output))


if __name__ == "__main__":
    args = sys.argv[sys.argv.index("--") + 1:]
    if len(args) != 2:
        raise SystemExit("Expected INPUT.fbx OUTPUT.fbx")
    main(args[0], args[1])
