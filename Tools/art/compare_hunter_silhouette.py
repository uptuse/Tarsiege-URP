#!/usr/bin/env python3
"""Generate a normalized prototype/current silhouette overlay and measurements."""

import json
import os

import cv2
import numpy as np


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
REFERENCE = os.path.join(
    REPO, "Artifacts", "concepts", "light-hunter-rescue",
    "reference-orthos", "gale_front.png")
CURRENT = os.path.join(
    REPO, "Artifacts", "concepts", "light-hunter-rescue",
    "mesh-human-proportions", "clay", "front.png")
OUTPUT = os.path.join(
    REPO, "Artifacts", "concepts", "light-hunter-rescue",
    "hunter_silhouette_overlay.png")
REPORT = os.path.join(
    REPO, "Artifacts", "concepts", "light-hunter-rescue",
    "hunter_silhouette_measurements.json")


def armor_mask(path):
    image = cv2.imread(path, cv2.IMREAD_COLOR)
    hsv = cv2.cvtColor(image, cv2.COLOR_BGR2HSV)
    # The proof environment is intentionally neutral; chroma separates painted
    # armor and brown webbing from the black/grey background without tracing it by
    # hand. Closing only reconnects sub-pixel antialiasing gaps.
    mask = np.where((hsv[:, :, 1] > 50) & (hsv[:, :, 2] > 28), 255, 0).astype(np.uint8)
    mask = cv2.morphologyEx(
        mask, cv2.MORPH_CLOSE, np.ones((5, 5), np.uint8), iterations=2)
    count, labels, stats, _ = cv2.connectedComponentsWithStats(mask, 8)
    height, width = mask.shape
    keep = np.zeros_like(mask)
    for index in range(1, count):
        x, y, w, h, area = stats[index]
        center = x + w * .5
        if area >= 35 and abs(center - width * .5) < width * .28 and y < height * .96:
            keep[labels == index] = 255
    points = cv2.findNonZero(keep)
    if points is None:
        raise RuntimeError("No armor silhouette found in " + path)
    return keep, cv2.boundingRect(points)


def normalized(mask, bounds, size=(600, 900)):
    x, y, w, h = bounds
    crop = mask[y:y + h, :]
    # Match stature and the render camera's anatomical centreline exactly.
    # Remaining contour displacement is proportion/shape error, not bbox drift
    # caused by an asymmetrical idle hand or antialiased boot shadow.
    target_w, target_h = size
    scale = (target_h - 40) / h
    resized = cv2.resize(
        crop, (max(1, round(mask.shape[1] * scale)), max(1, round(h * scale))),
        interpolation=cv2.INTER_NEAREST)
    canvas = np.zeros((target_h, target_w), np.uint8)
    oy = (target_h - resized.shape[0]) // 2
    source_center = round(mask.shape[1] * .5 * scale)
    ox = target_w // 2 - source_center
    src_x0 = max(0, -ox)
    src_x1 = min(resized.shape[1], target_w - ox)
    dst_x0 = max(0, ox)
    dst_x1 = dst_x0 + max(0, src_x1 - src_x0)
    canvas[oy:oy + resized.shape[0], dst_x0:dst_x1] = resized[:, src_x0:src_x1]
    return canvas


def widths(mask):
    ys = {
        "helmet_mid": .075,
        "neck": .155,
        "shoulders": .225,
        "elbows": .345,
        "hands": .505,
        "waist": .475,
        "upper_thigh": .600,
        "knees": .700,
        "calves": .800,
        "boots": .925,
    }
    result = {}
    rows = np.where(mask.any(axis=1))[0]
    top, bottom = int(rows.min()), int(rows.max())
    stature = max(1, bottom - top)
    for name, fraction in ys.items():
        row = min(mask.shape[0] - 1, round(top + stature * fraction))
        sample = mask[max(0, row - 2):min(mask.shape[0], row + 3)].max(axis=0)
        xs = np.where(sample > 0)[0]
        result[name] = {
            "row": row,
            "left": int(xs.min()) if len(xs) else None,
            "right": int(xs.max()) if len(xs) else None,
            "width": int(xs.max() - xs.min()) if len(xs) else None,
        }
    return result


reference_mask, reference_bounds = armor_mask(REFERENCE)
current_mask, current_bounds = armor_mask(CURRENT)
reference = normalized(reference_mask, reference_bounds)
current = normalized(current_mask, current_bounds)

reference_contours, _ = cv2.findContours(
    reference, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
current_contours, _ = cv2.findContours(
    current, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
overlay = np.full((900, 600, 3), (18, 20, 25), np.uint8)
cv2.drawContours(overlay, reference_contours, -1, (90, 245, 130), 3)
cv2.drawContours(overlay, current_contours, -1, (245, 80, 210), 2)
cv2.putText(overlay, "REFERENCE", (18, 34), cv2.FONT_HERSHEY_SIMPLEX,
            .72, (90, 245, 130), 2, cv2.LINE_AA)
cv2.putText(overlay, "CURRENT", (190, 34), cv2.FONT_HERSHEY_SIMPLEX,
            .72, (245, 80, 210), 2, cv2.LINE_AA)
cv2.imwrite(OUTPUT, overlay)

report = {
    "reference_bounds_px": reference_bounds,
    "current_bounds_px": current_bounds,
    "reference": widths(reference),
    "current": widths(current),
}
with open(REPORT, "w", encoding="utf-8") as handle:
    json.dump(report, handle, indent=2)
print(json.dumps(report, indent=2))
print("wrote:", OUTPUT)
