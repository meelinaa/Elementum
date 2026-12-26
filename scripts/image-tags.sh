#!/usr/bin/env bash
# ==============================================================================
# Elementum - Tags of the container images
# Prints the tags for the images of a release, one per line. v1.2.3 always
# results in 1.2.3. The tags 1.2, 1, and latest are only printed if there is no
# newer release for them. So if an old release is repeated, they still point to
# the newest images. A pre-release like v2.0.0-rc.1 only results in 2.0.0-rc.1.
#
# Usage: git tag --list | bash scripts/image-tags.sh v1.2.3
# Tests: bash scripts/check-image-tags.sh
# ==============================================================================
set -euo pipefail

tag="${1:-}"
if ! [[ "$tag" =~ ^v(([0-9]+)\.[0-9]+)\.[0-9]+(-[0-9A-Za-z.-]+)?$ ]]; then
  echo "'$tag' is not a version tag like v1.2.3." >&2
  exit 1
fi
minor="${BASH_REMATCH[1]}" major="${BASH_REMATCH[2]}" pre_release="${BASH_REMATCH[3]}"

all_tags="$(cat)"
if ! grep -qxF "$tag" <<< "$all_tags"; then
  echo "The list of all tags does not contain $tag, so it is incomplete." >&2
  exit 1
fi

echo "${tag#v}"
if [ -n "$pre_release" ]; then
  exit 0
fi

# Sorted by version, so the last match is the newest one (v1.10.0 is newer than v1.9.0).
newest_of_minor="" newest_of_major="" newest=""
while read -r release; do
  if [[ "$release" == "v$minor."* ]]; then newest_of_minor="$release"; fi
  if [[ "$release" == "v$major."* ]]; then newest_of_major="$release"; fi
  newest="$release"
done <<< "$(grep -E '^v[0-9]+\.[0-9]+\.[0-9]+$' <<< "$all_tags" | sort -V)"

if [ "$newest_of_minor" = "$tag" ]; then echo "$minor"; fi
if [ "$newest_of_major" = "$tag" ]; then echo "$major"; fi
if [ "$newest" = "$tag" ]; then echo "latest"; fi
