#!/usr/bin/env bash
# Stage 3 — install the genuine Fitbit / Google Health app (base + splits).
source "$(dirname "$0")/lib.sh"

if adb shell pm path "$PKG" >/dev/null 2>&1; then
  ok "$PKG already installed ($(adb shell dumpsys package "$PKG" | awk -F= '/versionName/{print $2; exit}' | tr -d '\r'))"
  exit 0
fi

[ -d "$APK_DIR" ] || die "APK_DIR not found: $APK_DIR
  Pull the app from a real device first:
    mkdir -p $APK_DIR
    for p in \$($ADB shell pm path $PKG | sed 's/package://'); do $ADB pull \"\$p\" $APK_DIR/; done"

mapfile -t APKS < <(find "$APK_DIR" -maxdepth 1 -name '*.apk' | sort)
[ "${#APKS[@]}" -gt 0 ] || die "no .apk files in $APK_DIR"
log "installing ${#APKS[@]} APK(s) (base + splits)…"
adb install-multiple -r "${APKS[@]}"
ok "installed $PKG"
