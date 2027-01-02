using Xunit;

namespace Gi.Tests;

public sealed unsafe class CompactOrderTests
{
    private const ulong Guard = 0xFEEDFACECAFEBEEFul;

    [Theory]
    [InlineData(9, 1)]
    [InlineData(10, 3)]
    [InlineData(11, 1)]
    [InlineData(12, 3)]
    public void DenseOrderMatchesEveryRankAndFallback(int power, int extra)
    {
        var world = World.New();
        try
        {
            var size = 1 << power;
            var side = size >> 5;
            var tiles = side * side;
            var count = 4 * tiles + extra;
            var reach = power == 9 ? 8f : power == 10 ? 2f : 1f;
            Assert.True(count * (2 * reach + 1) >= 16384);
            Grid.New(world, power, 0f, 0f, size);
            var layer = Layer.New(world);
            var box = Stamp.Box(world, 3, 3, 25);
            var one = World.Place(world, layer, 0.5f, 0.5f, box, 2);
            var last = World.Place(world, layer, size - 1.5f, size - 1.5f, box, -2);
            World.Process(world);
            var xs = new float[count];
            var ys = new float[count];
            var reaches = new float[count];
            var excludes = new World.SourceId[count];
            var expectedRanks = new int[count];
            var counts = new int[tiles];
            for (var i = 0; i < count; i++)
            {
                var tile = (i * 73) & (tiles - 1);
                var tx = tile % side;
                var ty = tile / side;
                xs[i] = tx * 32f + 0.5f;
                ys[i] = ty * 32f + 0.5f;
                reaches[i] = reach;
                if (tile == tiles - 1)
                {
                    xs[i] = size - 1.5f;
                    ys[i] = size - 1.5f;
                    excludes[i] = (i & 1) == 0 ? last : default;
                }
                else if (tile == 0) excludes[i] = (i & 1) == 0 ? one : default;
                var invalid = i >= tiles && i % 11 == 0;
                if (invalid) xs[i] = i % 2 == 0 ? float.NaN : size;
                if (i >= tiles && i % 17 == 0)
                {
                    reaches[i] = float.NaN;
                    invalid = true;
                }

                if (invalid)
                {
                    expectedRanks[i] = -1;
                    continue;
                }

                var rank = ((tx / 16) * side + ty) * 16 + tx % 16;
                expectedRanks[i] = rank;
                counts[rank]++;
            }

            Assert.All(counts, n => Assert.True(n > 0));
            var expected = Enumerable.Range(0, count).Where(i => expectedRanks[i] >= 0)
                .OrderBy(i => expectedRanks[i]).ThenBy(i => i).Select(i => (uint)i).ToArray();
            for (var i = 1; i < tiles; i++) counts[i] += counts[i - 1];

            var indexWords = (count + 1L) / 2;
            var prefix = indexWords + tiles / 2;
            var rankWords = (count + 3L) / 4;
            var floor = prefix + rankWords;
            var k = (int)(reach + .5f + 31f) >> 5;
            var rows = 1;
            while (rows < 2 * k + 1) rows *= 2;
            var bandWords = (17L + 2 * k) * rows * 513;
            var required = prefix + Math.Max(rankWords, bandWords);
            Assert.Equal(required, World.AreaScratchLength(world, count, reach));
            var legacy = 2L * count + bandWords;
            var scratch = new ulong[Math.Max(required, legacy) + 2];
            Array.Fill(scratch, Guard);
            void Check(long length, bool compact, bool untouched)
            {
                var totals = new long[count + 1];
                var bits = new ulong[((count + 63) >> 6) + 1];
                Array.Fill(totals, unchecked((long)Guard));
                Array.Fill(bits, Guard);
                var before = NativeHeap.Calls;
                World.ReadStatus status;
                fixed (float* px = xs, py = ys, pr = reaches)
                fixed (World.SourceId* pe = excludes)
                fixed (long* pt = totals)
                fixed (ulong* pb = bits, ps = scratch)
                    status = World.SenseAreaColumn(world, layer, px, py, pr, pe, count, pt, pb, ps, length);
                Assert.Equal(before, NativeHeap.Calls);
                Assert.Equal(unchecked((long)Guard), totals[count]);
                Assert.Equal(Guard, bits[^1]);
                for (var i = length; i < scratch.Length; i++) Assert.Equal(Guard, scratch[i]);
                if (untouched) Assert.All(scratch, v => Assert.Equal(Guard, v));
                if (compact)
                {
                    fixed (ulong* ps = scratch)
                    {
                        Assert.Equal(expected, new ReadOnlySpan<uint>((uint*)ps, expected.Length).ToArray());
                        Assert.Equal(counts, new ReadOnlySpan<int>((int*)(ps + indexWords), tiles).ToArray());
                        Assert.Equal((uint)(Guard >> 32), ((uint*)ps)[count]);
                    }
                }

                var any = false;
                var complete = true;
                for (var i = 0; i < count; i++)
                {
                    var ok = World.TrySenseArea(world, layer, xs[i], ys[i], reaches[i], excludes[i], out var total);
                    Assert.Equal(total, totals[i]);
                    Assert.Equal(ok, (bits[i >> 6] & (1UL << (i & 63))) != 0);
                    any |= ok;
                    complete &= ok;
                }
                Assert.Equal(complete ? World.ReadStatus.Complete : any ? World.ReadStatus.Partial : World.ReadStatus.Outside, status);
                Assert.Equal(0UL, bits[^2] >> (count & 63));
            }

            Check(required, true, false);
            Array.Fill(scratch, Guard);
            Check(legacy, true, false);
            Array.Fill(scratch, Guard);
            Check(floor, true, false);
            Array.Fill(scratch, Guard);
            Check(floor - 1, false, true);

            Array.Fill(xs, float.NaN);
            Array.Fill(scratch, Guard);
            Array.Clear(counts);
            expected = [];
            Check(required, true, false);

            Array.Fill(xs, 0.5f);
            Grid.New(world, power - 1, 0f, 0f, size / 4f);
            Array.Fill(scratch, Guard);
            Check(floor, false, true);
        }
        finally
        {
            World.Free(world);
        }
    }

    [Fact]
    public void ScratchRecommendationAtWorstFrameAndNoneligibleShapes()
    {
        var world = World.New();
        try
        {
            Grid.New(world, 12, 0f, 0f, 4096f);
            Assert.Equal(758192, World.AreaScratchLength(world, 1_000_000, 64f));
            Assert.Equal(758194, World.AreaScratchLength(world, 1_000_001, 64f));
            Assert.Equal(0, World.AreaScratchLength(world, 0, 64f));
            Assert.Equal(2L * 65535 + 86184, World.AreaScratchLength(world, 65535, 64f));
            Grid.New(world, 8, 0f, 0f, 256f);
            Assert.Equal(2086184, World.AreaScratchLength(world, 1_000_000, 64f));
        }
        finally
        {
            World.Free(world);
        }
    }
}
