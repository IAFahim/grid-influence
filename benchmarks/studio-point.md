# Studio point queries

The Studio-shaped probe uses the Bond integration workload's 64 moving
3×3 box sources, 64×64 field, 4,096 row-major cell-center positions, and
threshold of 10. It times move plus publish separately from point reads
plus threshold-transition tracking. The scatter control uses a fractional
scale and offset, random positions, missing tiles, non-finite inputs, and
both box and bell emissions. This is the Gi portion of the scenario, not
a benchmark for the whole Studio frame.

After 540 warm frames, the probe measures 2,400 frames, counts requested
native memory and managed allocations, checks all restored point values
and the layer digest, and verifies a byte-identical re-snapshot. Use the
same harness at the old and new sources, compare alternating fresh
processes on one CPU, and check digests and allocation counts as well as
latency:

```sh
dotnet build benchmarks/GiBenchmarks.csproj -c Release -m:1
bench=benchmarks/bin/Release/net10.0/GiBenchmarks.dll
taskset -c 8 dotnet "$bench" --studio-point
taskset -c 8 dotnet "$bench" --studio-point scatter
DOTNET_EnableHWIntrinsic=0 taskset -c 8 dotnet "$bench" --studio-point
DOTNET_EnableHWIntrinsic=0 taskset -c 8 dotnet "$bench" --studio-point scatter
```

The baseline is `c62d5b8`. For baseline measurements copy the candidate's
`benchmarks/StudioPointTiming.cs` and `benchmarks/Program.cs` into a
separate baseline worktree. Use a CPU allowed by the machine's affinity
mask in place of CPU 8 if needed.

The field's maximum extent in Q8 is 2²², below the original projection's
saturation at 2³⁰. Out-of-range and non-finite projections never resolved
to a cell. In the nonnegative in-range window, truncating to an integer
gives the same result as flooring before the shift. The bounded read
therefore needs no saturation path or second world/grid lookup. The
ordinary .NET build uses native truncation after those bounds. Hosted and
.NET Standard builds keep ordinary casts.

## Paired measurements

AMD EPYC 9V74, Linux x64, .NET SDK 10.0.401, Release. The table reports
medians of seven baseline and seven candidate hardware processes and
three of each with intrinsics disabled. Runs alternated order, were
pinned to one CPU, and used a shared timing lock.

| Workload | Point query baseline → candidate per frame | Move, publish, and query baseline → candidate per frame |
|---|---:|---:|
| Studio, hardware intrinsics | 43.499 → 33.965 µs | 49.600 → 38.948 µs |
| Scatter, hardware intrinsics | 45.698 → 33.365 µs | 68.761 → 55.376 µs |
| Studio, intrinsics disabled | 62.688 → 40.825 µs | 77.545 → 55.383 µs |
| Scatter, intrinsics disabled | 83.239 → 48.214 µs | 148.507 → 110.182 µs |

Across both versions and modes, Studio's cumulative point value was
560332800, threshold transitions 388428, layer hash `5700D62FA97D4B44`,
and the snapshot SHA-256 `3C1129B538B01A227047FE2648A210D11B155876D051C28EAB56EB4B48F8C51E`.
The scatter checksum was 206414624 and layer hash `080B6879549E5B23`.
Both paths made zero warm managed or native allocations on both shapes.
Live and peak native allocations were unchanged: 301268 B for Studio and
4940738 B for scatter. Move/publish code did not change; variations in its
timing reflect the shared test host. These are point-workload results, not
end-to-end engine throughput or memory savings.

A third benchmark variant projected both axes in one 128-bit vector. It
matched the baseline output, but was slower than the bounded scalar
conversion on both hardware cases (35.557 µs Studio, 39.893 µs scatter
for point queries), so it was not retained.
