#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

cat > "$work/rejected" <<'LOG'
Packages/com.gi.entities/Runtime/Gi/Runtime.cs(20,30): warning UAL0010: lifecycle
C:\Studio\libs\grid-influence\unity\com.gi.entities\Tests\Frame.cs(5,21): warning UAL0013: field
Packages/com.gi.entities/Runtime/Gi.cs(4,2): Burst error BC1016: job
Packages/com.gi.entities/Runtime/Gi.cs(4,2): Burst warning BC1370: job
Library/PackageCache/com.gi.entities@abc/Runtime/Job.cs(2,1): warning BC1303: job
Packages/com.gi.entities/Editor/Window.cs(1,2): warning CS0618: obsolete
Packages/com.gi.entities/Tests/Foo.cs(1,2): warning UAC1001: field
Burst error BC1303: unresolved function
LOG
cat > "$work/allowed" <<'LOG'
Library/PackageCache/com.unity.pipeline@abc/Runtime/Test.cs(2,1): warning CS0618: registry
Packages/com.gi.entities.other/Runtime/Gi.cs(4,2): warning UAL0013: different package
Packages/com.gi.entities/Runtime/Gi.cs(4,2): info CS1000: informational
QUICKSTART OK
LOG
cat "$work/rejected" "$work/allowed" > "$work/log"
LC_ALL=C sort "$work/rejected" > "$work/expected"
tools/unity-diagnostics.sh "$work/log" > "$work/actual"
diff -u "$work/expected" "$work/actual"
