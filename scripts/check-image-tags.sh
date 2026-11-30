#!/usr/bin/env bash
# ==============================================================================
# Elementum - Tests of image-tags.sh
#
# Usage: bash scripts/check-image-tags.sh
# ==============================================================================
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")"

# expect_tags <release> <expected image tags> <all git tags>
expect_tags() {
  local tags
  tags="$(tr ' ' '\n' <<< "$3" | bash image-tags.sh "$1" | paste -sd ' ' -)"
  if [ "$tags" != "$2" ]; then
    echo "FAILED: with the git tags '$3', $1 results in '$tags' instead of '$2'" >&2
    exit 1
  fi
  echo "ok: $1 -> $tags"
}

# expect_error <release> <all git tags>
expect_error() {
  if tr ' ' '\n' <<< "$2" | bash image-tags.sh "$1" > /dev/null 2>&1; then
    echo "FAILED: with the git tags '$2', '$1' does not result in an error" >&2
    exit 1
  fi
  echo "ok: '$1' results in an error"
}

echo "=== The newest release gets all tags"
expect_tags v1.0.0 "1.0.0 1.0 1 latest" "v1.0.0"
expect_tags v1.10.0 "1.10.0 1.10 1 latest" "v1.9.0 v1.10.0 v1.2.0"

echo "=== A repeated or older release does not move the tags back"
expect_tags v1.0.0 "1.0.0" "v1.0.0 v1.0.1 v1.1.0"
expect_tags v1.0.1 "1.0.1 1.0" "v1.0.0 v1.0.1 v1.1.0"
expect_tags v1.1.0 "1.1.0 1.1 1" "v1.0.1 v1.1.0 v2.0.0"
expect_tags v1.2.0 "1.2.0 1.2 1" "v1.2.0 v11.2.0 v112.0.0"

echo "=== A pre-release only gets its own tag, and does not count as newer"
expect_tags v2.0.0-rc.1 "2.0.0-rc.1" "v1.0.0 v2.0.0-rc.1"
expect_tags v1.0.0 "1.0.0 1.0 1 latest" "v1.0.0 v2.0.0-rc.1 not-a-version"

echo "=== Errors"
expect_error "" "v1.0.0"
expect_error "main" "main"
expect_error "v1.0" "v1.0"
expect_error "v1.0.0" "v1.0.1" # For example, if not all tags were downloaded
