using Gi.Validation;
using Xunit;

namespace Gi.Tests;

public class CapTests
{
    [Fact]
    public void FootprintsPastFiveHundredTwelveCellsAreRejectedAtPlaceAndScale()
    {
        var world = World.New();
        var big = Stamp.Box(world, 256, 256, 1);
        var medium = Stamp.Box(world, 100, 100, 1);
        try
        {
            Grid.New(world, 10, 0f, 0f, 256f);
            var layer = Layer.New(world);
            World.Place(world, layer, 100f, 100f, big, 1, out var status);
            Assert.Equal(World.WriteStatus.InvalidStamp, status);

            var id = World.Place(world, layer, 128f, 128f, medium, 1, out status);
            Assert.Equal(World.WriteStatus.Applied, status);
            Assert.Equal(World.WriteStatus.Applied, World.Scale(world, id, 1.25f));
            Assert.Equal(World.WriteStatus.CapacityReached, World.Scale(world, id, 1.4f));
            World.Process(world);
            Assert.Equal(World.WriteStatus.Applied, World.Scale(world, id, 1f));
        }
        finally
        {
            World.Free(world);
        }
    }

    static void AssertRestoredSource(byte world, World.SourceId source, byte layer, byte stamp, float scale)
    {
        Assert.True(World.TryGetSourceSpec(world, source, out var spec));
        Assert.Equal(16f, spec.X);
        Assert.Equal(16f, spec.Y);
        Assert.Equal(0f, spec.HeadingRadians);
        Assert.Equal(scale, spec.Scale);
        Assert.Equal((sbyte)1, spec.Gain);
        Assert.Equal(layer, spec.Layer);
        Assert.Equal(stamp, spec.Stamp);
    }

    [Theory]
    [InlineData("pending-remove")]
    [InlineData("pending-shrink")]
    [InlineData("journal-remove")]
    [InlineData("journal-shrink")]
    [InlineData("journal-expiry")]
    [InlineData("stopped-pending-remove")]
    public void LateGridCannotInvalidateARewindableSource(string history)
    {
        var world = World.New();
        try
        {
            var coarse = Grid.New(world, 5, 0f, 0f, 32f);
            var layer = Layer.New(world);
            var stamp = Stamp.Box(world, 200, 200, 5);
            var source = World.Place(world, layer, 16f, 16f, stamp, 1, out var status);
            Assert.Equal(World.WriteStatus.Applied, status);
            World.Process(world);
            Assert.Equal((short)5, World.QueryAt(world, coarse, layer, 16f, 16f));

            var recorded = history.StartsWith("journal", StringComparison.Ordinal);
            var stopped = history == "stopped-pending-remove";
            var shrink = history.EndsWith("shrink", StringComparison.Ordinal);
            if (recorded || stopped) World.Record(world);
            if (history == "journal-expiry")
                Assert.Equal(World.WriteStatus.Applied, World.Expire(world, source, 1));
            else if (shrink)
                Assert.Equal(World.WriteStatus.Applied, World.Scale(world, source, .5f));
            else
                Assert.Equal(World.WriteStatus.Applied, World.Remove(world, source));
            if (recorded) World.Process(world);
            if (stopped) World.StopRecording(world);
            if (shrink) AssertRestoredSource(world, source, layer, stamp, .5f);
            else Assert.False(World.TryGetSourceSpec(world, source, out _));

            var revision = World.Revision(world);
            var tick = World.Tick(world);
            var hash = World.LayerHash(world, coarse, layer);
            var rejected = false;
            try
            {
                Grid.New(world, 5, 12f, 12f, 8f);
            }
            catch (InvalidOperationException)
            {
                rejected = true;
            }

            Assert.True(rejected);
            Assert.Equal(1, Grid.Count(world));
            Assert.Equal(revision, World.Revision(world));
            Assert.Equal(tick, World.Tick(world));
            Assert.Equal(hash, World.LayerHash(world, coarse, layer));
            if (shrink) AssertRestoredSource(world, source, layer, stamp, .5f);
            else Assert.False(World.TryGetSourceSpec(world, source, out _));

            World.Rewind(world);
            AssertRestoredSource(world, source, layer, stamp, 1f);
            var legal = Grid.New(world, 5, 8f, 8f, 16f);
            Assert.Equal((byte)1, legal);
            World.Process(world);
            Assert.Equal((short)5, World.QueryAt(world, coarse, layer, 16f, 16f));
            Assert.Equal((short)5, World.QueryAt(world, legal, layer, 16f, 16f));
        }
        finally
        {
            World.Free(world);
        }
    }

    [Theory]
    [InlineData("committed-remove")]
    [InlineData("committed-shrink")]
    [InlineData("pending-fresh-removed")]
    [InlineData("recorded-fresh-removed")]
    [InlineData("stopped-recorded-remove")]
    [InlineData("reanchored-recorded-remove")]
    [InlineData("fitting-pending-remove")]
    [InlineData("fitting-recorded-remove")]
    public void LateGridStillAcceptsFittingOrDiscardedSourceHistory(string history)
    {
        var world = World.New();
        try
        {
            var coarse = Grid.New(world, 5, 0f, 0f, 32f);
            var layer = Layer.New(world);
            var fitting = history.StartsWith("fitting", StringComparison.Ordinal);
            var shrink = history == "committed-shrink";
            var pendingFresh = history == "pending-fresh-removed";
            var recordedFresh = history == "recorded-fresh-removed";
            var stopped = history == "stopped-recorded-remove";
            var reanchored = history == "reanchored-recorded-remove";
            var recordedFitting = history == "fitting-recorded-remove";
            var width = (ushort)(fitting ? 128 : 200);
            var stamp = Stamp.Box(world, width, width, 5);
            if (recordedFresh) World.Record(world);
            var source = World.Place(world, layer, 16f, 16f, stamp, 1, out var status);
            Assert.Equal(World.WriteStatus.Applied, status);
            if (!pendingFresh) World.Process(world);
            if (stopped || reanchored || recordedFitting) World.Record(world);
            if (shrink)
                Assert.Equal(World.WriteStatus.Applied, World.Scale(world, source, .5f));
            else
                Assert.Equal(World.WriteStatus.Applied, World.Remove(world, source));
            if (!pendingFresh && history != "fitting-pending-remove") World.Process(world);
            if (stopped) World.StopRecording(world);
            if (reanchored) World.Record(world);

            var fine = Grid.New(world, 5, 12f, 12f, 8f);
            Assert.Equal((byte)1, fine);
            World.Rewind(world);
            if (shrink || fitting)
                AssertRestoredSource(world, source, layer, stamp, shrink ? .5f : 1f);
            else Assert.False(World.TryGetSourceSpec(world, source, out _));
            World.Process(world);
            var expected = (short)(shrink || fitting ? 5 : 0);
            Assert.Equal(expected, World.QueryAt(world, coarse, layer, 16f, 16f));
            Assert.Equal(expected, World.QueryAt(world, fine, layer, 16f, 16f));
        }
        finally
        {
            World.Free(world);
        }
    }

    [Fact]
    public void ReachPastFourThousandNinetySixCellsIsRejected()
    {
        var world = World.New();
        var stamp = Stamp.Box(world, 4, 4, 3);
        try
        {
            Grid.New(world, 14, 0f, 0f, 16384f);
            var layer = Layer.New(world);
            World.Place(world, layer, 8000f, 8000f, stamp, 1);
            World.Process(world);
            Assert.True(World.TrySenseArea(world, layer, 8000f, 8000f, 4096f, out var total));
            Assert.True(total > 0);
            Assert.False(World.TrySenseArea(world, layer, 8000f, 8000f, 4096.5f, out total));
            Assert.Equal(0, total);
            Assert.False(World.TrySenseMax(world, layer, 8000f, 8000f, 5000f, out var value, out _, out _));
            Assert.Equal(0, value);
            Assert.False(World.Changed(world, layer, 8000f, 8000f, 5000f, -1));
        }
        finally
        {
            World.Free(world);
        }
    }

    [Fact]
    public void ValidationMirrorsTheCaps()
    {
        Assert.True(GiValidation.TryFootprint(512, 512, out _));
        Assert.False(GiValidation.TryFootprint(513, 4, out var error));
        Assert.NotNull(error);
        Assert.True(GiValidation.TryReach(4096f, out _));
        Assert.False(GiValidation.TryReach(4096.5f, out _));
        Assert.False(GiValidation.TryReach(float.NaN, out _));
    }
}
