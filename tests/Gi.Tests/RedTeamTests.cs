using Xunit;

namespace Gi.Tests;

public unsafe class RedTeamTests
{
    [Fact]
    public void RewoundPlaceIdStaysStaleAfterTheRevivedSourceIsRemoved()
    {
        var world = World.New();
        var stamp = Stamp.Box(2, 2, 10);
        try
        {
            Grid.New(world, 5, 0f, 0f, 32f);
            var layer = Layer.New(world);
            var survivor = World.Place(world, layer, 8f, 8f, stamp, 1);
            World.Process(world);

            World.Record(world);
            World.Remove(world, survivor);
            var rolledBack = World.Place(world, layer, 20f, 20f, stamp, 1);
            World.Process(world);
            World.Rewind(world);
            World.Process(world);

            World.Remove(world, survivor);
            var fresh = World.Place(world, layer, 24f, 24f, stamp, 1);
            World.Process(world);

            Assert.NotEqual(rolledBack, fresh);
            Assert.Equal(World.WriteStatus.StaleSource, World.Remove(world, rolledBack));
        }
        finally
        {
            World.Free(world);
            Stamp.Free(stamp);
        }
    }

    [Fact]
    public void RestoredWorldIssuesTheSameIdsAsTheWorldItWasCapturedFrom()
    {
        var a = World.New();
        var b = World.New();
        var stamp = Stamp.Box(3, 3, 20);
        try
        {
            Grid.New(a, 5, 0f, 0f, 32f);
            var layer = Layer.New(a);
            var ids = new List<World.SourceId>();
            for (var i = 0; i < 6; i++) ids.Add(World.Place(a, layer, 4f + i * 4, 16f, stamp, 5));
            foreach (var index in new[] { 4, 1, 3, 2 }) World.Remove(a, ids[index]);
            World.Process(a);

            var buffer = new byte[World.SnapshotSize(a)];
            Assert.True(World.TrySnapshot(a, buffer, out _));
            Assert.True(World.TryRestore(b, buffer));

            for (var i = 0; i < 5; i++)
            {
                var placedInSource = World.Place(a, layer, 8f, 8f, stamp, 5);
                var placedInRestored = World.Place(b, layer, 8f, 8f, stamp, 5);
                Assert.Equal(placedInSource, placedInRestored);
            }
        }
        finally
        {
            World.Free(a);
            World.Free(b);
            Stamp.Free(stamp);
        }
    }

    [Fact]
    public void PreClearIdStaysStaleInAWorldRestoredFromAClearedSnapshot()
    {
        var a = World.New();
        var b = World.New();
        var stamp = Stamp.Box(2, 2, 10);
        try
        {
            var grid = Grid.New(a, 5, 0f, 0f, 32f);
            var layer = Layer.New(a);
            var beforeClear = World.Place(a, layer, 8f, 8f, stamp, 1);
            World.Process(a);
            World.Clear(a);
            World.Process(a);

            var buffer = new byte[World.SnapshotSize(a)];
            Assert.True(World.TrySnapshot(a, buffer, out _));
            Assert.True(World.TryRestore(b, buffer));

            var placedInSource = World.Place(a, layer, 20f, 20f, stamp, 1);
            var placedInRestored = World.Place(b, layer, 20f, 20f, stamp, 1);
            World.Process(b);

            Assert.NotEqual(beforeClear, placedInRestored);
            Assert.Equal(placedInSource, placedInRestored);
            Assert.Equal(World.WriteStatus.StaleSource, World.Remove(b, beforeClear));
            World.Process(b);
            Assert.Equal(10, World.QueryAt(b, grid, layer, 20f, 20f));
        }
        finally
        {
            World.Free(a);
            World.Free(b);
            Stamp.Free(stamp);
        }
    }

    [Fact]
    public void PendingCellSplatKeepsItsStampShapeWhenTheIdIsFreedAndRebaked()
    {
        var world = World.New();
        var small = Stamp.Box(2, 2, 10);
        byte big = 0;
        var smallFreed = false;
        try
        {
            var grid = Grid.New(world, 6, 0f, 0f, 64f);
            var layer = Layer.New(world, Layer.Residency.Transient, Layer.Precision.Cell);
            Assert.Equal(1, World.Splat(world, layer, new[] { 20f }, new[] { 20f }, small, 1));
            smallFreed = Stamp.Free(small);
            big = Stamp.Box(20, 20, 50);
            World.Process(world);

            Assert.Equal(40, World.Query(world, grid, layer, 0, 0, 64, 64));
            Assert.Equal(10, World.QueryAt(world, grid, layer, 20f, 20f));
        }
        finally
        {
            World.Free(world);
            Stamp.Free(big);
            if (!smallFreed) Stamp.Free(small);
        }
    }

    [Fact]
    public void GridAddedAfterASourceHoldsWhatItWouldHoldIfItExistedFirst()
    {
        var placeFirst = World.New();
        var gridFirst = World.New();
        var stamp = Stamp.Box(200, 200, 100);
        try
        {
            Grid.New(placeFirst, 9, 0f, 0f, 512f);
            Grid.New(gridFirst, 9, 0f, 0f, 512f);
            var layerA = Layer.New(placeFirst);
            var layerB = Layer.New(gridFirst);
            Grid.New(gridFirst, 9, 192f, 192f, 128f);

            World.Place(placeFirst, layerA, 256f, 256f, stamp, 1);
            World.Place(gridFirst, layerB, 256f, 256f, stamp, 1);
            try
            {
                Grid.New(placeFirst, 9, 192f, 192f, 128f);
            }
            catch (InvalidOperationException)
            {
                return;
            }

            World.Process(placeFirst);
            World.Process(gridFirst);

            for (byte grid = 0; grid < 2; grid++)
                Assert.Equal(
                    World.Query(gridFirst, grid, layerB, 0, 0, 512, 512),
                    World.Query(placeFirst, grid, layerA, 0, 0, 512, 512));
        }
        finally
        {
            World.Free(placeFirst);
            World.Free(gridFirst);
            Stamp.Free(stamp);
        }
    }

    [Fact]
    public void TentOnAGridAddedLaterIsSensedWhereTheCoarseGridSeesIt()
    {
        var world = World.New();
        var tent = Stamp.Tent(200, 200, 100);
        try
        {
            var coarse = Grid.New(world, 8, 0f, 0f, 256f);
            var layer = Layer.New(world);
            Assert.NotEqual(default, World.Place(world, layer, 128f, 128f, tent, 1));
            try
            {
                Grid.New(world, 14, 120f, 120f, 16f);
            }
            catch (InvalidOperationException)
            {
                return;
            }

            World.Process(world);

            var coarseValue = World.QueryAt(world, coarse, layer, 128f, 128f);
            Assert.True(World.TrySense(world, layer, 128f, 128f, out var sensed));
            Assert.Equal(99, coarseValue);
            Assert.InRange(sensed, 90, 100);
        }
        finally
        {
            World.Free(world);
            Stamp.Free(tent);
        }
    }
}
