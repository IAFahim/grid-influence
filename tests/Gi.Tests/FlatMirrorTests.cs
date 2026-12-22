using Xunit;

namespace Gi.Tests;

public unsafe class FlatMirrorTests
{
    [Theory]
    [InlineData(1, 9, 3.5f, -2f)]
    [InlineData(2, 8, 0f, 0f)]
    [InlineData(3, 10, -40f, 12.25f)]
    public void MirroredReadsMatchPagedReadsThroughChurnClearAndToggles(int seed, int power, float originX,
        float originY)
    {
        var size = (float)(1 << power);
        var worlds = new byte[2];
        var transient = new byte[2];
        var persistent = new byte[2];
        var derived = new byte[2];
        var box = new byte[2];
        var bar = new byte[2];
        try
        {
            for (var k = 0; k < 2; k++)
            {
                worlds[k] = World.New();
                Grid.New(worlds[k], power, originX, originY, size);
                transient[k] = Layer.New(worlds[k], Layer.Residency.Transient, Layer.Precision.Cell);
                persistent[k] = Layer.New(worlds[k], Layer.Precision.Exact);
                derived[k] = Layer.Sum(worlds[k], transient[k], 1, persistent[k], 2);
                box[k] = Stamp.Box(worlds[k], 4, 4, 8);
                bar[k] = Stamp.Box(worlds[k], 3, 5, -6);
            }

            Assert.True(Layer.MirrorReads(worlds[0], transient[0], true));
            Assert.True(Layer.MirrorReads(worlds[0], persistent[0], true));
            Assert.True(Layer.MirrorReads(worlds[0], derived[0], true));

            var rng = new Random(seed);
            var agents = (int)(size * size / 12);
            var xs = new float[agents];
            var ys = new float[agents];
            for (var i = 0; i < agents; i++)
            {
                xs[i] = originX + (float)rng.NextDouble() * size;
                ys[i] = originY + (float)rng.NextDouble() * size;
            }

            var ids = new World.SourceId[2][];
            ids[0] = new World.SourceId[400];
            ids[1] = new World.SourceId[400];
            for (var frame = 0; frame < 24; frame++)
            {
                for (var i = 0; i < agents; i++)
                {
                    xs[i] += (float)(rng.NextDouble() - 0.5);
                    ys[i] += (float)(rng.NextDouble() - 0.5);
                }

                var splats = frame % 7 == 4 ? agents / 40 : agents;
                var moves = new Random(seed * 100 + frame);
                for (var k = 0; k < 2; k++)
                {
                    World.Splat(worlds[k], transient[k], xs.AsSpan(0, splats), ys.AsSpan(0, splats), box[k], 1);
                    if (frame % 3 == 0)
                        World.Splat(worlds[k], transient[k], xs.AsSpan(0, splats / 3), ys.AsSpan(0, splats / 3), bar[k], 2);
                }

                for (var i = 0; i < ids[0].Length; i++)
                {
                    var x = originX + (float)moves.NextDouble() * size;
                    var y = originY + (float)moves.NextDouble() * size;
                    var op = moves.Next(4);
                    for (var k = 0; k < 2; k++)
                        if (ids[k][i] == default)
                            ids[k][i] = World.Place(worlds[k], persistent[k], x, y, box[k], 3);
                        else if (op == 0)
                            World.Move(worlds[k], ids[k][i], x, y);
                        else if (op == 1 && frame % 5 == 2)
                        {
                            World.Remove(worlds[k], ids[k][i]);
                            ids[k][i] = default;
                        }
                }

                if (frame == 12)
                    for (var k = 0; k < 2; k++)
                    {
                        World.Clear(worlds[k]);
                        Array.Clear(ids[k]);
                    }

                if (frame == 16) Assert.True(Layer.MirrorReads(worlds[0], persistent[0], false));
                if (frame == 19) Assert.True(Layer.MirrorReads(worlds[0], persistent[0], true));
                World.Process(worlds[0]);
                World.Process(worlds[1]);
                var count = 1000 - frame;
                var probeX = new float[count];
                var probeY = new float[count];
                for (var i = 0; i < count; i++)
                {
                    var mode = moves.Next(6);
                    probeX[i] = mode switch
                    {
                        0 => originX + moves.Next((int)size) + 0.25f,
                        1 => originX + (float)moves.NextDouble() * size,
                        2 => originX + moves.Next(2),
                        3 => originX + size - (float)moves.NextDouble() * 1.5f,
                        4 => originX - 9f + (float)moves.NextDouble() * (size + 18f),
                        _ => float.NaN
                    };
                    probeY[i] = mode == 5 ? 1f : originY + (float)moves.NextDouble() * size;
                }

                AssertSameReads(worlds, transient, probeX, probeY);
                AssertSameReads(worlds, persistent, probeX, probeY);
                AssertSameReads(worlds, derived, probeX, probeY);
            }
        }
        finally
        {
            World.Free(worlds[0]);
            World.Free(worlds[1]);
        }
    }

    [Fact]
    public void MirrorCopiesOnlyGridsSmallEnoughToHelp()
    {
        var w = World.New();
        try
        {
            Grid.New(w, 10, 0f, 0f, 1024f);
            Grid.New(w, 11, 2048f, 0f, 2048f);
            var layer = Layer.New(w, Layer.Residency.Transient, Layer.Precision.Cell);
            Assert.True(Layer.MirrorReads(w, layer, true));
            Assert.True(World.HasFlat(w, layer, 0));
            Assert.False(World.HasFlat(w, layer, 1));
            World.Process(w);
            Assert.True(World.HasFlat(w, layer, 0));
            Assert.False(World.HasFlat(w, layer, 1));
            Assert.True(Layer.MirrorReads(w, layer, false));
            Assert.False(World.HasFlat(w, layer, 0));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public void MirrorRefusesUnknownWorldOrLayer()
    {
        var w = World.New();
        try
        {
            Grid.New(w, 6, 0f, 0f, 64f);
            var layer = Layer.New(w);
            Assert.False(Layer.MirrorReads(w, (byte)(layer + 1), true));
            Assert.False(Layer.MirrorReads(250, layer, true));
            Assert.True(Layer.MirrorReads(w, layer, true));
            Assert.True(Layer.MirrorReads(w, layer, false));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public void WarmMirroredProcessAndReadsAllocateNothing()
    {
        var w = World.New();
        try
        {
            Grid.New(w, 8, 0f, 0f, 256f);
            var layer = Layer.New(w, Layer.Residency.Transient, Layer.Precision.Cell);
            var box = Stamp.Box(w, 4, 4, 8);
            Assert.True(Layer.MirrorReads(w, layer, true));
            const int count = 4096;
            var xs = new float[count];
            var ys = new float[count];
            var rng = new Random(9);
            for (var i = 0; i < count; i++)
            {
                xs[i] = (float)rng.NextDouble() * 256f;
                ys[i] = (float)rng.NextDouble() * 256f;
            }

            var values = new short[count];
            var gx = new float[count];
            var gy = new float[count];
            var whole = new ulong[count / 64];
            fixed (float* px = xs, py = ys, pgx = gx, pgy = gy)
            fixed (short* pv = values)
            fixed (ulong* pw = whole)
            {
                for (var pass = 0; pass < 4; pass++) Frame(w, layer, box, xs, ys, px, py, pv, pgx, pgy, pw, count);
                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var pass = 0; pass < 32; pass++) Frame(w, layer, box, xs, ys, px, py, pv, pgx, pgy, pw, count);
                Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
            }
        }
        finally
        {
            World.Free(w);
        }
    }

    private static void Frame(byte w, byte layer, byte box, float[] xs, float[] ys, float* px, float* py, short* pv,
        float* pgx, float* pgy, ulong* pw, int count)
    {
        World.Splat(w, layer, xs, ys, box, 1);
        World.Process(w);
        World.SenseGradientColumn(w, layer, px, py, null, count, pv, pgx, pgy, pw);
        World.SenseColumn(w, layer, px, py, count, pv, pw);
    }

    private static void AssertSameReads(byte[] worlds, byte[] layers, float[] xs, float[] ys)
    {
        var count = xs.Length;
        var values = new short[2][];
        var gx = new float[2][];
        var gy = new float[2][];
        var whole = new ulong[2][];
        var sensed = new short[2][];
        var sensedWhole = new ulong[2][];
        var gradientOnlyX = new float[2][];
        var gradientOnlyY = new float[2][];
        var gradientOnlyWhole = new ulong[2][];
        var statuses = new World.ReadStatus[6];
        for (var k = 0; k < 2; k++)
        {
            values[k] = new short[count];
            gx[k] = new float[count];
            gy[k] = new float[count];
            whole[k] = new ulong[(count + 63) >> 6];
            sensed[k] = new short[count];
            sensedWhole[k] = new ulong[(count + 63) >> 6];
            gradientOnlyX[k] = new float[count];
            gradientOnlyY[k] = new float[count];
            gradientOnlyWhole[k] = new ulong[(count + 63) >> 6];
            fixed (float* px = xs, py = ys, pgx = gx[k], pgy = gy[k], qgx = gradientOnlyX[k], qgy = gradientOnlyY[k])
            fixed (short* pv = values[k], ps = sensed[k])
            fixed (ulong* pw = whole[k], psw = sensedWhole[k], pqw = gradientOnlyWhole[k])
            {
                statuses[k * 3] = World.SenseGradientColumn(worlds[k], layers[k], px, py, null, count, pv, pgx, pgy, pw);
                statuses[k * 3 + 1] = World.SenseColumn(worlds[k], layers[k], px, py, count, ps, psw);
                statuses[k * 3 + 2] = World.SenseGradientColumn(worlds[k], layers[k], px, py, null, count, qgx, qgy, pqw);
            }
        }

        Assert.Equal(statuses[3], statuses[0]);
        Assert.Equal(statuses[4], statuses[1]);
        Assert.Equal(statuses[5], statuses[2]);
        Assert.Equal(values[1], values[0]);
        Assert.Equal(sensed[1], sensed[0]);
        Assert.Equal(whole[1], whole[0]);
        Assert.Equal(sensedWhole[1], sensedWhole[0]);
        Assert.Equal(gradientOnlyWhole[1], gradientOnlyWhole[0]);
        for (var i = 0; i < count; i++)
        {
            Assert.Equal(BitConverter.SingleToInt32Bits(gx[1][i]), BitConverter.SingleToInt32Bits(gx[0][i]));
            Assert.Equal(BitConverter.SingleToInt32Bits(gy[1][i]), BitConverter.SingleToInt32Bits(gy[0][i]));
            Assert.Equal(BitConverter.SingleToInt32Bits(gradientOnlyX[1][i]), BitConverter.SingleToInt32Bits(gradientOnlyX[0][i]));
            Assert.Equal(BitConverter.SingleToInt32Bits(gradientOnlyY[1][i]), BitConverter.SingleToInt32Bits(gradientOnlyY[0][i]));
        }
    }
}
