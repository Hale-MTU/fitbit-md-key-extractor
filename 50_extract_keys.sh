#!/usr/bin/env bash
# Stage 5 — read device encodedIds from the app DB, invoke the app's own keys
# fetcher via Frida, and format the captured MD keys.
source "$(dirname "$0")/lib.sh"
mkdir -p "$OUT_DIR"

PID="$(app_pid)"
[ -n "$PID" ] || { adb shell monkey -p "$PKG" -c android.intent.category.LAUNCHER 1 >/dev/null 2>&1; sleep 5; PID="$(app_pid)"; }
[ -n "$PID" ] || die "app not running"
log "app pid=$PID"

# 1) enumerate devices on the account from the app's Room DB
DB=/data/data/$PKG/databases/device_database
log "reading devices from core_device…"
# rows: encodedId|deviceName   (char(124)='|' avoids quote nesting; skip MobileTrack unless KEEP_MOBILETRACK=1)
RAW="$(adb shell "su 0 sqlite3 \"$DB\" \"select encodedId||char(124)||deviceName from core_device\"" | tr -d '\r')"
[ -n "$RAW" ] || die "no devices in core_device — onboard your tracker on the phone first (README path 1, step 1)"

IDS_JSON="["
mapfile -t DEVLINES < <(printf '%s\n' "$RAW")
echo "    devices found:" >&2
for ln in "${DEVLINES[@]}"; do
  enc="${ln%%|*}"; name="${ln#*|}"
  [ -n "$enc" ] || continue
  if [ "${KEEP_MOBILETRACK:-0}" != 1 ] && [ "$name" = "MobileTrack" ]; then
    echo "      - $enc  $name   (skipped; set KEEP_MOBILETRACK=1 to include)" >&2
    continue
  fi
  echo "      - $enc  $name" >&2
  IDS_JSON="$IDS_JSON[\"$enc\",\"$name\"],"
done
IDS_JSON="${IDS_JSON%,}]"
[ "$IDS_JSON" != "[]" ] || die "no real trackers to query (only MobileTrack present). Onboard your tracker first."

# 2) generate the hook with ids inlined
HOOK="$OUT_DIR/extract.gen.js"
sed "s|__IDS_JSON__|$IDS_JSON|" "$SCRIPT_DIR/frida/extract.template.js" > "$HOOK"

# 3) run it
LOGF="$OUT_DIR/frida.log"
log "invoking the app's keys fetcher via Frida…"
( tail -f /dev/null | timeout 60 "$FRIDA" -D "$EMU_SERIAL" -p "$PID" -l "$HOOK" > "$LOGF" 2>&1 ) &
FP=$!
# wait until ALLDONE or timeout
for _ in $(seq 1 60); do grep -aq "ALLDONE" "$LOGF" && break; sleep 1; done
kill "$FP" 2>/dev/null || true

# 4) parse payloads → TSV (type, keyId, keyB64, encodedId, name), correlating keys to the current device
TSV="$OUT_DIR/keys.tsv"
"$PYTHON" - "$LOGF" > "$TSV" <<'PY'
import sys, re
raw = open(sys.argv[1], 'rb').read().decode('utf8', 'replace')
cur_enc, cur_name = "", ""
dev = {}
out = []
for m in re.finditer(r"'payload': '(.*?)'(?:, 'data'|\})", raw):
    p = m.group(1)
    f = p.split('|')
    if f[0] == 'DEV':
        cur_enc, cur_name = f[1], (f[2] if len(f) > 2 else '')
    elif f[0] == 'KEY' and len(f) >= 4:
        # KEY | type | keyId | keyB64
        out.append((f[1], f[2], f[3], cur_enc, cur_name))
for typ, kid, kb, enc, name in out:
    print(f"{typ}\t{kid}\t{kb}\t{enc}\t{name}")
PY

N="$(wc -l < "$TSV" | tr -d ' ')"
[ "$N" -gt 0 ] || { warn "no keys captured — see $LOGF"; grep -aoE "'payload': '(FAIL|ERR)[^']*'" "$LOGF" | head; die "extraction produced no keys"; }

# 5) format MD lines
OUTF="$OUT_DIR/md_keys.txt"
"$PYTHON" "$SCRIPT_DIR/tools/format_md.py" < "$TSV" > "$OUTF"
ok "captured $N key(s). MD lines written to:"
echo "    $OUTF" >&2
echo >&2
cat "$OUTF" >&2
