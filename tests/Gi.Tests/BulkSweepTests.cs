using System.Runtime.Intrinsics;
using Xunit;
using Xunit.Sdk;

namespace Gi.Tests;

public sealed class BulkSweepTests
{
    private const int StreamSeedBase = 2_400_000;

    private static bool HasBulkSweep =>
#if GI_NETSTANDARD
        false;
#else
        Vector256.IsHardwareAccelerated;
#endif

    [Theory]
    [InlineData(0, 700)]
    [InlineData(1, 60)]
    [InlineData(2, 12)]
    public void StreamsMatchTheInterpreterWhenEveryBoxMoveIsBulk(int profile, int streams)
    {
        var chosen = profile == 0 ? StreamProfile.Gate : profile == 1 ? StreamProfile.Kinds : StreamProfile.Heavy;
        for (var i = 0; i < streams; i++)
        {
            var seed = StreamSeedBase + profile * 10_000 + i;
            var setup = StreamGenerator.Generate(seed, (PrecisionMode)(i % (profile == 0 ? 3 : 5)), chosen);
            var mismatch = StreamRunner.TryRun(setup, setup.Commands, bulkFloor: 1);
            if (mismatch != null) throw new XunitException($"seed {seed}: {mismatch.Message}");
        }
    }

    [Theory]
    [InlineData(1L, 0)]
    [InlineData(4_100L, 1)]
    public void FoldedPlanesStayExactWhenEveryBoxMoveIsBulk(long limitI, int variant)
    {
        for (var i = 0; i < 120; i++)
        {
            var seed = StreamSeedBase + 50_000 + variant * 1_000 + i;
            var setup = StreamGenerator.Generate(seed, (PrecisionMode)(i % 3), StreamProfile.Gate);
            var mismatch = StreamRunner.TryRun(setup, setup.Commands, fold: (limitI, 1L << 42), bulkFloor: 1);
            if (mismatch != null) throw new XunitException($"seed {seed}: {mismatch.Message}");
        }
    }

    [Theory]
    [InlineData(8, 256, 1)]
    [InlineData(0, 256, 1)]
    [InlineData(2, 256, 2)]
    [InlineData(8, 200, 2)]
    [InlineData(8, 77, 1)]
    public unsafe void BulkAndSingleSweepsPublishTheSameFieldEveryFrame(int phaseBits, int scale, int grids)
    {
        const int power = 8;
        const int size = 1 << power;
        const int movers = 9_000;
        Assert.True(Layer.Precision.TryCreate(phaseBits, 16, out var precision));
        var bulk = new Crowd(power, precision, movers, scale / 256f, grids, 1);
        var single = new Crowd(power, precision, movers, scale / 256f, grids, int.MaxValue);
        try
        {
            var expected = new short[size * size];
            var actual = new short[size * size];
            var expectedTiles = new int[64];
            var actualTiles = new int[64];
            for (var frame = 0; frame < 24; frame++)
            {
                bulk.Step(frame);
                single.Step(frame);
                Assert.Equal(HasBulkSweep, BulkMoves(bulk.World) != 0);
                Assert.Equal(0, BulkMoves(single.World));
                for (byte grid = 0; grid < grids; grid++)
                for (byte layer = 0; layer < 3; layer++)
                {
                    single.Read(grid, layer, expected);
                    bulk.Read(grid, layer, actual);
                    Assert.True(expected.AsSpan().SequenceEqual(actual), $"frame {frame} grid {grid} layer {layer}");
                    Assert.Equal(World.LayerHash(single.World, grid, layer), World.LayerHash(bulk.World, grid, layer));
                    Assert.True(bulk.BoundsCoverTheirCells(grid, layer), $"frame {frame} grid {grid} layer {layer}");
                    int changed;
                    fixed (int* tiles = expectedTiles) changed = World.ChangedTiles(single.World, grid, layer, tiles);
                    fixed (int* tiles = actualTiles) Assert.Equal(changed, World.ChangedTiles(bulk.World, grid, layer, tiles));
                    Assert.Equal(expectedTiles.AsSpan(0, Math.Min(changed, 64)).ToArray(),
                        actualTiles.AsSpan(0, Math.Min(changed, 64)).ToArray());
                }
            }
        }
        finally
        {
            World.Free(bulk.World);
            World.Free(single.World);
        }
    }

    [Theory]
    [InlineData(4_096, 4, true, false)]
    [InlineData(4_095, 4, false, false)]
    [InlineData(4_096, 16, true, false)]
    [InlineData(4_096, 17, false, false)]
    [InlineData(4_096, 4, true, true)]
    public void OnlyADenseCrowdIsSweptInBulkByDefault(int movers, int side, bool dense, bool restored)
    {
        var chosen = MovedOnce(movers, side, restored, 0);
        var single = MovedOnce(movers, side, restored, int.MaxValue);
        try
        {
            Assert.Equal(dense && HasBulkSweep ? movers : 0, BulkMoves(chosen));
            Assert.Equal(0, BulkMoves(single));
            Assert.Equal(World.LayerHash(single, 0, 0), World.LayerHash(chosen, 0, 0));
        }
        finally
        {
            World.Free(chosen);
            World.Free(single);
        }
    }

    private static byte MovedOnce(int movers, int side, bool restored, int bulkFloor)
    {
        var world = World.New();
        Grid.New(world, 10, 0f, 0f, 1024f);
        var layer = Layer.New(world);
        var box = Stamp.Box(world, 6, 6, 3);
        var ids = new World.SourceId[movers];
        for (var i = 0; i < movers; i++) ids[i] = World.Place(world, layer, At(i % side), At(i / side % side), box, 1);
        World.Process(world);
        if (restored)
        {
            var bytes = new byte[World.SnapshotSize(world)];
            Assert.True(World.TrySnapshot(world, bytes, out var written));
            World.Free(world);
            world = World.New();
            Assert.True(World.TryRestore(world, bytes.AsSpan(0, written)));
        }

        World.ConfigureBulkFloor(world, bulkFloor);
        for (var i = 0; i < movers; i++) World.Move(world, ids[i], At(i % side) + 5f, At(i / side % side) + 2f);
        World.Process(world);
        return world;

        static float At(int tile) => 32f * tile + 28f;
    }

    [Fact]
    public void ACrowdThatReachesMoreTilesThanItsFirstFramePublishesThemAll()
    {
        const int side = 4;
        const int stack = 256;
        const int size = 256;
        var world = World.New();
        try
        {
            Grid.New(world, 8, 0f, 0f, size);
            var layer = Layer.New(world);
            var box = Stamp.Box(world, 4, 4, 1);
            var ids = new World.SourceId[side * side * stack];
            for (var i = 0; i < ids.Length; i++) ids[i] = World.Place(world, layer, At(i % side, 0), At(i / side % side, 0), box, 1);
            World.Process(world);
            for (var step = 7; step <= 14; step += 7)
            {
                for (var i = 0; i < ids.Length; i++)
                    World.Move(world, ids[i], At(i % side, step), At(i / side % side, step));
                World.Process(world);
                Assert.Equal(HasBulkSweep ? ids.Length : 0, BulkMoves(world));
                for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                    Assert.Equal(Covered(x, step) && Covered(y, step) ? stack : 0, World.Query(world, 0, layer, x, y));
            }
        }
        finally
        {
            World.Free(world);
        }

        return;

        static float At(int column, int step) => 30f + 32f * column + step;

        static bool Covered(int cell, int step)
        {
            var offset = cell - 28 - step;
            return offset >= 0 && offset < 32 * side && offset % 32 < 4;
        }
    }

    [Fact]
    public unsafe void AStackMovedOntoAnEmptyTileChargesItsWholeHeight()
    {
        const int height = 300;
        var world = World.New();
        try
        {
            World.ConfigureBulkFloor(world, 1);
            Grid.New(world, 6, 0f, 0f, 64f);
            var layer = Layer.New(world);
            var box = Stamp.Box(world, 4, 4, 10);
            var ids = new World.SourceId[height];
            for (var i = 0; i < height; i++) ids[i] = World.Place(world, layer, 28f, 10f, box, 2);
            World.Process(world);
            for (var i = 0; i < height; i++) World.Move(world, ids[i], 35f, 10f);
            World.Process(world);

            Assert.Equal(height * 20, World.Query(world, 0, layer, 35, 10));
            var set = World.GetContext(world)->Grids->Layers[layer].SetOf(1);
            Assert.True(set->BoundI >= height * 20, $"bound {set->BoundI}");
        }
        finally
        {
            World.Free(world);
        }
    }

    private static unsafe int BulkMoves(byte world) => World.GetContext(world)->Moves.Length;

    private sealed class Crowd
    {
        public readonly byte World;
        private readonly World.SourceId[] _ids;
        private readonly Random _random = new(811);
        private readonly int _size;
        private readonly float[] _xs;
        private readonly float[] _ys;

        public Crowd(int power, Layer.Precision precision, int movers, float scale, int grids, int bulkFloor)
        {
            _size = 1 << power;
            World = Gi.World.New();
            Gi.World.ConfigureBulkFloor(World, bulkFloor);
            Grid.New(World, power, 0f, 0f, _size);
            if (grids > 1) Grid.New(World, power - 1, -8f, 8f, _size);
            var first = Layer.New(World, precision);
            var second = Layer.New(World);
            Layer.Sum(World, first, 1, second, -1);
            byte[] stamps =
            [
                Stamp.Box(World, 8, 8, 16), Stamp.Box(World, 1, 1, 127), Stamp.Box(World, 15, 3, -40),
                Stamp.Box(World, 3, 15, 5), Stamp.Box(World, 24, 24, 2), Stamp.Tent(World, 9, 9, 30)
            ];
            _ids = new World.SourceId[movers];
            _xs = new float[movers];
            _ys = new float[movers];
            for (var i = 0; i < movers; i++)
            {
                _xs[i] = _random.NextSingle() * (_size + 8) - 4;
                _ys[i] = _random.NextSingle() * (_size + 8) - 4;
                var gain = (sbyte)(i % 7 == 0 ? 0 : i % 3 == 0 ? -1 - i % 16 : 1 + i % 16);
                _ids[i] = Gi.World.Place(World, i % 5 == 0 ? second : first, _xs[i], _ys[i], stamps[i % stamps.Length], gain);
                if (i % 4 == 0) Gi.World.Scale(World, _ids[i], scale);
            }

            Gi.World.Process(World);
        }

        public void Step(int frame)
        {
            for (var i = 0; i < _ids.Length; i++)
            {
                if ((i + frame) % 5 == 0) continue;
                var reach = i % 97 == 0 ? 40f : i % 11 == 0 ? 9f : 0.7f;
                _xs[i] = Math.Clamp(_xs[i] + (_random.NextSingle() * 2f - 1f) * reach, -4f, _size + 4f);
                _ys[i] = Math.Clamp(_ys[i] + (_random.NextSingle() * 2f - 1f) * reach, -4f, _size + 4f);
                Gi.World.Move(World, _ids[i], _xs[i], _ys[i]);
                if (i % 501 == frame) Gi.World.SetGain(World, _ids[i], (sbyte)(frame % 16 - 8));
                if (i % 503 == frame) Gi.World.Turn(World, _ids[i], frame * 15f);
            }

            Gi.World.Process(World);
        }

        public unsafe bool BoundsCoverTheirCells(byte grid, byte layer)
        {
            var g = Gi.World.GetContext(World)->Grids + grid;
            var data = g->Layers + layer;
            if (data->Derived != 0) return true;
            for (var tile = 0; tile < g->TileCount; tile++)
            {
                var set = data->SetOf(tile);
                if (set == null) continue;
                var cells = data->Store.Cells(*set).I;
                for (var i = 0; i < Gi.World.Cells; i++)
                    if (Math.Abs((long)cells[i]) > set->BoundI)
                        return false;
            }

            return true;
        }

        public unsafe void Read(byte grid, byte layer, short[] cells)
        {
            fixed (short* target = cells) Gi.World.QueryRegion(World, grid, layer, 0, 0, _size, _size, target);
        }
    }
}
