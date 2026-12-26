#!/usr/bin/env bash
# Stage 6 (optional) — answer the setup request of a tracker that was reset, so software other
# than the stock app can end its setup. Needs stages 20-40: the emulator up, the app signed in.
#
#   ./60_answer_setup.sh [REQUEST_FILE]      # default: the phone's Download/fitbit-setup-request.bin
#   ./60_answer_setup.sh --check             # checks the app's internals; sends nothing
#
# REQUEST_FILE holds what the tracker answered GET /sync/dump with, byte for byte. The answer is
# what the tracker takes at PUT /sync/response. The request goes to the vendor's servers, on the
# account signed in on the emulator, as the stock app would send it.
source "$(dirname "$0")/lib.sh"
mkdir -p "$OUT_DIR"

PHONE_DIR="${PHONE_DIR:-/sdcard/Download}"
REQUEST_NAME=fitbit-setup-request.bin
ANSWER_NAME=fitbit-setup-answer.bin
REQUEST="$OUT_DIR/$REQUEST_NAME"
ANSWER="$OUT_DIR/$ANSWER_NAME"

PHONE="$("$ADB" devices | awk 'NR>1 && $2=="device" {print $1}' | grep -v "^${EMU_SERIAL}$" | head -1 || true)"
DRY_RUN=false
if [ "${1:-}" = "--check" ]; then
  DRY_RUN=true
  printf 'check' > "$OUT_DIR/setup.check"
  REQUEST="$OUT_DIR/setup.check"
elif [ -n "${1:-}" ]; then
  [ -f "$1" ] || die "no such file: $1"
  [ "$1" -ef "$REQUEST" ] || cp "$1" "$REQUEST"
else
  [ -n "$PHONE" ] || die "no phone connected over adb — give the request's file instead"
  log "taking $REQUEST_NAME from the phone"
  "$ADB" -s "$PHONE" pull "$PHONE_DIR/$REQUEST_NAME" "$REQUEST" >/dev/null || die "the phone has no $PHONE_DIR/$REQUEST_NAME"
fi
[ -s "$REQUEST" ] || die "the request is empty"

PID="$(app_pid)"
[ -n "$PID" ] || die "the app is not running on the emulator (stages 20-40)"
[ -n "$(asu 'pidof frida-server' | tr -d '\r')" ] || die "frida-server is not running (stage 20)"

# The tracker's name, as the app sends it along.
DB=/data/data/$PKG/databases/device_database
if [ -z "${TRACKER_NAME:-}" ]; then
  NAMES="$(adb shell "su 0 sqlite3 \"$DB\" \"select deviceName from core_device where deviceName <> 'MobileTrack'\"" | tr -d '\r')"
  [ "$(printf '%s\n' "$NAMES" | grep -c .)" = 1 ] || die "not exactly one tracker on this account — set TRACKER_NAME to the one that was reset"
  TRACKER_NAME="$NAMES"
fi
case "$TRACKER_NAME" in *[!A-Za-z0-9\ ._-]*) die "TRACKER_NAME has characters a tracker's name has not";; esac

HOOK="$OUT_DIR/setup.gen.js"
"$PYTHON" - "$SCRIPT_DIR/frida/setup.template.js" "$REQUEST" "$TRACKER_NAME" "$DRY_RUN" > "$HOOK" <<'PY'
import base64, sys
template, request, name, dry = sys.argv[1:]
text = open(template).read()
text = text.replace("__REQUEST_B64__';", base64.b64encode(open(request, "rb").read()).decode() + "';")
print(text.replace("__NAME__';", name + "';").replace("= __DRY_RUN__;", "= " + dry + ";"))
PY

LOGF="$OUT_DIR/setup.log"
if $DRY_RUN; then log "looking for the app's sync client…"; else log "sending $(wc -c < "$REQUEST" | tr -d ' ') bytes with the app's sync client…"; fi
( timeout 90 tail -f /dev/null | timeout 90 "$FRIDA" -D "$EMU_SERIAL" -p "$PID" -l "$HOOK" > "$LOGF" 2>&1 ) &
FP=$!
for _ in $(seq 1 90); do grep -aq "ALLDONE" "$LOGF" && break; sleep 1; done
pkill -P "$FP" 2>/dev/null || true
kill "$FP" 2>/dev/null || true

# What the hook said after $1, whichever quotes frida put around it.
said() { sed -nE "s/^.*'payload': [\"']$1\|(.*)[\"']\} data: .*$/\1/p" "$LOGF" | head -1; }
ERR="$(said ERR || true)"
[ -z "$ERR" ] || die "the app did not answer it: $ERR  (see $LOGF)"
[ -n "$(said READY || true)" ] || die "the hook did not run — see $LOGF"
if $DRY_RUN; then rm -f "$OUT_DIR/setup.check"; ok "the app's sync client is there; nothing was sent"; exit 0; fi

FOUND="$(said ANSWER)"
FILE="${FOUND%%|*}"
case "$FILE" in "/data/user/0/$PKG/cache/"*|"/data/data/$PKG/cache/"*) ;; *) die "an answer in an unexpected place — see $LOGF";; esac
"$ADB" -s "$EMU_SERIAL" exec-out su 0 cat "$FILE" > "$ANSWER"
[ "$(wc -c < "$ANSWER" | tr -d ' ')" = "${FOUND##*|}" ] || die "the answer was cut short on its way; it is still on the emulator: $FILE"
asu "rm -f $FILE"
[ -s "$ANSWER" ] || die "the answer is empty"
ok "the answer: $ANSWER ($(wc -c < "$ANSWER" | tr -d ' ') bytes)"

if [ -n "$PHONE" ]; then
  "$ADB" -s "$PHONE" push "$ANSWER" "$PHONE_DIR/$ANSWER_NAME" >/dev/null
  ok "put on the phone too: $PHONE_DIR/$ANSWER_NAME"
fi
