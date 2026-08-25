"""Headless smoke test for tarsiege_kitbash_addon.py: register, load frame, add parts, fit/orient/mirror/bake,
emitters, validate, export manifest + fbx.  Run: blender -b --python addon_smoke.py -- <addon.py> <library.blend> <outdir>"""
import bpy, sys, os, importlib.util
argv = sys.argv[sys.argv.index("--") + 1:]
addon, lib, outdir = argv
spec = importlib.util.spec_from_file_location("tarsiege_kitbash_addon", addon)
mod = importlib.util.module_from_spec(spec); spec.loader.exec_module(mod)
mod.register()
bpy.ops.wm.read_factory_settings(use_empty=True)
mod.register() if not hasattr(bpy.types.Scene, "kitbash") else None
s = bpy.context.scene.kitbash
s.library = lib; s.export_dir = outdir; s.layout_name = "SMOKE_Layout"; s.jet_class = "Medium"
print("load_frame:", bpy.ops.kitbash.load_frame())
root = mod.find_root(bpy.context); assert root and tuple(round(v, 3) for v in root.location) == (0.0, 0.26, 1.335), root.location
assert not [i for i in bpy.data.images if i.name != "Render Result"], "images should be stripped"
s.ship = "R35"; s.role = "nozzle"
print("refresh:", bpy.ops.kitbash.refresh_parts(), "parts", len(s.parts))
assert len(s.parts) > 5
s.fit_axis = "mid"; s.fit_size = 0.1
bpy.context.scene.cursor.location = root.location + mod.Vector((0.2, 0.1, 0.1))
print("add_part:", bpy.ops.kitbash.add_part(part_name="R35_p041"))
noz = bpy.context.active_object; assert noz.parent == root and abs(noz.scale.x - 0.1 / 0.115) < 0.02, noz.scale
s.orient_axis = "+Y"; print("orient:", bpy.ops.kitbash.orient())
print("mirror:", bpy.ops.kitbash.mirror()); assert noz.modifiers.get("KB_Mirror")
print("bake:", bpy.ops.kitbash.bake_mirror()); assert bpy.data.objects.get(noz.name + "_R")
s.emitter_tag = "UL"; print("emitter:", bpy.ops.kitbash.add_emitter()); assert bpy.data.objects.get("JetEmitter_UL")
print("add wing:", bpy.ops.kitbash.add_part(part_name="R35_p005"))
wing = bpy.context.active_object
s.drop_axis = "-Y"; print("drop:", bpy.ops.kitbash.drop())
s.origin_face = "+X"; print("origin:", bpy.ops.kitbash.origin())
bpy.context.view_layer.objects.active = noz; print("attach:", bpy.ops.kitbash.attach())
s.material = "Signal_Gale"; print("material:", bpy.ops.kitbash.assign_material())
print("validate:", bpy.ops.kitbash.validate())
print("manifest:", bpy.ops.kitbash.export_manifest()); assert os.path.exists(os.path.join(outdir, "SMOKE_Layout.manifest.json"))
print("fbx:", bpy.ops.kitbash.export_fbx()); assert os.path.exists(os.path.join(outdir, "SMOKE_Layout.fbx"))
print("snapshot:", bpy.ops.kitbash.snapshot()); assert os.path.exists(os.path.join(outdir, "SMOKE_Layout_hero.png"))
mod.unregister()
print("ADDON SMOKE OK")
