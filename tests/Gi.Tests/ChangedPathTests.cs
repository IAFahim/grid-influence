using Xunit;

namespace Gi.Tests;

public sealed unsafe class ChangedPathTests
{
    [Theory]
    [InlineData(3, 1, false)]
    [InlineData(9, 2, false)]
    [InlineData(70, 3, false)]
    [InlineData(130, 4, false)]
    [InlineData(70, 5, true)]
    [InlineData(130, 6, true)]
    public void TilePathMatchesTheDiskDescentForEverySince(int side, int seed, bool anyEpoch)
    {
        var rng = new Random(seed);
        var epochs = new int[side * side];
        var g = new GridCtx { TilesPerSide = side, TileCount = side * side };
        var ld = default(LayerData);
        try
        {
            ld.EpochTree.Ensure(side);
            fixed (int* p = epochs)
            {
                ld.Epochs = p;
                var floor = World.EpochClampAt(rng.Next());
                for (var i = 0; i < epochs.Length; i++)
                    epochs[i] = anyEpoch ? rng.Next(int.MinValue, int.MaxValue) : floor + rng.Next(1 << 20);
                World.RebuildEpochTree(&g, &ld);
                var sinces = new List<int> { int.MinValue, int.MaxValue, -1, 0, 1, floor, floor - 1 };
                for (var probe = 0; probe < 12; probe++)
                {
                    var tile = epochs[rng.Next(epochs.Length)];
                    sinces.Add(tile);
                    sinces.Add(tile - 1);
                    sinces.Add(rng.Next(int.MinValue, int.MaxValue));
                }

                foreach (var since in sinces)
                {
                    for (var tile = 0; tile < side * side; tile++)
                    {
                        var tx = tile % side;
                        var ty = tile / side;
                        var cx = (tx << 5) + rng.Next(32);
                        var cy = (ty << 5) + rng.Next(32);
                        var cell = new World.Circle
                        {
                            Px = ((long)cx << 8) + rng.Next(256),
                            Py = ((long)cy << 8) + rng.Next(256),
                            Cx = cx,
                            Cy = cy,
                            X0 = cx,
                            Y0 = cy,
                            X1 = cx,
                            Y1 = cy
                        };
                        Assert.Equal(MaxQueries.AnyNewerInDisk(&g, &ld, cell, since),
                            MaxQueries.NewerAtTile(ld.EpochTree, tx, ty, since));
                    }
                }
            }
        }
        finally
        {
            ld.EpochTree.Reset();
        }
    }

    [Theory]
    [InlineData(8, 11)]
    [InlineData(9, 12)]
    [InlineData(12, 13)]
    public void ChangedMaskMatchesChangedAndTheDescentAtEveryReach(int power, int seed)
    {
        var rng = new Random(seed);
        var world = World.New();
        try
        {
            var size = 1 << power;
            var grid = Grid.New(world, power, 0f, 0f, size);
            var layer = Layer.New(world, Layer.Precision.Cell);
            var box = Stamp.Box(world, 3, 3, 9);
            var ids = new List<World.SourceId>();
            for (var i = 0; i < 150; i++)
                ids.Add(World.Place(world, layer, (float)(rng.NextDouble() * size), (float)(rng.NextDouble() * size),
                    box, 1));
            World.Process(world);
            for (var frame = 0; frame < 6; frame++)
            {
                for (var k = 0; k < 12; k++)
                    World.Move(world, ids[rng.Next(ids.Count)], (float)(rng.NextDouble() * size),
                        (float)(rng.NextDouble() * size));
                World.Process(world);
            }

            var tick = World.Tick(world);
            const int count = 3000;
            var xs = new float[count];
            var ys = new float[count];
            for (var i = 0; i < count; i++)
            {
                xs[i] = (float)(rng.NextDouble() * (size + 40) - 20);
                ys[i] = (float)(rng.NextDouble() * (size + 40) - 20);
            }

            xs[7] = float.NaN;
            ys[8] = float.PositiveInfinity;
            xs[9] = 3e9f;
            var words = new ulong[(count + 63) >> 6];
            var g = World.GetContext(world)->Grids + grid;
            var ld = g->Layers + layer;
            Assert.True(ld->EpochTree.Levels > 0);
            var sinces = new[] { -1, 0, tick - 1, tick - 3, tick, tick + 1, int.MinValue, int.MaxValue };
            var reaches = new[] { 0f, -2f, 0.001f, 0.003f, 0.5f, 1f, 3f, 24f, 64f, 300f };
            fixed (float* xp = xs)
            fixed (float* yp = ys)
            fixed (ulong* wp = words)
            {
                for (var probe = 0; probe < reaches.Length * sinces.Length; probe++)
                {
                    var reach = reaches[probe / sinces.Length];
                    var since = sinces[probe % sinces.Length];
                    Array.Fill(words, ulong.MaxValue);
                    var hits = World.ChangedMask(world, layer, xp, yp, reach, since, count, wp);
                    var expectedHits = 0;
                    for (var i = 0; i < count; i++)
                    {
                        var changed = World.Changed(world, layer, xs[i], ys[i], reach, since);
                        var descent = World.Covers(world, xs[i], ys[i]) &&
                                      MaxQueries.AnyNewerInDisk(g, ld, World.Disk(g, xs[i], ys[i], reach), since);
                        Assert.Equal(descent, changed);
                        Assert.Equal(changed, (words[i >> 6] & (1ul << (i & 63))) != 0);
                        if (changed) expectedHits++;
                    }

                    Assert.Equal(expectedHits, hits);
                    Assert.Equal(0ul, words[^1] >> (count & 63));
                }
            }
        }
        finally
        {
            World.Free(world);
        }
    }
}
