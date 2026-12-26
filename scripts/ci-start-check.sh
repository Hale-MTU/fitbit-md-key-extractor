#!/usr/bin/env bash
# Start the app from the file people download, and see that it stays open. For CI: it needs the
# system the file is for, and on Windows and macOS it takes a picture of the whole screen.
#
# Usage: scripts/ci-start-check.sh linux-x64|win-x64|osx-arm64|osx-x64
set -euo pipefail

rid="${1:?Usage: $0 linux-x64|win-x64|osx-arm64|osx-x64}"
cd "$(dirname "$0")/../desktop/out"
seconds=15
work="$(mktemp -d)"
log="$work/log.txt"

case "$rid" in
    linux-x64)
        tar -C "$work" -xzf release/*-linux-x64.tar.gz
        xvfb-run -a -s "-screen 0 1300x900x24" "$work/fitbit-md-extractor" > "$log" 2>&1 &
        sleep "$seconds"
        is_open() { pgrep -f "^$work/fitbit-md-extractor" > /dev/null; }
        ;;
    win-x64)
        cp release/*-windows-x64.exe "$work/fitbit-md-extractor.exe"
        "$work/fitbit-md-extractor.exe" > "$log" 2>&1 &
        sleep "$seconds"
        powershell -NoProfile -Command '
            Add-Type -AssemblyName System.Windows.Forms, System.Drawing
            $screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
            $picture = New-Object System.Drawing.Bitmap $screen.Width, $screen.Height
            [System.Drawing.Graphics]::FromImage($picture).CopyFromScreen($screen.Location, [System.Drawing.Point]::Empty, $screen.Size)
            $picture.Save("$PWD\window.png")' || echo "No picture."
        # Open means a window with a title, not only a process.
        is_open() {
            powershell -NoProfile -Command '
                $title = (Get-Process fitbit-md-extractor -ErrorAction SilentlyContinue).MainWindowTitle
                Write-Output "Window: $title"
                if (-not $title) { exit 1 }'
        }
        ;;
    osx-arm64 | osx-x64)
        ditto -x -k release/*-macos-*.zip "$work"
        app="$work/Fitbit MD-key extractor.app"
        codesign --verify --deep --strict "$app"
        open --stdout "$log" --stderr "$log" "$app"
        sleep "$seconds"
        screencapture -x window.png || echo "No picture."
        is_open() { pgrep -f "Contents/MacOS/fitbit-md-extractor" > /dev/null; }
        ;;
    *)
        echo "Unknown system: $rid" >&2
        exit 1
        ;;
esac

if ! is_open; then
    echo "The app did not stay open for $seconds seconds. What it said:" >&2
    cat "$log" >&2
    exit 1
fi
echo "The app was open after $seconds seconds."
