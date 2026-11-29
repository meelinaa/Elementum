#!/usr/bin/env bash
# Checks how much of the code the tests cover. Fails below 90 % of the lines or 85 % of the branches.
# Migrations and generated code do not count.
#
# Usage: bash scripts/check-coverage.sh [folder with the coverage files of "dotnet test"]
# Without a folder, it runs all tests first (Docker must be running). The HTML report is in
# TestResults/coverage-report. On Windows, run this in Git Bash.
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/.."
results="${1:-TestResults/coverage}"

if [ $# -eq 0 ]; then
  rm -rf "$results"
  dotnet test Elementum.slnx --collect:"XPlat Code Coverage" --results-directory "$results"
fi

dotnet tool restore
dotnet reportgenerator \
  "-reports:$results/**/coverage.cobertura.xml" \
  "-targetdir:TestResults/coverage-report" \
  "-reporttypes:Html;TextSummary;MarkdownSummaryGithub" \
  "-filefilters:-*/Migrations/*;-*/obj/*;-*.g.cs" \
  "minimumCoverageThresholds:lineCoverage=90" \
  "minimumCoverageThresholds:branchCoverage=85"
