#!/usr/bin/env bash
# One-shot orchestrator. Interactive at stages 40 (login) and possibly 00/05.
# Before running: complete README path 1, step 1 (onboard your tracker on a real phone).
cd "$(dirname "$0")"
set -e
./00_setup.sh          # install host prerequisites (SDK, emulator, frida) — idempotent
./05_pull_apk.sh       # pull app APKs from a connected real device (skips if ./apk exists)
./10_create_emulator.sh
./20_boot.sh
./30_install_app.sh
./40_login.sh
./50_extract_keys.sh
