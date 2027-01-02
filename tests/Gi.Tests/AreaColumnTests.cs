using Xunit;

namespace Gi.Tests;

public sealed unsafe class AreaColumnTests : IDisposable
{
    private readonly byte _world = World.New();

    public void Dispose()
    {
        World.Free(_world);
    }

    [Theory]
    [InlineData(1, 20)]
    [InlineData(2, 64)]
    [InlineData(3, 180)]
    [InlineData(4, 260)]
    public void ScratchedColumnMatchesSingleReads(int seed, int longest)
    {
        const int count = 6_000;
        var random = new Random(seed);
        var layers = Populate(random, 9, 5_000);
        var ids = _ids;
        var xs = new float[count];
        var ys = new float[count];
        var reaches = new float[count];
        var excludes = new World.SourceId[count];
        for (var pass = 0; pass < 3; pass++)
        {
            for (var i = 0; i < count; i++)
            {
                var own = random.Next(ids.Length);
                var near = i % 3 != 0;
                xs[i] = near ? _xs[own] : random.NextSingle() * 560f - 24f;
                ys[i] = near ? _ys[own] : random.NextSingle() * 560f - 24f;
                reaches[i] = i % 4 == 0 ? longest : random.NextSingle() * longest;
                excludes[i] = i % 5 == 0 ? default : near ? ids[own] : ids[random.Next(ids.Length)];
            }

            xs[7] = float.NaN;
            ys[11] = float.PositiveInfinity;
            reaches[13] = float.NaN;
            reaches[17] = 0f;
            reaches[19] = -4f;
            reaches[23] = 1f;
            excludes[29] = new World.SourceId(uint.MaxValue, 9);
            foreach (var layer in layers)
            {
                Assert.True(AssertMatches(layer, xs, ys, reaches, excludes, World.AreaScratchLength(_world, count, longest), count));
                Assert.True(AssertMatches(layer, xs, ys, reaches, null, World.AreaScratchLength(_world, count, longest), count));
                AssertMatches(layer, xs, ys, reaches, excludes, 2L * count + 20_000, count);
                Assert.False(AssertMatches(layer, xs, ys, reaches, excludes, 2L * count, count));
                AssertMatches(layer, xs, ys, reaches, excludes, 100, count);
                AssertMatches(layer, xs, ys, reaches, excludes, World.AreaScratchLength(_world, 63, longest), 63);
            }

            for (var i = 0; i < ids.Length; i += 3) World.Move(_world, ids[i], _xs[i] += 0.375f, _ys[i] -= 0.625f);
            if (pass == 1) World.Remove(_world, ids[5]);
            World.Process(_world);
        }
    }

    [Theory]
    [InlineData(9, -1)]
    [InlineData(9, 0)]
    [InlineData(9, 1)]
    [InlineData(11, 1)]
    [InlineData(12, 1)]
    public void DenseSingleGridOrderMatchesSingleReadsAtScratchAndCountBoundaries(int power, int extra)
    {
        const float ox = -32f;
        const float oy = 16f;
        var size = 1 << power;
        var side = size / 32;
        var count = 4 * side * side + extra;
        Grid.New(_world, power, ox, oy, size / 2f);
        var layer = Layer.New(_world);
        var box = Stamp.Box(_world, 8, 8, 16);
        var own = World.Place(_world, layer, ox + size / 4f, oy + size / 4f, box, -7);
        World.Place(_world, layer, ox + 0.25f, oy + 0.25f, box, 4);
        World.Place(_world, layer, ox + size / 2f - 0.25f, oy + size / 2f - 0.25f, box, -4);
        World.Process(_world);
        var xs = new float[count];
        var ys = new float[count];
        var reaches = new float[count];
        var excludes = new World.SourceId[count];
        var reach = power == 9 ? 4f : 1f;
        for (var i = 0; i < count; i++)
        {
            var tile = (i * 73) % (side * side);
            xs[i] = ox + (tile % side) * 16f + (i & 3) * 0.125f;
            var tileRow = tile / side;
            ys[i] = oy + tileRow * 16f + ((i >> 2) & 3) * 0.125f;
            reaches[i] = i % 31 == 0 ? float.NaN : i % 13 == 0 ? -1f : reach;
            if (i % 37 == 0) xs[i] = float.NaN;
            if (i % 41 == 0) ys[i] = oy + size / 2f;
            if ((i & 1) == 0) excludes[i] = own;
        }

        AssertMatches(layer, xs, ys, reaches, excludes, World.AreaScratchLength(_world, count, reach), count);
        var histogram = 2L * count + side * side / 2;
        AssertMatches(layer, xs, ys, reaches, excludes, histogram - 1, count);
        AssertMatches(layer, xs, ys, reaches, excludes, histogram, count);
    }

    [Fact]
    public void ClusteredReadsOverAnEmptyWorldMatchSingleReads()
    {
        const int count = 512;
        Grid.New(_world, 12, 0f, 0f, 4096f);
        var layer = Layer.New(_world);
        var box = Stamp.Box(_world, 6, 6, 90);
        World.Place(_world, layer, 4090f, 4090f, box, 3);
        World.Place(_world, layer, 2f, 4090f, box, -3);
        World.Process(_world);
        var random = new Random(5);
        var xs = new float[count];
        var ys = new float[count];
        var reaches = new float[count];
        for (var i = 0; i < count; i++)
        {
            xs[i] = (i & 1) * 4000f + random.NextSingle() * 96f;
            ys[i] = 4000f + random.NextSingle() * 96f;
            reaches[i] = 90f;
        }

        Assert.True(AssertMatches(layer, xs, ys, reaches, null, World.AreaScratchLength(_world, count, 90f), count));
    }

    [Fact]
    public void ScratchLengthIsZeroWithoutReadsOrAFiniteReach()
    {
        Grid.New(_world, 8, 0f, 0f, 256f);
        Assert.Equal(0, World.AreaScratchLength(_world, 0, 8f));
        Assert.Equal(0, World.AreaScratchLength(_world, 100, float.NaN));
        Assert.Equal(0, World.AreaScratchLength(byte.MaxValue, 100, 8f));
        Assert.Equal(200, World.AreaScratchLength(_world, 100, 0.5f));
        Assert.True(World.AreaScratchLength(_world, 100, 8f) > 200);
        Assert.Equal(World.AreaScratchLength(_world, 100, 180f), World.AreaScratchLength(_world, 100, 4000f));
    }

    [Theory]
    [InlineData(32, 38_990L, 86_186L)]
    [InlineData(64, 86_186L, 94_394L)]
    [InlineData(96, 94_394L, 205_202L)]
    [InlineData(128, 205_202L, 221_618L)]
    [InlineData(160, 221_618L, 238_034L)]
    public void ScratchLengthCoversInclusiveHalfCellTileBoundaries(int cells, long before, long boundary)
    {
        Grid.New(_world, 10, 0f, 0f, 1024f);
        const int count = 1;
        const float q8 = 1f / 256f;
        var reach = cells + 0.5f;
        Assert.Equal(before, World.AreaScratchLength(_world, count, reach - q8));
        Assert.Equal(boundary, World.AreaScratchLength(_world, count, reach + q8));
        Assert.Equal(boundary, World.AreaScratchLength(_world, count, reach));
    }

    private World.SourceId[] _ids = [];
    private float[] _xs = [];
    private float[] _ys = [];

    private byte[] Populate(Random random, int power, int sources)
    {
        var size = 1 << power;
        Grid.New(_world, power, 0f, 0f, size);
        Grid.New(_world, power - 2, -64f, -64f, 2 * size);
        var exact = Layer.New(_world);
        var cell = Layer.New(_world, Layer.Precision.Cell);
        var sum = Layer.Sum(_world, exact, 1, cell, 2, 1);
        byte[] stamps =
        [
            Stamp.Box(_world, 8, 8, 16), Stamp.Box(_world, 5, 2, 127), Stamp.Box(_world, 40, 40, 9), Stamp.Tent(_world, 11, 11, 60),
            Stamp.Bell(_world, 9, 9, 50), Stamp.Disk(_world, 6, 30)
        ];
        _ids = new World.SourceId[sources];
        _xs = new float[sources];
        _ys = new float[sources];
        for (var i = 0; i < sources; i++)
        {
            var dense = i % 2 == 0;
            _xs[i] = dense ? 100f + random.NextSingle() * 40f : random.NextSingle() * (size - 200);
            _ys[i] = dense ? 100f + random.NextSingle() * 40f : random.NextSingle() * size;
            _ids[i] = World.Place(_world, i % 3 == 0 ? cell : exact, _xs[i], _ys[i], stamps[random.Next(stamps.Length)],
                (sbyte)(dense ? 16 : random.Next(-16, 17)));
        }

        World.Process(_world);
        return [exact, cell, sum];
    }

    private bool AssertMatches(byte layer, float[] xs, float[] ys, float[] reaches, World.SourceId[]? excludes, long scratchLength,
        int count)
    {
        var totals = new long[count];
        var whole = new ulong[(count + 63) >> 6];
        Array.Fill(totals, -77);
        Array.Fill(whole, ulong.MaxValue);
        var scratch = new ulong[scratchLength + 1];
        scratch[scratchLength] = 0xFEEDFACECAFEBEEFul;
        World.ReadStatus status;
        fixed (float* px = xs, py = ys, pr = reaches)
        fixed (World.SourceId* pe = excludes)
        fixed (long* pt = totals)
        fixed (ulong* pw = whole, ps = scratch)
            status = World.SenseAreaColumn(_world, layer, px, py, pr, pe, count, pt, pw, ps, scratchLength);

        Assert.Equal(0xFEEDFACECAFEBEEFul, scratch[scratchLength]);
        var any = false;
        var complete = true;
        for (var i = 0; i < count; i++)
        {
            long expected;
            var filled = excludes != null && excludes[i].Generation != 0
                ? World.TrySenseArea(_world, layer, xs[i], ys[i], reaches[i], excludes[i], out expected)
                : World.TrySenseArea(_world, layer, xs[i], ys[i], reaches[i], out expected);
            Assert.True(expected == totals[i], $"read {i} at {xs[i]},{ys[i]} reach {reaches[i]}: {expected} vs {totals[i]}");
            Assert.Equal(filled, (whole[i >> 6] >> (i & 63) & 1) != 0);
            any |= filled;
            complete &= filled;
        }

        for (var i = count; i < whole.Length << 6; i++) Assert.Equal(0ul, whole[i >> 6] >> (i & 63) & 1);
        Assert.Equal(complete ? World.ReadStatus.Complete : any ? World.ReadStatus.Partial : World.ReadStatus.Outside, status);
        var band = 2L * count;
        return band < scratchLength && scratch.AsSpan((int)band, (int)(scratchLength - band)).ContainsAnyExcept(0ul);
    }
}
