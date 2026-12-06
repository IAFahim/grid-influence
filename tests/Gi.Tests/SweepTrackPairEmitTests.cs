using Xunit;

namespace Gi.Tests;

public sealed class SweepTrackPairEmitTests : IDisposable
{
    private const int Side = 128;

    private readonly byte _grid;
    private readonly byte _layer;
    private readonly byte _stamp;
    private readonly byte _world = World.New();

    public SweepTrackPairEmitTests()
    {
        _stamp = Stamp.Box(_world, 4, 4, 12);
        _grid = Grid.New(_world, 7, 0f, 0f, Side);
        _layer = Layer.New(_world, Layer.Precision.Exact);
    }

    public void Dispose()
    {
        World.Free(_world);
    }

    private static unsafe void AssertFieldMatchesRebuild(byte world, byte grid, byte layer,
        (float X, float Y, sbyte Gain, float Scale)[] live)
    {
        var twin = World.New();
        var twinGrid = Grid.New(twin, 7, 0f, 0f, Side);
        var twinLayer = Layer.New(twin, Layer.Precision.Exact);
        try
        {
            var stamp = Stamp.Box(twin, 4, 4, 12);
            foreach (var source in live)
            {
                var id = World.Place(twin, twinLayer, source.X, source.Y, stamp, source.Gain);
                Assert.NotEqual(default, id);
                if (source.Scale != 1f) World.Scale(twin, id, source.Scale);
            }
            World.Process(twin);

            Assert.Equal(World.Query(twin, twinGrid, twinLayer, 0, 0, Side, Side),
                World.Query(world, grid, layer, 0, 0, Side, Side));
            Assert.Equal(World.LayerHash(twin, twinGrid, twinLayer), World.LayerHash(world, grid, layer));
            for (var tile = 0; tile < (Side / TileBake.TileSize) * (Side / TileBake.TileSize); tile++)
                Assert.Equal(World.TileHash(twin, twinGrid, twinLayer, tile), World.TileHash(world, grid, layer, tile));
            var mine = stackalloc short[Side * Side];
            var theirs = stackalloc short[Side * Side];
            World.QueryRegion(world, grid, layer, 0, 0, Side, Side, mine);
            World.QueryRegion(twin, twinGrid, twinLayer, 0, 0, Side, Side, theirs);
            Assert.True(new Span<short>(mine, Side * Side).SequenceEqual(new Span<short>(theirs, Side * Side)));
        }
        finally
        {
            World.Free(twin);
        }
    }

    [Fact]
    public unsafe void SameTileMoveChargesBothEmissionsAcrossAnIntegerFold()
    {
        var source = World.Place(_world, _layer, 8.25f, 9.75f, _stamp, -3);
        World.Process(_world);

        var data = World.GetContext(_world)->Grids[0].Layers + _layer;
        data->Store.LimitI = 36;
        Assert.Equal(World.WriteStatus.Applied, World.Move(_world, source, 9.5f, 10.25f));
        World.Process(_world);

        Assert.NotEqual(0, data->SummaryOf(0)->CarryI);
        Assert.Equal(36, data->SetOf(0)->BoundI);
        AssertFieldMatchesRebuild(_world, _grid, _layer, [(9.5f, 10.25f, (sbyte)-3, 1f)]);
    }

    [Fact]
    public void CellCrossingBoxMovesMatchAFieldRebuiltFromFinalSources()
    {
        const int count = 96;
        var ids = new World.SourceId[count];
        var xs = new float[count];
        var ys = new float[count];
        for (var i = 0; i < count; i++)
        {
            var col = i % 12;
            var row = i / 12;
            xs[i] = 6f + col * 8 + (row % 2) * 0.5f;
            ys[i] = 6f + row * 8;
            ids[i] = World.Place(_world, _layer, xs[i], ys[i], _stamp, 1);
        }

        World.Process(_world);

        for (var frame = 0; frame < 24; frame++)
        {
            for (var i = 0; i < count; i++)
            {
                xs[i] += 0.5f;
                ys[i] += 0.25f;
                World.Move(_world, ids[i], xs[i], ys[i]);
            }

            World.Process(_world);
        }

        var live = new (float, float, sbyte, float)[count];
        for (var i = 0; i < count; i++) live[i] = (xs[i], ys[i], 1, 1f);
        AssertFieldMatchesRebuild(_world, _grid, _layer, live);
    }

    [Fact]
    public void MixedMovesGainChangesAndRemovalsMatchAFieldRebuild()
    {
        const int count = 120;
        var ids = new World.SourceId[count];
        var xs = new float[count];
        var ys = new float[count];
        var gains = new sbyte[count];
        var scales = new float[count];
        var removed = new bool[count];
        for (var i = 0; i < count; i++)
        {
            var row = i / 15;
            xs[i] = 8f + (i % 15) * 7;
            ys[i] = 8f + row * 7;
            gains[i] = (sbyte)(1 + i % 5);
            scales[i] = 1f;
            ids[i] = World.Place(_world, _layer, xs[i], ys[i], _stamp, gains[i]);
        }

        World.Process(_world);

        for (var frame = 0; frame < 20; frame++)
        {
            for (var i = 0; i < count; i++)
            {
                if (removed[i]) continue;
                xs[i] += 0.5f;
                ys[i] += (i % 3 == 0 ? 0.5f : 0.25f);
                World.Move(_world, ids[i], xs[i], ys[i]);
                if (i % 7 == frame % 7 && frame % 2 == 0)
                {
                    gains[i] = (sbyte)(gains[i] == 5 ? 1 : gains[i] + 1);
                    World.SetGain(_world, ids[i], gains[i]);
                }

                if (i % 5 == frame % 5)
                {
                    scales[i] = frame % 2 == 0 ? 0.75f : 1.5f;
                    World.Scale(_world, ids[i], scales[i]);
                }

                if (i % 11 == frame % 11 && frame % 3 == 0)
                {
                    removed[i] = true;
                    World.Remove(_world, ids[i]);
                }
            }

            World.Process(_world);
        }

        var live = new List<(float, float, sbyte, float)>();
        for (var i = 0; i < count; i++)
            if (!removed[i])
                live.Add((xs[i], ys[i], gains[i], scales[i]));
        AssertFieldMatchesRebuild(_world, _grid, _layer, live.ToArray());
    }

    [Fact]
    public unsafe void SameTileMoveCanFoldBetweenRemovalAndAddition()
    {
        var ld = World.GetContext(_world)->Grids[_grid].Layers + _layer;
        ld->Store.LimitI = 12;
        var mover = World.Place(_world, _layer, 8f, 8f, _stamp, -1);
        World.Process(_world);

        World.Move(_world, mover, 9f, 10f);
        World.Process(_world);

        Assert.NotEqual(0, ld->Store.Cells(*ld->SetOf(0)).Summary->CarryI);
        AssertFieldMatchesRebuild(_world, _grid, _layer, [(9f, 10f, -1, 1f)]);
    }

    [Fact]
    public void ZeroGainMoversAndCrossTileMoversLeaveTheFieldUnchangedOrExact()
    {
        var still = World.Place(_world, _layer, 32f, 32f, _stamp, 3);
        var walker = World.Place(_world, _layer, 60f, 60f, _stamp, 3);
        var muted = World.Place(_world, _layer, 96f, 96f, _stamp, 0);
        World.Process(_world);
        var before = World.Query(_world, _grid, _layer, 0, 0, Side, Side);
        var beforeHash = World.LayerHash(_world, _grid, _layer);

        World.Move(_world, muted, 97.5f, 97.75f);
        World.Process(_world);
        Assert.Equal(before, World.Query(_world, _grid, _layer, 0, 0, Side, Side));

        World.Move(_world, still, 32.5f, 32.25f);
        for (var step = 0; step < 8; step++)
        {
            World.Move(_world, walker, 60.5f + step * 0.5f, 60f);
            World.Process(_world);
        }

        (float, float, sbyte, float)[] live =
        {
            (32.5f, 32.25f, 3, 1f), (60.5f + 7 * 0.5f, 60f, 3, 1f), (97.5f, 97.75f, 0, 1f)
        };
        AssertFieldMatchesRebuild(_world, _grid, _layer, live);
        Assert.NotEqual(beforeHash, World.LayerHash(_world, _grid, _layer));
    }
}
