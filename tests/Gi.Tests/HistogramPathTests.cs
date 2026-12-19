using Xunit;

namespace Gi.Tests;

public unsafe class HistogramPathTests
{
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
