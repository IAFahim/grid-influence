using Xunit;

namespace Gi.Tests;

public unsafe class EpochRolloverTests
{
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
            Assert.Equal(int.MaxValue, World.Tick(a));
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

    [Fact]
    public void OrdinaryAndWrappedHistoryIsUnchanged()
    {
        var a = World.New();
        var b = World.New();
        var stamp = Stamp.Box(a, 1, 1, 40);
        try
        {
            Grid.New(a, 9, 0f, 0f, 512f);
            var layer = Layer.New(a);
            World.GetContext(a)->Tick = -3;
            var near = World.Place(a, layer, 16f, 16f, stamp, 4);
            World.Place(a, layer, 500f, 500f, stamp, 4);
            World.Process(a);
            for (var i = 0; i < 3; i++) World.Process(a);
            World.SetGain(a, near, 6);
            World.Process(a);
            Assert.Equal(2, World.Tick(a));

            Assert.True(World.TryRestore(b, Snapshot(a)));
            foreach (var world in new[] { a, b })
            {
                AssertChanged(world, layer, 1, true);
                AssertChanged(world, layer, 1, false, 500f);
                AssertChanged(world, layer, -3, true, 500f);
                AssertChanged(world, layer, -2, false, 500f);
                AssertChanged(world, layer, 2, false);
                Assert.Equal(1, ChangedTileCount(world, layer, 1));
                Assert.Equal(0, ChangedTileCount(world, layer, 2));
            }
        }
        finally
        {
            World.Free(a);
            World.Free(b);
        }
    }

    [Theory]
    [InlineData(5, 1)]
    [InlineData(33, 2)]
    [InlineData(130, 3)]
    public void LiveAndRebuiltTreesCollectTheSameLeavesAcrossRollover(int side, int seed)
    {
        var rng = new Random(seed);
        var live = default(Pyramid<int, EpochMaxOp>);
        var rebuilt = default(Pyramid<int, EpochMaxOp>);
        var leaves = new int[side * side];
        var buffer = new int[leaves.Length];
        try
        {
            live.Ensure(side);
            var tick = int.MaxValue - 299;
            for (var step = 0; step < 300; step++)
            {
                tick++;
                var batch = rng.Next(1, 12);
                for (var i = 0; i < batch; i++)
                {
                    var tile = rng.Next(leaves.Length);
                    leaves[tile] = tick;
                    World.StampEpochTree(&live, side, tile, tick, tick);
                }

                rebuilt.Reset();
                rebuilt.Ensure(side);
                foreach (var tile in Order(rng, leaves.Length))
                    World.StampEpochTree(&rebuilt, side, tile, leaves[tile], tick + 1);

                for (var age = 0; age < 6; age++)
                {
                    var since = tick - age;
                    var expected = new List<int>();
                    for (var i = 0; i < leaves.Length; i++)
                        if (leaves[i] - since > 0)
                            expected.Add(i);

                    Assert.Equal(expected, Collect(live, side, since, buffer));
                    Assert.Equal(expected, Collect(rebuilt, side, since, buffer));
                }
            }

            Assert.Equal(int.MinValue, tick);
        }
        finally
        {
            live.Reset();
            rebuilt.Reset();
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

    private static int[] Order(Random rng, int count)
    {
        var order = new int[count];
        for (var i = 0; i < count; i++) order[i] = i;
        rng.Shuffle(order);
        return order;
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

        if (!expected) return;
        Assert.True(ChangedTileCount(world, layer, since) >= 1);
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
