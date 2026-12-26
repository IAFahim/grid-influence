#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
mkdir -p "$work/tools" "$work/unity/project/ProjectSettings"
cp unity/compile.sh "$work/unity/"
cp tools/unity-diagnostics.sh "$work/tools/"
cp unity/project/ProjectSettings/ProjectVersion.txt "$work/unity/project/ProjectSettings/"
export GIT_DIR
GIT_DIR=$(git rev-parse --absolute-git-dir)
export UNITY_EDITOR=$work/fixture
cat > "$UNITY_EDITOR" <<'SH'
#!/usr/bin/env bash
printf 'Tundra build success\n%s\n' "$MESSAGE" > "${!#}"
exit "$EDITOR_RC"
SH
cat > "$work/tools/check-unity-lifecycle.sh" <<'SH'
#!/usr/bin/env bash
echo 'analyzer ran'
exit "$ANALYZER_RC"
SH
chmod +x "$UNITY_EDITOR" "$work/tools/check-unity-lifecycle.sh"

check() {
    local status=0
    MESSAGE="$1" EDITOR_RC="$2" ANALYZER_RC="$3" "$work/unity/compile.sh" >"$work/result" 2>&1 || status=$?
    [ "$status" -eq "$4" ] &&
        grep -Eq "^errors: +$5$" "$work/result" &&
        grep -Eq "^diagnostics: +$6$" "$work/result" &&
        grep -Eq "^lifecycle: +$7$" "$work/result" || { cat "$work/result" >&2; exit 1; }
}

check 'Library/PackageCache/com.unity.example/Job.cs(1,1): warning CS0618: registry' 0 0 0 0 0 ok
check 'Packages/com.gi.entities/Runtime/Gi.cs(1,1): warning UAL0013: unowned static' 0 0 1 1 1 skipped
check 'Packages/com.gi.entities/Runtime/Job.cs(3,4): Burst error BC1016: job' 0 0 1 1 1 skipped
check 'Assets/Test.cs(4,2): error CS0246: unresolved type' 0 0 1 1 0 skipped
check '' 2 0 2 1 0 skipped
check '' 0 1 1 1 0 failed
check '' 0 2 2 1 0 failed
grep -B1 '^errors:' "$work/result" | grep -qx 'analyzer ran'
