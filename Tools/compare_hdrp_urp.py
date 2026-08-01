#!/usr/bin/env python3
"""HDRP vs URP bookmark comparison: composites, crops, metrics.

Run after a URP Screenshot forge step:  python3 Tools/compare_hdrp_urp.py
Reads  ~/Tarsiege/Screenshots/HDRP_Reference/  (the fixed reference plates)
and    ~/Tarsiege-URP/Screenshots/            (freshly captured)
Writes side-by-sides, diff heatmaps, close-up crops and metrics.json to compare_out/.

Ratio = mean URP luminance / mean HDRP luminance; 1.000 is a perfect match.
night_sky and dusk have INVALID reference plates - see the handoff prompt.
"""
import json, os
import numpy as np
from PIL import Image, ImageDraw, ImageFont

HDRP = os.path.expanduser("~/Tarsiege/Screenshots/HDRP_Reference")
URP = os.path.expanduser("~/Tarsiege-URP/Screenshots")
OUT = os.environ.get("TARSIEGE_COMPARE_OUT",
                     os.path.join(os.path.dirname(os.path.abspath(__file__)), "compare_out"))
os.makedirs(OUT, exist_ok=True)

BOOKMARKS = ["vista","base_wide","base_closeup","turret_hero","interior_hall","dusk",
             "night_sky","planet_vista","storm","landmark","primary_route","weapon_pov","thirdperson"]

def lum(a):  # rec709 luminance on [0,1]
    return 0.2126*a[...,0]+0.7152*a[...,1]+0.0722*a[...,2]

def load(p):
    return np.asarray(Image.open(p).convert("RGB"), dtype=np.float32)/255.0

try:
    FONT = ImageFont.truetype("/System/Library/Fonts/Helvetica.ttc", 48)
    FONT_S = ImageFont.truetype("/System/Library/Fonts/Helvetica.ttc", 32)
except Exception:
    FONT = FONT_S = ImageFont.load_default()

def label(img, text):
    d = ImageDraw.Draw(img, "RGBA")
    d.rectangle([0,0,420,70], fill=(0,0,0,180))
    d.text((16,10), text, fill=(255,255,255,255), font=FONT)
    return img

results = []
for bm in BOOKMARKS:
    h = load(os.path.join(HDRP, bm+".png"))
    u = load(os.path.join(URP, bm+".png"))
    if h.shape != u.shape:
        u = np.asarray(Image.fromarray((u*255).astype(np.uint8)).resize((h.shape[1], h.shape[0]), Image.LANCZOS), dtype=np.float32)/255.0
    lh, lu = lum(h), lum(u)
    ratio = float(lu.mean()/max(lh.mean(),1e-6))
    m = {
        "bookmark": bm,
        "lum_ratio_urp_over_hdrp": round(ratio,3),
        "hdrp_mean_rgb": [round(float(h[...,i].mean()*255),1) for i in range(3)],
        "urp_mean_rgb": [round(float(u[...,i].mean()*255),1) for i in range(3)],
        "hdrp_clip_pct": round(float(((h>=254/255).all(-1)|(h<=1/255).all(-1)).mean()*100),2),
        "urp_clip_pct": round(float(((u>=254/255).all(-1)|(u<=1/255).all(-1)).mean()*100),2),
        "mean_abs_diff": round(float(np.abs(h-u).mean()*255),2),
        "p95_abs_diff": round(float(np.percentile(np.abs(lh-lu),95)*255),2),
    }
    results.append(m)

    # side-by-side (downscale halves to keep files sane)
    W,H = h.shape[1]//2, h.shape[0]//2
    hi = label(Image.fromarray((h*255).astype(np.uint8)).resize((W,H), Image.LANCZOS), "HDRP")
    ui = label(Image.fromarray((u*255).astype(np.uint8)).resize((W,H), Image.LANCZOS), "URP")
    sbs = Image.new("RGB",(W*2+8,H),(20,20,20)); sbs.paste(hi,(0,0)); sbs.paste(ui,(W+8,0))
    d = ImageDraw.Draw(sbs, "RGBA")
    d.rectangle([0,H-52,W*2+8,H], fill=(0,0,0,190))
    d.text((16,H-46), f"{bm}   lum ratio {m['lum_ratio_urp_over_hdrp']}x   meanΔ {m['mean_abs_diff']}/255", fill=(255,255,60), font=FONT_S)
    sbs.save(os.path.join(OUT, f"{bm}_sbs.jpg"), quality=88)

    # diff heatmap
    dmap = np.abs(lh-lu)
    heat = np.zeros((*dmap.shape,3), np.uint8)
    heat[...,0] = np.clip(dmap*4*255,0,255); heat[...,1] = np.clip((dmap*4-1)*255,0,255)
    Image.fromarray(heat).resize((W,H)).save(os.path.join(OUT, f"{bm}_diff.jpg"), quality=80)

    # close-up crop where diff is subtle (mean_abs_diff < 20): crop the max-diff region
    if m["mean_abs_diff"] < 20:
        # find 512x512 window with max summed diff via box filter on downsample
        ds = 8
        small = dmap[::ds,::ds]
        k = 512//ds
        cs = np.cumsum(np.cumsum(small,0),1)
        best, by, bx = -1,0,0
        for y in range(0, small.shape[0]-k, 4):
            for x in range(0, small.shape[1]-k, 4):
                s = cs[y+k,x+k]-cs[y,x+k]-cs[y+k,x]+cs[y,x]
                if s>best: best,by,bx = s,y,x
        Y,X = by*ds, bx*ds
        ch = Image.fromarray((h[Y:Y+512,X:X+512]*255).astype(np.uint8)).resize((512,512))
        cu = Image.fromarray((u[Y:Y+512,X:X+512]*255).astype(np.uint8)).resize((512,512))
        crop = Image.new("RGB",(1032,512),(20,20,20)); crop.paste(label(ch,"HDRP"),(0,0)); crop.paste(label(cu,"URP"),(520,0))
        crop.save(os.path.join(OUT, f"{bm}_crop.jpg"), quality=90)

with open(os.path.join(OUT,"metrics.json"),"w") as f:
    json.dump(results, f, indent=1)
for m in results:
    print(f"{m['bookmark']:15s} ratio {m['lum_ratio_urp_over_hdrp']:>6} meanΔ {m['mean_abs_diff']:>6} p95Δ {m['p95_abs_diff']:>6} clipH {m['hdrp_clip_pct']:>5} clipU {m['urp_clip_pct']:>5}")
