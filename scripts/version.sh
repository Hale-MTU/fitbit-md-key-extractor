#!/usr/bin/env bash
# Print the desktop app's version, X.Y.Z.
set -euo pipefail
cd "$(dirname "$0")/.."

version="$(sed -n 's:.*<Version>\([0-9]*\.[0-9]*\.[0-9]*\)</Version>.*:\1:p' desktop/Directory.Build.props)"
if [ -z "$version" ]; then
    echo "No X.Y.Z <Version> in desktop/Directory.Build.props" >&2
    exit 1
fi
echo "$version"
