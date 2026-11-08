#!/usr/bin/env -S blender --background --python
"""Read-only component audit of the immutable Hunter PBRGate pelvis."""

import os

import bpy


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
SOURCE = os.path.join(
    REPO, "Tools", "blender", "generated", "hunter", "SK_Hunter_PBRGate.blend")


def components(obj):
    adjacency = [set() for _ in obj.data.vertices]
    for edge in obj.data.edges:
        a, b = edge.vertices
        adjacency[a].add(b)
        adjacency[b].add(a)
    remaining = set(range(len(obj.data.vertices)))
    result = []
    while remaining:
        seed = remaining.pop()
        stack = [seed]
        found = {seed}
        while stack:
            current = stack.pop()
            linked = adjacency[current] & remaining
            remaining.difference_update(linked)
            found.update(linked)
            stack.extend(linked)
        result.append(sorted(found))
    return sorted(result, key=len, reverse=True)


def main():
    bpy.ops.wm.open_mainfile(filepath=SOURCE)
    for object_name in ("Hunter_LOD0", "HunterBelt_LOD0"):
        obj = bpy.data.objects[object_name]
        print("OBJECT", object_name, "verts", len(obj.data.vertices))
        for index, component in enumerate(components(obj)):
            vertices = [obj.data.vertices[item] for item in component]
            minimum = tuple(round(min(v.co[axis] for v in vertices), 3)
                            for axis in range(3))
            maximum = tuple(round(max(v.co[axis] for v in vertices), 3)
                            for axis in range(3))
            if maximum[2] < 80.0 or minimum[2] > 110.0:
                continue
            print("COMP", index, "count", len(component),
                  "min", minimum, "max", maximum)


if __name__ == "__main__":
    main()
