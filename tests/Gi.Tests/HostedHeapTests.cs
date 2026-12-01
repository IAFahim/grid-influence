#if GI_HOSTED
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xunit;

namespace Gi.Tests;

public static unsafe class HostedTestAllocator
{
    public static long Allocations;
    public static long Frees;

    [ModuleInitializer]
    internal static void InstallBeforeAnyTestTouchesGi()
    {
        if (!World.SetAllocator(&Allocate, &Free)) throw new InvalidOperationException("Gi held memory before the hosted test allocator was installed.");
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static void* Allocate(nuint bytes, nuint alignment)
    {
        Interlocked.Increment(ref Allocations);
        return NativeMemory.AlignedAlloc(bytes == 0 ? 1 : bytes, alignment < 16 ? 16 : alignment);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static void Free(void* pointer)
    {
        Interlocked.Increment(ref Frees);
        NativeMemory.AlignedFree(pointer);
    }
}

public sealed unsafe class HostedHeapTests
{
    private static void DrainEverything()
    {
        Span<byte> ids = stackalloc byte[World.MaxWorlds];
        var count = World.CopyWorldIds(ids);
        for (var i = 0; i < count; i++) World.Free(ids[i]);
        for (var id = 1; id < StampCatalog.Count; id++)
            if (StampCatalog.Get((byte)id)->Live != 0)
                Stamp.Free((byte)id);
        World.Teardown();
    }

    [Fact]
    public void AHostedBuildRefusesTheFirstWorldUntilTheHostInstallsAnAllocator()
    {
        DrainEverything();
        Assert.True(World.SetAllocator(null, null));
        try
        {
            Assert.Throws<InvalidOperationException>(() => World.New());
            Assert.Throws<InvalidOperationException>(() => Stamp.Box(3, 3, 10));
        }
        finally
        {
            Assert.True(World.SetAllocator(&HostedTestAllocator.Allocate, &HostedTestAllocator.Free));
        }

        var world = World.New();
        Grid.New(world, 6, 0f, 0f, 64f);
        var layer = Layer.New(world);
        var stamp = Stamp.Box(3, 3, 10);
        World.Place(world, layer, 10.5f, 10.5f, stamp, 1);
        World.Process(world);
        Assert.Equal(10, World.QueryAt(world, 0, layer, 10.5f, 10.5f));
        Assert.True(World.Free(world));
        Assert.True(Stamp.Free(stamp));
        Assert.True(World.Teardown());
    }

    [Fact]
    public void EveryHostedAllocationGoesThroughTheHostAndIsFreedOnTeardown()
    {
        DrainEverything();
        var allocationsBefore = HostedTestAllocator.Allocations;
        var freesBefore = HostedTestAllocator.Frees;

        var world = World.New();
        Grid.New(world, 8, 0f, 0f, 256f);
        var persistent = Layer.New(world);
        var transient = Layer.New(world, Layer.Residency.Transient, Layer.Precision.Exact);
        var derived = Layer.Sum(world, persistent, 1, transient, 1);
        var tent = Stamp.Tent(12, 12, 40);
        var xs = new float[32];
        var ys = new float[32];
        for (var i = 0; i < xs.Length; i++)
        {
            xs[i] = i * 7.3f % 240f + 8f;
            ys[i] = i * 5.1f % 240f + 8f;
            World.Place(world, persistent, xs[i], ys[i], tent, 2);
        }

        World.Splat(world, transient, xs, ys, tent, 1);
        World.Process(world);
        Assert.True(World.Query(world, 0, derived, 0, 0, 256, 256) > 0);
        Assert.True(HostedTestAllocator.Allocations > allocationsBefore);

        Assert.True(World.Free(world));
        Assert.True(Stamp.Free(tent));
        Assert.True(World.Teardown());
        Assert.Equal(HostedTestAllocator.Allocations - allocationsBefore, HostedTestAllocator.Frees - freesBefore);
    }
}
#endif
