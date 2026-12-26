#!/usr/bin/env bash
# Stage 1 — create the rooted Google-APIs AVD (idempotent).
source "$(dirname "$0")/lib.sh"

[ -x "$SDKMANAGER" ] || die "sdkmanager not found at $SDKMANAGER (install Android cmdline-tools)"
[ -x "$AVDMANAGER" ] || die "avdmanager not found at $AVDMANAGER"

IMG_DIR="$SDK_ROOT/$(echo "$SYS_IMAGE" | tr ';' '/')"
if [ -d "$IMG_DIR" ]; then
  ok "system image already installed: $SYS_IMAGE"
else
  log "installing system image: $SYS_IMAGE"
  yes | "$SDKMANAGER" "$SYS_IMAGE" >/dev/null 2>&1 || warn "sdkmanager returned non-zero (continuing)"
  [ -d "$IMG_DIR" ] || die "system image not installed — if sdkmanager warned about 'SDK XML version', bump CMDLINE_TOOLS_URL in config.sh and re-run 00_setup.sh"
fi

if "$AVDMANAGER" list avd 2>/dev/null | grep -q "Name: $AVD_NAME"; then
  ok "AVD '$AVD_NAME' already exists"
else
  log "creating AVD '$AVD_NAME'"
  echo "no" | "$AVDMANAGER" create avd -n "$AVD_NAME" -k "$SYS_IMAGE" -d pixel_6 --force
  ok "AVD created"
fi

CFG="$HOME/.android/avd/$AVD_NAME.avd/config.ini"
if [ -f "$CFG" ]; then
  log "tuning AVD config (keyboard + density)"
  # hardware keyboard so you can type the Google password; density matches xxxhdpi split
  grep -q '^hw.keyboard' "$CFG" && sed -i 's/^hw.keyboard.*/hw.keyboard = yes/' "$CFG" || echo 'hw.keyboard = yes' >> "$CFG"
  ok "config tuned: $CFG"
fi
