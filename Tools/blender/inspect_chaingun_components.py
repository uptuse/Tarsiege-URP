"""Print disconnected-component bounds for the authored chaingun donor mesh."""

import os
import sys

import bpy
from mathutils import Vector


def components(mesh):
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
        connected = []
        while stack:
            current = stack.pop()
            connected.append(current)
            for neighbor in adjacency[current]:
                if neighbor not in seen:
                    seen.add(neighbor)
                    stack.append(neighbor)
        result.append(connected)
    return result


source = sys.argv[sys.argv.index("--") + 1]
bpy.ops.object.select_all(action="SELECT")
bpy.ops.object.delete(use_global=False)
bpy.ops.import_scene.fbx(filepath=os.path.abspath(source))

for obj in bpy.context.scene.objects:
    if obj.type != "MESH":
        continue
    found = components(obj.data)
    print("MESH %s vertices=%d components=%d" %
          (obj.name, len(obj.data.vertices), len(found)))
    rows = []
    for index, component in enumerate(found):
        points = [obj.data.vertices[i].co for i in component]
        low = Vector((min(p.x for p in points), min(p.y for p in points),
                      min(p.z for p in points)))
        high = Vector((max(p.x for p in points), max(p.y for p in points),
                       max(p.z for p in points)))
        rows.append((index, len(component), (low + high) * .5, high - low))
    for index, count, center, size in sorted(rows, key=lambda row: -row[1]):
        print("  %4d v=%4d center=(% .4f,% .4f,% .4f) "
              "size=(%.4f,%.4f,%.4f)" %
              (index, count, center.x, center.y, center.z,
               size.x, size.y, size.z))
