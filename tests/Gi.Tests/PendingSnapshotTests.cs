using Xunit;

namespace Gi.Tests;

public unsafe class PendingSnapshotTests
{
    [Fact]
    public void RewindWithoutRecordingCancelsPendingMutations()
    {
        var w = World.New();
        var rw = new ReferenceWorld(w);
        var stamp = Stamp.Box(w, 4, 4, 60);
        try
        {
            var g = Grid.New(w, 6, 0f, 0f, 64f);
            Assert.Equal(g, rw.AddGrid(6, 0f, 0f, 64f));
            var l = Layer.New(w, Layer.Precision.Exact);
            Assert.Equal(l, rw.AddLayer(Layer.Precision.Exact));

            var id = World.Place(w, l, 20.5f, 20.5f, stamp, 2);
            Assert.Equal(rw.Place(l, 20.5f, 20.5f, stamp, 2), id);
            World.Process(w);
            rw.Process();

            World.Move(w, id, 40.25f, 12.75f);
            rw.Move(id, 40.25f, 12.75f);
            World.SetGain(w, id, -3);
            rw.SetGain(id, -3);
            World.Rewind(w);
            rw.Rewind();
            World.Process(w);
            rw.Process();

            Compare(w, rw, g, l);
            Assert.Equal(rw.QueryAt(g, l, 20.5f, 20.5f), World.QueryAt(w, g, l, 20.5f, 20.5f));
            Assert.NotEqual(0, World.QueryAt(w, g, l, 20.5f, 20.5f));
            Assert.Equal(0, World.QueryAt(w, g, l, 40.25f, 12.75f));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public void RewindRestoresMutationsMadeBeforeRecord()
    {
        var w = World.New();
        var rw = new ReferenceWorld(w);
        var stamp = Stamp.Box(w, 4, 4, 60);
        try
        {
            var g = Grid.New(w, 6, 0f, 0f, 64f);
            Assert.Equal(g, rw.AddGrid(6, 0f, 0f, 64f));
            var l = Layer.New(w, Layer.Precision.Exact);
            Assert.Equal(l, rw.AddLayer(Layer.Precision.Exact));

            var id = World.Place(w, l, 20.5f, 20.5f, stamp, 2);
            Assert.Equal(rw.Place(l, 20.5f, 20.5f, stamp, 2), id);
            World.Process(w);
            rw.Process();

            World.Move(w, id, 40.25f, 12.75f);
            rw.Move(id, 40.25f, 12.75f);
            World.Record(w);
            rw.Record();
            World.Process(w);
            rw.Process();
            World.Move(w, id, 50.5f, 50.5f);
            rw.Move(id, 50.5f, 50.5f);
            World.Process(w);
            rw.Process();
            Compare(w, rw, g, l);

            World.Rewind(w);
            rw.Rewind();
            World.Process(w);
            rw.Process();
            Compare(w, rw, g, l);
            Assert.Equal(rw.QueryAt(g, l, 20.5f, 20.5f), World.QueryAt(w, g, l, 20.5f, 20.5f));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Theory]
    [InlineData("gain", false)]
    [InlineData("gain", true)]
    [InlineData("move", false)]
    [InlineData("move", true)]
    [InlineData("scale", false)]
    [InlineData("scale", true)]
    [InlineData("turn", false)]
    [InlineData("turn", true)]
    [InlineData("remove", false)]
    [InlineData("remove", true)]
    [InlineData("reuse", false)]
    [InlineData("reuse", true)]
    [InlineData("batch", false)]
    [InlineData("batch", true)]
    [InlineData("sync", false)]
    [InlineData("sync", true)]
    public void ASecondRewindCancelsMutationsBeforeTheNextProcess(string kind, bool recordAgain)
    {
        var w = World.New();
        var rw = new ReferenceWorld(w);
        try
        {
            var g = Grid.New(w, 6, 0, 0, 64);
            Assert.Equal(g, rw.AddGrid(6, 0, 0, 64));
            var l = Layer.New(w, Layer.Precision.Exact);
            Assert.Equal(l, rw.AddLayer(Layer.Precision.Exact));
            var stamp = Stamp.Box(w, 4, 2, 19);
            var id = World.Place(w, l, 12.5f, 12.5f, stamp, 2);
            Assert.Equal(rw.Place(l, 12.5f, 12.5f, stamp, 2), id);
            World.Process(w);
            rw.Process();
            Assert.True(World.TryGetSourceSpec(w, id, out var original));
            var hash = World.LayerHash(w, g, l);

            Assert.Equal(World.WriteStatus.Applied, World.SetGain(w, id, 5));
            rw.SetGain(id, 5);
            World.Rewind(w);
            rw.Rewind();
            Assert.True(World.TryGetSourceSpec(w, id, out var first));
            Assert.Equal(original, first);

            if (recordAgain)
            {
                World.Record(w);
                rw.Record();
            }

            World.SourceId replacement = default;
            switch (kind)
            {
                case "gain":
                    Assert.Equal(World.WriteStatus.Applied, World.SetGain(w, id, -3));
                    rw.SetGain(id, -3);
                    break;
                case "move":
                    Assert.Equal(World.WriteStatus.Applied, World.Move(w, id, 24.5f, 7.5f));
                    rw.Move(id, 24.5f, 7.5f);
                    break;
                case "scale":
                    Assert.Equal(World.WriteStatus.Applied, World.Scale(w, id, 1.5f));
                    rw.Scale(id, 1.5f);
                    break;
                case "turn":
                    Assert.Equal(World.WriteStatus.Applied, World.Turn(w, id, 1.5707964f));
                    rw.Turn(id, 1.5707964f);
                    break;
                case "remove":
                    Assert.Equal(World.WriteStatus.Applied, World.Remove(w, id));
                    rw.Remove(id);
                    break;
                case "reuse":
                    Assert.Equal(World.WriteStatus.Applied, World.Remove(w, id));
                    rw.Remove(id);
                    replacement = World.Place(w, l, 24.5f, 7.5f, stamp, 4);
                    Assert.Equal(rw.Place(l, 24.5f, 7.5f, stamp, 4), replacement);
                    Assert.Equal(id.Slot, replacement.Slot);
                    Assert.True(replacement.Generation > id.Generation);
                    break;
                case "batch":
                    var commands = new[] { World.SourceCommand.Move(id, 24.5f, 7.5f) };
                    var results = new World.SourceResult[1];
                    Assert.Equal(World.BatchStatus.Applied, World.ApplyBatch(w, commands, results));
                    Assert.Equal(World.SourceResultStatus.Applied, results[0].Status);
                    Assert.Equal(id, results[0].SourceId);
                    rw.Move(id, 24.5f, 7.5f);
                    break;
                case "sync":
                    World.SourceId* ids = stackalloc World.SourceId[1] { id };
                    float* xs = stackalloc float[1] { 24.5f };
                    float* ys = stackalloc float[1] { 7.5f };
                    World.Sync(w, ids, xs, ys, 1);
                    rw.Move(id, 24.5f, 7.5f);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind));
            }
            Assert.True(!World.TryGetSourceSpec(w, id, out var mutated) ||
                !mutated.X.Equals(original.X) || !mutated.Y.Equals(original.Y) ||
                !mutated.HeadingRadians.Equals(original.HeadingRadians) || !mutated.Scale.Equals(original.Scale) ||
                mutated.Gain != original.Gain || mutated.Layer != original.Layer || mutated.Stamp != original.Stamp);

            var tick = World.Tick(w);
            World.Rewind(w);
            rw.Rewind();
            Assert.Equal(tick, World.Tick(w));
            Assert.Equal(hash, World.LayerHash(w, g, l));
            Assert.True(World.TryGetSourceSpec(w, id, out var after));
            Assert.Equal(original, after);
            if (replacement.Generation != 0)
                Assert.False(World.TryGetSourceSpec(w, replacement, out _));

            World.Process(w);
            rw.Process();
            Compare(w, rw, g, l);
            Assert.Equal(hash, World.LayerHash(w, g, l));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public void TwoUnpublishedPlacementsOfTheSameSlotCanBothBeCancelled()
    {
        var w = World.New();
        try
        {
            var g = Grid.New(w, 6, 0, 0, 64);
            var l = Layer.New(w, Layer.Precision.Exact);
            var stamp = Stamp.Box(w, 4, 2, 19);
            World.Process(w);
            var empty = World.LayerHash(w, g, l);
            var first = World.Place(w, l, 12.5f, 12.5f, stamp, 2);
            Assert.NotEqual(default, first);
            World.Rewind(w);
            Assert.False(World.TryGetSourceSpec(w, first, out _));

            var second = World.Place(w, l, 24.5f, 7.5f, stamp, 2);
            Assert.Equal(first.Slot, second.Slot);
            Assert.True(second.Generation > first.Generation);
            World.Rewind(w);
            Assert.False(World.TryGetSourceSpec(w, first, out _));
            Assert.False(World.TryGetSourceSpec(w, second, out _));
            World.Process(w);
            Assert.Equal(empty, World.LayerHash(w, g, l));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RewindPreservesNewGridDeposition(bool cancelAgain)
    {
        var w = World.New();
        try
        {
            var coarse = Grid.New(w, 5, 0, 0, 32);
            var l = Layer.New(w, Layer.Precision.Exact);
            var stamp = Stamp.Box(w, 4, 2, 19);
            var source = World.Place(w, l, 12.5f, 12.5f, stamp, 2);
            World.Process(w);
            Assert.True(World.TryGetSourceSpec(w, source, out var original));
            var hash = World.LayerHash(w, coarse, l);
            var fine = Grid.New(w, 5, 8, 8, 16);

            World.Rewind(w);
            if (cancelAgain)
            {
                Assert.Equal(World.WriteStatus.Applied, World.Move(w, source, 24.5f, 7.5f));
                World.Rewind(w);
            }
            Assert.True(World.TryGetSourceSpec(w, source, out var after));
            Assert.Equal(original, after);
            Assert.Equal(2, Grid.Count(w));
            World.Process(w);
            Assert.Equal(hash, World.LayerHash(w, coarse, l));
            Assert.Equal(38, World.QueryAt(w, coarse, l, 12.5f, 12.5f));
            Assert.Equal(38, World.QueryAt(w, fine, l, 12.5f, 12.5f));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public void RecordAfterCancellingAMixedWindowRetainsBothLiveBaselines()
    {
        var w = World.New();
        try
        {
            var g = Grid.New(w, 5, 0, 0, 32);
            var l = Layer.New(w, Layer.Precision.Exact);
            var stamp = Stamp.Box(w, 4, 2, 19);
            var a = World.Place(w, l, 12.5f, 12.5f, stamp, 2);
            var b = World.Place(w, l, 20.5f, 20.5f, stamp, 2);
            World.Process(w);
            Assert.True(World.TryGetSourceSpec(w, a, out var originalA));
            Assert.True(World.TryGetSourceSpec(w, b, out var originalB));
            var hash = World.LayerHash(w, g, l);
            Assert.Equal(World.WriteStatus.Applied, World.SetGain(w, a, 5));
            var c = World.Place(w, l, 7.5f, 24.5f, stamp, 4);
            Assert.Equal(World.WriteStatus.Applied, World.Move(w, b, 24.5f, 7.5f));
            World.Rewind(w);
            Assert.False(World.TryGetSourceSpec(w, c, out _));

            World.Record(w);
            Assert.Equal(World.WriteStatus.Applied, World.SetGain(w, b, -3));
            var d = World.Place(w, l, 7.5f, 24.5f, stamp, 4);
            Assert.Equal(c.Slot, d.Slot);
            Assert.True(d.Generation > c.Generation);
            Assert.Equal(World.WriteStatus.Applied, World.Move(w, a, 7.5f, 24.5f));
            World.Rewind(w);
            Assert.True(World.TryGetSourceSpec(w, a, out var afterA));
            Assert.True(World.TryGetSourceSpec(w, b, out var afterB));
            Assert.Equal(originalA, afterA);
            Assert.Equal(originalB, afterB);
            Assert.False(World.TryGetSourceSpec(w, c, out _));
            Assert.False(World.TryGetSourceSpec(w, d, out _));
            World.Process(w);
            Assert.Equal(hash, World.LayerHash(w, g, l));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public void CancelledDeadSlotsDoNotKeepUnusedStampsReserved()
    {
        var w = World.New();
        try
        {
            var g = Grid.New(w, 5, 0, 0, 32);
            var l = Layer.New(w, Layer.Precision.Exact);
            var oldStamp = Stamp.Box(w, 4, 2, 19);
            var unusedStamp = Stamp.Box(w, 2, 2, 23);
            var first = World.Place(w, l, 12.5f, 12.5f, oldStamp, 2);
            World.Process(w);
            Assert.False(Stamp.Free(w, oldStamp));
            Assert.Equal(World.WriteStatus.Applied, World.Remove(w, first));
            Assert.False(Stamp.Free(w, oldStamp));
            World.Process(w);
            var empty = World.LayerHash(w, g, l);

            var cancelled = World.Place(w, l, 24.5f, 7.5f, unusedStamp, 2);
            Assert.Equal(first.Slot, cancelled.Slot);
            Assert.True(cancelled.Generation > first.Generation);
            World.Rewind(w);
            Assert.False(World.TryGetSourceSpec(w, first, out _));
            Assert.False(World.TryGetSourceSpec(w, cancelled, out _));
            Assert.True(Stamp.Free(w, oldStamp));
            Assert.True(Stamp.Free(w, unusedStamp));
            World.Process(w);
            Assert.Equal(empty, World.LayerHash(w, g, l));

            var replacementStamp = Stamp.Box(w, 3, 3, 17);
            Assert.Equal(oldStamp, replacementStamp);
            var replacement = World.Place(w, l, 12.5f, 12.5f, replacementStamp, 2);
            Assert.Equal(first.Slot, replacement.Slot);
            Assert.True(replacement.Generation > cancelled.Generation);
            World.Process(w);
            Assert.Equal(34, World.QueryAt(w, g, l, 12.5f, 12.5f));
            Assert.False(World.TryGetSourceSpec(w, first, out _));
            Assert.False(World.TryGetSourceSpec(w, cancelled, out _));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public void ASecondRewindCancelsMixedJournalAndPendingReplay()
    {
        var w = World.New();
        try
        {
            var g = Grid.New(w, 5, 0, 0, 32);
            var l = Layer.New(w, Layer.Precision.Exact);
            var stamp = Stamp.Box(w, 4, 2, 19);
            var a = World.Place(w, l, 12.5f, 12.5f, stamp, 2);
            var b = World.Place(w, l, 20.5f, 20.5f, stamp, 2);
            var c = World.Place(w, l, 7.5f, 24.5f, stamp, 2);
            World.Process(w);
            Assert.True(World.TryGetSourceSpec(w, a, out var checkpointA));
            Assert.True(World.TryGetSourceSpec(w, b, out var checkpointB));
            Assert.True(World.TryGetSourceSpec(w, c, out var checkpointC));

            World.Record(w);
            Assert.Equal(World.WriteStatus.Applied, World.SetGain(w, a, -2));
            Assert.Equal(World.WriteStatus.Applied, World.Move(w, b, 24.5f, 7.5f));
            World.Process(w);
            Assert.True(World.TryGetSourceSpec(w, a, out var appliedA));
            Assert.True(World.TryGetSourceSpec(w, b, out var appliedB));
            Assert.True(World.TryGetSourceSpec(w, c, out var appliedC));
            var hash = World.LayerHash(w, g, l);
            Assert.Equal(World.WriteStatus.Applied, World.SetGain(w, c, 4));
            Assert.Equal(World.WriteStatus.Applied, World.SetGain(w, b, 5));

            World.Rewind(w);
            Assert.True(World.TryGetSourceSpec(w, a, out var firstA));
            Assert.True(World.TryGetSourceSpec(w, b, out var firstB));
            Assert.True(World.TryGetSourceSpec(w, c, out var firstC));
            Assert.Equal(checkpointA, firstA);
            Assert.Equal(checkpointB, firstB);
            Assert.Equal(checkpointC, firstC);
            World.Rewind(w);
            Assert.True(World.TryGetSourceSpec(w, a, out var afterA));
            Assert.True(World.TryGetSourceSpec(w, b, out var afterB));
            Assert.True(World.TryGetSourceSpec(w, c, out var afterC));
            Assert.Equal(appliedA, afterA);
            Assert.Equal(appliedB, afterB);
            Assert.Equal(appliedC, afterC);
            World.Process(w);
            Assert.Equal(hash, World.LayerHash(w, g, l));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void UnmarkedWritesRemainImmediateAfterACancelledWindow(bool turn, bool cancelFirst)
    {
        var w = World.New();
        var rw = new ReferenceWorld(w);
        try
        {
            var g = Grid.New(w, 6, 0, 0, 64);
            Assert.Equal(g, rw.AddGrid(6, 0, 0, 64));
            Assert.True(Layer.Precision.TryCreate(0, 4, out var precision));
            var l = Layer.New(w, precision);
            Assert.Equal(l, rw.AddLayer(precision));
            var stamp = Stamp.Box(w, 4, 2, 19);
            var id = World.Place(w, l, 12.25f, 12.25f, stamp, 2);
            Assert.Equal(id, rw.Place(l, 12.25f, 12.25f, stamp, 2));
            Assert.Equal(World.WriteStatus.Applied, World.Turn(w, id, .5f));
            rw.Turn(id, .5f);
            World.Process(w);
            rw.Process();
            Assert.True(World.TryGetSourceSpec(w, id, out var original));
            var hash = World.LayerHash(w, g, l);

            if (cancelFirst)
            {
                Assert.Equal(World.WriteStatus.Applied, World.SetGain(w, id, 5));
                rw.SetGain(id, 5);
                World.Rewind(w);
                rw.Rewind();
                Assert.True(World.TryGetSourceSpec(w, id, out var first));
                Assert.Equal(original, first);
            }
            if (turn)
            {
                Assert.Equal(World.WriteStatus.Applied, World.Turn(w, id, .5001f));
                rw.Turn(id, .5001f);
            }
            else
            {
                Assert.Equal(World.WriteStatus.Applied, World.Move(w, id, 12.5f, 12.5f));
                rw.Move(id, 12.5f, 12.5f);
            }
            Assert.True(World.TryGetSourceSpec(w, id, out var changed));
            Assert.NotEqual(original, changed);
            World.Rewind(w);
            rw.Rewind();
            Assert.True(World.TryGetSourceSpec(w, id, out var after));
            Assert.True(rw.TryGetSource(id, out var reference));
            Assert.Equal(changed, after);
            Assert.Equal(reference.X, after.X);
            Assert.Equal(reference.Y, after.Y);
            Assert.Equal(reference.Angle * ((float)Math.PI * 2 / 65536), after.HeadingRadians);
            World.Process(w);
            rw.Process();
            Compare(w, rw, g, l);
            Assert.Equal(hash, World.LayerHash(w, g, l));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void RecordedUnmarkedWritesKeepTheirExactReplayBaseline(bool turn, bool cancelReplay)
    {
        var w = World.New();
        try
        {
            var g = Grid.New(w, 5, 0, 0, 32);
            Assert.True(Layer.Precision.TryCreate(0, 4, out var precision));
            var l = Layer.New(w, precision);
            var stamp = Stamp.Box(w, 4, 2, 19);
            var id = World.Place(w, l, 12.25f, 12.25f, stamp, 2);
            Assert.Equal(World.WriteStatus.Applied, World.Turn(w, id, .5f));
            World.Process(w);
            Assert.True(World.TryGetSourceSpec(w, id, out var original));
            var hash = World.LayerHash(w, g, l);

            if (!cancelReplay)
            {
                Assert.Equal(World.WriteStatus.Applied, World.SetGain(w, id, 5));
                World.Rewind(w);
            }
            World.Record(w);
            if (turn)
                Assert.Equal(World.WriteStatus.Applied, World.Turn(w, id, .5001f));
            else
                Assert.Equal(World.WriteStatus.Applied, World.Move(w, id, 12.5f, 12.5f));
            Assert.True(World.TryGetSourceSpec(w, id, out var changed));
            Assert.NotEqual(original, changed);
            if (cancelReplay)
            {
                World.Process(w);
                Assert.Equal(hash, World.LayerHash(w, g, l));
            }
            World.Rewind(w);
            Assert.True(World.TryGetSourceSpec(w, id, out var first));
            Assert.Equal(original, first);
            if (cancelReplay) World.Rewind(w);

            Assert.True(World.TryGetSourceSpec(w, id, out var after));
            Assert.Equal(cancelReplay ? changed : original, after);
            World.Process(w);
            Assert.Equal(hash, World.LayerHash(w, g, l));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public void CancellingAReplayPreservesTheAppliedSignedZeroCoordinate()
    {
        var w = World.New();
        try
        {
            var g = Grid.New(w, 5, -16, -16, 32);
            var l = Layer.New(w, Layer.Precision.Cell);
            var stamp = Stamp.Box(w, 4, 2, 19);
            var id = World.Place(w, l, 0f, 0f, stamp, 2);
            World.Process(w);
            Assert.True(World.TryGetSourceSpec(w, id, out var original));
            Assert.Equal(0, BitConverter.SingleToInt32Bits(original.X));
            var hash = World.LayerHash(w, g, l);
            World.Record(w);
            World.SourceId* ids = stackalloc World.SourceId[1] { id };
            float* xs = stackalloc float[1] { BitConverter.Int32BitsToSingle(int.MinValue) };
            float* ys = stackalloc float[1] { 0f };
            World.Sync(w, ids, xs, ys, 1);
            Assert.True(World.TryGetSourceSpec(w, id, out var mutated));
            Assert.Equal(int.MinValue, BitConverter.SingleToInt32Bits(mutated.X));
            World.Process(w);
            Assert.Equal(hash, World.LayerHash(w, g, l));

            World.Rewind(w);
            Assert.True(World.TryGetSourceSpec(w, id, out var first));
            Assert.Equal(0, BitConverter.SingleToInt32Bits(first.X));
            World.Rewind(w);
            Assert.True(World.TryGetSourceSpec(w, id, out var after));
            Assert.Equal(int.MinValue, BitConverter.SingleToInt32Bits(after.X));
            World.Process(w);
            Assert.Equal(hash, World.LayerHash(w, g, l));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public void CancellingAReplayPreservesTheAppliedGenerationWhenThePoseIsIdentical()
    {
        var w = World.New();
        try
        {
            var g = Grid.New(w, 5, 0, 0, 32);
            var l = Layer.New(w, Layer.Precision.Cell);
            var stamp = Stamp.Box(w, 4, 2, 19);
            var old = World.Place(w, l, 12.25f, 12.25f, stamp, 2);
            World.Process(w);
            Assert.True(World.TryGetSourceSpec(w, old, out var original));
            var hash = World.LayerHash(w, g, l);
            World.Record(w);
            Assert.Equal(World.WriteStatus.Applied, World.Remove(w, old));
            var latest = World.Place(w, l, 12.25f, 12.25f, stamp, 2);
            Assert.Equal(old.Slot, latest.Slot);
            Assert.True(latest.Generation > old.Generation);
            World.Process(w);
            Assert.Equal(hash, World.LayerHash(w, g, l));

            World.Rewind(w);
            Assert.True(World.TryGetSourceSpec(w, old, out var first));
            Assert.Equal(original, first);
            Assert.False(World.TryGetSourceSpec(w, latest, out _));
            World.Rewind(w);
            Assert.True(World.TryGetSourceSpec(w, latest, out var after));
            Assert.Equal(original, after);
            Assert.False(World.TryGetSourceSpec(w, old, out _));
            World.Process(w);
            Assert.Equal(hash, World.LayerHash(w, g, l));
        }
        finally
        {
            World.Free(w);
        }
    }

    private static void Compare(byte w, ReferenceWorld rw, byte grid, byte layer)
    {
        var actual = new short[64 * 64];
        var expected = new short[64 * 64];
        fixed (short* pa = actual)
        fixed (short* pe = expected)
        {
            World.QueryRegion(w, grid, layer, 0, 0, 64, 64, pa);
            rw.QueryRegion(grid, layer, 0, 0, 64, 64, pe);
        }

        Assert.Equal(expected, actual);
    }
}
