#!/usr/bin/env bash
set -euo pipefail

export LC_ALL=C
export LANG=C

root=$(cd -- "$(dirname -- "$0")/.." && pwd)
host=$root/unity/project
version=$(sed -n 's/^m_EditorVersion: //p' "$host/ProjectSettings/ProjectVersion.txt")
editor=${UNITY_EDITOR:-$HOME/Unity/Hub/Editor/$version/Editor/Unity}
[ -x "$editor" ] || { printf 'editor not found: %s; set UNITY_EDITOR\n' "$editor" >&2; exit 2; }

work=$host/Logs/quickstart
rm -rf -- "$work"
mkdir -p "$work/Packages" "$work/ProjectSettings" "$work/Assets/Editor"
cp -- "$host/ProjectSettings/ProjectVersion.txt" "$work/ProjectSettings/"
cp -- "$root/unity/quickstart/QuickStartCheck.cs" "$work/Assets/Editor/"
cat >"$work/Assets/Editor/QuickStartCheck.asmdef" <<'JSON'
{
    "name": "QuickStartCheck",
    "references": ["Gi", "Gi.Entities", "Gi.Entities.Authoring", "Unity.Entities", "Unity.Entities.Hybrid", "Unity.Collections", "Unity.Mathematics"],
    "includePlatforms": ["Editor"],
    "overrideReferences": true,
    "autoReferenced": false
}
JSON
python3 -I - "$host/Packages/manifest.json" "$work/Packages/manifest.json" "$root/unity/com.gi.entities" <<'PY'
import json
import sys

source, target, package = sys.argv[1:4]
pins = json.load(open(source))["dependencies"]
integrations = ("com.bovinelabs.anchor", "com.bovinelabs.core", "com.bovinelabs.quill")
dependencies = {name: pins[name] for name in integrations if name in pins}
dependencies["com.unity.modules.audio"] = pins["com.unity.modules.audio"]
dependencies["com.gi.entities"] = "file:" + package
json.dump({"dependencies": dependencies}, open(target, "w"), indent=2)
PY

log=$work/quickstart.log
shim=$host/Logs/lib-shim
export LD_LIBRARY_PATH=$shim${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}
set +e
timeout 1200 "$editor" -batchmode -nographics -projectPath "$work" -executeMethod QuickStartCheck.Run -logFile "$log" >/dev/null 2>&1
rc=$?
set -e
grep -E 'QUICKSTART|error CS[0-9]+' "$log" | sort -u | head -20 || true
diagnostics=$(awk '/com[.]gi[.]entities[/\\@].*: (warning|error) [A-Z]+[0-9]+:/ {print}' "$log" | sort -u)
if [ -n "$diagnostics" ]; then
    printf '%s\n' "$diagnostics" >&2
    exit 1
fi
if [ "$rc" -eq 0 ] && grep -q 'QUICKSTART OK' "$log"; then
    printf 'quickstart: ok\n'
    exit 0
fi

printf 'quickstart: failed (editor exit %s); log: %s\n' "$rc" "$log" >&2
exit 1
