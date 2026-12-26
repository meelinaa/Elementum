#!/usr/bin/env bash
# Checks how good the unit tests of the domain and the application layer are. Stryker makes many small changes to the
# code, one at a time, e.g. "<" instead of "<=", and runs the tests. A change that no test notices is a gap.
#
# Fails if the score is too low (see tests/Elementum.UnitTests/stryker-config.json).
# The HTML reports are in StrykerOutput/<project>/reports. On Windows, run this in Git Bash.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$root"
dotnet tool restore

cd tests/Elementum.UnitTests
for project in Elementum.Domain Elementum.Application; do
  echo "=== $project"
  dotnet stryker --project "$project.csproj" --output "../../StrykerOutput/$project"
done
