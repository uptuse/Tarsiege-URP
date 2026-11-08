import bpy
import json
import math
import os


ROOT = "/Users/koshy/Tarsiege-URP"
OUTPUT_BLEND = os.path.join(
    ROOT,
    "Tools/blender/generated/hunter/"
    "SK_Hunter_Light_GaleFamilyShellsV4_LowerBackStraight.blend",
)
REPORT_PATH = os.path.join(
    ROOT, "Artifacts/reviews/light-family-shells-v4-lower-back/build_report.json")
BODY_NAME = "Hunter_LOD0_BackWaistV1"
KEY_NAME = "LowerBackStraighten_V4"


def smoothstep(value):
    value = max(0.0, min(1.0, value))
    return value * value * (3.0 - 2.0 * value)


def correction(coordinate):
    """Return a localized +Y correction for the rear lumbar valley.

    Hunter local coordinates are centimeters. Front is -Y and back is +Y.
    The old silhouette collapses to y=0 around z=113 cm between healthy rear
    contours near y=4.5--5.3 cm. A 3.35 cm peak correction retains a modest
    lumbar curve while removing the unnatural notch.
    """
    z = coordinate.z
    if not 99.0 <= z <= 125.5:
        return 0.0

    if z <= 112.5:
        z_mask = smoothstep((z - 99.0) / 13.5)
    else:
        z_mask = smoothstep((125.5 - z) / 13.0)

    # Restrict the change to the rear surface and feather it toward the flanks.
    back_mask = smoothstep((coordinate.y + 6.5) / 7.0)
    side_mask = 1.0 - smoothstep((abs(coordinate.x) - 7.5) / 9.5)
    return 3.35 * z_mask * back_mask * side_mask


def current_mix_coordinates(obj):
    keys = obj.data.shape_keys
    if keys is None:
        return [vertex.co.copy() for vertex in obj.data.vertices]
    basis = keys.key_blocks.get("Basis")
    coordinates = [point.co.copy() for point in basis.data]
    for key in keys.key_blocks:
        if key == basis or abs(key.value) < 1e-8:
            continue
        for index, point in enumerate(key.data):
            coordinates[index] += (point.co - basis.data[index].co) * key.value
    return coordinates


def add_additive_shape(obj):
    before = current_mix_coordinates(obj)
    if obj.data.shape_keys is None:
        obj.shape_key_add(name="Basis", from_mix=False)
    basis = obj.data.shape_keys.key_blocks["Basis"]
    key = obj.data.shape_keys.key_blocks.get(KEY_NAME)
    if key is None:
        key = obj.shape_key_add(name=KEY_NAME, from_mix=False)

    changed = 0
    peak = 0.0
    for index, coordinate in enumerate(before):
        delta = correction(coordinate)
        key.data[index].co = basis.data[index].co
        if delta > 1e-6:
            key.data[index].co.y += delta
            changed += 1
            peak = max(peak, delta)
    key.value = 1.0
    return {"changed_vertices": changed, "peak_cm": peak}


body = bpy.data.objects.get(BODY_NAME)
if body is None:
    raise RuntimeError("V3 Hunter body is missing")

results = {BODY_NAME: add_additive_shape(body)}
for obj in bpy.data.objects:
    if obj.type == "MESH" and obj.name.startswith("FAMILYV3_"):
        results[obj.name] = add_additive_shape(obj)

body["lower_back_revision"] = "V4"
body["lower_back_strategy"] = (
    "Localized additive lumbar correction; 99-125.5 cm; rear-only; flank feather; "
    "same field applied to conformal shells")

os.makedirs(os.path.dirname(REPORT_PATH), exist_ok=True)
report = {
    "source": bpy.data.filepath,
    "output": OUTPUT_BLEND,
    "shape_key": KEY_NAME,
    "objects": results,
}
with open(REPORT_PATH, "w", encoding="utf-8") as handle:
    json.dump(report, handle, indent=2)

bpy.ops.wm.save_as_mainfile(filepath=OUTPUT_BLEND)
result = report
