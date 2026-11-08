#!/usr/bin/env -S blender --background --python
"""Report disconnected donor-mesh components for intentional surface zoning."""

import collections

import bpy


obj = bpy.data.objects["Kite_Roamer_Donor_PelvisAndLegs"]
adjacency = collections.defaultdict(set)
for edge in obj.data.edges:
    a, b = edge.vertices
    adjacency[a].add(b)
    adjacency[b].add(a)

remaining = set(range(len(obj.data.vertices)))
components = []
while remaining:
    start = remaining.pop()
    stack = [start]
    component = {start}
    while stack:
        index = stack.pop()
        for neighbor in adjacency[index]:
            if neighbor in remaining:
                remaining.remove(neighbor)
                component.add(neighbor)
                stack.append(neighbor)
    components.append(component)

vertex_to_component = {}
for component_index, component in enumerate(components):
    for vertex_index in component:
        vertex_to_component[vertex_index] = component_index

polygon_counts = collections.Counter()
for polygon in obj.data.polygons:
    indices = {vertex_to_component[index] for index in polygon.vertices}
    if len(indices) == 1:
        polygon_counts[next(iter(indices))] += 1

rows = []
for index, component in enumerate(components):
    points = [obj.matrix_world @ obj.data.vertices[v].co for v in component]
    rows.append({
        "component": index,
        "vertices": len(component),
        "polygons": polygon_counts[index],
        "x": (min(p.x for p in points), max(p.x for p in points)),
        "y": (min(p.y for p in points), max(p.y for p in points)),
        "z": (min(p.z for p in points), max(p.z for p in points)),
    })

for row in sorted(rows, key=lambda value: (-value["polygons"], value["component"])):
    print("ROAMER_COMPONENT", row)
