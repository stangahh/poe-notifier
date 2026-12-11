#!/usr/bin/env bash
# Prints the next semantic version (no leading "v") from the latest v* tag and the commits since it.
#   "type!:" or "BREAKING CHANGE" in a commit -> major
#   "feat:" / "feat(scope):"              -> minor
#   anything else                          -> patch
# No tags yet -> 0.0.1.
set -euo pipefail

last=$(git tag --list 'v[0-9]*' --sort=-v:refname | head -n1)
if [ -z "$last" ]; then echo "0.0.1"; exit 0; fi

IFS=. read -r major minor patch <<<"${last#v}"
msgs=$(git log "${last}..HEAD" --format='%s%n%b')

if grep -Eq '^[a-z]+(\([^)]*\))?!:|BREAKING CHANGE' <<<"$msgs"; then
  echo "$((major + 1)).0.0"
elif grep -Eq '^feat(\([^)]*\))?:' <<<"$msgs"; then
  echo "${major}.$((minor + 1)).0"
else
  echo "${major}.${minor}.$((patch + 1))"
fi
