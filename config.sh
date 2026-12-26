# Shared configuration for the Fitbit MD-key extractor pipeline.
# Edit these to match your machine. Every stage script sources this via lib.sh.
# `00_setup.sh` installs everything below that is missing, all under your home
# dir / this folder — no root required.

# Resolve this folder even when sourced.
_CFG_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

# --- Android SDK / tools ---------------------------------------------------
export SDK_ROOT="${SDK_ROOT:-$HOME/Android/Sdk}"
export ADB="${ADB:-$SDK_ROOT/platform-tools/adb}"
export EMULATOR="${EMULATOR:-$SDK_ROOT/emulator/emulator}"
export SDKMANAGER="${SDKMANAGER:-$SDK_ROOT/cmdline-tools/latest/bin/sdkmanager}"
export AVDMANAGER="${AVDMANAGER:-$SDK_ROOT/cmdline-tools/latest/bin/avdmanager}"

# --- Emulator (rooted Google-APIs image; NOT Play, so `adb root` works) -----
export AVD_NAME="${AVD_NAME:-fitbit}"
export SYS_IMAGE="${SYS_IMAGE:-system-images;android-35;google_apis;x86_64}"
export EMU_SERIAL="${EMU_SERIAL:-emulator-5554}"
export EMU_DENSITY="${EMU_DENSITY:-560}"            # matches the xxxhdpi APK split
export EMU_GPU="${EMU_GPU:-swangle_indirect}"       # software GL; use "host" if your GPU works

# --- Frida -----------------------------------------------------------------
export VENV="${VENV:-$_CFG_DIR/.venv}"              # python venv holding frida-tools
export FRIDA="${FRIDA:-$VENV/bin/frida}"            # the frida CLI
export FRIDA_SERVER="${FRIDA_SERVER:-$_CFG_DIR/frida-server}"  # android-x86_64 binary (00_setup downloads it)
export FRIDA_SERVER_DEV=/data/local/tmp/frida-server

# --- The app ---------------------------------------------------------------
export PKG="${PKG:-com.fitbit.FitbitMobile}"
# Directory holding base.apk + split_config.*.apk pulled from a real device:
export APK_DIR="${APK_DIR:-$_CFG_DIR/apk}"

# --- Output ----------------------------------------------------------------
export OUT_DIR="${OUT_DIR:-$_CFG_DIR/out}"

# --- Download URLs used only by 00_setup.sh (override if they go stale) -----
# Android command-line tools (Linux). Pick the current build from
# https://developer.android.com/studio#command-line-tools-only
export CMDLINE_TOOLS_URL="${CMDLINE_TOOLS_URL:-https://dl.google.com/android/repository/commandlinetools-linux-11076708_latest.zip}"
# Adoptium Temurin 21 JRE (latest GA, via the redirecting API) — used only if no `java` is found.
export JRE_URL="${JRE_URL:-https://api.adoptium.net/v3/binary/latest/21/ga/linux/x64/jre/hotspot/normal/eclipse}"

# --- Auto-wire a locally-downloaded JDK/JRE (set up by 00_setup.sh) ---------
if ! command -v java >/dev/null 2>&1 && [ -d "$_CFG_DIR/jdk" ]; then
  _JH="$(find "$_CFG_DIR/jdk" -maxdepth 2 -name bin -type d 2>/dev/null | head -1)"
  if [ -n "$_JH" ]; then export JAVA_HOME="$(dirname "$_JH")"; export PATH="$JAVA_HOME/bin:$PATH"; fi
fi

export PYTHON="${PYTHON:-python3}"
