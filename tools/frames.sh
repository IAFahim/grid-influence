#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C
root=$(cd "$(dirname "$0")/.." && pwd)
for frame in FrameScenarios FrameSupport FrameHarness FrameDriver FrameReceipts FramePieces StampCopy; do
    sed -E \
        -e 's/(System\.Runtime\.CompilerServices\.)?MethodImplOptions\.AggressiveOptimization/(System.Runtime.CompilerServices.MethodImplOptions)512/g' \
        -e '/^using System\.Runtime\.Intrinsics/d' \
        -e 's/Stopwatch\.GetElapsedTime/GiStopwatch.GetElapsedTime/g' \
        -e 's/Vector128\.IsHardwareAccelerated/GiFrameCpu.HardwareIntrinsics/g' \
        -e 's/Avx2\.IsSupported/GiFrameCpu.Avx2Supported/g' \
        "$root/benchmarks/$frame.cs" > "$1/$frame.cs"
done
