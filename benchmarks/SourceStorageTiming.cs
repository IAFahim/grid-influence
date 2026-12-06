using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Gi;

internal static unsafe class SourceStorageTiming
{
    private const int Alignment = 64;
    private static long _nativeBytes;
    private static long _peakNativeBytes;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void* Allocate(nuint bytes, nuint _)
    {
        var address = (byte*)NativeMemory.AlignedAlloc(bytes + Alignment, Alignment);
        var result = address + Alignment;
        ((nuint*)result)[-1] = bytes;
        _nativeBytes += (long)bytes;
        _peakNativeBytes = Math.Max(_nativeBytes, _peakNativeBytes);
        return result;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Free(void* pointer)
    {
        if (pointer == null) return;
        _nativeBytes -= (long)((nuint*)pointer)[-1];
        NativeMemory.AlignedFree((byte*)pointer - Alignment);
    }

    private static byte Setup(out byte layer, out byte stamp)
    {
        var world = World.New();
        Grid.New(world, 6, 0f, 0f, 64f);
        layer = Layer.New(world);
        stamp = Stamp.Box(world, 3, 3, 10);
        return world;
    }

    public static int Run()
    {
        if (!World.SetAllocator(&Allocate, &Free)) return 1;
        var world = Setup(out var layer, out var stamp);
        var before = _nativeBytes;
        _peakNativeBytes = before;
        Console.WriteLine($"Setup: {before} requested native bytes live (includes runtime and world)");
        foreach (var target in new[] { 1, 64, 4096, 16385 })
        {
            World.Memory(world, out _, out _, out _, out _, out var count);
            for (var i = count; i < target; i++)
                if (World.Place(world, layer, 10.5f, 10.5f, stamp, 1).Generation == 0)
                    return 1;

            Console.WriteLine($"{target} live sources: {_nativeBytes - before} additional requested native bytes; " +
                $"{_nativeBytes} total live; {_peakNativeBytes} peak since setup");
        }

        if (!World.Free(world) || !World.Teardown() || _nativeBytes != 0 ||
            !World.SetAllocator(null, null)) return 1;

        const int placements = 64;
        var times = new double[9];
        var guard = 0u;
        long allocated = 0;
        for (var pass = -2; pass < times.Length; pass++)
        {
            var elapsed = 0L;
            for (var i = 0; i < placements; i++)
            {
                world = Setup(out layer, out stamp);
                var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                var start = Stopwatch.GetTimestamp();
                var source = World.Place(world, layer, 10.5f, 10.5f, stamp, 1);
                elapsed += Stopwatch.GetTimestamp() - start;
                if (pass >= 0) allocated += GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
                guard += source.Generation;
                if (!World.Free(world)) return 1;
            }

            if (pass >= 0) times[pass] = Stopwatch.GetElapsedTime(0, elapsed).TotalNanoseconds / placements;
        }

        Array.Sort(times);
        Console.WriteLine($"First place median: {times[times.Length / 2]:F0} ns; {allocated} B managed over {times.Length * placements} calls");
        return guard == (times.Length + 2) * placements && World.Teardown() ? 0 : 1;
    }
}
