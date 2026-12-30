#!/usr/bin/env bash
set -euo pipefail
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 PYTHONDONTWRITEBYTECODE=1
unset DOTNET_EnableHWIntrinsic DOTNET_EnableAVX2 DOTNET_EnableAVX512F
base=4d65bfa6b5d76873a2d712f33251ad5c7dc2a64b
base_tree=5e3d15642bcaab7bc32578a3d62b8e2cb6f75775
candidate_tree=2afa89e21bcaca1050fbed6dc2622449a06d6131
[[ "$GITHUB_EVENT_NAME" = push && "$GITHUB_REPOSITORY" = IAFahim/grid-influence &&
   "$GITHUB_ACTOR" = IAFahim && "$GITHUB_TRIGGERING_ACTOR" = IAFahim &&
   "$GITHUB_REF" = refs/heads/dot/gi40-area-validation && "$GITHUB_RUN_ATTEMPT" = 1 &&
   "$RUNNER_OS" = Linux && "$GI40_RUNNER_KIND" = github-hosted ]]
ctrl="$GITHUB_WORKSPACE/gi40-controller"
stock="$GITHUB_WORKSPACE/gi40-stock"
candidate="$GITHUB_WORKSPACE/gi40-candidate"
out="$RUNNER_TEMP/gi40-area-validation"
[[ ! -e "$out" && ! -L "$out" ]]
mkdir -- "$out"
trap 'code=$?; printf "exit=%s\n" "$code" > "$out/status.txt"' EXIT
python3 - "$GITHUB_WORKSPACE" "$RUNNER_TEMP" <<'PY'
import pathlib, shutil, sys
for text in sys.argv[1:]:
    p = pathlib.Path(text)
    if not p.is_dir() or p.is_symlink() or shutil.disk_usage(p).free < 8*1024**3:
        raise SystemExit("Insufficient or unexpected isolated hosted workspace")
    print(p, "free bytes", shutil.disk_usage(p).free)
PY
dotnet --version | tee "$out/sdk-version.txt"
[[ "$(cat "$out/sdk-version.txt")" =~ ^10\.0\.[0-9]+$ ]]
dotnet --info > "$out/sdk-info.txt"
dotnet --list-runtimes > "$out/runtimes.txt"
printf 'Hosted-only; no physical performance or native Unity qualification.\n' > "$out/scope.txt"

patch="$ctrl/eng/gi40-validation/area-band.patch"
fixture="$ctrl/eng/gi40-validation/SmallAreaReceiptTests.cs"
for repo in "$stock" "$candidate"; do
    [[ -d "$repo" && ! -L "$repo" && "$(git -C "$repo" rev-parse HEAD)" = "$base" &&
       "$(git -C "$repo" rev-parse 'HEAD^{tree}')" = "$base_tree" &&
       -z "$(git -C "$repo" status --porcelain --untracked-files=all)" ]]
    [[ "$(git -C "$repo" hash-object src/Gi/Sense.cs)" = 47dd485a9d2cf38dc836a3c2ed827b058c5f0823 &&
       "$(git -C "$repo" hash-object unity/com.gi.entities/Gi/Sense.cs)" = e63e12c49d9482dc60559709cb15a334e800804e ]]
done
printf '%s  %s\n' \
  7e46da2c5e72d2aa6181f12d0159275d5a57800f0762753b2582a298cea41561 "$patch" \
  556e9de9c403df297951514df803ed2956386214f2a6edba11ac0a6c167b2ea4 "$fixture" | sha256sum -c --strict
git -C "$candidate" apply --check "$patch"
git -C "$candidate" apply "$patch"
[[ "$(git -C "$candidate" hash-object src/Gi/Sense.cs)" = 973fc5b35bec01af0337ad17891a62650400a908 &&
   "$(git -C "$candidate" hash-object unity/com.gi.entities/Gi/Sense.cs)" = ebbd069fa47ef9b7172d77fd2837eaa6c3c9daea ]]
[[ "$(git -C "$candidate" diff --name-only HEAD | LC_ALL=C sort)" = "$(printf '%s\n' src/Gi/Sense.cs unity/com.gi.entities/Gi/Sense.cs | LC_ALL=C sort)" ]]
index="$RUNNER_TEMP/gi40-area-projection-index"
[[ ! -e "$index" && ! -L "$index" ]]
GIT_INDEX_FILE="$index" git -C "$candidate" read-tree HEAD
GIT_INDEX_FILE="$index" git -C "$candidate" add -- src/Gi/Sense.cs unity/com.gi.entities/Gi/Sense.cs
actual_tree="$(GIT_INDEX_FILE="$index" git -C "$candidate" write-tree)"
[[ "$actual_tree" = "$candidate_tree" ]]
printf 'accepted=%s\naccepted_tree=%s\nephemeral_candidate_tree=%s\n' "$base" "$base_tree" "$actual_tree" | tee "$out/source-identities.txt"
git -C "$candidate" diff HEAD -- src/Gi/Sense.cs unity/com.gi.entities/Gi/Sense.cs > "$out/candidate-exact.diff"
sha256sum "$stock/src/Gi/Sense.cs" "$stock/unity/com.gi.entities/Gi/Sense.cs" \
    "$candidate/src/Gi/Sense.cs" "$candidate/unity/com.gi.entities/Gi/Sense.cs" >> "$out/source-identities.txt"

run() {
    local wd="$1" log="$2"
    shift 2
    printf 'Running %s\n' "$(basename "$log")"
    if ! (cd "$wd" && "$@") > "$log" 2>&1; then
        tail -n 80 "$log" >&2
        return 1
    fi
    tail -n 6 "$log"
}
source_check() {
    local repo="$1" arm="$2" testpath=tests/Gi.Tests/SmallAreaReceiptTests.cs
    [[ "$(git -C "$repo" rev-parse HEAD)" = "$base" ]]
    local expected
    if [[ "$arm" = candidate ]]; then
        expected="$(printf ' M src/Gi/Sense.cs\n M unity/com.gi.entities/Gi/Sense.cs\n?? %s\n' "$testpath" | LC_ALL=C sort)"
        [[ "$(git -C "$repo" hash-object src/Gi/Sense.cs)" = 973fc5b35bec01af0337ad17891a62650400a908 &&
           "$(git -C "$repo" hash-object unity/com.gi.entities/Gi/Sense.cs)" = ebbd069fa47ef9b7172d77fd2837eaa6c3c9daea ]]
    else
        expected="?? $testpath"
        [[ "$(git -C "$repo" hash-object src/Gi/Sense.cs)" = 47dd485a9d2cf38dc836a3c2ed827b058c5f0823 &&
           "$(git -C "$repo" hash-object unity/com.gi.entities/Gi/Sense.cs)" = e63e12c49d9482dc60559709cb15a334e800804e ]]
    fi
    [[ "$(git -C "$repo" status --porcelain --untracked-files=all | LC_ALL=C sort)" = "$expected" ]]
    cmp "$fixture" "$repo/$testpath"
}

for arm in stock candidate; do
    repo="$GITHUB_WORKSPACE/gi40-$arm"
    a="$out/$arm"
    mkdir -- "$a"
    testpath="$repo/tests/Gi.Tests/SmallAreaReceiptTests.cs"
    [[ ! -e "$testpath" && ! -L "$testpath" ]]
    cp -- "$fixture" "$testpath"
    source_check "$repo" "$arm"
    run "$repo" "$a/sync-unity.log" bash tools/sync-unity.sh --check
    run "$repo" "$a/unity-diagnostics.log" bash tools/test-unity-diagnostics.sh
    run "$repo" "$a/unity-lint.log" bash unity/lint.sh

    run "$repo" "$a/build-release.log" dotnet build Gi.slnx -c Release -m:1 -warnaserror
    run "$repo" "$a/solution-tests.log" env GI_AREA_PROOF_RECEIPT="$a/net10.bin" \
        dotnet test Gi.slnx -c Release --no-build --logger trx --results-directory "$a/solution-trx"
    python3 -B "$ctrl/eng/gi40-validation/verify.py" graph "$repo" "$a/package-graph-net10.json"
    run "$repo" "$a/world-sample.log" dotnet run --project samples/world -c Release --no-build
    run "$repo" "$a/verify-intrinsic.log" dotnet run --project benchmarks -c Release --no-build -- --verify
    run "$repo" "$a/verify-scalar.log" env DOTNET_EnableHWIntrinsic=0 dotnet run --project benchmarks -c Release --no-build -- --verify
    for precision in exact cell; do
        (cd "$repo" && dotnet run --project benchmarks -c Release --no-build -- \
          --frames B1-area64 --precision "$precision" --entities 1000 --seed 7 --warmup 30 --measure 12 --jit-ms 0 --state checked) \
          > "$a/frame-$precision.jsonl" 2> "$a/frame-$precision.stderr.log"
    done
    python3 -B "$ctrl/eng/gi40-validation/verify.py" identity "$a/net10.bin" "$repo/src/Gi/bin/Release/net10.0/Gi.dll" "$repo"
    run "$repo" "$a/jobs-tests.log" dotnet test unity/tests/Gi.Entities.Jobs.Tests -c Release --logger trx --results-directory "$a/jobs-trx"

    python3 -B "$ctrl/eng/gi40-validation/verify.py" graph "$repo" "$a/package-graph-jobs.json"

    run "$repo" "$a/hosted-tests.log" env GI_AREA_PROOF_RECEIPT="$a/hosted.bin" \
        dotnet test tests/Gi.Tests -c Release -m:1 -p:GiHosted=true --logger trx --results-directory "$a/hosted-trx"
    python3 -B "$ctrl/eng/gi40-validation/verify.py" identity "$a/hosted.bin" "$repo/src/Gi/bin/hosted/Release/net10.0/Gi.dll" "$repo"

    python3 -B "$ctrl/eng/gi40-validation/verify.py" graph "$repo" "$a/package-graph-hosted.json"

    run "$repo" "$a/ns-tests-build.log" dotnet build tests/Gi.Tests -c Release -m:1 -p:GiNetStandard=true -warnaserror
    run "$repo" "$a/ns-bench-build.log" dotnet build benchmarks -c Release -m:1 -p:GiNetStandard=true -warnaserror
    run "$repo" "$a/ns-tests.log" env GI_AREA_PROOF_RECEIPT="$a/ns.bin" \
        dotnet test tests/Gi.Tests -c Release --no-build -p:GiNetStandard=true --logger trx --results-directory "$a/ns-trx"
    python3 -B "$ctrl/eng/gi40-validation/verify.py" identity "$a/ns.bin" "$repo/src/Gi/bin/Release/netstandard2.1/Gi.dll" "$repo"
    run "$repo" "$a/verify-ns.log" dotnet run --project benchmarks -c Release --no-build -p:GiNetStandard=true -- --verify
    python3 -B "$ctrl/eng/gi40-validation/verify.py" graph "$repo" "$a/package-graph-ns.json"
    source_check "$repo" "$arm"
done
python3 -B "$ctrl/eng/gi40-validation/verify.py" compare "$out" | tee "$out/verified.txt"
