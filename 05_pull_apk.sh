#!/usr/bin/env bash
# Stage 0.5 (optional) — pull the genuine app's APK + splits from a REAL device
# connected over adb (USB debugging on, app installed). Skips if ./apk already
# has the app. The real phone's serial is auto-detected (anything not the emulator).
source "$(dirname "$0")/lib.sh"

if [ -d "$APK_DIR" ] && ls "$APK_DIR"/*.apk >/dev/null 2>&1; then
  ok "APKs already present in $APK_DIR"; exit 0
fi

# pick a connected device that is not our emulator
PHONE="$("$ADB" devices | awk 'NR>1 && $2=="device" {print $1}' | grep -v "^${EMU_SERIAL}$" | head -1)"
[ -n "$PHONE" ] || die "no real device found over adb.
  Connect your phone (the one with the Fitbit app), enable USB debugging, accept the prompt,
  then re-run. ('$ADB devices' should list it as 'device'.)"
log "pulling $PKG from device $PHONE"

mapfile -t PATHS < <("$ADB" -s "$PHONE" shell pm path "$PKG" | sed 's/package://' | tr -d '\r')
[ "${#PATHS[@]}" -gt 0 ] || die "$PKG not installed on $PHONE"
mkdir -p "$APK_DIR"
for p in "${PATHS[@]}"; do
  [ -n "$p" ] || continue
  log "  $p"
  "$ADB" -s "$PHONE" pull "$p" "$APK_DIR"/ >/dev/null
done
ok "pulled ${#PATHS[@]} APK(s) into $APK_DIR"
