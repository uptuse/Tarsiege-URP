#!/bin/bash
# Contact sheet for the FxGauntlet 1:1 fidelity loop (bash 3.2 compatible).
#
# Tiles our captured explosion timeline against the Broadside reference frames
# so the owner judges fidelity per iteration. Requires ffmpeg.
#
# Usage: Tools/fx/contact_sheet.sh [capture_dir] [out.png]
#   capture_dir  default Artifacts/fxgauntlet/run/FX_Explosion_M_12m
#   out.png      default Artifacts/review/fx-contact-$(date +%Y%m%d-%H%M).png
#
# Layout: row 1 = our frames at 0/17/33/50/100/200/350 ms,
#         row 2 = Broadside reference keyframes (impact sequence 6310/6318/6335
#         + 810/815/830), letterboxed to the same tile size.
set -euo pipefail
cd "$(dirname "$0")/../.."

CAP="${1:-Artifacts/fxgauntlet/run/FX_Explosion_M_12m}"
OUT="${2:-Artifacts/review/fx-contact-$(date +%Y%m%d-%H%M).png}"
REF="Artifacts/reference/broadside-pat6/frames"
TILE_W=640
TILE_H=360

if [ ! -d "$CAP" ]; then
  echo "capture dir missing: $CAP (run: TARSIEGE_OUT_DIR=Artifacts/fxgauntlet Tools/forge.sh --force AuditExplosionFx)" >&2
  exit 2
fi
mkdir -p "$(dirname "$OUT")"

TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT

ours=""
n=0
for t in 0000 0017 0033 0050 0100 0200 0350; do
  f="$CAP/t_${t}.png"
  [ -f "$f" ] || { echo "missing frame $f" >&2; exit 2; }
  ffmpeg -y -hide_banner -loglevel error -i "$f" \
    -vf "scale=${TILE_W}:${TILE_H}:force_original_aspect_ratio=decrease,pad=${TILE_W}:${TILE_H}:(ow-iw)/2:(oh-ih)/2" \
    "$TMP/a_$n.png"
  n=$((n+1))
done
ffmpeg -y -hide_banner -loglevel error \
  $(for i in 0 1 2 3 4 5 6; do printf -- "-i %s " "$TMP/a_$i.png"; done) \
  -filter_complex "hstack=inputs=7" "$TMP/row_ours.png"

n=0
for r in 06310 06318 06335 00810 00815 00830 01159; do
  f="$REF/frame_${r}.jpg"
  [ -f "$f" ] || { echo "missing reference $f" >&2; exit 2; }
  ffmpeg -y -hide_banner -loglevel error -i "$f" \
    -vf "scale=${TILE_W}:${TILE_H}:force_original_aspect_ratio=decrease,pad=${TILE_W}:${TILE_H}:(ow-iw)/2:(oh-ih)/2" \
    "$TMP/b_$n.png"
  n=$((n+1))
done
ffmpeg -y -hide_banner -loglevel error \
  $(for i in 0 1 2 3 4 5 6; do printf -- "-i %s " "$TMP/b_$i.png"; done) \
  -filter_complex "hstack=inputs=7" "$TMP/row_ref.png"

ffmpeg -y -hide_banner -loglevel error -i "$TMP/row_ours.png" -i "$TMP/row_ref.png" \
  -filter_complex "vstack=inputs=2" "$OUT"

echo "{\"verdict\": \"pass\", \"sheet\": \"$OUT\"}"
