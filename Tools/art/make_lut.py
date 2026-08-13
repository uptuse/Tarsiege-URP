#!/usr/bin/env python3
"""Generate URP ColorLookup strip LUTs (32x32x32 -> 1024x32 PNG). Stdlib only.

Layout, matching URP's ApplyLut2D: the strip is size*size wide and size tall.
x = blue_block * size + red_index, and y is the GREEN axis. Unity textures put
(0,0) at bottom-left while PNG row 0 is the top, so green is written inverted.

The identity LUT is the self-test: apply it and the image must not change. If a
"neutral" grade shifts anything, the layout is wrong, not the grade.
"""
import struct, zlib, sys, os

SIZE = 32


def write_png(path, width, height, rows_rgb):
    raw = b"".join(b"\x00" + bytes(row) for row in rows_rgb)

    def chunk(tag, data):
        c = struct.pack(">I", len(data)) + tag + data
        return c + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(raw, 9))
    png += chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(png)


def clamp01(v):
    return 0.0 if v < 0.0 else (1.0 if v > 1.0 else v)


def build(grade):
    """grade: (r,g,b) in 0..1 -> (r,g,b) in 0..1"""
    w, h = SIZE * SIZE, SIZE
    rows = []
    for y_png in range(h):
        # PNG row 0 is the top = green 1.0
        g = (h - 1 - y_png) / (h - 1)
        row = bytearray()
        for x in range(w):
            b = (x // SIZE) / (SIZE - 1)
            r = (x % SIZE) / (SIZE - 1)
            nr, ng, nb = grade(r, g, b)
            row += bytes((int(round(clamp01(nr) * 255)),
                          int(round(clamp01(ng) * 255)),
                          int(round(clamp01(nb) * 255))))
        rows.append(row)
    return w, h, rows


def luma(r, g, b):
    return 0.2126 * r + 0.7152 * g + 0.0722 * b


def make_grade(sat, warm, lift, contrast, sky_cool):
    """sat: 1.0 keeps saturation, <1 desaturates.
       warm: pushes mids toward khaki/amber.
       lift: raises shadows (crushes less).
       contrast: S-curve strength around 0.5.
       sky_cool: cools the brightest values so sky separates from ground."""
    def grade(r, g, b):
        l = luma(r, g, b)
        # desaturate toward luma
        r = l + (r - l) * sat
        g = l + (g - l) * sat
        b = l + (b - l) * sat
        # warm the midtones: strongest at l=0.5, tapering at both ends
        midw = 1.0 - abs(l - 0.5) * 2.0
        r += warm * midw * 0.10
        g += warm * midw * 0.045
        b -= warm * midw * 0.055
        # cool the highlights so the sky lifts away from the terrain
        hi = max(0.0, (l - 0.62) / 0.38)
        b += sky_cool * hi * 0.09
        r -= sky_cool * hi * 0.025
        # lift shadows
        r = r + lift * (1.0 - r) * 0.14
        g = g + lift * (1.0 - g) * 0.14
        b = b + lift * (1.0 - b) * 0.14
        # gentle S-curve
        def scurve(v):
            v = clamp01(v)
            return v + contrast * (v * v * (3.0 - 2.0 * v) - v)
        return scurve(r), scurve(g), scurve(b)
    return grade


VARIANTS = {
    # name:            sat   warm  lift  contrast sky_cool
    "identity":       (1.00, 0.00, 0.00, 0.00, 0.00),
    "L1_gentle":      (0.82, 0.35, 0.30, 0.18, 0.35),
    "L2_broadside":   (0.68, 0.55, 0.45, 0.28, 0.55),
    "L3_bleak":       (0.55, 0.30, 0.55, 0.38, 0.75),
}

if __name__ == "__main__":
    outdir = sys.argv[1]
    os.makedirs(outdir, exist_ok=True)
    for name, p in VARIANTS.items():
        w, h, rows = build(make_grade(*p))
        path = os.path.join(outdir, "LUT_%s.png" % name)
        write_png(path, w, h, rows)
        print("%s  %dx%d  sat=%.2f warm=%.2f lift=%.2f contrast=%.2f cool=%.2f"
              % (path, w, h, p[0], p[1], p[2], p[3], p[4]))
