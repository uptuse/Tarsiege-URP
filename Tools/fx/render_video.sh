#!/bin/bash
# Assembles FxGauntlet video frames into the owner-review explosion reel.
#
# Input:  Artifacts/fxgauntlet/video/<FX>_<dist>m/f_%04d.png  (100 frames @ 60 fps sim)
#         produced by: TARSIEGE_FX_VIDEO=1 Tools/forge.sh --force AuditExplosionFx
# Output: Artifacts/review/fx-explosions-<stamp>.mp4
#
# Reel structure per explosion size (S, M, L): the 12 m gameplay view in
# real time, then the same detonation at 6 m in 3x slow motion — the slow
# pass is where the layer timing (flash -> filaments -> ring -> smoke) is
# judged. Requires ffmpeg. bash 3.2 compatible.
set -euo pipefail
cd "$(dirname "$0")/../.."

SRC="${1:-Artifacts/fxgauntlet/video}"
OUT="${2:-Artifacts/review/fx-explosions-$(date +%Y%m%d-%H%M).mp4}"

if [ ! -d "$SRC" ]; then
  echo "{\"verdict\": \"could-not-run\", \"message\": \"no video frames at $SRC\"}" >&2
  exit 2
fi
mkdir -p "$(dirname "$OUT")"

TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT

n=0
: > "$TMP/concat.txt"
for fx in FX_Explosion_S FX_Explosion_M FX_Explosion_L \
          FX_Explosion_M_Solar FX_Explosion_M_Volt FX_Explosion_M_Void FX_Explosion_M_Cryo; do
  for spec in "12m 60 rt" "6m 20 slow"; do
    dist="${spec%% *}"; rest="${spec#* }"; fps="${rest%% *}"; tag="${rest#* }"
    dir="$SRC/${fx}_${dist}"
    [ -d "$dir" ] || { echo "missing $dir" >&2; exit 2; }
    clip="$TMP/clip_$n.mp4"
    # Slow-mo clips only need the action (first 60 frames = 1 s of sim);
    # real-time keeps all 100 so the smoke tail shows at true speed.
    frames=100; [ "$tag" = "slow" ] && frames=60
    ffmpeg -y -hide_banner -loglevel error -framerate "$fps" \
      -i "$dir/f_%04d.png" -frames:v "$frames" \
      -c:v libx264 -pix_fmt yuv420p -crf 18 -vf "scale=1280:720" "$clip"
    echo "file '$clip'" >> "$TMP/concat.txt"
    n=$((n+1))
  done
done

ffmpeg -y -hide_banner -loglevel error -f concat -safe 0 -i "$TMP/concat.txt" \
  -c:v libx264 -pix_fmt yuv420p -crf 18 "$OUT"

echo "{\"verdict\": \"pass\", \"video\": \"$OUT\", \"clips\": $n}"
