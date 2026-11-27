#!/usr/bin/env bash
# Выбирает подходящий dotnet: нужен рантайм 8+ (или SDK 8+ для сборки).
# Порядок: dotnet из PATH → /usr/bin/dotnet → /usr/lib/dotnet/dotnet → ~/.dotnet/dotnet.
# Печатает путь к исполняемому файлу; если ничего не подошло — "dotnet".
#
# Использование:  DOTNET="$(scripts/pick-dotnet.sh)"; "$DOTNET" build …

set -uo pipefail

candidates=()
if command -v dotnet >/dev/null 2>&1; then
  candidates+=("$(command -v dotnet)")
fi
candidates+=("/usr/bin/dotnet" "/usr/lib/dotnet/dotnet" "$HOME/.dotnet/dotnet")

has_runtime() {  # $1 — путь; $2 — минимальная мажорная версия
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

# 1) Предпочтительно тот, где есть 8-й рантайм (точное соответствие цели проекта).
for exe in "${candidates[@]}"; do
  if has_runtime "$exe" 8 && "$exe" --list-runtimes 2>/dev/null | grep -q 'Microsoft\.NETCore\.App 8\.'; then
    echo "$exe"
    exit 0
  fi
done

# 2) Иначе подойдёт любой 9/10/11+ — сработает RollForward=LatestMajor.
for exe in "${candidates[@]}"; do
  if has_runtime "$exe" 9; then
    echo "$exe"
    exit 0
  fi
done

# 3) Ничего не нашли — пусть пользователь увидит стандартную ошибку dotnet.
echo "dotnet"
