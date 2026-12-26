#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C
cd "$(dirname "$0")/.."

version=$(sed -n 's/^m_EditorVersion: //p' unity/project/ProjectSettings/ProjectVersion.txt)
editor=${UNITY_EDITOR:-$HOME/Unity/Hub/Editor/$version/Editor/Unity}
data=$(dirname "$editor")/Data
sdk=$data/DotNetSdk
host=$sdk/dotnet
if [ -x "$sdk/dotnet.exe" ]; then
    host=$sdk/dotnet.exe
fi
[ -x "$host" ] || { printf 'missing Unity SDK host: %s\n' "$host" >&2; exit 2; }
compiler=$(ls -d "$sdk"/sdk/*/Roslyn/bincore/csc.dll | sort -V | tail -1)
references=$(ls -d "$sdk"/packs/Microsoft.NETCore.App.Ref/*/ref/net10.0 | sort -V | tail -1)
analyzers=$data/Tools/BuildPipeline/Unity.Analyzers
out=$(mktemp -d)
trap 'rm -rf "$out"' EXIT

cat > "$out/lifecycle.globalconfig" <<'CONFIG'
is_global = true
build_property.UnityEnableLongAutoStaticsCleanupUsageAnalysis = true
build_property.UnityEnableAutoStaticsCleanupAnalysis = true
CONFIG

printf '%s' "$PWD/unity/project" > "$out/Gi.UnityAdditionalFile.txt"
args=(
    -nologo -target:library -unsafe -nostdlib -warnaserror
    -define:UNITY_EDITOR,UNITY_INCLUDE_TESTS,NET,ENABLE_CORECLR,UNITY_AUTOSTATICS_CLEANUP_ANALYSIS_ENABLED
    -analyzerconfig:"$out/lifecycle.globalconfig"
    -additionalfile:"$out/Gi.UnityAdditionalFile.txt"
    -analyzer:"$analyzers/Unity.Analyzers.Common.dll"
    -analyzer:"$analyzers/Unity.Analyzers.LongLiving.dll"
    -r:"$data/Managed/Bootstrap/Unity.Scripting.dll"
    -r:"$data/Managed/UnityEngine/UnityEngine.CoreModule.dll"
)
for reference in "$references"/*.dll; do
    args+=("-r:$reference")
done

for folder in Runtime/Gi Runtime/Gi.Validation Tests/Gi.Corpus Tests/GiBenchmarks; do
    name=${folder#*/}
    sources=unity/com.gi.entities/$folder
    links=()
    if [[ $folder == Tests/* ]]; then
        links+=("-r:$out/Gi.dll")
    fi
    "$host" "$compiler" "${args[@]}" @"$sources/csc.rsp" "${links[@]}" -out:"$out/$name.dll" "$sources/"*.cs
    printf 'lifecycle: %s ok\n' "$name"
done
