using Xunit;

namespace Gi.Tests;

public unsafe class EpochWindowTests
{
    private const int Window = 1 << 30;
    private const int Period = World.EpochSweepPeriod;
    private const int History = World.EpochHistory;

    [Theory]
    [InlineData(5)]
    [InlineData(9)]
    public void RestoreKeepsAOneTickChangeAcrossSignedRollover(int log2)
    {
        var a = World.New();
        var b = World.New();
        var stamp = Stamp.Box(a, 1, 1, 40);
        try
        {
            Grid.New(a, log2, 0f, 0f, 1 << log2);
            var layer = Layer.New(a);
            World.GetContext(a)->Tick = int.MaxValue - 1;
            var id = World.Place(a, layer, 16f, 16f, stamp, 4);
            World.Process(a);
            World.SetGain(a, id, 6);
            World.Process(a);
            Assert.Equal(int.MinValue, World.Tick(a));

            var buffer = Snapshot(a);
            Assert.True(World.TryRestore(b, buffer));
            Assert.Equal(World.LayerHash(a, 0, layer), World.LayerHash(b, 0, layer));
            Assert.Equal(buffer, Snapshot(b));

            foreach (var world in new[] { a, b })
            {
                AssertChanged(world, layer, int.MaxValue, true);
                AssertChanged(world, layer, int.MaxValue - 1, true);
                AssertChanged(world, layer, int.MinValue, false);
            }
        }
        finally
        {
            World.Free(a);
            World.Free(b);
        }
    }

    [Theory]
    [InlineData(5, 16f)]
    [InlineData(9, 16f)]
    [InlineData(9, 500f)]
    public void FirstChangeAtSignedRolloverReachesTheTree(int log2, float x)
    {
        var a = World.New();
        var b = World.New();
        var stamp = Stamp.Box(a, 1, 1, 40);
        try
        {
            Grid.New(a, log2, 0f, 0f, 1 << log2);
            var layer = Layer.New(a);
            World.GetContext(a)->Tick = int.MaxValue;
            World.Place(a, layer, x, x, stamp, 4);
            World.Process(a);
            Assert.Equal(int.MinValue, World.Tick(a));

            AssertChanged(a, layer, int.MaxValue, true, x);
            AssertChanged(a, layer, int.MinValue, false, x);

            Assert.True(World.TryRestore(b, Snapshot(a)));
            AssertChanged(b, layer, int.MaxValue, true, x);
            AssertChanged(b, layer, int.MinValue, false, x);
        }
        finally
        {
            World.Free(a);
            World.Free(b);
        }
    }

    [Theory]
    [InlineData(-Window)]
    [InlineData(Window)]
    [InlineData(int.MinValue)]
    public void NeverChangedTilesStayQuietAcrossEveryWindowStart(int start)
    {
        var a = World.New();
        var b = World.New();
        var stamp = Stamp.Box(a, 1, 1, 40);
        try
        {
            Grid.New(a, 9, 0f, 0f, 512f);
            var layer = Layer.New(a);
            World.GetContext(a)->Tick = start - 3;
            var id = World.Place(a, layer, 16f, 16f, stamp, 4);
            World.Process(a);
            for (var i = 0; i < 4; i++) World.Process(a);
            World.SetGain(a, id, 6);
            World.Process(a);
            var tick = World.Tick(a);
            Assert.Equal(start + 3, tick);

            Assert.True(World.TryRestore(b, Snapshot(a)));
            foreach (var world in new[] { a, b })
            {
                Assert.Equal(1, ChangedTileCount(world, layer, tick - 1));
                Assert.Equal(1, ChangedTileCount(world, layer, tick - 6));
                Assert.Equal(0, ChangedTileCount(world, layer, tick));
                AssertChanged(world, layer, tick - 1, false, 500f);
                AssertChanged(world, layer, tick - 1, true);
            }
        }
        finally
        {
            World.Free(a);
            World.Free(b);
        }
    }

    [Fact]
    public void LayerFirstTouchedAfterHalfRangeReportsOnlyItsOwnChanges()
    {
        var a = World.New();
        var b = World.New();
        var stamp = Stamp.Box(a, 1, 1, 40);
        try
        {
            Grid.New(a, 9, 0f, 0f, 512f);
            var first = Layer.New(a);
            var late = Layer.New(a);
            World.GetContext(a)->Tick = -Window - 1;
            World.Place(a, first, 16f, 16f, stamp, 4);
            World.Process(a);
            World.Process(a);
            World.Place(a, late, 500f, 500f, stamp, 4);
            World.Process(a);
            var tick = World.Tick(a);

            Assert.True(World.TryRestore(b, Snapshot(a)));
            foreach (var world in new[] { a, b })
            {
                Assert.Equal(1, ChangedTileCount(world, late, tick - 1));
                Assert.Equal(0, ChangedTileCount(world, first, tick - 1));
                AssertChanged(world, late, tick - 1, true, 500f);
                AssertChanged(world, late, tick - 1, false);
            }
        }
        finally
        {
            World.Free(a);
            World.Free(b);
        }
    }

    [Fact]
    public void RestoreRepairsEpochsOlderThanTheWindow()
    {
        var a = World.New();
        var b = World.New();
        var c = World.New();
        var stamp = Stamp.Box(a, 1, 1, 40);
        try
        {
            Grid.New(a, 9, 0f, 0f, 512f);
            var layer = Layer.New(a);
            World.GetContext(a)->Tick = -1000;
            var id = World.Place(a, layer, 16f, 16f, stamp, 4);
            World.Process(a);
            World.SetGain(a, id, 6);
            World.Process(a);
            var tick = World.Tick(a);

            Assert.True(World.TryRestore(b, Snapshot(a)));
            Assert.Equal(1, ChangedTileCount(b, layer, tick - 1));
            Assert.Equal(1, ChangedTileCount(b, layer, tick - 2));
            Assert.Equal(World.LayerHash(a, 0, layer), World.LayerHash(b, 0, layer));

            var repaired = Snapshot(b);
            Assert.True(World.TryRestore(c, repaired));
            Assert.Equal(repaired, Snapshot(c));
        }
        finally
        {
            World.Free(a);
            World.Free(b);
            World.Free(c);
        }
    }

    [Theory]
    [InlineData(5, 1)]
    [InlineData(33, 2)]
    [InlineData(130, 3)]
    public void RebuiltTreeCollectsExactlyTheNewerLeaves(int side, int seed)
    {
        var rng = new Random(seed);
        var epochs = new int[side * side];
        var buffer = new int[epochs.Length];
        var g = new GridCtx { TilesPerSide = side, TileCount = side * side };
        var ld = default(LayerData);
        try
        {
            ld.EpochTree.Ensure(side);
            fixed (int* p = epochs)
            {
                ld.Epochs = p;
                foreach (var anchor in new[] { 7, Window, int.MinValue, int.MinValue + 3, -Window + 9, 0, Period - 1 })
                {
                    var floor = World.EpochClampAt(anchor);
                    var span = anchor - floor;
                    for (var i = 0; i < epochs.Length; i++) epochs[i] = floor + (int)(rng.NextInt64(span + 1L));
                    World.RebuildEpochTree(&g, &ld);
                    for (var probe = 0; probe < 12; probe++)
                    {
                        var since = floor + (int)rng.NextInt64(span + 1L);
                        var expected = new List<int>();
                        for (var i = 0; i < epochs.Length; i++)
                            if (epochs[i] - since > 0)
                                expected.Add(i);

                        Assert.Equal(expected, Collect(ld.EpochTree, side, since, buffer));
                    }
                }
            }
        }
        finally
        {
            ld.EpochTree.Reset();
        }
    }

    [Fact]
    public void ClampKeepsTheDocumentedHistoryAndFillFollowsTheWrap()
    {
        Assert.Equal(-History, World.EpochClampAt(0));
        Assert.Equal(-History, World.EpochClampAt(Period - 1));
        Assert.Equal(Period - History, World.EpochClampAt(Period));
        Assert.Equal(0, World.EpochFillAt(0, false));
        Assert.Equal(0, World.EpochFillAt(History, false));
        Assert.Equal(-History, World.EpochFillAt(0, true));
        Assert.Equal(World.EpochClampAt(History), World.EpochFillAt(History, true));
        Assert.NotEqual(0, World.EpochClampAt(History));
        Assert.Equal(1, World.EpochFillAt(History + 1, false));
        Assert.Equal(unchecked(int.MinValue - History), World.EpochFillAt(int.MinValue, false));
        Assert.Equal(World.EpochClampAt(-1), World.EpochFillAt(-1, false));
        for (var tick = -2; tick <= Period + 2; tick++)
        {
            var oldest = World.EpochClampAt(tick);
            Assert.True((uint)(tick + 1 - oldest) <= int.MaxValue);
            Assert.True((uint)(tick - oldest) >= History);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IdleWrapToZeroKeepsAnOldChangeOld(bool changeOnWrapTick)
    {
        var a = World.New();
        var b = World.New();
        var stamp = Stamp.Box(a, 1, 1, 40);
        try
        {
            World.GetContext(a)->Tick = -4;
            Grid.New(a, 9, 0f, 0f, 512f);
            var layer = Layer.New(a);
            var near = World.Place(a, layer, 16f, 16f, stamp, 4);
            World.Process(a);
            World.SetGain(a, near, 6);
            World.Process(a);
            Assert.Equal(-2, World.Tick(a));
            World.Process(a);
            if (changeOnWrapTick) World.Place(a, layer, 500f, 500f, stamp, 4);
            World.Process(a);
            Assert.Equal(0, World.Tick(a));

            Assert.True(World.TryRestore(b, Snapshot(a)));
            foreach (var world in new[] { a, b })
            {
                Assert.Equal(changeOnWrapTick ? 1 : 0, ChangedTileCount(world, layer, -1));
                Assert.Equal(changeOnWrapTick ? 2 : 1, ChangedTileCount(world, layer, -3));
                AssertChanged(world, layer, -1, false);
                AssertChanged(world, layer, -3, true);
                AssertChanged(world, layer, -1, changeOnWrapTick, 500f);
            }
        }
        finally
        {
            World.Free(a);
            World.Free(b);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void LayerFirstUsedJustAfterTheWrapReportsOnlyItsFirstStamp(int firstUse)
    {
        var a = World.New();
        var b = World.New();
        var stamp = Stamp.Box(a, 1, 1, 40);
        try
        {
            World.GetContext(a)->Tick = -4;
            Grid.New(a, 9, 0f, 0f, 512f);
            var busy = Layer.New(a);
            var late = Layer.New(a);
            World.Place(a, busy, 16f, 16f, stamp, 4);
            World.Process(a);
            while (World.Tick(a) + 1 != firstUse) World.Process(a);
            World.Place(a, late, 16f, 16f, stamp, 4);
            World.Process(a);
            Assert.Equal(firstUse, World.Tick(a));

            Assert.True(World.TryRestore(b, Snapshot(a)));
            foreach (var world in new[] { a, b })
            {
                Assert.Equal(1, ChangedTileCount(world, late, -1));
                Assert.Equal(1, ChangedTileCount(world, late, firstUse - 1));
                Assert.Equal(0, ChangedTileCount(world, late, firstUse));
                AssertChanged(world, late, -1, true);
                AssertChanged(world, late, -1, false, 500f);
                AssertChanged(world, late, firstUse, false);
            }
        }
        finally
        {
            World.Free(a);
            World.Free(b);
        }
    }

    [Fact]
    public void RestoreBetweenTheWrapAndFirstUseKeepsTheLateLayerExact()
    {
        var a = World.New();
        var b = World.New();
        var stamp = Stamp.Box(a, 1, 1, 40);
        try
        {
            World.GetContext(a)->Tick = -4;
            Grid.New(a, 9, 0f, 0f, 512f);
            var busy = Layer.New(a);
            var late = Layer.New(a);
            World.Place(a, busy, 16f, 16f, stamp, 4);
            while (World.Tick(a) != 0) World.Process(a);

            Assert.True(World.TryRestore(b, Snapshot(a)));
            foreach (var world in new[] { a, b })
            {
                World.Place(world, late, 16f, 16f, stamp, 4);
                World.Process(world);
                Assert.Equal(1, World.Tick(world));
                Assert.Equal(1, ChangedTileCount(world, late, -1));
                AssertChanged(world, late, -1, false, 500f);
            }
        }
        finally
        {
            World.Free(a);
            World.Free(b);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void RestoreOfAnUntouchedWrappedWorldKeepsTheWrap(int captureAt)
    {
        var a = World.New();
        var b = World.New();
        var stamp = Stamp.Box(a, 1, 1, 40);
        try
        {
            World.GetContext(a)->Tick = -4;
            Grid.New(a, 9, 0f, 0f, 512f);
            var layer = Layer.New(a);
            while (World.Tick(a) != captureAt) World.Process(a);

            var buffer = Snapshot(a);
            Assert.True(World.TryRestore(b, buffer));
            Assert.True(World.GetContext(b)->EpochZeroUsed);
            foreach (var world in new[] { a, b })
            {
                World.Place(world, layer, 16f, 16f, stamp, 4);
                World.Process(world);
                Assert.Equal(1, ChangedTileCount(world, layer, -1));
                AssertChanged(world, layer, -1, false, 500f);
            }

            var c = World.New();
            try
            {
                Assert.True(World.TryRestore(c, Snapshot(b)));
                Assert.True(World.GetContext(c)->EpochZeroUsed);
                Assert.Equal(Snapshot(b), Snapshot(c));
            }
            finally
            {
                World.Free(c);
            }
        }
        finally
        {
            World.Free(a);
            World.Free(b);
        }
    }

    [Fact]
    public void RestoreKeepsTheWrapWhenNoNegativeEpochSurvives()
    {
        var a = World.New();
        var b = World.New();
        var stamp = Stamp.Box(a, 1, 1, 40);
        try
        {
            World.GetContext(a)->Tick = -4;
            Grid.New(a, 5, 0f, 0f, 32f);
            var layer = Layer.New(a);
            var id = World.Place(a, layer, 16f, 16f, stamp, 4);
            while (World.Tick(a) != -1) World.Process(a);
            World.SetGain(a, id, 6);
            World.Process(a);
            Assert.Equal(0, World.Tick(a));

            Assert.True(World.TryRestore(b, Snapshot(a)));
            Assert.True(World.GetContext(b)->EpochZeroUsed);
            Assert.Equal(1, ChangedTileCount(b, layer, -1));
        }
        finally
        {
            World.Free(a);
            World.Free(b);
        }
    }

    [Fact]
    public void FreshWorldStillCountsUnchangedTilesAsChangedAtTickZero()
    {
        var a = World.New();
        var b = World.New();
        var stamp = Stamp.Box(a, 1, 1, 40);
        try
        {
            Grid.New(a, 9, 0f, 0f, 512f);
            var layer = Layer.New(a);
            World.Place(a, layer, 16f, 16f, stamp, 4);
            World.Process(a);
            var expected = ChangedTileCount(a, layer, -1);
            Assert.True(expected > 1);

            Assert.True(World.TryRestore(b, Snapshot(a)));
            Assert.False(World.GetContext(b)->EpochZeroUsed);
            Assert.Equal(expected, ChangedTileCount(b, layer, -1));
            Assert.Equal(1, ChangedTileCount(b, layer, 0));
            AssertChanged(b, layer, -1, true, 500f);
        }
        finally
        {
            World.Free(a);
            World.Free(b);
        }
    }

    [Fact]
    public void HistoryInsideTheDocumentedRangeStaysExact()
    {
        var a = World.New();
        var stamp = Stamp.Box(a, 1, 1, 40);
        try
        {
            Grid.New(a, 9, 0f, 0f, 512f);
            var layer = Layer.New(a);
            World.Place(a, layer, 16f, 16f, stamp, 4);
            World.Process(a);
            World.GetContext(a)->Tick = Window - 2;
            World.Place(a, layer, 500f, 500f, stamp, 4);
            World.Process(a);
            World.Process(a);
            World.Process(a);
            Assert.Equal(Window + 1, World.Tick(a));

            Assert.Equal(1, ChangedTileCount(a, layer, 1));
            Assert.Equal(2, ChangedTileCount(a, layer, 0));
            AssertChanged(a, layer, 1, false);
        }
        finally
        {
            World.Free(a);
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(11)]
    public void PageFreeChangesSurviveRecapture(int tick)
    {
        var a = World.New();
        var b = World.New();
        var c = World.New();
        try
        {
            World.GetContext(a)->Tick = tick - 1;
            var grid = Grid.New(a, 9, 0f, 0f, 512f);
            var layer = Layer.New(a);
            var stamp = Stamp.Box(a, 1, 1, 40);
            World.Place(a, layer, 16f, 16f, stamp, 4);
            World.Process(a);
            World.Clear(a);

            var captured = Snapshot(a);
            Assert.True(World.TryRestore(b, captured));
            var recaptured = Snapshot(b);
            Assert.True(World.TryRestore(c, recaptured));
            foreach (var world in new[] { a, b, c })
            {
                Assert.Equal(1, World.ChangedTiles(world, grid, layer, tick, null));
                AssertChanged(world, layer, tick, true);
                AssertChanged(world, layer, tick, false, 500f);
            }
            Assert.Equal(captured, recaptured);
            Assert.Equal(recaptured, Snapshot(c));
        }
        finally
        {
            World.Free(a);
            World.Free(b);
            World.Free(c);
        }
    }

    [Fact]
    public void ZeroLayerSnapshotKeepsTheWrapForFirstUse()
    {
        var a = World.New();
        var b = World.New();
        try
        {
            World.GetContext(a)->Tick = -1;
            var grid = Grid.New(a, 9, 0f, 0f, 512f);
            World.Process(a);
            Assert.Equal(0, World.Tick(a));

            var captured = Snapshot(a);
            Assert.True(World.TryRestore(b, captured));
            Assert.Equal(captured, Snapshot(b));
            foreach (var world in new[] { a, b })
            {
                var layer = Layer.New(world);
                var stamp = Stamp.Box(world, 1, 1, 40);
                World.Place(world, layer, 16f, 16f, stamp, 4);
                World.Process(world);

                Assert.Equal(1, World.ChangedTiles(world, grid, layer, -1, null));
                AssertChanged(world, layer, -1, true);
                AssertChanged(world, layer, -1, false, 500f);
            }
        }
        finally
        {
            World.Free(a);
            World.Free(b);
        }
    }

    [Fact]
    public void LegacyV4RecipeFlagStillRestoresTheWrap()
    {
        var a = World.New();
        var b = World.New();
        try
        {
            var grid = Grid.New(a, 9, 0f, 0f, 512f);
            var layer = Layer.New(a);
            var stamp = Stamp.Box(a, 1, 1, 40);
            var captured = Snapshot(a);
            Assert.Equal(4, captured[4]);
            captured[39] = 1;

            Assert.True(World.TryRestore(b, captured));
            World.Place(b, layer, 16f, 16f, stamp, 4);
            World.Process(b);
            Assert.Equal(1, World.ChangedTiles(b, grid, layer, -1, null));
            AssertChanged(b, layer, -1, false, 500f);
        }
        finally
        {
            World.Free(a);
            World.Free(b);
        }
    }

    [Fact]
    public void SignedMarkRolloverSnapshotsRestoreAndResume()
    {
        var a = World.New();
        var b = World.New();
        try
        {
            var context = World.GetContext(a);
            context->Tick = int.MaxValue - 1;
            context->MarkEpoch = int.MaxValue;
            var grid = Grid.New(a, 9, 0f, 0f, 512f);
            var layer = Layer.New(a);
            var stamp = Stamp.Box(a, 1, 1, 40);
            var source = World.Place(a, layer, 16f, 16f, stamp, 4);
            World.Process(a);
            Assert.Equal(int.MaxValue, World.Tick(a));
            Assert.Equal(int.MinValue, context->MarkEpoch);

            var captured = Snapshot(a);
            Assert.True(World.TryRestore(b, captured));
            Assert.Equal(captured, Snapshot(b));
            foreach (var world in new[] { a, b })
            {
                World.SetGain(world, source, 6);
                World.Process(world);
                Assert.Equal(int.MinValue, World.Tick(world));
                Assert.Equal(60, World.Query(world, grid, layer, 16, 16));
                Assert.Equal(1, World.ChangedTiles(world, grid, layer, int.MaxValue, null));
            }
            Assert.Equal(Snapshot(a), Snapshot(b));
        }
        finally
        {
            World.Free(a);
            World.Free(b);
        }
    }

    [Fact]
    public void MarkCounterSkipsZeroAndDiscardsStaleMarks()
    {
        var world = World.New();
        try
        {
            var grid = Grid.New(world, 5, 0f, 0f, 32f);
            var layer = Layer.New(world);
            var stamp = Stamp.Box(world, 1, 1, 40);
            var source = World.Place(world, layer, 16f, 16f, stamp, 4);
            World.Process(world);
            var context = World.GetContext(world);
            context->MarkEpoch = -1;
            World.Process(world);
            Assert.Equal(1, context->MarkEpoch);

            World.SetGain(world, source, 6);
            World.Process(world);
            Assert.Equal(60, World.Query(world, grid, layer, 16, 16));

            context->MarkEpoch = -1;
            World.Clear(world);
            Assert.Equal(1, context->MarkEpoch);
            World.Place(world, layer, 16f, 16f, stamp, 3);
            World.Process(world);
            Assert.Equal(30, World.Query(world, grid, layer, 16, 16));
        }
        finally
        {
            World.Free(world);
        }
    }

    [Fact]
    public void FirstClampKeepsAMaximumGridSnapshotSparse()
    {
        var a = World.New();
        var b = World.New();
        try
        {
            const int firstSweep = int.MaxValue & -Period;
            const int size = 1 << ValidationRules.MaxPower;
            var grid = Grid.New(a, ValidationRules.MaxPower, 0f, 0f, size);
            var layer = Layer.New(a);
            var stamp = Stamp.Box(a, 1, 1, 40);
            World.GetContext(a)->Tick = firstSweep - 2;
            World.Place(a, layer, 16f, 16f, stamp, 4);
            World.Process(a);
            var originalSize = World.SnapshotSize(a);

            World.Process(a);
            var captured = Snapshot(a);
            Assert.InRange(captured.Length, 1, originalSize + 8);
            Assert.True(World.TryRestore(b, captured));
            Assert.Equal(captured, Snapshot(b));
            foreach (var world in new[] { a, b })
            {
                Assert.Equal(1, World.ChangedTiles(world, grid, layer, firstSweep - 2, null));
                AssertChanged(world, layer, firstSweep - 2, true);
                AssertChanged(world, layer, firstSweep - 2, false, size - 12f);
            }
        }
        finally
        {
            World.Free(a);
            World.Free(b);
        }
    }

    [Fact]
    public void ClearIsVisibleAtTheOldestSupportedSince()
    {
        var world = World.New();
        try
        {
            var grid = Grid.New(world, 9, 0f, 0f, 512f);
            var layer = Layer.New(world);
            var stamp = Stamp.Box(world, 1, 1, 40);
            World.Place(world, layer, 16f, 16f, stamp, 4);
            World.Process(world);
            var tick = World.Tick(world);
            World.Clear(world);

            AssertChanged(world, layer, tick - int.MaxValue, true);
            Assert.Equal(256, World.ChangedTiles(world, grid, layer, tick - int.MaxValue, null));
            Assert.Equal(1, World.ChangedTiles(world, grid, layer, tick, null));
            Assert.Equal(0, World.ChangedTiles(world, grid, layer, tick + 1, null));
            AssertChanged(world, layer, tick, false, 500f);
        }
        finally
        {
            World.Free(world);
        }
    }

    private static List<int> Collect(in Pyramid<int, EpochMaxOp> tree, int side, int since, int[] buffer)
    {
        var count = 0;
        fixed (int* p = buffer) Walk(tree, side, tree.Levels - 1, 0, 0, since, p, ref count);
        var found = new List<int>(buffer.AsSpan(0, count).ToArray());
        found.Sort();
        return found;
    }

    private static void Walk(in Pyramid<int, EpochMaxOp> tree, int side, int level, int nodeX, int nodeY, int since,
        int* destination, ref int count)
    {
        var node = tree.Node(level, nodeX, nodeY);
        var childSide = tree.ChildSide(level, side);
        var vx = Math.Min(8, childSide - (nodeX << 3));
        var vy = Math.Min(8, childSide - (nodeY << 3));
        for (var cy = 0; cy < vy; cy++)
        for (var cx = 0; cx < vx; cx++)
        {
            if (node[cy * 8 + cx] - since <= 0) continue;
            var childX = (nodeX << 3) + cx;
            var childY = (nodeY << 3) + cy;
            if (level != 0) Walk(tree, side, level - 1, childX, childY, since, destination, ref count);
            else destination[count++] = childY * side + childX;
        }
    }

    private static void AssertChanged(byte world, byte layer, int since, bool expected, float at = 16f)
    {
        Assert.Equal(expected, World.Changed(world, layer, at, at, 4f, since));

        var xs = stackalloc float[1];
        var ys = stackalloc float[1];
        var words = stackalloc ulong[1];
        xs[0] = at;
        ys[0] = at;
        words[0] = 0;
        World.ChangedMask(world, layer, xs, ys, 4f, since, 1, words);
        Assert.Equal(expected ? 1UL : 0UL, words[0] & 1);
    }

    private static int ChangedTileCount(byte world, byte layer, int since)
    {
        var tiles = stackalloc int[256];
        return World.ChangedTiles(world, 0, layer, since, tiles);
    }

    private static byte[] Snapshot(byte world)
    {
        var buffer = new byte[World.SnapshotSize(world)];
        Assert.True(World.TrySnapshot(world, buffer, out var written));
        Assert.Equal(buffer.Length, written);
        return buffer;
    }
}
