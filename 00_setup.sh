#!/usr/bin/env bash
# Stage 0 — install all host prerequisites (no root). Idempotent: skips what's
# already present. Installs under $SDK_ROOT and inside this folder only.
source "$(dirname "$0")/lib.sh"

for t in curl unzip tar xz; do require "$t" || die "please install '$t' (user package manager or ask your admin)"; done
command -v "$PYTHON" >/dev/null 2>&1 || die "python3 not found"

# --- /dev/kvm (hardware accel for the x86_64 emulator) ---------------------
if [ -w /dev/kvm ]; then ok "/dev/kvm is writable (hardware accel OK)"
else warn "/dev/kvm not writable — emulator will be slow or fail. Add yourself to the 'kvm' group:
       sudo usermod -aG kvm \$USER   (then re-login)   [needs admin, one-time]"; fi

# --- Java (needed by sdkmanager/avdmanager) --------------------------------
if command -v java >/dev/null 2>&1; then
  ok "java present: $(java -version 2>&1 | head -1)"
elif [ -d "$SCRIPT_DIR/jdk" ]; then
  ok "local JRE already downloaded in ./jdk"
else
  log "no java found — downloading a local Temurin JRE…"
  mkdir -p "$SCRIPT_DIR/jdk"
  curl -fSL "$JRE_URL" -o "$SCRIPT_DIR/jdk/jre.tar.gz"
  tar -xzf "$SCRIPT_DIR/jdk/jre.tar.gz" -C "$SCRIPT_DIR/jdk"
  rm -f "$SCRIPT_DIR/jdk/jre.tar.gz"
  ok "JRE installed in ./jdk"
fi
# re-source so JAVA_HOME/PATH pick up a freshly-downloaded JRE
source "$SCRIPT_DIR/config.sh"
command -v java >/dev/null 2>&1 || die "java still not on PATH after setup"

# --- Android command-line tools -> sdkmanager ------------------------------
if [ -x "$SDKMANAGER" ]; then
  ok "sdkmanager present"
else
  log "installing Android command-line tools into $SDK_ROOT…"
  mkdir -p "$SDK_ROOT/cmdline-tools"
  TMP="$(mktemp -d)"
  curl -fSL "$CMDLINE_TOOLS_URL" -o "$TMP/clt.zip"
  unzip -q "$TMP/clt.zip" -d "$TMP"
  rm -rf "$SDK_ROOT/cmdline-tools/latest"
  mv "$TMP/cmdline-tools" "$SDK_ROOT/cmdline-tools/latest"
  rm -rf "$TMP"
  [ -x "$SDKMANAGER" ] || die "sdkmanager not found after install (check CMDLINE_TOOLS_URL)"
  ok "command-line tools installed"
fi

# --- Accept licenses + install platform-tools and emulator -----------------
# (sdkmanager may warn "SDK XML version 4" on older command-line tools; harmless.
#  If a *fresh* install fails because of it, bump CMDLINE_TOOLS_URL in config.sh.)
if [ -x "$ADB" ] && [ -x "$EMULATOR" ]; then
  ok "platform-tools + emulator already present"
else
  log "accepting SDK licenses"
  yes | "$SDKMANAGER" --licenses >/dev/null 2>&1 || true
  log "installing platform-tools + emulator (system image is installed by 10_create_emulator.sh)"
  yes | "$SDKMANAGER" "platform-tools" "emulator" >/dev/null 2>&1 || warn "sdkmanager returned non-zero (continuing)"
fi
[ -x "$ADB" ] || die "adb missing after install"
[ -x "$EMULATOR" ] || die "emulator missing after install"
ok "adb: $("$ADB" version | head -1)"

# --- Python venv + frida-tools (the frida CLI) -----------------------------
if [ -x "$FRIDA" ]; then
  ok "frida present: $("$FRIDA" --version)"
else
  log "creating python venv + installing frida-tools…"
  "$PYTHON" -m venv "$VENV"
  "$VENV/bin/pip" -q install --upgrade pip
  "$VENV/bin/pip" -q install frida-tools
  ok "frida installed: $("$FRIDA" --version)"
fi
FRIDA_VER="$("$FRIDA" --version | tr -d '\r')"

# --- Matching frida-server for android-x86_64 ------------------------------
if [ -f "$FRIDA_SERVER" ]; then
  ok "frida-server binary present (./frida-server)"
else
  log "downloading matching frida-server $FRIDA_VER (android-x86_64)…"
  URL="https://github.com/frida/frida/releases/download/${FRIDA_VER}/frida-server-${FRIDA_VER}-android-x86_64.xz"
  curl -fSL "$URL" -o "$FRIDA_SERVER.xz" || die "download failed: $URL"
  xz -d -f "$FRIDA_SERVER.xz"
  chmod +x "$FRIDA_SERVER"
  ok "frida-server ready (./frida-server)"
fi

echo >&2
ok "setup complete. Next: pull the app APKs into ./apk (see README), then ./run.sh"
