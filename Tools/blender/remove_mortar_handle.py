"""Remove the Cybertron donor's detached carry-handle assembly and re-export FBX.

Run with Blender, not system Python:
  blender -b --python Tools/blender/remove_mortar_handle.py -- INPUT.fbx OUTPUT.fbx

The handle is five disconnected mesh islands inside Object_7. The component-count
checks make this fail loudly if the donor mesh changes instead of deleting unrelated
geometry from a future revision.
"""

import os
import sys

import bpy


HANDLE_COMPONENTS = (25, 60, 63, 89, 105)
EXPECTED_VERTEX_COUNTS = (93, 56, 53, 35, 21)
ORIGINAL_BODY_VERTEX_COUNT = 9080
CLEAN_BODY_VERTEX_COUNT = ORIGINAL_BODY_VERTEX_COUNT - sum(EXPECTED_VERTEX_COUNTS)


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
    result.sort(key=len, reverse=True)
    return result


def main(source, output):
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    bpy.ops.import_scene.fbx(filepath=os.path.abspath(source))

    body = next(
        (obj for obj in bpy.context.scene.objects
         if obj.type == "MESH" and obj.name == "Object_7"),
        None,
    )
    if body is None:
        raise RuntimeError("Mortar donor mesh Object_7 was not found")

    if len(body.data.vertices) == ORIGINAL_BODY_VERTEX_COUNT:
        components = connected_components(body.data)
        actual_counts = tuple(len(components[index]) for index in HANDLE_COMPONENTS)
        if actual_counts != EXPECTED_VERTEX_COUNTS:
            raise RuntimeError(
                "Mortar topology changed; expected handle component sizes %s, got %s"
                % (EXPECTED_VERTEX_COUNTS, actual_counts)
            )

        remove = [
            vertex
            for component_index in HANDLE_COMPONENTS
            for vertex in components[component_index]
        ]
        bpy.context.view_layer.objects.active = body
        body.select_set(True)
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="DESELECT")
        bpy.ops.object.mode_set(mode="OBJECT")
        for vertex_index in remove:
            body.data.vertices[vertex_index].select = True
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.delete(type="VERT")
        bpy.ops.object.mode_set(mode="OBJECT")
        print("Removed %d handle vertices" % len(remove))
    elif len(body.data.vertices) == CLEAN_BODY_VERTEX_COUNT:
        print("Handle geometry is already absent")
    else:
        raise RuntimeError(
            "Mortar topology changed; expected %d or %d body vertices, got %d"
            % (ORIGINAL_BODY_VERTEX_COUNT, CLEAN_BODY_VERTEX_COUNT,
               len(body.data.vertices))
        )

    # The donor ships with a skeletal hierarchy even though the gun is static. Keeping
    # that hierarchy made Unity import the cleaned pieces as SkinnedMeshRenderers and
    # allowed them to vanish when no Animator updated their bounds. Bake the current
    # authored shape and export only ordinary mesh objects.
    mesh_objects = [obj for obj in bpy.context.scene.objects if obj.type == "MESH"]
    for obj in mesh_objects:
        bpy.context.view_layer.objects.active = obj
        obj.select_set(True)
        for modifier in list(obj.modifiers):
            if modifier.type == "ARMATURE":
                bpy.ops.object.modifier_apply(modifier=modifier.name)
        world = obj.matrix_world.copy()
        obj.parent = None
        obj.matrix_world = world
        obj.select_set(False)

    for obj in list(bpy.context.scene.objects):
        if obj.type != "MESH":
            bpy.data.objects.remove(obj, do_unlink=True)

    bpy.ops.export_scene.fbx(
        filepath=os.path.abspath(output),
        use_selection=False,
        object_types={"MESH"},
        apply_unit_scale=True,
        add_leaf_bones=False,
        bake_anim=False,
        path_mode="AUTO",
    )
    print("Exported clean static mortar to %s" % output)


if __name__ == "__main__":
    args = sys.argv[sys.argv.index("--") + 1:]
    if len(args) != 2:
        raise SystemExit("Expected INPUT.fbx OUTPUT.fbx")
    main(args[0], args[1])
