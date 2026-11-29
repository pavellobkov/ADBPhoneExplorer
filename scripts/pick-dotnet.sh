#!/usr/bin/env bash
# Picks a suitable dotnet: runtime 8+ is needed (or SDK 8+ for building).
# Order: dotnet from PATH → /usr/bin/dotnet → /usr/lib/dotnet/dotnet → ~/.dotnet/dotnet.
# Prints the executable path; when nothing matched — "dotnet".
#
# Usage:  DOTNET="$(scripts/pick-dotnet.sh)"; "$DOTNET" build …

set -uo pipefail

candidates=()
if command -v dotnet >/dev/null 2>&1; then
  candidates+=("$(command -v dotnet)")
fi
candidates+=("/usr/bin/dotnet" "/usr/lib/dotnet/dotnet" "$HOME/.dotnet/dotnet")

has_runtime() {  # $1 — path; $2 — minimum major version
  local exe="$1" min="$2" major
  [ -x "$exe" ] || return 1
  while read -r major; do
    [ -n "$major" ] || continue
    if [ "$major" -ge "$min" ] 2>/dev/null; then
      return 0
    fi
  done < <("$exe" --list-runtimes 2>/dev/null |
             awk '/Microsoft\.NETCore\.App /{split($2,v,"."); print v[1]}')
  return 1
}

# 1) Prefer the one that has the 8th runtime (an exact match for the project target).
for exe in "${candidates[@]}"; do
  if has_runtime "$exe" 8 && "$exe" --list-runtimes 2>/dev/null | grep -q 'Microsoft\.NETCore\.App 8\.'; then
    echo "$exe"
    exit 0
  fi
done

# 2) Otherwise any 9/10/11+ works — RollForward=LatestMajor takes care of it.
for exe in "${candidates[@]}"; do
  if has_runtime "$exe" 9; then
    echo "$exe"
    exit 0
  fi
done

# 3) Nothing found — let the user see the standard dotnet error.
echo "dotnet"
