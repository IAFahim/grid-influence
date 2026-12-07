using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Gi;

internal static unsafe class StudioPointTiming
{
    private const int Actors = 4096;
    private const int Sources = 64;
    private const int WarmFrames = 540;
    private const int TimedFrames = 2400;
    private static long _nativeBytes;
    private static long _peakBytes;
    private static long _allocations;

    public static int Run(string[] args)
    {
        var scattered = args.Length == 2 && args[1] == "scatter";
        if (args.Length > 1 && !scattered) return 2;
        if (!World.SetAllocator(&Allocate, &Free)) return 1;
        var world = World.New();
        try
        {
            return Measure(world, scattered);
        }
        finally
        {
            if (!World.Free(world) || !World.Teardown() || _nativeBytes != 0 || !World.SetAllocator(null, null))
                throw new InvalidOperationException("Allocator did not balance.");
        }
    }

    private static int Measure(byte world, bool scattered)
    {
        var grid = scattered ? Grid.New(world, 8, -12.5f, 3.25f, 113.75f) : Grid.New(world, 6, 0, 0, 64);
        var layer = Layer.New(world);
        var box = Stamp.Box(world, 3, 3, 25);
        var bell = scattered ? Stamp.Bell(world, 7, 7, 25) : box;
        var ids = new World.SourceId[Sources];
        for (var a = 0; a < ids.Length; ++a)
            ids[a] = World.Place(world, layer, AuraX(a, 0), AuraY(a, 0), (a & 1) == 0 ? box : bell, 25);

        var xs = new float[Actors];
        var ys = new float[Actors];
        var inside = new bool[Actors];
        var random = new Random(2057);
        for (var e = 0; e < Actors; ++e)
        {
            xs[e] = scattered ? random.NextSingle() * 132f - 22f : (e & 63) + 0.5f;
            ys[e] = scattered ? random.NextSingle() * 132f - 4f : ((e >> 6) & 63) + 0.5f;
            if (scattered && e % 251 == 0) xs[e] = float.NaN;
            if (scattered && e % 257 == 0) ys[e] = float.PositiveInfinity;
        }

        var state = (Value: 0L, Edges: 0);
        for (var frame = 0; frame < WarmFrames; ++frame)
        {
            MoveSources(world, ids, frame);
            ReadPoints(world, grid, layer, xs, ys, inside, ref state);
        }

        state = default;
        var processTicks = 0L;
        var queryTicks = 0L;
        var startNative = _nativeBytes;
        var startNativeAllocations = _allocations;
        var startManaged = GC.GetAllocatedBytesForCurrentThread();
        _peakBytes = startNative;
        for (var frame = WarmFrames; frame < WarmFrames + TimedFrames; ++frame)
        {
            var start = Stopwatch.GetTimestamp();
            MoveSources(world, ids, frame);
            var step = Stopwatch.GetTimestamp();
            ReadPoints(world, grid, layer, xs, ys, inside, ref state);
            var read = Stopwatch.GetTimestamp();
            processTicks += step - start;
            queryTicks += read - step;
        }

        var measuredPeak = _peakBytes;
        var endNative = _nativeBytes;
        var nativeAllocations = _allocations - startNativeAllocations;
        var managedBytes = GC.GetAllocatedBytesForCurrentThread() - startManaged;
        var snapshot = new byte[World.SnapshotSize(world)];
        if (!World.TrySnapshot(world, snapshot, out var length) || length != snapshot.Length) return 1;
        var layerHash = World.LayerHash(world, grid, layer);
        var copy = World.New();
        try
        {
            if (!World.TryRestore(copy, snapshot) || World.LayerHash(copy, grid, layer) != layerHash) return 1;
            for (var e = 0; e < Actors; ++e)
                if (World.QueryAt(world, grid, layer, xs[e], ys[e]) != World.QueryAt(copy, grid, layer, xs[e], ys[e]))
                    return 1;
            var resaved = new byte[World.SnapshotSize(copy)];
            if (!World.TrySnapshot(copy, resaved, out _) || !snapshot.AsSpan().SequenceEqual(resaved)) return 1;
        }
        finally
        {
            World.Free(copy);
        }

        var us = 1e6 / Stopwatch.Frequency / TimedFrames;
        Console.WriteLine($"{(scattered ? "scatter" : "studio")} {TimedFrames} frames, {Actors} points/frame: " +
            $"query-us={queryTicks * us:F3} move-process-us={processTicks * us:F3} combined-us={(processTicks + queryTicks) * us:F3} " +
            $"managed-bytes={managedBytes} native-live-start={startNative} native-live-end={endNative} " +
            $"native-peak={measuredPeak} native-allocations={nativeAllocations}; values={state.Value} edges={state.Edges} " +
            $"layer={layerHash:X16} snapshot-sha256={Convert.ToHexString(SHA256.HashData(snapshot))}");
        return 0;
    }

    private static void MoveSources(byte world, World.SourceId[] ids, int frame)
    {
        for (var a = 0; a < ids.Length; ++a)
            World.Move(world, ids[a], AuraX(a, frame), AuraY(a, frame));
        World.Process(world);
    }

    private static void ReadPoints(byte world, byte grid, byte layer, float[] xs, float[] ys, bool[] inside,
        ref (long Value, int Edges) result)
    {
        var checksum = result.Value;
        var edges = result.Edges;
        for (var e = 0; e < Actors; ++e)
        {
            var value = World.QueryAt(world, grid, layer, xs[e], ys[e]);
            checksum += value;
            var entered = value >= 10;
            if (inside[e] == entered) continue;
            inside[e] = entered;
            ++edges;
        }

        result = (checksum, edges);
    }

    private static float AuraX(int aura, int frame) => Lane(aura * 7 + frame / 4);
    private static float AuraY(int aura, int frame) => Lane(aura * 13 + frame / 6);
    private static float Lane(int step) => step % 60 + 2f;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void* Allocate(nuint bytes, nuint _)
    {
        const int alignment = 64;
        var address = (byte*)NativeMemory.AlignedAlloc(bytes + alignment, alignment);
        var result = address + alignment;
        ((nuint*)result)[-1] = bytes;
        _nativeBytes += (long)bytes;
        _peakBytes = Math.Max(_peakBytes, _nativeBytes);
        ++_allocations;
        return result;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Free(void* pointer)
    {
        if (pointer == null) return;
        _nativeBytes -= (long)((nuint*)pointer)[-1];
        NativeMemory.AlignedFree((byte*)pointer - 64);
    }
}
