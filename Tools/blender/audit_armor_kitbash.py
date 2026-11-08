#!/usr/bin/env -S blender --background --python
"""Inventory connected armor shells in the Hunter-family source meshes."""

import bpy
import collections
import os


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
MODELS = {
    "HunterHuman": "Assets/Meshes/Character/SK_Hunter_Human.fbx",
    "HunterVendor": "Assets/FaxLab3D/SciFiRobotCharactersPack/Models/SK_Hunter.fbx",
    "Tactical": "Assets/FaxLab3D/SciFiRobotCharactersPack/Models/SK_Tactical.fbx",
    "Exterminator": "Assets/FaxLab3D/SciFiRobotCharactersPack/Models/SK_Exterminator.fbx",
    "Trooper": "Assets/ThirdParty/SciFiTrooper/Models/SK_SciFiTrooperManV3.fbx",
}


def components(mesh):
    neighbors = [[] for _ in mesh.vertices]
    for edge in mesh.edges:
        a, b = edge.vertices
        neighbors[a].append(b)
        neighbors[b].append(a)
    unseen = set(range(len(mesh.vertices)))
    result = []
    while unseen:
        seed = unseen.pop()
        todo = [seed]
        found = [seed]
        while todo:
            index = todo.pop()
            for other in neighbors[index]:
                if other in unseen:
                    unseen.remove(other)
                    todo.append(other)
                    found.append(other)
        result.append(found)
    return result


def main():
    for label, relative_path in MODELS.items():
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.ops.import_scene.fbx(filepath=os.path.join(REPO, relative_path))
        candidates = [obj for obj in bpy.context.scene.objects
                      if obj.type == "MESH" and "LOD0" in obj.name]
        if not candidates and label == "Trooper":
            candidates = [obj for obj in bpy.context.scene.objects
                          if obj.type == "MESH" and obj.vertex_groups]
        if not candidates:
            print("MISSING", label)
            continue
        obj = max(candidates, key=lambda item: len(item.data.vertices))
        islands = components(obj.data)
        records = []
        for island_index, indices in enumerate(islands):
            if len(indices) < 12:
                continue
            points = [obj.matrix_world @ obj.data.vertices[index].co
                      for index in indices]
            minimum = [min(point[axis] for point in points) for axis in range(3)]
            maximum = [max(point[axis] for point in points) for axis in range(3)]
            center = [(minimum[axis] + maximum[axis]) * .5 for axis in range(3)]
            size = [maximum[axis] - minimum[axis] for axis in range(3)]
            weights = collections.defaultdict(float)
            for index in indices:
                for link in obj.data.vertices[index].groups:
                    weights[obj.vertex_groups[link.group].name] += link.weight
            dominant = sorted(weights.items(), key=lambda item: item[1], reverse=True)[:3]
            records.append((len(indices), island_index, center, size, dominant))
        records.sort(reverse=True)
        print("\nMODEL", label, "islands", len(islands), "listed", len(records))
        for count, island_index, center, size, dominant in records[:90]:
            print("PART %03d verts=%4d center=(% .3f,% .3f,% .3f) "
                  "size=(%.3f,%.3f,%.3f) bones=%s" % (
                      island_index, count, center[0], center[1], center[2],
                      size[0], size[1], size[2],
                      ",".join(name for name, _ in dominant)))


if __name__ == "__main__":
    main()
