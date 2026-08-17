#!/bin/sh
# The whole watchdog. Two questions, every ${WATCHDOG_INTERVAL_SEC} seconds:
#
#   1. does systemd think tarsiege.service is active?
#   2. is anything actually listening on UDP ${GAME_PORT}?
#
# Both have to be true. The second is the one that matters: a unit can be "active"
# while the game has wedged without binding, and "systemctl says running" is exactly
# the reassurance that costs you an evening.
#
# IT DOES NOT RESTART ANYTHING. That is deliberate and it is the point of F7 in
# docs/proposed/PLAN_PRESSURE_TEST.md. tarsiege.service is Restart=on-failure with
# StartLimitBurst=5/300s, so a crash loop LATCHES into `failed` on purpose -- a
# server that cannot start should stop trying loudly, not flap forever. A watchdog
# that restarted it would erase that decision and turn a diagnosable failure into a
# permanent half-alive one. So this writes down what it found, shouts into the
# journal, and leaves the judgement to a human.
#
# The output is a file nginx serves at /health, so the answer is reachable from a
# phone, from a player, from anybody -- no SSH, no gcloud, no laptop.
#
# POSIX sh on purpose: this runs on a stock Ubuntu image with no assumptions.

set -u

HEALTH_DIR="${HEALTH_DIR}"
UP="$HEALTH_DIR/health-up.json"
DOWN="$HEALTH_DIR/health-down.json"
UNIT="tarsiege"
PORT="${GAME_PORT}"

now="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
mkdir -p "$HEALTH_DIR" 2>/dev/null || true

unit_state="$(systemctl is-active "$UNIT" 2>/dev/null || true)"
[ -n "$unit_state" ] || unit_state="unknown"

# `ss -lun` needs no root and lists listening UDP sockets. The trailing space in the
# pattern stops :7979 matching :79790 on a busier box.
if ss -lun 2>/dev/null | grep -q ":$PORT "; then
  port_state="listening"
else
  port_state="not-listening"
fi

reason=""
if [ "$unit_state" != "active" ]; then
  reason="the tarsiege service is $unit_state"
  if [ "$unit_state" = "failed" ]; then
    reason="$reason (it gave up after repeated crashes -- that latch is deliberate; \
read journalctl -u tarsiege and fix the cause before restarting)"
  fi
elif [ "$port_state" != "listening" ]; then
  reason="the service is running but nothing is listening on UDP $PORT"
fi

write_status() {
  # Write to a temp file and move it into place: a reader must never see half a
  # JSON document, and /health is polled by strangers.
  tmp="$HEALTH_DIR/.status.$$"
  cat > "$tmp" <<JSON
{"ok": $1, "checked_at": "$now", "unit": "$unit_state", "udp_$PORT": "$port_state", "reason": "$2"}
JSON
  mv -f "$tmp" "$3"
  chmod 0644 "$3" 2>/dev/null || true
}

if [ -z "$reason" ]; then
  write_status true "" "$UP"
  rm -f "$DOWN"
  exit 0
fi

write_status false "$reason" "$DOWN"
rm -f "$UP"
# daemon.err, so it lands in the journal at a level that stands out, and on stdout,
# which systemd captures for the oneshot unit.
logger -t tarsiege-watchdog -p daemon.err "TARSIEGE SERVER DOWN: $reason" 2>/dev/null || true
echo "TARSIEGE SERVER DOWN: $reason" >&2
exit 1
