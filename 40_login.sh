#!/usr/bin/env bash
# Stage 4 — launch the app and wait for you to sign in to the SAME Google
# account your Fitbit tracker is onboarded under (see README path 1, step 1).
# Credentials are typed by YOU in the emulator; this script never handles them.
source "$(dirname "$0")/lib.sh"

log "launching $PKG"
adb shell monkey -p "$PKG" -c android.intent.category.LAUNCHER 1 >/dev/null 2>&1 || true

cat >&2 <<EOF

  ┌───────────────────────────────────────────────────────────────────┐
  │  In the emulator window:                                            │
  │   1. Sign in with the SAME Google account your tracker is on.       │
  │   2. Wait until the Home screen is shown and it finishes syncing.   │
  │  (Type your password with your host keyboard — hw.keyboard is on.)  │
  └───────────────────────────────────────────────────────────────────┘

EOF
read -r -p "  Press ENTER once you are signed in and on the Home screen… " _ </dev/tty

# sanity: an account directory should now exist
if [ -n "$(asu 'ls /data/data/'"$PKG"'/files/accounts/ 2>/dev/null' | tr -d '\r')" ]; then
  ok "account present — login detected"
else
  warn "no account dir detected yet; if you did sign in, give it a moment and continue anyway"
fi
