#!/usr/bin/env python3
"""Is the residual HDRP-vs-URP difference fog, or missing bounce?

Fog signature:    lifts the black point, compresses local contrast, desaturates —
                  and all three grow with distance (upper image bands = far).
Missing-GI sig.:  lifts shadows roughly uniformly, no distance dependence,
                  contrast preserved.
"""
import os
import numpy as np
from PIL import Image

HDRP = os.path.expanduser("~/Tarsiege/Screenshots/HDRP_Reference")
URP = os.path.expanduser("~/Tarsiege-URP/Screenshots")
SHOTS = ["vista", "landmark", "base_wide", "turret_hero", "primary_route"]


def load(p):
    return np.asarray(Image.open(p).convert("RGB"), dtype=np.float32) / 255.0


def lum(a):
    return 0.2126 * a[..., 0] + 0.7152 * a[..., 1] + 0.0722 * a[..., 2]


def sat(a):
    mx, mn = a.max(-1), a.min(-1)
    return (mx - mn) / np.maximum(mx, 1e-6)


def local_contrast(l, step=8):
    # std-dev of 8x8 tiles: fog flattens texture detail, exposure changes do not
    h, w = l.shape
    t = l[:h // step * step, :w // step * step].reshape(h // step, step, w // step, step)
    return t.std(axis=(1, 3)).mean()


print(f"{'shot':14s} {'band':6s} {'blackpt H/U':>16s} {'contrast H/U':>16s} {'sat H/U':>14s}")
print("-" * 74)
for s in SHOTS:
    h, u = load(f"{HDRP}/{s}.png"), load(f"{URP}/{s}.png")
    if h.shape != u.shape:
        continue
    lh, lu = lum(h), lum(u)
    sh, su = sat(h), sat(u)
    H = h.shape[0]
    # sky occupies the top in these framings; sample terrain bands only
    bands = {"far": (int(H * 0.42), int(H * 0.58)),
             "mid": (int(H * 0.58), int(H * 0.75)),
             "near": (int(H * 0.75), H)}
    for name, (a, b) in bands.items():
        bp_h, bp_u = np.percentile(lh[a:b], 5) * 255, np.percentile(lu[a:b], 5) * 255
        c_h, c_u = local_contrast(lh[a:b]) * 255, local_contrast(lu[a:b]) * 255
        s_h, s_u = sh[a:b].mean(), su[a:b].mean()
        print(f"{s:14s} {name:6s} {bp_h:7.1f}/{bp_u:6.1f}   {c_h:7.2f}/{c_u:6.2f}   "
              f"{s_h:6.3f}/{s_u:5.3f}")
    print()
