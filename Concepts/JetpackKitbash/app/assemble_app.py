#!/usr/bin/env python3
"""assemble_app.py — inline three.js, the packed parts and the mockup presets into the Kitbash Bench HTML.
usage: assemble_app.py template.html three.classic.js parts.json manifest.json out.html"""
import json, sys
tpl, three, parts, manifest, out = sys.argv[1:6]
html = open(tpl).read()
three_js = open(three).read()
parts_json = open(parts).read()
m = json.load(open(manifest))
presets = {}
for k, v in m.items():
    presets[k] = {"name": v["name"], "class": v["class"],
                  "parts": [{kk: r[kk] for kk in ("part", "material", "loc", "rot_euler_deg", "scale", "mirrored", "size") if kk in r} for r in v["parts"]],
                  "emitters": [{"name": e["name"], "pos": e["pos"], "dir": e["dir"]} for e in v["emitters"]]}
presets_json = json.dumps(presets, separators=(",", ":"))
def safe(s):
    return s.replace("</script", "<\\/script")
html = html.replace("{{THREE}}", three_js).replace("{{PARTS}}", safe(parts_json)).replace("{{PRESETS}}", safe(presets_json))
open(out, "w").write(html)
print("wrote", out, round(len(html) / 1024 / 1024, 2), "MB; presets", len(presets))
