#!/usr/bin/env python3
"""Author Gale/Forge Hunter paint coverage and tattoo masks in the existing UVs.

Gale uses nested contour/ring motifs; Forge uses chevrons, rails, and datum ticks.
Both are deterministic and island-aware. The vendor-neutral albedo is the authority
for material identity: bright ceramic receives team paint while the dark flexible
undersuit remains exposed. Existing B/A weather channels are preserved exactly.
"""

import os
import cv2
import numpy as np
from PIL import Image


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
CONTROL = os.path.join(REPO, "Assets", "Textures", "Character",
                       "T_Hunter_ArmorControl.png")
NORMAL = os.path.join(REPO, "Assets", "FaxLab3D", "SciFiRobotCharactersPack",
                      "Textures", "T_Hunter_NormalGL.png")
NEUTRAL_BASE = os.path.join(
    REPO, "Assets", "FaxLab3D", "SciFiRobotCharactersPack", "Textures",
    "T_Hunter_BaseColor_NeutralPaint.png")
OUT_DIR = os.path.join(REPO, "Assets", "Textures", "Character")


def component_masks(occupancy):
    count, labels, stats, _ = cv2.connectedComponentsWithStats(occupancy, 8)
    result = []
    for label in range(1, count):
        x, y, width, height, area = stats[label]
        if area < 240:
            continue
        component = np.uint8(labels == label) * 255
        result.append((component, x, y, width, height, area))
    return result


def clipped_draw(canvas, component, draw):
    temporary = np.zeros_like(canvas)
    draw(temporary)
    np.maximum(canvas, cv2.bitwise_and(temporary, component), out=canvas)


def gale_pattern(occupancy):
    pattern = np.zeros_like(occupancy)
    for component, x, y, width, height, area in component_masks(occupancy):
        distance = cv2.distanceTransform(component, cv2.DIST_L2, 5)
        # Three thin, manufactured contour echoes create the approved all-over
        # tattoo density while following the actual UV shell instead of crossing
        # from one armor part to another.
        pattern[(distance >= 4.5) & (distance <= 6.0)] = 235
        if area > 2600:
            pattern[(distance >= 13.0) & (distance <= 14.6)] = 205
        if area > 7000:
            pattern[(distance >= 23.0) & (distance <= 24.8)] = 175

        if area < 1800 or min(width, height) < 24:
            continue
        center = (x + width // 2, y + height // 2)
        axes = (max(5, int(width * .18)), max(5, int(height * .18)))

        def rings(target):
            cv2.ellipse(target, center, axes, 0, 18, 342, 255, 2, cv2.LINE_AA)
            inner = (max(3, int(axes[0] * .55)), max(3, int(axes[1] * .55)))
            cv2.ellipse(target, center, inner, 0, 35, 325, 235, 2, cv2.LINE_AA)
            # A deliberate open spiral tail; it reads as carved script, not a target.
            points = np.array([
                (center[0], center[1]),
                (center[0] + int(width * .10), center[1] - int(height * .08)),
                (center[0] + int(width * .18), center[1] + int(height * .02)),
                (center[0] + int(width * .10), center[1] + int(height * .16)),
            ], np.int32)
            cv2.polylines(target, [points], False, 235, 2, cv2.LINE_AA)

            # Four authored circuit roots leave the spiral at unequal angles.
            # Their asymmetry within each island keeps Gale organic, while the UV
            # atlas's mirrored shells preserve the suit's overall bilateral read.
            roots = (
                ((-.12, -.03), (-.28, -.18), (-.40, -.12)),
                ((.10, -.12), (.25, -.28), (.38, -.22)),
                ((-.08, .12), (-.22, .26), (-.34, .34)),
                ((.13, .08), (.29, .17), (.40, .08)),
            )
            for root in roots:
                branch = np.array([
                    (center[0] + int(width * px),
                     center[1] + int(height * py))
                    for px, py in root
                ], np.int32)
                cv2.polylines(target, [branch], False, 215, 1, cv2.LINE_AA)
                end = tuple(branch[-1])
                cv2.circle(target, end, 2, 225, 1, cv2.LINE_AA)

        clipped_draw(pattern, component, rings)
    return cv2.bitwise_and(pattern, occupancy)


def forge_pattern(occupancy):
    pattern = np.zeros_like(occupancy)
    for component, x, y, width, height, area in component_masks(occupancy):
        distance = cv2.distanceTransform(component, cv2.DIST_L2, 5)
        pattern[(distance >= 4.5) & (distance <= 6.0)] = 235
        if area > 2600:
            pattern[(distance >= 12.0) & (distance <= 13.6)] = 205
        if area > 7000:
            pattern[(distance >= 21.0) & (distance <= 22.8)] = 175
        if area < 1800 or min(width, height) < 24:
            continue
        cx = x + width // 2
        top = y + int(height * .23)
        bottom = y + int(height * .78)

        def datum(target):
            # Nested down-pointing chevrons, the Forge team's fabricated/datum motif.
            for scale, value in ((.28, 255), (.18, 220)):
                half = int(width * scale)
                rise = int(height * scale * .45)
                points = np.array([
                    (cx - half, top), (cx, top + rise), (cx + half, top)
                ], np.int32)
                cv2.polylines(target, [points], False, value, 2, cv2.LINE_AA)
            cv2.line(target, (cx, top + int(height * .12)),
                     (cx, bottom), 235, 2, cv2.LINE_AA)
            tick_half = max(4, int(width * .10))
            for fraction in (.48, .62, .76):
                yy = y + int(height * fraction)
                cv2.line(target, (cx - tick_half, yy), (cx + tick_half, yy),
                         220, 2, cv2.LINE_AA)

            # Parallel fabrication rails and opposing diagonal braces are the
            # Forge team's visual signature.  They are placed as a deliberate
            # symmetric datum system, never random texture noise.
            rail = max(3, int(width * .12))
            cv2.line(target, (cx - rail, top), (cx - rail, bottom),
                     205, 1, cv2.LINE_AA)
            cv2.line(target, (cx + rail, top), (cx + rail, bottom),
                     205, 1, cv2.LINE_AA)
            brace_half = max(5, int(width * .23))
            mid = y + int(height * .53)
            rise = max(4, int(height * .14))
            cv2.line(target, (cx - brace_half, mid - rise),
                     (cx + brace_half, mid + rise), 215, 1, cv2.LINE_AA)
            cv2.line(target, (cx + brace_half, mid - rise),
                     (cx - brace_half, mid + rise), 215, 1, cv2.LINE_AA)

        clipped_draw(pattern, component, datum)
    return cv2.bitwise_and(pattern, occupancy)


def ceramic_paint_mask(source):
    """Map paint to authored ceramic, never to arbitrary UV-space noise.

    The neutral base texture already separates pale hard armor from graphite
    undersuit. A soft luminance ramp retains material-edge antialiasing and the
    original partial-paint breakup while raising broad plate coverage to the
    approved prototype's dominant team-color read.
    """
    neutral = np.asarray(Image.open(NEUTRAL_BASE).convert("RGB"), dtype=np.float32)
    neutral = cv2.resize(
        neutral, (source.shape[1], source.shape[0]), interpolation=cv2.INTER_AREA)
    luminance = (neutral[:, :, 0] * .2126 + neutral[:, :, 1] * .7152 +
                 neutral[:, :, 2] * .0722)
    ramp = np.clip((luminance - 58.0) / (168.0 - 58.0), 0.0, 1.0)
    ramp = ramp * ramp * (3.0 - 2.0 * ramp)
    occupied = source[:, :, 3] > 4
    return np.uint8(np.where(occupied, ramp * 235.0, 0.0))


def write_control(source, paint_mask, pattern, suffix):
    result = source.copy()
    result[:, :, 0] = np.maximum(result[:, :, 0], paint_mask)
    result[:, :, 1] = np.maximum(result[:, :, 1], pattern)
    path = os.path.join(OUT_DIR, "T_Hunter_ArmorControl_%s.png" % suffix)
    Image.fromarray(result, "RGBA").save(path)
    return path


def combine_normal(base_path, pattern, suffix):
    base = np.asarray(Image.open(base_path).convert("RGB"), dtype=np.float32)
    target_size = (base.shape[1], base.shape[0])
    height = (cv2.resize(pattern, target_size,
                         interpolation=cv2.INTER_CUBIC).astype(np.float32) / 255.0)
    height = cv2.GaussianBlur(height, (0, 0), .85)
    dx = cv2.Sobel(height, cv2.CV_32F, 1, 0, ksize=3) * 1.70
    dy = cv2.Sobel(height, cv2.CV_32F, 0, 1, ksize=3) * 1.70
    detail = np.dstack((-dx, -dy, np.ones_like(dx)))
    detail /= np.maximum(np.linalg.norm(detail, axis=2, keepdims=True), 1e-6)
    source = base / 127.5 - 1.0
    combined = np.dstack((
        source[:, :, 0] + detail[:, :, 0],
        source[:, :, 1] + detail[:, :, 1],
        np.maximum(source[:, :, 2], .08) * detail[:, :, 2],
    ))
    combined /= np.maximum(np.linalg.norm(combined, axis=2, keepdims=True), 1e-6)
    encoded = np.uint8(np.clip((combined + 1.0) * 127.5, 0, 255))
    path = os.path.join(OUT_DIR, "T_Hunter_NormalGL_%sTattoo.png" % suffix)
    Image.fromarray(encoded, "RGB").save(path)
    return path


def main():
    source = np.asarray(Image.open(CONTROL).convert("RGBA"), dtype=np.uint8)
    occupancy = np.uint8(source[:, :, 3] > 4) * 255
    # Keep all marks safely within UV shells; this prevents mip bleed across seams.
    occupancy = cv2.erode(occupancy, np.ones((7, 7), np.uint8), iterations=1)
    gale = gale_pattern(occupancy)
    forge = forge_pattern(occupancy)
    paint = ceramic_paint_mask(source)
    paths = [
        write_control(source, paint, gale, "Gale"),
        write_control(source, paint, forge, "Forge"),
        combine_normal(NORMAL, gale, "Gale"),
        combine_normal(NORMAL, forge, "Forge"),
    ]
    for path in paths:
        print("wrote", path)


if __name__ == "__main__":
    main()
