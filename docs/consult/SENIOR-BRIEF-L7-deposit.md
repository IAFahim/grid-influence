# Senior brief: L7 reconcile target versus Gi's own deposit cost

**Status, 2026-12-02:** L7 is restated to ≤ 25 ms for 10k+10k at 1M sources (1.25 µs per command; `plan-speed.md` Y21). It measures 20.7–21.2 ms. The questions below now aim at the stretch goal of 0.3 µs per command.

Answer with code snippets only (file and line, the change, the expected effect, and why it stays bit-identical). Run nothing.

## Goal and the gap

`plan-speed.md` L7: reconcile 10k places + 10k removes at 1M sources in at most 1.5 ms, which is 0.075 µs per command.

Measured 2026-12-02 on a Ryzen 5 8500G, .NET 10 Release JIT, Gi only (no ECS). Harness at the end of this brief: 1M sources on a 64- and a 128-cell grid, the six stamps of the standard profile, gain 3. All numbers are µs per command; "Process" means Process minus a quiet Process.

| Condition | Runs |
|---|---|
| busy host (load 12), 10k + 10k | 0.559, 0.493, 0.834 |
| busy host, 1k + 1k | 1.049 |
| busy host, 20k + 20k | 1.026 |
| busy host, 10k + 10k, no derived layers | 1.038 |
| quiet host (load 0.7, `taskset -c 2`), 10k + 10k, Process only | 0.631, 0.604, 0.602, 0.629, 0.604, 0.610 |
| Unity perf suite, same quiet host (editor CoreCLR + Burst, 200k sources, 2k each way) | 0.775 (15.5 ms extrapolated to 10k each way) |

Writes (`Remove`/`Place` calls) are 0.02–0.04 µs; the rest is `Process`. The cost tracks the command count (2.0 ms at 1k + 1k, 39 ms at 20k + 20k), so it is per-command deposit work, not a per-tile floor. Gi alone is therefore at least 6x over L7 (8x on the quiet host) before any ECS cost.

## Where Process spends its time

`dotnet-trace` thread-time sampling, 600 churn frames at 1M sources, 10k + 10k:

| Function | Inclusive | Exclusive |
|---|---|---|
| `World.SweepChanged` | 91% | 5.6% |
| `World.EmitDelta` | 81% | 6.4% |
| `World.EmitKernelTaps` (`src/Gi/World.Sweep.cs:456`) | 35% | 33% |
| `World.EmitFallback` | 20% | 1% |
| `TileBake.EmitTurnedDense` (`src/Gi/TileShape.cs:358`) | 19% | 19% |
| `TileBake.PlaceAnchored` (`src/Gi/TileShape.cs:112`) | 9% | 7.8% |
| `World.EmitBoxFast` / `EmitBoxNarrow` / `EmitBoxDelta` | 6.7% / 3.9% / 2.3% | |
| `KernelCache.Find` | 3.0% | |
| `KernelFactory.TryFindTaps` | 3.6% | |
| publish, derive and the layer hash together | about 3% | |

## The hot code

`EmitKernelTaps`, long-plane rows (Tent, Bell, Q40), `src/Gi/World.Sweep.cs`:

    var row = q40 + ry * taps.Width;
    var target = plane + ly * size + shift;
    for (var kx = kxA; kx < kxB; kx++) target[kx] += row[kx] * gain;

The int-plane rows use `TileBake.AddScaledRow`, which has a `Vector256<int>` front door.

`EmitTurnedDense`, the per-cell analytic fallback, `src/Gi/TileShape.cs:358`:

    for (var cy = y0; cy < y1; cy++)
    {
        var dy = (long)cy * CellHalf + CellHalf / 2 - p->CentreY;
        var row = dense + (cy - tileY0) * TileSize - tileX0;
        for (var cx = x0; cx < x1; cx++)
        {
            var value = DenseAt(p, (long)cx * CellHalf + CellHalf / 2 - p->CentreX, dy);
            if (value != 0) row[cx] += value * gain;
        }
    }

`PlaceAnchored` (`src/Gi/TileShape.cs:112`) makes every round stamp "turned": `var round = v->Kind >= StampKind.Disk; var turned = round || angle != 0;`. So Disk, Cone and Dome either hit the tap cache (`KernelCache.Find`, `KernelFactory.TryFindTaps`) or fall back to `EmitTurnedDense` and call `DenseAt` for every cell.

## Tried

- **`Vector256<long>` for the Q40 row above** (`TileBake.AddScaledRow(long*, long*, int, long)`): Process went from 0.604–0.629 to 0.588–0.600 µs per command on the quiet core, 2–4%. The rows are 5–9 cells, so most of each row falls in the scalar tail. Not kept.
- **J33 (entity-level touched list) and J34 (move-only fast path)** are merged. Removes already subtract exact deposit records.

## Constraints

- Output must stay bit-identical across scalar, SSE, AVX2, AVX-512, arm64, and Unity Burst. CI runs a determinism job per tier, and a pinned corpus and pinned frame checksums gate every change. A change that alters any cell value needs a corpus re-pin, which is the owner's call.
- No allocation on warm paths (`NativeHeap.Calls` is asserted flat).
- `netstandard2.1` builds take the scalar path (`#if NET` front doors).
- Burst traps seen on 7000.0.0a22: vector `~` compiled to all bits set, and vector `!=` is banned in `src/Gi` by `BurstTrapTests`. Any new vector operation needs a Burst witness test.
- No code comments; the public API is only `World`, `Grid`, `Layer`, `Stamp` and `Gi.Validation`.

## Questions

1. What is the tap-cache hit rate for round stamps at random sub-cell positions, and what decides a hit? Can the fallback share of 20% be turned into cache hits without changing any cell value? For example, a key that captures only the phases that change the rasterized taps.
2. If question 1 needs quantized phases, which quantization keeps every cell equal for the corpus stamps? If none does, how many cells change, so the owner can weigh a re-pin?
3. `EmitTurnedDense` calls `DenseAt` per cell, with `if (value != 0)`. Is there an exact incremental form across a row (dx steps by `CellHalf`) that removes most of the per-cell work while staying integer-exact?
4. For a kernel that lies wholly inside one 32×32 tile, can the long-plane rows be laid out at stride 32 (padded) so one strided loop covers the whole kernel and vectorizes without a per-row tail?
5. Is 0.075 µs per command physically reachable for stamps of 25–169 cells (about 0.5–3 ns per cell)? If not, propose L7 restated per cell written, or per stamp area, with a number you can defend.

## Harness (`/home/os/GitHub/_work/churn/Program.cs`, csproj references `src/Gi/Gi.csproj`; args: sources, churn per side, `plain` to drop derived layers, frames)

    using System.Diagnostics;
    using Gi;
    
    var sources = args.Length > 0 ? int.Parse(args[0]) : 200_000;
    var churn = args.Length > 1 ? int.Parse(args[1]) : sources / 100;
    var plain = args.Length > 2 && args[2] == "plain";
    var w = World.New();
    Grid.New(w, 6, 0f, 0f, 64f);
    Grid.New(w, 7, 0f, 0f, 64f);
    var exact = Layer.New(w, Layer.Precision.Exact);
    var cell = Layer.New(w, Layer.Precision.Cell);
    if (!plain)
    {
        Layer.New(w, Layer.Residency.Transient, Layer.Precision.Cell);
        Layer.Sum(w, exact, 1, cell, 1);
        Layer.Max(w, exact, cell);
    }
    byte[] stamps =
    [
        Stamp.Box(3, 3, 50), Stamp.Tent(5, 5, 40), Stamp.Cone((ushort)6, 30, 60),
        Stamp.Box(4, 4, 20), Stamp.Disk((ushort)4, 20, 360), Stamp.Bell(7, 7, 30),
    ];
    var side = (int)Math.Ceiling(Math.Sqrt(sources));
    var ids = new World.SourceId[sources];
    for (var i = 0; i < sources; i++)
        ids[i] = World.Place(w, (byte)(i % 2), 2f + i % side * (60f / side), 2f + i / side * (60f / side), stamps[i % 6], 3);
    World.Process(w);
    for (var i = 0; i < 30; i++) World.Process(w);
    
    double Median(double[] v) { var c = (double[])v.Clone(); Array.Sort(c); return c[c.Length / 2]; }
    var quiet = new double[40];
    for (var f = 0; f < quiet.Length; f++)
    {
        var t = Stopwatch.GetTimestamp();
        World.Process(w);
        quiet[f] = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
    }
    
    var Frames = args.Length > 3 ? int.Parse(args[3]) : 40;
    var write = new double[Frames];
    var process = new double[Frames];
    var next = 0;
    for (var f = 0; f < Frames; f++)
    {
        var t = Stopwatch.GetTimestamp();
        for (var i = 0; i < churn; i++)
        {
            var slot = (f * churn + i * 7) % sources;
            World.Remove(w, ids[slot]);
            ids[slot] = World.Place(w, (byte)(next % 2), 2f + next % 100 * 0.5f, 2f + next / 100 % 100 * 0.5f, stamps[next % 6], 3);
            next++;
        }
        var mid = Stopwatch.GetTimestamp();
        World.Process(w);
        var end = Stopwatch.GetTimestamp();
        write[f] = Stopwatch.GetElapsedTime(t, mid).TotalMilliseconds;
        process[f] = Stopwatch.GetElapsedTime(mid, end).TotalMilliseconds;
    }
    
    var q = Median(quiet);
    var wr = Median(write);
    var pr = Median(process);
    Console.WriteLine($"sources {sources}, {churn} removes + {churn} places per frame");
    Console.WriteLine($"quiet process {q:F3} ms | writes {wr:F3} ms | process after churn {pr:F3} ms");
    Console.WriteLine($"per command: writes {wr * 1000 / (2 * churn):F3} us, process share {(pr - q) * 1000 / (2 * churn):F3} us, total {(wr + pr - q) * 1000 / (2 * churn):F3} us");
