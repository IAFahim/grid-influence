using Xunit;

namespace Gi.Tests;

public class BoxSnapshotTests
{
    private static byte[] Before231(string name)
    {
        using var stream = typeof(BoxSnapshotTests).Assembly.GetManifestResourceStream($"Gi.Tests.Fixtures.febb09d-{name}.bin")!;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static byte[] Capture(byte world)
    {
        var data = new byte[World.SnapshotSize(world)];
        Assert.True(World.TrySnapshot(world, data, out var written));
        Assert.Equal(data.Length, written);
        return data;
    }

    [Theory]
    [InlineData("box-v4")]
    [InlineData("box-v5")]
    [InlineData("spread-v4")]
    public void OldOverweightDepositIsRefusedBeforeInstallingTheCatalog(string name)
    {
        var target = World.New();
        try
        {
            var before = Capture(target);
            Assert.False(World.TryRestore(target, Before231(name)));
            Assert.Equal(before, Capture(target));
            Assert.Equal(1, Stamp.Box(target, 2, 2, 10));
        }
        finally
        {
            World.Free(target);
        }
    }

    [Theory]
    [InlineData("edge-v4", 6)]
    [InlineData("edge-v5", 7)]
    [InlineData("edge-spread-v4", 6)]
    public void CompatibleOldBoxCanMoveIntoOneCellAndRoundTrip(string name, byte version)
    {
        var a = World.New();
        var b = World.New();
        try
        {
            var data = Before231(name);
            Assert.True(World.TryRestore(a, data));
            Assert.Equal(data, Capture(a));
            var id = new World.SourceId(0, 1);
            World.Move(a, id, 21f, 21f);
            World.Process(a);
            var current = Capture(a);
            Assert.Equal(version, current[4]);
            Assert.False(World.TryRestore(b, current.AsSpan(0, current.Length - 1)));
            Assert.True(World.TryRestore(b, current));
            Assert.Equal(current, Capture(b));
            foreach (var w in new[] { a, b })
            {
                Assert.Equal(4, World.Query(w, 0, 0, 5, 5));
                Assert.True(World.TrySense(w, 0, 21f, 21f, id, out var excluded));
                Assert.Equal(0, excluded);
                Assert.True(World.TrySenseArea(w, 0, 22f, 22f, 8f, out var area));
                Assert.Equal(64, area);
                Assert.True(World.TrySenseArea(w, 0, 22f, 22f, 8f, id, out var without));
                Assert.Equal(0, without);
                World.Move(w, id, 29f, 21f);
                World.Process(w);
                Assert.Equal(0, World.Query(w, 0, 0, 5, 5));
                Assert.Equal(4, World.Query(w, 0, 0, 7, 5));
                World.Remove(w, id);
                World.Process(w);
                Assert.True(World.TrySenseArea(w, 0, 26f, 22f, 12f, out var remaining));
                Assert.Equal(0, remaining);
            }

            Assert.Equal(Capture(a), Capture(b));
        }
        finally
        {
            World.Free(a);
            World.Free(b);
        }
    }

    [Theory]
    [InlineData(21f, 20f, 6)]
    [InlineData(20f, 21f, 6)]
    [InlineData(20.5f, 23.5f, 4)]
    [InlineData(-1f, 21f, 4)]
    [InlineData(21f, 129f, 4)]
    public void OnlyAnInteriorBandOnAnIntersectingGridNeedsNewWeights(float x, float y, byte version)
    {
        var a = World.New();
        var b = World.New();
        try
        {
            Grid.New(a, 5, 0f, 0f, 32f);
            Grid.New(a, 5, 0f, 0f, 128f);
            var layer = Layer.New(a);
            var id = World.Place(a, layer, x, y, Stamp.Box(a, 1, 1, -64), 1);
            World.Process(a);
            var bytes = Capture(a);
            Assert.Equal(version, bytes[4]);
            Assert.True(World.TryRestore(b, bytes));
            World.Remove(b, id);
            World.Process(b);
            Assert.Equal(4, Capture(b)[4]);
            for (byte grid = 0; grid < 2; grid++)
            for (var cy = 0; cy < 32; cy++)
            for (var cx = 0; cx < 32; cx++)
                Assert.Equal(0, World.Query(b, grid, layer, cx, cy));
        }
        finally
        {
            World.Free(a);
            World.Free(b);
        }
    }
}
