using Xunit;

namespace Gi.Tests;

public sealed class SnapshotDepositLivenessTests
{
    [Theory]
    [InlineData(2, 8)]
    [InlineData(255, 8)]
    [InlineData(2, 0)]
    [InlineData(255, 0)]
    public void RestoreRejectsNonBooleanDepositRecordWithoutMutatingTheTarget(int invalidAlive, int gain)
    {
        var source = World.New();
        var target = World.New();
        try
        {
            Grid.New(source, 5, 0f, 0f, 32f);
            var layer = Layer.New(source);
            var stamp = Stamp.Box(source, 3, 3, 40);
            var id = World.Place(source, layer, 8f, 8f, stamp, (sbyte)gain);
            World.Process(source);
            var canonical = Capture(source);
            const int sourceStart = 32 + 32 + 13 + 1 + 19 + 4;
            const int recordStart = sourceStart + 35 + 4 + 4 + 4 + 4;
            Assert.Equal((byte)4, canonical[4]);
            Assert.Equal((byte)0, canonical[5]);
            Assert.Equal((byte)1, canonical[6]);
            Assert.Equal((byte)1, canonical[7]);
            Assert.Equal((byte)1, canonical[sourceStart + 11]);
            Assert.Equal(layer, canonical[recordStart]);
            Assert.Equal(stamp, canonical[recordStart + 1]);
            Assert.Equal((byte)gain, canonical[recordStart + 2]);
            Assert.Equal((byte)1, canonical[recordStart + 3]);

            var empty = Capture(target);
            var token = World.Capture(target);
            var badSource = (byte[])canonical.Clone();
            badSource[sourceStart + 11] = (byte)invalidAlive;
            Assert.False(World.TryRestore(target, badSource));
            Assert.Equal(empty, Capture(target));
            Assert.Equal(token.RevisionAtCapture, World.Capture(target).RevisionAtCapture);

            var badRecord = (byte[])canonical.Clone();
            badRecord[recordStart + 3] = (byte)invalidAlive;
            Assert.False(World.TryRestore(target, badRecord));
            Assert.Equal(empty, Capture(target));
            Assert.Equal(token.RevisionAtCapture, World.Capture(target).RevisionAtCapture);

            Assert.True(World.TryRestore(target, canonical));
            Assert.Equal(canonical, Capture(target));
            Assert.Equal(World.WriteStatus.Applied, World.Move(source, id, 24f, 24f));
            Assert.Equal(World.WriteStatus.Applied, World.Move(target, id, 24f, 24f));
            World.Process(source);
            World.Process(target);
            Assert.Equal(Capture(source), Capture(target));
        }
        finally
        {
            World.Free(target);
            World.Free(source);
        }
    }

    private static byte[] Capture(byte world)
    {
        var bytes = new byte[World.SnapshotSize(world)];
        Assert.True(World.TrySnapshot(world, bytes, out var written));
        Assert.Equal(bytes.Length, written);
        return bytes;
    }
}
