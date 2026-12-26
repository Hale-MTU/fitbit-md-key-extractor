#!/usr/bin/env bash
# Stage 6 (optional) — end the setup of a tracker that was reset, without the stock app on the phone.
#
#   ./60_answer_setup.sh                 # all of it, with an app on the phone that takes part (below)
#   ./60_answer_setup.sh --again         # the same for a tracker already set up: sets its clock
#   ./60_answer_setup.sh REQUEST_FILE    # only the answer, to out/fitbit-setup-answer.bin
#   ./60_answer_setup.sh --check         # checks the stock app's internals; sends nothing
#
# The request is what the tracker answers GET /sync/dump with, byte for byte; the answer is what it
# takes at PUT /sync/response. The request goes to the vendor's servers, on the account signed in
# on the emulator, as the stock app would send it. It can hold what the tracker recorded.
#
# The app on the phone (SETUP_APPS) holds the session with the tracker. It takes part through a
# content provider, <package>.fitbit.setup, that only adb can reach:
#   call start [again] | status | answered <sha256>;  read /request;  write /answer
source "$(dirname "$0")/lib.sh"
mkdir -p "$OUT_DIR"

SETUP_APPS="${SETUP_APPS:-tech.mmarca.openwatch tech.mmarca.openwatch.nightly tech.mmarca.openwatch.ci}"
REQUEST="$OUT_DIR/fitbit-setup-request.bin"
ANSWER="$OUT_DIR/fitbit-setup-answer.bin"
LOGF="$OUT_DIR/setup.log"
size() { wc -c < "$1" | tr -d ' '; }

# --- the emulator: up, with the stock app running -----------------------------
ready_emulator() {
  if ! adb get-state >/dev/null 2>&1 || [ -z "$(asu 'pidof frida-server' 2>/dev/null | tr -d '\r')" ]; then "$SCRIPT_DIR/20_boot.sh"; fi
  if [ -z "$(app_pid)" ]; then
    log "starting the stock app on the emulator"
    adb shell monkey -p "$PKG" -c android.intent.category.LAUNCHER 1 >/dev/null 2>&1 || die "the stock app is not on the emulator (stages 30-40)"
    sleep 10
  fi
  PID="$(app_pid)"
  [ -n "$PID" ] || die "the stock app does not stay up on the emulator"

  # The tracker's name, as the app sends it along.
  if [ -z "${TRACKER_NAME:-}" ]; then
    local db=/data/data/$PKG/databases/device_database names
    names="$(adb shell "su 0 sqlite3 \"$db\" \"select deviceName from core_device where deviceName <> 'MobileTrack'\"" | tr -d '\r')"
    [ "$(printf '%s\n' "$names" | grep -c .)" = 1 ] || die "not exactly one tracker on this account — set TRACKER_NAME to the one that was reset"
    TRACKER_NAME="$names"
  fi
  case "$TRACKER_NAME" in *[!A-Za-z0-9\ ._-]*) die "TRACKER_NAME has characters a tracker's name has not";; esac
}

# --- the hook ------------------------------------------------------------------
# What the hook said after $1, whichever quotes frida put around it.
said() { sed -nE "s/^.*'payload': [\"']$1\|(.*)[\"']\} data: .*$/\1/p" "$LOGF" | head -1; }

# run_hook REQUEST_FILE DRY_RUN
run_hook() {
  local hook="$OUT_DIR/setup.gen.js" fp err
  "$PYTHON" - "$SCRIPT_DIR/frida/setup.template.js" "$1" "$TRACKER_NAME" "$2" > "$hook" <<'PY'
import base64, sys
template, request, name, dry = sys.argv[1:]
text = open(template).read()
text = text.replace("__REQUEST_B64__';", base64.b64encode(open(request, "rb").read()).decode() + "';")
print(text.replace("__NAME__';", name + "';").replace("= __DRY_RUN__;", "= " + dry + ";"))
PY
  : > "$LOGF"
  ( timeout 90 tail -f /dev/null | timeout 90 "$FRIDA" -D "$EMU_SERIAL" -p "$PID" -l "$hook" > "$LOGF" 2>&1 ) &
  fp=$!
  for _ in $(seq 1 300); do grep -aq "ALLDONE" "$LOGF" && break; sleep 0.3; done
  pkill -P "$fp" 2>/dev/null || true
  kill "$fp" 2>/dev/null || true
  rm -f "$hook"
  err="$(said ERR)"
  [ -z "$err" ] || die "the stock app did not get an answer: $err  (see $LOGF)"
  [ -n "$(said READY)" ] || die "the hook did not run — see $LOGF"
}

# Has $REQUEST answered into $ANSWER.
get_answer() {
  local found file
  log "sending $(size "$REQUEST") bytes with the stock app's sync client…"
  run_hook "$REQUEST" false
  found="$(said ANSWER)"
  file="${found%%|*}"
  case "$file" in "/data/user/0/$PKG/cache/"*|"/data/data/$PKG/cache/"*) ;; *) die "an answer in an unexpected place — see $LOGF";; esac
  "$ADB" -s "$EMU_SERIAL" exec-out su 0 cat "$file" > "$ANSWER"
  [ "$(size "$ANSWER")" = "${found##*|}" ] || die "the answer was cut short on its way; it is still on the emulator: $file"
  asu "rm -f $file"
  [ -s "$ANSWER" ] || die "the answer is empty"
  ok "answered: $(size "$ANSWER") bytes"
}

# --- the app on the phone --------------------------------------------------------
# call METHOD [ARG] — what the app says, or nothing when it has no such provider.
call() {
  "$ADB" -s "$PHONE" shell "content call --uri content://$AUTH --method $1 ${2:+--arg $2}" </dev/null 2>/dev/null |
    tr -d '\r' | sed -nE 's/^Result: Bundle\[\{result=([A-Z_]+)\}\].*$/\1/p'
}

# until_step SECONDS STEP… — waits for one of the steps; dies when the setup ends in another way.
until_step() {
  local seconds="$1" step=""; shift
  for _ in $(seq 1 $((seconds * 2))); do
    step="$(call status)"
    case " $* " in *" $step "*) STEP="$step"; return;; esac
    [ "$step" != FAILED ] || die "the app on the phone could not go on with the tracker. Keep it close, and run this again"
    sleep 0.5
  done
  die "the app on the phone is still at '${step:-no answer}' after $seconds seconds"
}

with_the_phone() {
  local again="$1" app said_start="" took
  PHONE="${PHONE:-$("$ADB" devices | awk 'NR>1 && $2=="device" {print $1}' | grep -v '^emulator-' | head -1 || true)}"
  [ -n "$PHONE" ] || die "no phone connected over adb"
  # Neither file is kept: the request can hold what the tracker recorded, and the answer is good once.
  trap 'rm -f "$REQUEST" "$ANSWER"' EXIT
  # Before the tracker is asked: its clock is set to when the answer was made.
  ready_emulator

  for app in $SETUP_APPS; do
    AUTH="$app.fitbit.setup"
    [ -n "$(call status)" ] || continue
    said_start="$(call start "$again")"
    case "$said_start" in STARTED|BUSY) break;; esac
  done
  case "$said_start" in
    STARTED) ;;
    BUSY) log "$app is at it already: joining in";;
    NO_TRACKER) die "no tracker in the app waits for its setup. Pair it there and open it once; for one already set up, use --again";;
    SEVERAL) die "more than one tracker in the app it could be: switch the others off there";;
    *) die "no app on the phone takes part (looked for: $SETUP_APPS)";;
  esac
  log "$app reads the tracker's request…"
  until_step 120 WAITING
  "$ADB" -s "$PHONE" exec-out content read --uri "content://$AUTH/request" </dev/null > "$REQUEST"
  [ -s "$REQUEST" ] || die "the request is empty"
  get_answer
  "$ADB" -s "$PHONE" shell -T "content write --uri content://$AUTH/answer" < "$ANSWER"
  took="$(call answered "$(sha256sum "$ANSWER" | cut -d' ' -f1)")"
  [ "$took" = TAKEN ] || die "the answer did not reach the phone whole"
  log "$app writes the answer to the tracker…"
  until_step 240 DONE STILL_WAITING
  [ "$STEP" = DONE ] || die "the tracker took the answer, but shares no measurements yet. Look at its screen"
  ok "the tracker is set up"
}

case "${1:-}" in
  --check)
    ready_emulator
    printf 'check' > "$OUT_DIR/setup.check"
    run_hook "$OUT_DIR/setup.check" true
    rm -f "$OUT_DIR/setup.check"
    ok "the stock app's sync client is there; nothing was sent";;
  "") with_the_phone "";;
  --again) with_the_phone again;;
  -*) die "unknown option: $1";;
  *)
    [ -s "$1" ] || die "no such file, or an empty one: $1"
    ready_emulator
    [ "$1" -ef "$REQUEST" ] || cp "$1" "$REQUEST"
    get_answer
    ok "the answer: $ANSWER — write it to the tracker soon, its clock is set to when it was made";;
esac
