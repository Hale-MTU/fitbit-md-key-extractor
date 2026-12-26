#!/usr/bin/env bash
# Stage 2 — boot the emulator, gain root, push + start frida-server.
source "$(dirname "$0")/lib.sh"

if adb get-state >/dev/null 2>&1; then
  ok "emulator already running on $EMU_SERIAL"
else
  log "booting AVD '$AVD_NAME' (gpu=$EMU_GPU)…"
  nohup "$EMULATOR" -avd "$AVD_NAME" -no-snapshot -gpu "$EMU_GPU" -no-boot-anim \
    >"$SCRIPT_DIR/emulator.log" 2>&1 &
  sleep 4
fi
wait_boot

log "setting display density to $EMU_DENSITY (match xxxhdpi split)"
adb shell wm density "$EMU_DENSITY" || true

log "gaining root (Google-APIs image allows adb root)…"
adb root >/dev/null 2>&1 || true
sleep 2
adb wait-for-device
[ "$(adb shell id -u 2>/dev/null | tr -d '\r')" = "0" ] || warn "adb is not uid 0; 'su 0' fallback will be used"

# --- frida-server ---
[ -f "$FRIDA_SERVER" ] || die "frida-server binary not found at $FRIDA_SERVER
  download the matching version:  frida-server-<ver>-android-x86_64  (xz -d it)  into $SCRIPT_DIR/"
log "pushing frida-server"
adb push "$FRIDA_SERVER" "$FRIDA_SERVER_DEV" >/dev/null
asu "chmod 755 $FRIDA_SERVER_DEV"
asu "pidof frida-server >/dev/null 2>&1 || (cd /data/local/tmp && ./frida-server -D >/dev/null 2>&1 &)"
sleep 2
if [ -n "$(asu 'pidof frida-server' | tr -d '\r')" ]; then ok "frida-server running"; else die "frida-server failed to start"; fi
