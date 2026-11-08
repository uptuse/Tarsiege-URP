"""Audit the twenty unique-receiver disc conversion .blend sources."""

import json
from pathlib import Path

import bpy


root = Path(__file__).resolve().parents[2]
source_dir = root / "Tools" / "blender" / "generated" / "disc_conversion20"
records = []
for path in sorted(source_dir.glob("SpinfusorModel_*.blend")):
    bpy.ops.wm.open_mainfile(filepath=str(path), load_ui=False)
    objects = list(bpy.context.scene.objects)
    foundations = [obj for obj in objects if obj.get("receiver_foundation")]
    record = {
        "file": path.name,
        "disc_nodes": sum(obj.name == "DiscProjectile" for obj in objects),
        "rail_nodes": sum(obj.name == "DiscTopRailRecoil" for obj in objects),
        "foundations": len(foundations),
        "source": bpy.context.scene.get("disc_conversion_receiver_source", ""),
        "source_label": bpy.context.scene.get("disc_conversion_receiver_label", ""),
        "unique_index": bpy.context.scene.get("disc_conversion_unique_receiver_index", -1),
        "visible_spinfusor_body": bpy.context.scene.get("visible_spinfusor_body", True),
        "foundation_dimensions": [round(value, 3) for value in foundations[0].dimensions] if foundations else [],
        "untagged_meshes": [
            obj.name for obj in objects
            if obj.type == "MESH" and "disc_conversion_variant" not in obj
        ],
    }
    records.append(record)

labels = [record["source_label"] for record in records]
valid = (
    len(records) == 20
    and len(set(labels)) == 20
    and all(record["disc_nodes"] == 1 for record in records)
    and all(record["rail_nodes"] == 1 for record in records)
    and all(record["foundations"] == 1 for record in records)
    and all(record["visible_spinfusor_body"] is False for record in records)
    and all(not record["untagged_meshes"] for record in records)
    and sorted(record["unique_index"] for record in records) == list(range(20))
)
print("DISC_CONVERSION_AUDIT=" + json.dumps({"valid": valid, "records": records}, sort_keys=True))
if not valid:
    raise RuntimeError("Disc conversion audit failed")
