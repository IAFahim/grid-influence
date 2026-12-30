using Xunit;

namespace Gi.Tests;

public unsafe class HistogramPathTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void CellSplatWithZeroPairedRowsDoesNotCreateColdHistogram(int xCount, int yCount)
    {
        var world = World.New();
        try
        {
            var gridA = Grid.New(world, 6, 0f, 0f, 64f);
            var gridB = Grid.New(world, 5, 0f, 0f, 32f);
            var stamp = Stamp.Box(world, 4, 4, 7);
            var persistent = Layer.New(world, Layer.Precision.Cell);
            var transient = Layer.New(world, Layer.Residency.Transient, Layer.Precision.Cell);
            var exact = Layer.New(world, Layer.Residency.Transient, Layer.Precision.Exact);
            var xs = new float[xCount];
            var ys = new float[yCount];

            var ctx = World.GetContext(world);
            Assert.True(ctx->Grids[gridA].Layers[transient].Hist == null);
            Assert.True(ctx->Grids[gridB].Layers[transient].Hist == null);
            var tick = World.Tick(world);
            var before = NativeHeap.Calls;

            // Rejection/other precision controls must not initialize either Cell histogram.
            Assert.Equal(0, World.Splat(byte.MaxValue, transient, xs, ys, stamp, 3));
            Assert.Equal(0, World.Splat(world, byte.MaxValue, xs, ys, stamp, 3));
            Assert.Equal(0, World.Splat(world, persistent, xs, ys, stamp, 3));
            Assert.Equal(0, World.Splat(world, transient, xs, ys, 0, 3));
            Assert.Equal(0, World.Splat(world, transient, xs, ys, stamp, 0));
            Assert.Equal(0, World.Splat(world, exact, xs, ys, stamp, 3));
            Assert.Equal(before, NativeHeap.Calls);
            Assert.True(ctx->Grids[gridA].Layers[transient].Hist == null);
            Assert.True(ctx->Grids[gridB].Layers[transient].Hist == null);

            Assert.Equal(0, World.Splat(world, transient, xs, ys, stamp, 3));
            var after = NativeHeap.Calls;
            Assert.Equal(before, after);
            Assert.True(ctx->Grids[gridA].Layers[transient].Hist == null);
            Assert.True(ctx->Grids[gridB].Layers[transient].Hist == null);
            Assert.Equal(tick, World.Tick(world));
            Assert.Equal(0UL, World.LayerHash(world, gridA, transient));
            Assert.Equal(0UL, World.LayerHash(world, gridB, transient));
        }
        finally
        {
            World.Free(world);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CellSplatPairsOnlyAvailableRowsAndEmptyCallDoesNotChangePublishedFrame(bool extraX)
    {
        var world = World.New();
        try
        {
            var gridA = Grid.New(world, 6, 0f, 0f, 64f);
            var gridB = Grid.New(world, 5, 0f, 0f, 32f);
            var stamp = Stamp.Box(world, 4, 4, 7);
            var persistent = Layer.New(world, Layer.Precision.Cell);
            var transient = Layer.New(world, Layer.Residency.Transient, Layer.Precision.Cell);
            float[] xs = extraX ? [12.5f, 18.5f] : [12.5f];
            float[] ys = extraX ? [12.5f] : [12.5f, 18.5f];

            // Real first deposit is still allowed to allocate and grow both histograms.
            var before = NativeHeap.Calls;
            Assert.Equal(1, World.Splat(world, transient, xs, ys, stamp, 3));
            Assert.True(NativeHeap.Calls > before);
            var ctx = World.GetContext(world);
            Assert.True(ctx->Grids[gridA].Layers[transient].Hist != null);
            Assert.True(ctx->Grids[gridB].Layers[transient].Hist != null);
            Assert.NotEqual(default, World.Place(world, persistent, xs[0], ys[0], stamp, 3));
            World.Process(world);
            Compare(world, gridA, persistent, transient, true);
            Compare(world, gridB, persistent, transient, true);

            var tick = World.Tick(world);
            var hashA = World.LayerHash(world, gridA, transient);
            var hashB = World.LayerHash(world, gridB, transient);
            var warm = NativeHeap.Calls;
            Assert.Equal(0, World.Splat(world, transient, ReadOnlySpan<float>.Empty, ys, stamp, 3));
            Assert.Equal(0, World.Splat(world, transient, xs, ReadOnlySpan<float>.Empty, stamp, 3));
            Assert.Equal(0, World.Splat(world, transient, ReadOnlySpan<float>.Empty, ReadOnlySpan<float>.Empty, stamp, 3));
            Assert.Equal(warm, NativeHeap.Calls);
            Assert.Equal(tick, World.Tick(world));
            Assert.Equal(hashA, World.LayerHash(world, gridA, transient));
            Assert.Equal(hashB, World.LayerHash(world, gridB, transient));

            // Only Process clears the transient publication; the persistent control remains.
            World.Process(world);
            Assert.Equal(tick + 1, World.Tick(world));
            Assert.Equal(0UL, World.LayerHash(world, gridA, transient));
            Assert.Equal(0UL, World.LayerHash(world, gridB, transient));
            Assert.Equal(hashA, World.LayerHash(world, gridA, persistent));
            Assert.Equal(hashB, World.LayerHash(world, gridB, persistent));
        }
        finally
        {
            World.Free(world);
        }
    }

    [Fact]
    public void UniformCellSplatsMatchPersistentSourcesAtGridAndFloatBoundaries()
    {
        var world = World.New();
        try
        {
            var grid = Grid.New(world, 6, 0f, 0f, 64f);
            var stamp = Stamp.Box(world, 4, 4, 7);
            var persistent = Layer.New(world, Layer.Precision.Cell);
            var transient = Layer.New(world, Layer.Residency.Transient, Layer.Precision.Cell);
            float[] xs = [1f, 2.5f, 3f, 4f, 5.5f, 6.9f, 7f, 8f, -0.01f, 63.9f, 64f, float.MaxValue, float.NaN,
                float.NegativeInfinity, 32f, float.Epsilon];
            float[] ys = [15f, 16f, 17f, 18f, 19f, 20f, 21f, 22f, 13f, 63.9f, 10f, 60f, 31f, 45f, float.PositiveInfinity,
                0f];
            var expected = 0;
            for (var i = 0; i < xs.Length; i++)
            {
                if (!float.IsFinite(xs[i]) || !float.IsFinite(ys[i])) continue;

                World.Place(world, persistent, xs[i], ys[i], stamp, 1);
                expected++;
            }

            Assert.Equal(expected, World.Splat(world, transient, xs, ys, stamp, 1));
            World.Process(world);
            Compare(world, grid, persistent, transient, true);
        }
        finally
        {
            World.Free(world);
        }
    }

    [Theory]
    [InlineData(81)]
    [InlineData(82)]
    [InlineData(83)]
    [InlineData(84)]
    public void CellSplatsEqualPersistentSourcesForEveryBoxShapeGridScaleAndOffGridPosition(int seed)
    {
        var rng = new Random(seed);
        var w = World.New();
        var stamps = new List<byte>();
        for (var width = 1; width <= 9; width += 2)
        for (var height = 2; height <= 9; height += 3)
            stamps.Add(Stamp.Box(w, (ushort)width, (ushort)height,
                (sbyte)(rng.Next(1, 40) * (rng.Next(2) == 0 ? 1 : -1))));
        stamps.Add(Stamp.Box(w, 4, 4, 7));
        stamps.Add(Stamp.Box(w, 6, 6, -9));
        stamps.Add(Stamp.Tent(w, 5, 5, 30));
        stamps.Add(Stamp.Disk(w, 4, 40));
        try
        {
            Grid.New(w, 6, 0f, 0f, 64f);
            Grid.New(w, 5, 8f, 8f, 16f);
            Grid.New(w, 5, 4f, 4f, 64f);
            var persistent = Layer.New(w, Layer.Precision.Cell);
            var transient = Layer.New(w, Layer.Residency.Transient, Layer.Precision.Cell);
            var ids = new List<World.SourceId>();
            for (var frame = 0; frame < 4; frame++)
            {
                foreach (var id in ids) World.Remove(w, id);
                ids.Clear();
                var count = frame == 2 ? 3 : 900;
                var xs = new float[count];
                var ys = new float[count];
                var stampRows = new byte[count];
                var gains = new sbyte[count];
                for (var i = 0; i < count; i++)
                {
                    var cluster = rng.Next(4) == 0;
                    xs[i] = cluster ? 20f + rng.Next(3) : (float)(rng.NextDouble() * 90.0 - 14.0);
                    ys[i] = cluster ? 31f + rng.Next(3) : (float)(rng.NextDouble() * 90.0 - 14.0);
                    stampRows[i] = stamps[rng.Next(stamps.Count)];
                    gains[i] = (sbyte)(rng.Next(1, 17) * (rng.Next(3) == 0 ? -1 : 1));
                    ids.Add(World.Place(w, persistent, xs[i], ys[i], stampRows[i], gains[i]));
                }

                Assert.Equal(count, World.Splat(w, transient, xs, ys, stampRows, gains));
                World.Process(w);
                for (byte grid = 0; grid < 3; grid++) Compare(w, grid, persistent, transient, grid == 0 && count > 100);
            }
        }
        finally
        {
            World.Free(w);
        }
    }

    private static void Compare(byte w, byte grid, byte left, byte right, bool expectContent)
    {
        Grid.TryGetSpec(w, grid, out var power, out _, out _, out _);
        var size = 1 << power;
        var a = new short[size * size];
        var b = new short[size * size];
        fixed (short* pa = a)
        fixed (short* pb = b)
        {
            World.QueryRegion(w, grid, left, 0, 0, size, size, pa);
            World.QueryRegion(w, grid, right, 0, 0, size, size, pb);
        }

        Assert.Equal(a, b);
        if (expectContent) Assert.Contains(a, v => v != 0);
    }
}
