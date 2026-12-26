#!/usr/bin/env bash
set -euo pipefail

export LC_ALL=C
export LANG=C

root=$(cd -- "$(dirname -- "$0")/.." && pwd)
project=$root/unity/project

version=$(sed -n 's/^m_EditorVersion: //p' "$project/ProjectSettings/ProjectVersion.txt")
[ -n "$version" ] || { printf 'missing ProjectVersion.txt\n' >&2; exit 2; }
editor=${UNITY_EDITOR:-$HOME/Unity/Hub/Editor/$version/Editor/Unity}
[ -x "$editor" ] || { printf 'editor not found: %s; set UNITY_EDITOR\n' "$editor" >&2; exit 2; }

mkdir -p "$project/Logs"
log=$project/Logs/compile.log
rm -f "$log"

shim=$project/Logs/lib-shim
export LD_LIBRARY_PATH=$shim${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}

set +e
timeout 900 "$editor" -batchmode -nographics -quit -projectPath "$project" -logFile "$log" >/dev/null 2>&1
rc=$?
set -e

[ -f "$log" ] || { printf 'no log at %s\n' "$log" >&2; exit 2; }

errors=$(grep -cE 'error CS[0-9]+' "$log" || true)
burst=$(grep -c 'Burst error' "$log" || true)
diagnostics=$("$root/tools/unity-diagnostics.sh" "$log")
built=0
if grep -q 'Tundra build success' "$log"; then
    built=1
elif grep -q '^MSBuild project cache:' "$log" &&
    grep -q '^AssetDatabase: script compilation time:' "$log" &&
    grep -q '^Exiting batchmode successfully' "$log" &&
    [ -s "$project/Library/ScriptAssemblies/Gi.Entities.dll" ] &&
    [ -s "$project/Library/ScriptAssemblies/Gi.Entities.Tests.dll" ]; then
    built=1
fi

grep -E 'error CS[0-9]+' "$log" | sort -u | head -40 || true
if [ -n "$diagnostics" ]; then
    printf '%s\n' "$diagnostics" >&2
fi
printf 'errors:    %s\n' "$errors"
printf 'burst:     %s\n' "$burst"
printf 'unity:     %s\n' "$version"
printf 'head:      %s\n' "$(git -C "$root" rev-parse HEAD)"

if [ "$errors" -ne 0 ] || [ "$burst" -ne 0 ] || [ -n "$diagnostics" ]; then
    exit 1
fi
if [ "$rc" -ne 0 ] || [ "$built" -eq 0 ]; then
    printf 'editor exited %s without a successful build; log: %s\n' "$rc" "$log" >&2
    exit 2
fi

UNITY_EDITOR="$editor" "$root/tools/check-unity-lifecycle.sh"
