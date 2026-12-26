#!/usr/bin/env bash
# Build the desktop app for one system, as the file people download, and its checksum.
#
# Usage: scripts/package-desktop.sh linux-x64|win-x64|osx-arm64|osx-x64
#
# They go to desktop/out/release/. The macOS ones can only be made on a Mac.
set -euo pipefail

rid="${1:?Usage: $0 linux-x64|win-x64|osx-arm64|osx-x64}"
cd "$(dirname "$0")/.."
version="$(scripts/version.sh)"

out=desktop/out
build="$out/build-$rid"
release="$out/release"
rm -rf "$build"
mkdir -p "$release"

dotnet publish desktop/src/Extractor.Desktop -c Release -r "$rid" --self-contained \
    -p:PublishSingleFile=true -p:DebugType=none -o "$build"

name="fitbit-md-extractor-v$version"
case "$rid" in
    linux-x64)
        # An archive, since a plain download loses the permission to run.
        file="$name-linux-x64.tar.gz"
        tar -C "$build" -czf "$release/$file" fitbit-md-extractor
        ;;
    win-x64)
        file="$name-windows-x64.exe"
        cp "$build/fitbit-md-extractor.exe" "$release/$file"
        ;;
    osx-arm64 | osx-x64)
        case "$rid" in
            osx-arm64) file="$name-macos-apple-silicon.zip" ;;
            osx-x64) file="$name-macos-intel.zip" ;;
        esac
        app="$build/Fitbit MD-key extractor.app"
        icons="$build/icon.iconset"
        mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" "$icons"
        cp "$build/fitbit-md-extractor" "$app/Contents/MacOS/"
        for size in 16 32 128 256; do
            sips -z "$size" "$size" desktop/src/Extractor.Desktop/Assets/icon.png \
                --out "$icons/icon_${size}x${size}.png" > /dev/null
        done
        iconutil -c icns "$icons" -o "$app/Contents/Resources/icon.icns"
        cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleIdentifier</key><string>tech.mmarca.fitbit-md-extractor</string>
    <key>CFBundleName</key><string>Fitbit MD-key extractor</string>
    <key>CFBundleExecutable</key><string>fitbit-md-extractor</string>
    <key>CFBundleIconFile</key><string>icon</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleShortVersionString</key><string>$version</string>
    <key>CFBundleVersion</key><string>$version</string>
    <key>LSMinimumSystemVersion</key><string>14.0</string>
    <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST
        # Signed with no certificate: Apple silicon runs nothing that has no signature at all.
        codesign --force --sign - "$app"
        ditto -c -k --keepParent "$app" "$release/$file"
        ;;
    *)
        echo "Unknown system: $rid" >&2
        exit 1
        ;;
esac

cd "$release"
if command -v sha256sum > /dev/null; then
    sha256sum "$file" > "$file.sha256"
else
    shasum -a 256 "$file" > "$file.sha256"
fi
ls -l "$file" "$file.sha256"
