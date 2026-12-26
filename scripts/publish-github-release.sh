#!/usr/bin/env bash
# Publish the GitHub release of a tag, with the files of a folder.
#
# Usage: scripts/publish-github-release.sh <tag> <folder>
#
# Needs GH_TOKEN. The tag's message is the notes. A second run for the same tag replaces the files
# and the notes, so a release that failed half way can be finished by running it again.
set -euo pipefail

tag="${1:?Usage: $0 <tag> <folder>}"
folder="${2:?Usage: $0 <tag> <folder>}"

# actions/checkout leaves the commit where the tag was; the message is in the tag.
git fetch --force origin "refs/tags/$tag:refs/tags/$tag"
if [ "$(git cat-file -t "refs/tags/$tag")" != tag ]; then
    echo "$tag has no message to use as notes: make it with scripts/release.sh" >&2
    exit 1
fi

files=("$folder"/*)
if [ "${#files[@]}" -ne 8 ]; then
    echo "Expected four builds and their checksums, found: ${files[*]}" >&2
    exit 1
fi

notes="$(mktemp)"
git for-each-ref "refs/tags/$tag" --format='%(contents)' > "$notes"
cat >> "$notes" <<NOTES

### Which file

| Your computer | File |
|---------------|------|
| Linux (x86-64) | \`fitbit-md-extractor-$tag-linux-x64.tar.gz\`: unpack it and run \`./fitbit-md-extractor\` |
| Windows (x86-64) | \`fitbit-md-extractor-$tag-windows-x64.exe\`: it runs as it is |
| Mac with Apple silicon | \`fitbit-md-extractor-$tag-macos-apple-silicon.zip\`: unpack it and open the app |
| Mac with Intel | \`fitbit-md-extractor-$tag-macos-intel.zip\`: unpack it and open the app |

They need no .NET. The builds carry no certificate, so the first start brings a warning. On Windows choose *More info*, then *Run anyway*. On a Mac close the warning, then choose *Open Anyway* in System Settings → Privacy & Security.
NOTES

title="Fitbit MD-key extractor $tag"
if gh release view "$tag" > /dev/null 2>&1; then
    gh release upload "$tag" --clobber "${files[@]}"
    gh release edit "$tag" --title "$title" --notes-file "$notes"
else
    # gh keeps it a draft until every file is up.
    gh release create "$tag" --verify-tag --title "$title" --notes-file "$notes" "${files[@]}"
fi
