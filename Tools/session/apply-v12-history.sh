#!/bin/bash
# Reviewed operator entrypoint for protocol v12. This wrapper authenticates the Python
# engine and both reviewed manifests before any check/apply/rollback/finalize action.
set -u

if [ -L "$0" ]; then
    echo '{"verdict":"refused","message":"symlinked operator entrypoint"}' >&2
    exit 2
fi

ROOT="$(cd "$(dirname "$0")/../.." 2>/dev/null && pwd)" || ROOT=""
if [ -z "$ROOT" ] || [ "$ROOT" = "/" ] || [ ! -d "$ROOT/.git" ]; then
    echo '{"verdict":"refused","message":"exact live repository root not found"}' >&2
    exit 2
fi

ENGINE="Tools/session/apply-v12-history.py"
PINS="Tools/session/v12/live-v11-pins.tsv"
OVERLAYS="Tools/session/v12/overlay-pins.sha256"
EXPECTED_ENGINE="fbd5deb274c5b2a4cb4ffbeda1c5186dd93c8f0719b0970e0db2d430dfb12db9"
EXPECTED_PINS="2ec1bd49a137a85fc159107e687b2513ee637ab2d8a9ddbecc9eaac376c0cc8e"
EXPECTED_OVERLAYS="3cacb4a58ee859b2276016ab5eb1661a7405cd98f2028b1a91423fa9efe63af0"

cd "$ROOT" || exit 2
for path in "$ENGINE" "$PINS" "$OVERLAYS"; do
    if [ ! -f "$path" ] || [ -L "$path" ]; then
        echo "{\"verdict\":\"refused\",\"message\":\"missing or linked operator input: $path\"}" >&2
        exit 2
    fi
done

sha() { shasum -a 256 "$1" | awk '{print $1}'; }
[ "$(sha "$ENGINE")" = "$EXPECTED_ENGINE" ] || {
    echo '{"verdict":"refused","message":"operator engine digest moved"}' >&2; exit 2; }
[ "$(sha "$PINS")" = "$EXPECTED_PINS" ] || {
    echo '{"verdict":"refused","message":"live-v11 pin manifest digest moved"}' >&2; exit 2; }
[ "$(sha "$OVERLAYS")" = "$EXPECTED_OVERLAYS" ] || {
    echo '{"verdict":"refused","message":"reviewed overlay manifest digest moved"}' >&2; exit 2; }

exec python3 -B "$ENGINE" "$@"
