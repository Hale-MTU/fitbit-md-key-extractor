#!/usr/bin/env bash
# Release a version of the desktop app: set it, tag it and push. GitHub does the rest
# (.github/workflows/release.yml).
#
# Usage: scripts/release.sh <version> <notes-file>      (e.g. 0.2.0 /tmp/notes.md)
#
# The notes become the tag's message, and that the text of the GitHub release.
set -euo pipefail

usage="Usage: $0 <version> <notes-file>"
version="${1:?$usage}"
notes="$(realpath "${2:?$usage}")"
tag="v$version"
cd "$(dirname "$0")/.."

fail() {
    echo "$1" >&2
    exit 1
}
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || fail "The version must be X.Y.Z"
[ -s "$notes" ] || fail "No notes in $notes"
[ "$(git branch --show-current)" = main ] || fail "Not on main"
[ -z "$(git status --porcelain)" ] || fail "There are changes that are not committed"
if git rev-parse -q --verify "refs/tags/$tag" > /dev/null; then fail "$tag exists already"; fi

if [ "$(scripts/version.sh)" != "$version" ]; then
    sed -i "s:<Version>.*</Version>:<Version>$version</Version>:" desktop/Directory.Build.props
    git commit -q -m "Desktop app $version" desktop/Directory.Build.props
fi
# Whitespace only: git's usual cleanup drops the lines that start with "#", the headings.
git tag -a "$tag" --cleanup=whitespace -F "$notes"

# Both or neither, on each. GitHub is the one that builds.
git push --atomic github main "$tag"
git push --atomic origin main "$tag"
echo "Pushed $tag. Follow it: gh run watch -R Hale-MTU/fitbit-md-key-extractor"
