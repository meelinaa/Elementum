#!/usr/bin/env bash
# Checks all NuGet packages for known vulnerabilities, including indirect packages. Fails if the severity is High or
# Critical, and also if the check itself does not work. A lower severity only causes a warning.
#
# Usage: bash scripts/check-vulnerabilities.sh [solution or project]      On Windows, run this in Git Bash.
set -euo pipefail

target="${1:-$(dirname "${BASH_SOURCE[0]}")/../Elementum.slnx}"
export DOTNET_CLI_UI_LANGUAGE=en

# Table for people. Its columns are different for direct and indirect packages, so the script checks the JSON output.
dotnet list "$target" package --vulnerable --include-transitive
report="$(dotnet list "$target" package --vulnerable --include-transitive --format json)"

if ! grep -q '"projects"' <<< "$report" || grep -qE '"level": *"error"' <<< "$report"; then
  echo "$report"
  echo "::error::The packages could not be checked."
  exit 1
fi

if grep -qE '"severity": *"(High|Critical)"' <<< "$report"; then
  echo "::error::At least one package has a known vulnerability with the severity High or Critical. Please update it."
  exit 1
fi

if grep -q '"severity"' <<< "$report"; then
  echo "::warning::At least one package has a known vulnerability with a lower severity."
fi
echo "No package has a known vulnerability with the severity High or Critical."
