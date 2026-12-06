# Source storage benchmark

A world used to provision its first 16,384 source slots and all ten maximum-size
chunk-pointer tables on its first placement. It now starts at 64 slots, grows
the first chunk geometrically, and grows the pointer table only as needed.
The chunk lookup used by updates and queries is unchanged.

## Measured results

Linux x86-64, .NET SDK 10.0.401, Release, baseline `2aba1bc`, candidate
`8952b15`. Five fresh processes per revision, CPU affinity fixed to one core,
alternating old/new and new/old. Each timing process warmed up for two passes
and reported the median of nine more, each timing the first `World.Place` on
64 fresh, already-set-up worlds. Setup, teardown, and managed allocations from
the harness were not timed.

| | Baseline | Candidate |
|---|---:|---:|
| Median of the five first-placement timings | 17,211 ns | 733 ns |
| Range of process medians | 17,103–18,484 ns | 717–828 ns |
| Managed bytes allocated by 576 timed placements | 0 | 0 |

The allocator-hook test counts live **requested native bytes**, not resident
process memory. It starts with a world, one grid, one layer and one stamp.
Both versions used 189,860 native bytes up to that point. The difference from
that common starting point was:

| Live sources | Baseline additional bytes | Candidate additional bytes |
|---:|---:|---:|
| 1 | 1,376,704 | 5,584 |
| 64 | 1,378,048 | 6,928 |
| 4,096 | 1,490,944 | 438,352 |
| 16,385 | 3,588,096 | 3,506,336 |

The one-source result is **23.5× faster first placement** and **246.5× smaller
incremental allocation**. Including the common setup, total native allocation
at one source is 1,566,564 vs. 195,444 bytes (**8.0×**); at 16,385 sources
it is 3,777,956 vs. 3,696,196 bytes. These are not per-frame speedups.
The dense `--place` test (4,000 resident sources, 200 additions/removals per
round) produced checksum 662036480 in both revisions over 512 rounds.
Dense runtimes on this shared host overlapped; no throughput gain is claimed.

## Reproduce

On the candidate:

```sh
dotnet build benchmarks/GiBenchmarks.csproj -c Release -m:1
dotnet benchmarks/bin/Release/net10.0/GiBenchmarks.dll --source-storage
PLACE_ROUNDS=512 dotnet benchmarks/bin/Release/net10.0/GiBenchmarks.dll --place
```

For an apples-to-apples baseline, use a separate worktree at `2aba1bc`,
copy this revision's `benchmarks/SourceStorageTiming.cs` and
`benchmarks/Program.cs` into it, and run the same commands with the same SDK.
On Linux, prefix runs with `taskset -c <cpu>` when that CPU is available.
Run several alternating fresh processes; avoid comparing one lucky minimum.
Run the ordinary correctness tests separately (`dotnet test Gi.slnx -c Release`).
