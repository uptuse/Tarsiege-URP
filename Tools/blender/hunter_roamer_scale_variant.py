"""Create a reviewable Kite/Roamer lower-body scale variant.

Run from the V4 hybrid (before its fitted waist transition is added).  The donor
geometry and its leg bones are scaled uniformly around the donor's open waist
rim.  The fitted V5 transition is then rebuilt against the unchanged Kite body.
"""

from pathlib import Path
import collections

import bpy
from mathutils import Vector


REPO = Path("/Users/koshy/Tarsiege-URP")
PERCENT = int(globals().get("SCALE_PERCENT", 90))
if PERCENT not in {90, 85, 80, 75, 70, 65}:
    raise ValueError(f"Unsupported review scale: {PERCENT}")

DONOR_NAME = "Kite_Roamer_Donor_PelvisAndLegs"
RIG_NAME = "root"
donor = bpy.data.objects[DONOR_NAME]
rig = bpy.data.objects[RIG_NAME]
factor = PERCENT / 100.0

# The open cut is the most reliable attachment pivot; unlike a typed height it
# follows the actual donor topology if that donor is revised later.
edge_faces = collections.Counter()
for polygon in donor.data.polygons:
    for edge_key in polygon.edge_keys:
        edge_faces[tuple(sorted(edge_key))] += 1
boundary_edges = [edge for edge, count in edge_faces.items() if count == 1]
boundary_ids = sorted({index for edge in boundary_edges for index in edge})
if not boundary_ids:
    raise RuntimeError("Roamer donor has no open waist boundary")

pivot_z = max(donor.data.vertices[index].co.z for index in boundary_ids)
pivot = Vector((0.0, 0.0, pivot_z))
for vertex in donor.data.vertices:
    vertex.co = pivot + (vertex.co - pivot) * factor
donor.data.update()
donor["review_scale_percent"] = PERCENT
donor["review_scale_pivot_local"] = tuple(pivot)

# Keep the deform rig proportional to the review mesh.  Only the two leg chains
# are changed; the shared pelvis/root and all Kite upper-body bones stay fixed.
leg_tokens = ("thigh", "calf", "shin", "foot", "toe", "ball")
bpy.context.view_layer.objects.active = rig
rig.select_set(True)
bpy.ops.object.mode_set(mode="EDIT")
scaled_bones = []
for bone in rig.data.edit_bones:
    if any(token in bone.name.lower() for token in leg_tokens):
        bone.head = pivot + (bone.head - pivot) * factor
        bone.tail = pivot + (bone.tail - pivot) * factor
        bone.head_radius *= factor
        bone.tail_radius *= factor
        scaled_bones.append(bone.name)
bpy.ops.object.mode_set(mode="OBJECT")
rig.select_set(False)

# Reuse the fitted seam authoring pass, with variant-specific non-destructive
# outputs.  This rebuilds the collar from the scaled donor rim to the untouched
# Kite torso rather than scaling the old collar and opening a gap.
seam_path = REPO / "Tools/blender/hunter_roamer_hybrid_seam_v5.py"
seam_code = seam_path.read_text()
seam_code = seam_code.replace(
    'OUT_BLEND = REPO / "Tools/blender/generated/hunter/SK_Kite_RoamerLowerBody_HybridV5.blend"',
    f'OUT_BLEND = REPO / "Tools/blender/generated/hunter/scale-variants/SK_Kite_RoamerLowerBody_{PERCENT}pct.blend"',
)
seam_code = seam_code.replace(
    'OUT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/roamer-lowerbody-hybrid-v5"',
    f'OUT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/roamer-scale-variants/{PERCENT}pct"',
)

namespace = {"__name__": "__main__"}
exec(compile(seam_code, str(seam_path), "exec"), namespace)
result = dict(namespace["result"])
result.update({
    "scale_percent": PERCENT,
    "scale_factor": factor,
    "pivot_local_z": pivot_z,
    "scaled_leg_bones": scaled_bones,
})
