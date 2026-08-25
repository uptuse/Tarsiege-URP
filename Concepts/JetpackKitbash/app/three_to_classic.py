"""Turn three.module.min.js into a classic script exposing window.THREE (artifact CSP forbids external modules)."""
import re, sys
src = open(sys.argv[1]).read()
i = src.rfind("export{")
assert i > 0, "no export block"
body, exp = src[:i], src[i:]
exp = exp.strip().rstrip(";")
assert exp.endswith("}"), exp[-40:]
inner = exp[len("export{"):-1]
pairs = []
for item in inner.split(","):
    item = item.strip()
    if not item:
        continue
    if " as " in item:
        a, b = item.split(" as ")
        pairs.append(f"{b.strip()}:{a.strip()}")
    else:
        pairs.append(f"{item}:{item}")
out = body + "window.THREE={" + ",".join(pairs) + "};\n"
# module-only syntax guards: import.meta is not used by three core; ensure no stray top-level import
assert "import " not in out[:2000] or "import(" in out[:2000], "unexpected import statement"
open(sys.argv[2], "w").write(out)
print("wrote", sys.argv[2], len(out) // 1024, "KB", len(pairs), "exports")
