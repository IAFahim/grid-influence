using Xunit;

namespace Gi.Tests;

public unsafe class FieldTierApiTests
{
    [Theory]
    [InlineData(0, 4)]
    [InlineData(0, 5)]
    [InlineData(1, 5)]
    [InlineData(2, 6)]
    [InlineData(3, 3)]
    public void SenseExcludingOwnSplatAtAnotherPointEqualsSplattingWithoutIt(int kind, int size)
    {
        var rng = new Random(71 + kind * 7 + size);
        var w = World.New();
        try
        {
            Grid.New(w, 7, 0f, 0f, 128f);
            var layer = Layer.New(w, Layer.Residency.Transient, Layer.Precision.Cell);
            var stamp = kind switch
            {
                0 => Stamp.Box(w, (ushort)size, (ushort)size, 8),
                1 => Stamp.Tent(w, (ushort)size, (ushort)size, 9),
                2 => Stamp.Bell(w, (ushort)size, (ushort)size, 11),
                _ => Stamp.Disk(w, (ushort)size, 7)
            };
            const int n = 300;
            var xs = new float[n];
            var ys = new float[n];
            for (var i = 0; i < n; i++)
            {
                xs[i] = (float)(rng.NextDouble() * 100.0 + 14.0);
                ys[i] = (float)(rng.NextDouble() * 100.0 + 14.0);
            }

            for (var t = 0; t < 12; t++)
            {
                var me = rng.Next(n);
                var gain = (sbyte)rng.Next(1, 5);
                var probes = new (float X, float Y)[40];
                for (var p = 0; p < probes.Length; p++)
                    probes[p] = (xs[me] + (float)(rng.NextDouble() * 12.0 - 6.0), ys[me] + (float)(rng.NextDouble() * 12.0 - 6.0));

                World.Splat(w, layer, xs, ys, stamp, gain);
                World.Process(w);
                var excluded = new short[probes.Length];
                var excludedGx = new float[probes.Length];
                var excludedGy = new float[probes.Length];
                for (var p = 0; p < probes.Length; p++)
                {
                    Assert.True(World.TrySense(w, layer, probes[p].X, probes[p].Y, stamp, gain, xs[me], ys[me], out excluded[p]));
                    Assert.True(World.TrySenseGradient(w, layer, probes[p].X, probes[p].Y, stamp, gain, xs[me], ys[me],
                        out excludedGx[p], out excludedGy[p]));
                }

                World.Splat(w, layer, xs.Where((_, k) => k != me).ToArray(), ys.Where((_, k) => k != me).ToArray(), stamp, gain);
                World.Process(w);
                for (var p = 0; p < probes.Length; p++)
                {
                    Assert.True(World.TrySense(w, layer, probes[p].X, probes[p].Y, out var without));
                    Assert.True(World.TrySenseGradient(w, layer, probes[p].X, probes[p].Y, out var gx, out var gy));
                    Assert.Equal(without, excluded[p]);
                    Assert.Equal(gx, excludedGx[p]);
                    Assert.Equal(gy, excludedGy[p]);
                }
            }
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public void SenseExcludingOwnSplatAtItsOwnPointMatchesTheSamePointOverload()
    {
        var w = World.New();
        try
        {
            Grid.New(w, 6, 0f, 0f, 64f);
            var layer = Layer.New(w, Layer.Residency.Transient, Layer.Precision.Cell);
            var stamp = Stamp.Tent(w, 5, 5, 9);
            float[] xs = [20.3f, 21.7f, 23.1f, 30f];
            float[] ys = [20.9f, 22.2f, 19.4f, 30f];
            World.Splat(w, layer, xs, ys, stamp, 3);
            World.Process(w);
            for (var i = 0; i < xs.Length; i++)
            {
                Assert.True(World.TrySense(w, layer, xs[i], ys[i], stamp, 3, out var same));
                Assert.True(World.TrySense(w, layer, xs[i], ys[i], stamp, 3, xs[i], ys[i], out var offset));
                Assert.Equal(same, offset);
            }
        }
        finally
        {
            World.Free(w);
        }
    }

    [Theory]
    [InlineData(81)]
    [InlineData(82)]
    public void WindowEqualsCellReadsInsidePagesAcrossTileEdgesAndOffTheGrid(int seed)
    {
        var rng = new Random(seed);
        var w = World.New();
        var scratch = stackalloc short[11 * 11];
        try
        {
            var grid = Grid.New(w, 7, 0f, 0f, 128f);
            var layer = Layer.New(w, Layer.Residency.Transient, Layer.Precision.Cell);
            var stamp = Stamp.Box(w, 4, 4, 8);
            var xs = new float[400];
            var ys = new float[400];
            for (var i = 0; i < xs.Length; i++)
            {
                xs[i] = (float)(rng.NextDouble() * 90.0);
                ys[i] = (float)(rng.NextDouble() * 90.0);
            }

            World.Splat(w, layer, xs, ys, stamp, 2);
            World.Process(w);
            var view = World.View(w, grid, layer);
            var direct = 0;
            for (var t = 0; t < 3000; t++)
            {
                var x = rng.Next(-4, 132);
                var y = rng.Next(-4, 132);
                var reach = rng.Next(0, 6);
                var center = view.Window(x, y, reach, scratch, out var stride);
                if (center < scratch || center >= scratch + 11 * 11) direct++;
                for (var dy = -reach; dy <= reach; dy++)
                for (var dx = -reach; dx <= reach; dx++)
                    Assert.Equal(view[x + dx, y + dy], center[dy * stride + dx]);
            }

            Assert.True(direct > 1000);
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public void WarmWindowAndOffsetSensingAllocateNothing()
    {
        var w = World.New();
        try
        {
            var grid = Grid.New(w, 7, 0f, 0f, 128f);
            var layer = Layer.New(w, Layer.Residency.Transient, Layer.Precision.Cell);
            var stamp = Stamp.Box(w, 5, 5, 8);
            float[] xs = [40f, 42f, 44f, 70f];
            float[] ys = [40f, 41f, 44f, 31f];
            World.Splat(w, layer, xs, ys, stamp, 1);
            World.Process(w);
            long total = 0;
            var scratch = stackalloc short[9 * 9];
            for (var pass = 0; pass < 2; pass++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 1000; i++)
                {
                    var view = World.View(w, grid, layer);
                    total += view.Window(30 + (i & 63), 30 + ((i >> 3) & 31), 3, scratch, out var stride)[stride];
                    World.TrySense(w, layer, 41f + (i & 3), 41f, stamp, 1, 40f, 40f, out var v);
                    World.TrySenseGradient(w, layer, 41f, 41f + (i & 3), stamp, 1, 40f, 40f, out var gx, out _);
                    total += v + (long)gx;
                }

                if (pass == 1) Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
            }

            Assert.NotEqual(long.MinValue, total);
        }
        finally
        {
            World.Free(w);
        }
    }

    [Theory]
    [InlineData(91)]
    [InlineData(92)]
    public void RaycastEqualsACellByCellMarch(int seed)
    {
        var rng = new Random(seed);
        var w = World.New();
        try
        {
            var grid = Grid.New(w, 8, 10f, -6f, 512f);
            var crowd = Layer.New(w, Layer.Residency.Transient, Layer.Precision.Cell);
            var signed = Layer.New(w, Layer.Precision.Exact);
            var box = Stamp.Box(w, 4, 4, 8);
            var tent = Stamp.Tent(w, 9, 9, 20);
            var xs = new float[150];
            var ys = new float[150];
            for (var i = 0; i < xs.Length; i++)
            {
                xs[i] = 10f + (float)(rng.NextDouble() * 512.0);
                ys[i] = -6f + (float)(rng.NextDouble() * 512.0);
                World.Place(w, signed, xs[i] + 7f, ys[i] - 3f, tent, (sbyte)rng.Next(-4, 5));
            }

            World.Splat(w, crowd, xs, ys, box, 3);
            World.Process(w);
            var hits = 0;
            foreach (var layer in new[] { crowd, signed })
            {
                var view = World.View(w, grid, layer);
                for (var r = 0; r < 4000; r++)
                {
                    var x = 10f + (float)(rng.NextDouble() * 540.0 - 14.0);
                    var y = -6f + (float)(rng.NextDouble() * 540.0 - 14.0);
                    var angle = rng.NextDouble() * Math.Tau;
                    var dx = r % 17 == 0 ? 0f : (float)Math.Cos(angle);
                    var dy = r % 19 == 0 ? 0f : (float)Math.Sin(angle);
                    if (r % 17 == 0 && r % 19 == 0) dx = 1f;
                    var max = (float)(rng.NextDouble() * 400.0);
                    var threshold = (short)rng.Next(-30, 60);
                    var found = view.Raycast(x, y, dx, dy, max, threshold, out var hx, out var hy, out var value);
                    var expected = March(view, 10f, -6f, 0.5f, x, y, dx, dy, max, threshold, out var ex, out var ey, out var ev);
                    Assert.Equal(expected, found);
                    Assert.Equal(ev, value);
                    Assert.Equal(ex, hx);
                    Assert.Equal(ey, hy);
                    if (found) hits++;
                }
            }

            Assert.True(hits > 500);
        }
        finally
        {
            World.Free(w);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WallStampHasACorePlateauAndAFringeThatFallsAwayFromIt(bool oneSided)
    {
        var w = World.New();
        try
        {
            var grid = Grid.New(w, 6, 0f, 0f, 64f);
            var layer = Layer.New(w, Layer.Precision.Cell);
            var wall = Stamp.Wall(w, 6, 2, 3, 100, oneSided);
            World.Place(w, layer, 32f, 32f, wall, 1);
            World.Process(w);
            var view = World.View(w, grid, layer);
            for (var y = 20; y < 45; y++)
            for (var x = 20; x < 45; x++)
            {
                var dx = x < 29 ? 29 - x : x > 34 ? x - 34 : 0;
                var dy = y < 31 ? 31 - y : y > 32 ? y - 32 : 0;
                var d = Math.Max(dx, dy);
                var expected = d > 3 || (oneSided && y < 31) ? 0 : 100 * (4 - d) / 4;
                Assert.Equal(expected, view[x, y]);
            }

            Assert.True(World.TrySenseGradient(w, layer, 32.5f, 34.5f, out _, out var front));
            Assert.True(front < 0f);
            Assert.True(World.TrySenseGradient(w, layer, 32.5f, 28.5f, out _, out var back));
            if (oneSided) Assert.Equal(0f, back);
            else Assert.True(back > 0f);
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public void TurnedOneSidedWallKeepsItsFringeOnTheLeftOfItsDirection()
    {
        var w = World.New();
        try
        {
            var grid = Grid.New(w, 6, 0f, 0f, 64f);
            var layer = Layer.New(w, Layer.Precision.Cell);
            var wall = Stamp.Wall(w, 6, 2, 3, 100, true);
            var id = World.Place(w, layer, 32f, 32f, wall, 1);
            Assert.Equal(World.WriteStatus.Applied, World.Turn(w, id, MathF.PI / 2f));
            World.Process(w);
            var view = World.View(w, grid, layer);
            Assert.Equal(25, view[28, 32]);
            Assert.Equal(0, view[34, 32]);
            Assert.Equal(100, view[31, 32]);
        }
        finally
        {
            World.Free(w);
        }
    }

    [Theory]
    [InlineData(1e20f)]
    [InlineData(1e-23f)]
    [InlineData(float.MaxValue)]
    [InlineData(1e-20f)]
    public void RaycastDirectionMagnitudeDoesNotChangeAnAxisRay(float magnitude)
    {
        var w = World.New();
        try
        {
            var grid = Grid.New(w, 6, 0f, 0f, 64f);
            var layer = Layer.New(w, Layer.Precision.Cell);
            World.Place(w, layer, 32f, 32f, Stamp.Wall(w, 6, 2, 3, 100), 1);
            World.Process(w);
            var view = World.View(w, grid, layer);
            Assert.True(view.Raycast(32.5f, 45.5f, 0f, -1f, 30f, 100, out var x, out var y, out var value));
            Assert.Equal((32.5f, 33f, (short)100), (x, y, value));
            Assert.True(view.Raycast(32.5f, 45.5f, 0f, -magnitude, 30f, 100, out var scaledX, out var scaledY, out var scaledValue));
            Assert.Equal((x, y, value), (scaledX, scaledY, scaledValue));
            Assert.True(view.Raycast(20.5f, 45.5f, 1f, -1f, 30f, 100, out x, out y, out value));
            Assert.True(view.Raycast(20.5f, 45.5f, magnitude, -magnitude, 30f, 100, out scaledX, out scaledY, out scaledValue));
            Assert.Equal((x, y, value), (scaledX, scaledY, scaledValue));
            Assert.False(view.Raycast(32.5f, 45.5f, 0f, -magnitude, 9f, 100, out _, out _, out _));
            Assert.False(view.Raycast(32.5f, 45.5f, 0f, 0f, 30f, 100, out _, out _, out _));
            Assert.False(view.Raycast(32.5f, 45.5f, 0f, float.NaN, 30f, 100, out _, out _, out _));
            Assert.False(view.Raycast(32.5f, 45.5f, 0f, float.PositiveInfinity, 30f, 100, out _, out _, out _));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Theory]
    [InlineData(1f, 1e-40f, 9f)]
    [InlineData(1f, 1e-40f, 30f)]
    [InlineData(1e20f, 1e-20f, 9f)]
    [InlineData(1e20f, 1e-20f, 30f)]
    public void RaycastTinyNegativeAxisAtCellBoundaryDoesNotProduceNaN(float major, float minor, float distance)
    {
        var w = World.New();
        try
        {
            var grid = Grid.New(w, 6, 0f, 0f, 64f);
            var layer = Layer.New(w, Layer.Precision.Cell);
            World.Place(w, layer, 32f, 32f, Stamp.Wall(w, 6, 2, 3, 100), 1);
            World.Process(w);
            var view = World.View(w, grid, layer);
            Assert.False(view.Raycast(32.5f, 45f, 1f, 0f, distance, 100, out var x, out var y, out var value));
            Assert.False(view.Raycast(32.5f, 45f, major, -minor, distance, 100, out var sx, out var sy, out var sv));
            Assert.Equal((x, y, value), (sx, sy, sv));
            Assert.False(view.Raycast(45f, 32.5f, 0f, 1f, distance, 100, out x, out y, out value));
            Assert.False(view.Raycast(45f, 32.5f, -minor, major, distance, 100, out sx, out sy, out sv));
            Assert.Equal((x, y, value), (sx, sy, sv));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public void RaycastStopsAtTheWallCoreOrItsFringeByThreshold()
    {
        var w = World.New();
        try
        {
            var grid = Grid.New(w, 6, 0f, 0f, 64f);
            var layer = Layer.New(w, Layer.Precision.Cell);
            World.Place(w, layer, 32f, 32f, Stamp.Wall(w, 6, 2, 3, 100), 1);
            World.Process(w);
            var view = World.View(w, grid, layer);
            Assert.True(view.Raycast(32.5f, 45.5f, 0f, -1f, 30f, 100, out var hx, out var hy, out var core));
            Assert.Equal(100, core);
            Assert.Equal(32.5f, hx);
            Assert.Equal(33f, hy);
            Assert.True(view.Raycast(32.5f, 45.5f, 0f, -1f, 30f, 25, out _, out var fy, out var fringe));
            Assert.Equal(25, fringe);
            Assert.Equal(36f, fy);
            Assert.False(view.Raycast(32.5f, 45.5f, 0f, -1f, 9f, 100, out _, out _, out _));
            Assert.False(view.Raycast(10.5f, 45.5f, 0f, -1f, 30f, 25, out _, out _, out _));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public void WallStampRejectsSizesPastTheAxisLimit()
    {
        var w = World.New();
        try
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Stamp.Wall(w, 0, 2, 3, 100));
            Assert.Throws<ArgumentOutOfRangeException>(() => Stamp.Wall(w, 6, 0, 3, 100));
            Assert.Throws<ArgumentOutOfRangeException>(() => Stamp.Wall(w, 255, 2, 3, 100));
        }
        finally
        {
            World.Free(w);
        }
    }

    private static bool March(World.FieldView view, float ox, float oy, float perUnit, float x, float y, float dirX, float dirY,
        float maxDistance, short threshold, out float hitX, out float hitY, out short value)
    {
        value = 0;
        var length = MathF.Sqrt(dirX * dirX + dirY * dirY);
        var ux = dirX / length;
        var uy = dirY / length;
        hitX = x + ux * maxDistance;
        hitY = y + uy * maxDistance;
        var px = (x - ox) * perUnit;
        var py = (y - oy) * perUnit;
        if (!(px >= 0f) || !(py >= 0f) || px >= view.Size || py >= view.Size) return false;
        var cx = (int)MathF.Floor(px);
        var cy = (int)MathF.Floor(py);
        var limit = maxDistance * perUnit;
        var stepX = ux > 0f ? 1 : ux < 0f ? -1 : 0;
        var stepY = uy > 0f ? 1 : uy < 0f ? -1 : 0;
        var deltaX = stepX != 0 ? 1f / MathF.Abs(ux) : float.PositiveInfinity;
        var deltaY = stepY != 0 ? 1f / MathF.Abs(uy) : float.PositiveInfinity;
        var nextX = stepX > 0 ? (cx + 1 - px) * deltaX : stepX < 0 ? (px - cx) * deltaX : float.PositiveInfinity;
        var nextY = stepY > 0 ? (cy + 1 - py) * deltaY : stepY < 0 ? (py - cy) * deltaY : float.PositiveInfinity;
        var t = 0f;
        while (true)
        {
            var cell = view[cx, cy];
            if (cell >= threshold)
            {
                value = cell;
                hitX = x + ux * (t / perUnit);
                hitY = y + uy * (t / perUnit);
                return true;
            }

            if (nextX < nextY)
            {
                t = nextX;
                nextX += deltaX;
                cx += stepX;
            }
            else
            {
                t = nextY;
                nextY += deltaY;
                cy += stepY;
            }

            if (t > limit || (uint)cx >= (uint)view.Size || (uint)cy >= (uint)view.Size) return false;
        }
    }
}
