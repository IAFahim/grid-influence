using System.Buffers.Binary;
using Xunit;

namespace Gi.Tests;

public unsafe class MarkEpochSnapshotTests
{
    [Fact]
    public void SnapshotRoundTripsTheFirstNegativeMarkAndStillRejectsZero()
    {
        var source = World.New();
        var restored = World.New();
        var rejected = World.New();
        try
        {
            var seed = Capture(source);
            BinaryPrimitives.WriteInt32LittleEndian(seed.AsSpan(8), int.MaxValue - 1);
            BinaryPrimitives.WriteInt32LittleEndian(seed.AsSpan(12), int.MaxValue);
            Assert.True(World.TryRestore(source, seed));

            World.Process(source);
            var snapshot = Capture(source);
            Assert.Equal(int.MaxValue, World.Tick(source));
            Assert.Equal(int.MinValue, BinaryPrimitives.ReadInt32LittleEndian(snapshot.AsSpan(12)));
            Assert.True(World.TryRestore(restored, snapshot));
            Assert.Equal(snapshot, Capture(restored));

            var before = Capture(rejected);
            BinaryPrimitives.WriteInt32LittleEndian(snapshot.AsSpan(12), 0);
            Assert.False(World.TryRestore(rejected, snapshot));
            Assert.Equal(before, Capture(rejected));
        }
        finally
        {
            World.Free(rejected);
            World.Free(restored);
            World.Free(source);
        }
    }

    [Fact]
    public void SnapshotRoundTripsAPopulatedWorldAcrossTheMarkRollover()
    {
        var source = World.New();
        var restored = World.New();
        try
        {
            Grid.New(source, 5, 0, 0, 32);
            var layer = Layer.New(source);
            var stamp = Stamp.Box(source, 3, 3, 19);
            var placed = World.Place(source, layer, 7.5f, 7.5f, stamp, 1);
            World.Process(source);
            World.GetContext(source)->MarkEpoch = -1;

            Assert.Equal(World.WriteStatus.Applied, World.SetGain(source, placed, 2));
            World.Process(source);
            Assert.Equal(1, World.GetContext(source)->MarkEpoch);

            var snapshot = Capture(source);
            Assert.True(World.TryRestore(restored, snapshot));
            Assert.Equal(snapshot, Capture(restored));
            Assert.Equal(World.View(source, 0, layer)[7, 7], World.View(restored, 0, layer)[7, 7]);
            Assert.Equal(38, World.View(restored, 0, layer)[7, 7]);
        }
        finally
        {
            World.Free(restored);
            World.Free(source);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReusingMarkOneDoesNotReuseAnOldPackedSourceMark(bool clear)
    {
        var w = World.New();
        try
        {
            Grid.New(w, 5, 0, 0, 32);
            var layer = Layer.New(w);
            var stamp = Stamp.Box(w, 1, 1, 19);
            var first = World.Place(w, layer, 7.5f, 7.5f, stamp, 1);
            var second = World.Place(w, layer, 20.5f, 20.5f, stamp, 1);
            World.Process(w);
            var ctx = World.GetContext(w);
            Assert.Equal(1, (int)ctx->Sources.Mark[(int)first.Slot]);

            ctx->Sources.Mark[(int)second.Slot] = (17L << 32) | 1u;
            ctx->MarkEpoch = -1;

            if (clear) World.Clear(w);
            else World.Process(w);

            Assert.Equal(1, ctx->MarkEpoch);
            Assert.Equal(0L, ctx->Sources.Mark[(int)first.Slot]);
            Assert.Equal(0L, ctx->Sources.Mark[(int)second.Slot]);
            if (clear)
            {
                Assert.NotEqual(default, World.Place(w, layer, 7.5f, 7.5f, stamp, 1));
            }
            else
            {
                Assert.Equal(World.WriteStatus.Applied, World.SetGain(w, first, 3));
                Assert.Equal(World.WriteStatus.Applied, World.SetGain(w, second, 3));
            }

            World.Process(w);
            Assert.True(World.View(w, 0, layer)[7, 7] > 0);
            if (!clear) Assert.Equal(57, World.View(w, 0, layer)[20, 20]);
        }
        finally
        {
            World.Free(w);
        }
    }

    private static byte[] Capture(byte w)
    {
        var bytes = new byte[World.SnapshotSize(w)];
        Assert.True(World.TrySnapshot(w, bytes, out var n));
        Assert.Equal(bytes.Length, n);
        return bytes;
    }
}
