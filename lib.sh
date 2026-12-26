# Common helpers. Sourced by every stage.
set -euo pipefail
export SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck disable=SC1091
source "$SCRIPT_DIR/config.sh"

log()  { printf '\033[1;36m[*]\033[0m %s\n' "$*" >&2; }
ok()   { printf '\033[1;32m[+]\033[0m %s\n' "$*" >&2; }
warn() { printf '\033[1;33m[!]\033[0m %s\n' "$*" >&2; }
die()  { printf '\033[1;31m[x]\033[0m %s\n' "$*" >&2; exit 1; }

adb()   { "$ADB" -s "$EMU_SERIAL" "$@"; }
asu()   { adb shell "su 0 sh -c '$1'"; } # run a command as root inside the emulator (single arg to adb so the device shell doesn't re-split it)

wait_boot() {
  log "waiting for emulator to finish booting…"
  adb wait-for-device
  until [ "$(adb shell getprop sys.boot_completed 2>/dev/null | tr -d '\r')" = "1" ]; do sleep 2; done
  ok "emulator booted"
}

app_pid() { adb shell pidof "$PKG" | tr -d '\r'; }

require() { command -v "$1" >/dev/null 2>&1 || [ -x "$1" ] || die "missing required tool: $1"; }
