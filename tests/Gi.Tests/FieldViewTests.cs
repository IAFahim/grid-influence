using Xunit;

namespace Gi.Tests;

public class FieldViewTests
{
    [Theory]
    [InlineData(61)]
    [InlineData(62)]
    [InlineData(63)]
    public void ViewReadsEqualQueryOnEveryCellAndGradientAndWorldPoint(int seed)
    {
        var rng = new Random(seed);
        var w = World.New();
        var stamps = new List<byte> { Stamp.Box(w, 5, 5, 40), Stamp.Tent(w, 7, 7, -35), Stamp.Disk(w, 5, 50) };
        try
        {
            Grid.New(w, 7, 0f, 0f, 128f);
            Grid.New(w, 6, 20f, 24f, 64f);
            var a = Layer.New(w, Layer.Precision.Exact);
            var b = Layer.New(w, Layer.Precision.Cell);
            var sum = Layer.Sum(w, a, 2, b, -1);
            for (var i = 0; i < 260; i++)
                World.Place(w, rng.Next(2) == 0 ? a : b, (float)(rng.NextDouble() * 120.0 + 4.0),
                    (float)(rng.NextDouble() * 120.0 + 4.0),
                    stamps[rng.Next(stamps.Count)], (sbyte)rng.Next(-5, 6));
            World.Process(w);

            foreach (var layer in new[] { a, b, sum })
            foreach (var grid in new byte[] { 0, 1 })
            {
                var view = World.View(w, grid, layer);
                var size = view.Size;
                Assert.True(size > 0);
                for (var y = -3; y < size + 3; y++)
                for (var x = -3; x < size + 3; x++)
                {
                    Assert.Equal(World.Query(w, grid, layer, x, y), view[x, y]);
                    view.Gradient(x, y, out var gx, out var gy);
                    Assert.Equal(World.Query(w, grid, layer, x + 1, y) - World.Query(w, grid, layer, x - 1, y), gx);
                    Assert.Equal(World.Query(w, grid, layer, x, y + 1) - World.Query(w, grid, layer, x, y - 1), gy);
                }

                for (var i = 0; i < 2000; i++)
                {
                    var x = (float)(rng.NextDouble() * 170.0 - 20.0);
                    var y = (float)(rng.NextDouble() * 170.0 - 20.0);
                    Assert.Equal(World.QueryAt(w, grid, layer, x, y), view.At(x, y));
                    var found = view.TryCell(x, y, out var cx, out var cy);
                    Grid.TryGetSpec(w, grid, out _, out var ox, out var oy, out var worldSize);
                    var dx = x - ox;
                    var dy = y - oy;
                    if (MathF.Abs(dx) > 1e-3f && MathF.Abs(dy) > 1e-3f && MathF.Abs(dx - worldSize) > 1e-3f &&
                        MathF.Abs(dy - worldSize) > 1e-3f)
                        Assert.Equal(dx >= 0f && dy >= 0f && dx < worldSize && dy < worldSize, found);
                    if (found) Assert.Equal(World.QueryAt(w, grid, layer, x, y), view[cx, cy]);
                    else Assert.Equal(0, World.QueryAt(w, grid, layer, x, y));
                }
            }

            Assert.Equal(0, World.View(w, 5, a).Size);
            Assert.Equal(0, World.View(w, 0, 99).Size);
            var freed = World.New();
            World.Free(freed);
            Assert.Equal(0, World.View(freed, 0, a).Size);
            Assert.Equal(0, World.View(freed, 0, a)[3, 3]);
        }
        finally
        {
            World.Free(w);
        }
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, 7)]
    [InlineData(0, 8)]
    [InlineData(0, 15)]
    [InlineData(0, 16)]
    [InlineData(0, 17)]
    [InlineData(0, 31)]
    [InlineData(0, 32)]
    [InlineData(0, 33)]
    [InlineData(1, 1)]
    [InlineData(1, 7)]
    [InlineData(1, 8)]
    [InlineData(1, 15)]
    [InlineData(1, 16)]
    [InlineData(1, 17)]
    [InlineData(1, 31)]
    [InlineData(1, 32)]
    [InlineData(1, 33)]
    [InlineData(2, 1)]
    [InlineData(2, 7)]
    [InlineData(2, 8)]
    [InlineData(2, 15)]
    [InlineData(2, 16)]
    [InlineData(2, 17)]
    [InlineData(2, 31)]
    [InlineData(2, 32)]
    [InlineData(2, 33)]
    public unsafe void RegionReadClearsTheReusedOutputForInvalidHandles(int kind, int width)
    {
        var w = World.New();
        try
        {
            var g = Grid.New(w, 5, 0f, 0f, 32f);
            var l = Layer.New(w);
            var stamp = Stamp.Box(w, 5, 5, 40);
            World.Place(w, l, 8f, 8f, stamp, 1);
            World.Process(w);
            const int height = 3;
            var cells = new short[width * height + 2];
            Array.Fill(cells, (short)123);
            fixed (short* p = cells) World.QueryRegion(w, g, l, 5, 7, width, height, p + 1);
            var any = false;
            for (var i = 0; i < width * height; i++)
            {
                Assert.Equal(World.Query(w, g, l, 5 + i % width, 7 + i / width), cells[i + 1]);
                any |= cells[i + 1] > 0;
            }
            Assert.True(any);
            Assert.Equal((short)123, cells[0]);
            Assert.Equal((short)123, cells[^1]);
            if (kind == 0) Assert.True(World.Free(w));
            var grid = kind == 1 ? byte.MaxValue : g;
            var layer = kind == 2 ? byte.MaxValue : l;
            fixed (short* p = cells) World.QueryRegion(w, grid, layer, 5, 7, width, height, p + 1);
            for (var i = 0; i < width * height; i++)
            {
                Assert.Equal((short)0, World.Query(w, grid, layer, 5 + i % width, 7 + i / width));
                Assert.Equal((short)0, cells[i + 1]);
            }
            Assert.Equal((short)123, cells[0]);
            Assert.Equal((short)123, cells[^1]);
        }
        finally { World.Free(w); }
    }
}
