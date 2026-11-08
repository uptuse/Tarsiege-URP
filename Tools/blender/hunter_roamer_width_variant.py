"""Create same-height Kite/Roamer lower-body width/depth variants."""

from pathlib import Path
import collections

import bpy


REPO = Path("/Users/koshy/Tarsiege-URP")
PERCENT = int(globals().get("WIDTH_PERCENT", 90))
if PERCENT not in {90, 85, 80, 75, 70, 65}:
    raise ValueError(f"Unsupported width review scale: {PERCENT}")

DONOR_NAME = "Kite_Roamer_Donor_PelvisAndLegs"
RIG_NAME = "root"
donor = bpy.data.objects[DONOR_NAME]
rig = bpy.data.objects[RIG_NAME]
factor = PERCENT / 100.0

# Thin only across X/Y. Z is deliberately never assigned, preserving the exact
# original waist, knee, ankle, sole, and total lower-body heights.
original_z = [vertex.co.z for vertex in donor.data.vertices]
for vertex in donor.data.vertices:
    vertex.co.x *= factor
    vertex.co.y *= factor
donor.data.update()
if any(abs(vertex.co.z - z) > 1e-8 for vertex, z in zip(donor.data.vertices, original_z)):
    raise RuntimeError("Height-lock failed while thinning donor geometry")
donor["review_width_percent"] = PERCENT
donor["height_locked"] = True

# Move the paired leg chains inward and thin their envelopes, but retain every
# bone's head/tail Z so animation landmarks stay at the donor's original height.
leg_tokens = ("thigh", "calf", "shin", "foot", "toe", "ball")
bpy.context.view_layer.objects.active = rig
rig.select_set(True)
bpy.ops.object.mode_set(mode="EDIT")
scaled_bones = []
for bone in rig.data.edit_bones:
    if any(token in bone.name.lower() for token in leg_tokens):
        head_z, tail_z = bone.head.z, bone.tail.z
        bone.head.x *= factor
        bone.head.y *= factor
        bone.tail.x *= factor
        bone.tail.y *= factor
        bone.head.z = head_z
        bone.tail.z = tail_z
        bone.head_radius *= factor
        bone.tail_radius *= factor
        scaled_bones.append(bone.name)
bpy.ops.object.mode_set(mode="OBJECT")
rig.select_set(False)

# Rebuild the donor-to-Kite collar from the newly thinned open rim.
seam_path = REPO / "Tools/blender/hunter_roamer_hybrid_seam_v5.py"
seam_code = seam_path.read_text()
seam_code = seam_code.replace(
    'OUT_BLEND = REPO / "Tools/blender/generated/hunter/SK_Kite_RoamerLowerBody_HybridV5.blend"',
    f'OUT_BLEND = REPO / "Tools/blender/generated/hunter/width-variants/SK_Kite_RoamerLowerBody_Width{PERCENT}.blend"',
)
seam_code = seam_code.replace(
    'OUT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/roamer-lowerbody-hybrid-v5"',
    f'OUT_DIR = REPO / "Artifacts/concepts/light-hunter-rescue/roamer-width-variants/{PERCENT}pct"',
)
namespace = {"__name__": "__main__"}
exec(compile(seam_code, str(seam_path), "exec"), namespace)

result = dict(namespace["result"])
result.update({
    "width_percent": PERCENT,
    "width_factor": factor,
    "height_locked": True,
    "z_min": min(original_z),
    "z_max": max(original_z),
    "scaled_leg_bones": scaled_bones,
})
