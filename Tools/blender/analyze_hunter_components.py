"""Report disconnected source-shell components by bounds and skin region."""

import bpy
import os


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
SOURCE = os.path.join(REPO, "Assets", "Meshes", "Character",
                      "SK_Hunter_Light.fbx")

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=SOURCE)
obj = bpy.data.objects["Hunter_LOD0"]

adjacency = [set() for _ in obj.data.vertices]
for edge in obj.data.edges:
    a, b = edge.vertices
    adjacency[a].add(b)
    adjacency[b].add(a)

remaining = set(range(len(obj.data.vertices)))
components = []
while remaining:
    seed = remaining.pop()
    stack = [seed]
    component = {seed}
    while stack:
        current = stack.pop()
        linked = adjacency[current] & remaining
        remaining.difference_update(linked)
        component.update(linked)
        stack.extend(linked)
    components.append(sorted(component))

group_names = {group.index: group.name for group in obj.vertex_groups}
records = []
for index, component in enumerate(components):
    vertices = [obj.data.vertices[item] for item in component]
    minimum = tuple(min(vertex.co[axis] for vertex in vertices)
                    for axis in range(3))
    maximum = tuple(max(vertex.co[axis] for vertex in vertices)
                    for axis in range(3))
    weights = {}
    for vertex in vertices:
        for link in vertex.groups:
            name = group_names[link.group]
            weights[name] = weights.get(name, 0.0) + link.weight
    dominant = sorted(weights.items(), key=lambda item: item[1], reverse=True)[:4]
    records.append((index, len(component), minimum, maximum, dominant))

print("COMPONENTS", len(records))
for record in sorted(records, key=lambda item: item[1], reverse=True):
    _index, count, minimum, maximum, _dominant = record
    if minimum[2] <= 22.0 or maximum[2] >= 145.0:
        print(record)
