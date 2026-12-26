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

burst=$(grep -c 'Burst error' "$log" || true)
diagnostics=$("$root/tools/unity-diagnostics.sh" "$log")
diagnostic_count=$(printf '%s\n' "$diagnostics" | awk 'NF {n++} END {print n+0}')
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

issues=$(
    {
        grep -E 'error CS[0-9]+' "$log" || true
        printf '%s\n' "$diagnostics"
    } | sort -u | awk 'NF'
)
errors=$(printf '%s\n' "$issues" | awk 'NF {n++} END {print n+0}')
result=0
lifecycle=skipped
if [ "$errors" -ne 0 ] || [ "$burst" -ne 0 ]; then
    printf '%s\n' "$issues" >&2
    result=1
elif [ "$rc" -ne 0 ] || [ "$built" -eq 0 ]; then
    printf 'editor exited %s without a successful build; log: %s\n' "$rc" "$log" >&2
    result=2
    errors=1
elif UNITY_EDITOR="$editor" "$root/tools/check-unity-lifecycle.sh"; then
    lifecycle=ok
else
    result=$?
    lifecycle=failed
    errors=1
fi

printf 'errors:       %s\n' "$errors"
printf 'burst:        %s\n' "$burst"
printf 'diagnostics:  %s\n' "$diagnostic_count"
printf 'lifecycle:    %s\n' "$lifecycle"
printf 'unity:        %s\n' "$version"
printf 'head:         %s\n' "$(git -C "$root" rev-parse HEAD)"
exit "$result"
