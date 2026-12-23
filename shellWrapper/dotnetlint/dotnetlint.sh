#!/usr/bin/env bash
set -euo pipefail

lint() {
  echo "Processing: $1"
  dotnet format style --no-restore --severity info --verify-no-changes -v d "$1"
}

projects="$(find . -type f \( -name "*.csproj" -o -name "*.fsproj" \) | sed 's|^\./||' | LC_ALL=C sort)"
[ -z "$projects" ] && exit 0

solution="$(find . -maxdepth 1 -type f -name '*.slnx' | sort | head -n 1)"
[ -z "$solution" ] && solution="$(find . -maxdepth 1 -type f -name '*.sln' | sort | head -n 1)"

listed=""
if [ -n "$solution" ]; then
  if ! listed="$(dotnet sln "$solution" list | tr -d '\r' | tr '\134' '/' | grep -E '\.[a-z]+proj$' | LC_ALL=C sort)"; then
    echo "⚠️ Cannot list $solution: linting each project on its own"
    listed=""
  fi
fi

# One `dotnet format` call costs a full tooling start plus a project load, so the
# solution goes through in a single call. Only when it lists exactly the projects
# found here: then no project is missed, linted twice or added from elsewhere.
if [ "$listed" = "$projects" ]; then
  lint "$solution"
  exit 0
fi

failed=0
while IFS= read -r project; do
  lint "./$project" </dev/null || failed=1
done <<<"$projects"

exit "$failed"
