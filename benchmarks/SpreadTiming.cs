using System.Diagnostics;
using Gi;

internal static class SpreadTiming
{
    public static int Run()
    {
        if (!Layer.Flow.TryCreate(8, 4096, 1024, 8192, -4096, out var flow) || !Verify(flow))
        {
            Console.Error.WriteLine("Spread impulse receipt failed.");
            return 1;
        }

        return Measure(8, flow) && Measure(10, flow) ? 0 : 1;
    }

    private static bool Verify(Layer.Flow flow)
    {
        var w = World.New();
        try
        {
            var grid = Grid.New(w, 6, 0, 0, 64);
            var source = Layer.New(w);
            var field = Layer.Spread(w, source, flow);
            var id = World.Place(w, source, 31.5f, 32.5f, Stamp.Box(w, 1, 1, 64), 16, out var status);
            if (status != World.WriteStatus.Applied) return false;
            World.Process(w);
            if (World.Remove(w, id) != World.WriteStatus.Applied) return false;
            World.Process(w);
            return World.Query(w, grid, field, 31, 32) == 304 && World.Query(w, grid, field, 32, 32) == 192 &&
                   World.Query(w, grid, field, 31, 31) == 128 && World.Query(w, grid, field, 32, 31) == 64 &&
                   World.Query(w, grid, field, 0, 0, 64, 64) == 1008;
        }
        finally
        {
            World.Free(w);
        }
    }

    private static bool Measure(int power, Layer.Flow flow)
    {
        const int ticks = 64;
        var side = 1 << power;
        var w = World.New();
        try
        {
            var grid = Grid.New(w, power, 0, 0, side);
            var source = Layer.New(w);
            var field = Layer.Spread(w, source, flow);
            var stamp = Stamp.Box(w, 24, 24, 48);
            for (var y = 16; y < side; y += 32)
            for (var x = 16; x < side; x += 32)
            {
                World.Place(w, source, x, y, stamp, 4, out var status);
                if (status != World.WriteStatus.Applied) return false;
            }

            for (var i = 0; i < 16; i++) World.Process(w);
            var before = World.LayerHash(w, grid, field);
            if (before == 0 || World.Query(w, grid, field, 0, 0, side, side) <= 0) return false;
            Span<long> samples = stackalloc long[ticks];
            var calls = NativeHeap.Calls;
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < samples.Length; i++)
            {
                var start = Stopwatch.GetTimestamp();
                World.Process(w);
                samples[i] = Stopwatch.GetTimestamp() - start;
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
            var native = NativeHeap.Calls - calls;
            var hash = World.LayerHash(w, grid, field);
            samples.Sort();
            var ns = samples[ticks / 2] * 1e9 / Stopwatch.Frequency;
            Console.WriteLine($"spread {side}x{side} ticks={ticks} median-ms={ns / 1e6:F4} ns/cell={ns / side / side:F3} " +
                              $"managed-bytes={allocated} native-calls={native} hash={hash:X16}");
            return allocated == 0 && native == 0 && hash != 0 && hash != before && World.Tick(w) == 16 + ticks;
        }
        finally
        {
            World.Free(w);
        }
    }
}
