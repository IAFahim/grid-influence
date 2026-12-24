using Xunit;

namespace Gi.Tests;

public sealed class SpreadTests
{
    private const int Power = 6;
    private const int Size = 1 << Power;

    private static Layer.Flow Flow(int neighbours, int share, int decay = 0, int windX = 0, int windY = 0)
    {
        Assert.True(Layer.Flow.TryCreate(neighbours, share, decay, windX, windY, out var flow));
        return flow;
    }

    private static long Total(byte w, byte layer)
    {
        var total = 0L;
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
            total += World.Query(w, 0, layer, x, y);
        return total;
    }

    private static int[,] Reference(int[,] state, int[,] feed, bool[,] open, Layer.Flow flow)
    {
        var size = state.GetLength(0);
        var next = new int[size, size];
        int S(int x, int y) => x < 0 || y < 0 || x >= size || y >= size || !open[x, y] ? 0 : state[x, y];
        int O(int x, int y) => x < 0 || y < 0 || x >= size || y >= size || !open[x, y] ? 0 : 1;
        int Part(int v, int rate) => Math.Sign(v) * (int)((long)Math.Abs(v) * rate / Layer.Flow.One);
        int Loss(int v, int rate) => Math.Sign(v) * (int)(((long)Math.Abs(v) * rate + Layer.Flow.One - 1) / Layer.Flow.One);
        var dx = Math.Sign(flow.WindX);
        var dy = Math.Sign(flow.WindY);
        for (var x = 0; x < size; x++)
        for (var y = 0; y < size; y++)
        {
            if (O(x, y) == 0) continue;
            var s = S(x, y);
            long value = s + feed[x, y] - Loss(s, flow.Decay);
            for (var ny = -1; ny <= 1; ny++)
            for (var nx = -1; nx <= 1; nx++)
            {
                if (nx == 0 && ny == 0) continue;
                if (flow.Neighbours == 4 && nx != 0 && ny != 0) continue;
                value += Part(S(x + nx, y + ny), flow.Share);
                value -= O(x + nx, y + ny) * Part(s, flow.Share);
            }

            value += Part(S(x - dx, y), Math.Abs(flow.WindX)) - O(x + dx, y) * Part(s, Math.Abs(flow.WindX));
            value += Part(S(x, y - dy), Math.Abs(flow.WindY)) - O(x, y + dy) * Part(s, Math.Abs(flow.WindY));
            next[x, y] = (int)Math.Clamp(value, -short.MaxValue, short.MaxValue);
        }

        return next;
    }

    [Fact]
    public void FlowRejectsLawsThatSendMoreThanACellHolds()
    {
        Assert.True(Layer.Flow.TryCreate(4, Layer.Flow.One / 4, 0, 0, 0, out _));
        Assert.False(Layer.Flow.TryCreate(4, Layer.Flow.One / 4, 1, 0, 0, out _));
        Assert.False(Layer.Flow.TryCreate(8, Layer.Flow.One / 8, 0, 1, 0, out _));
        Assert.False(Layer.Flow.TryCreate(6, 100, 0, 0, 0, out _));
        Assert.False(Layer.Flow.TryCreate(4, -1, 0, 0, 0, out _));
        Assert.True(Layer.Flow.TryCreate(4, 0, 0, -Layer.Flow.One, 0, out _));
    }

    [Fact]
    public void SpreadConservesAPuffExactly()
    {
        var w = World.New();
        try
        {
            Grid.New(w, Power, 0f, 0f, Size);
            var source = Layer.New(w);
            var fire = Layer.Spread(w, source, Flow(4, Layer.Flow.One / 8));
            var puff = World.Place(w, source, 32.5f, 32.5f, Stamp.Box(w, 1, 1, 100), 1);
            World.Process(w);
            Assert.Equal(100, Total(w, fire));
            World.Remove(w, puff);
            for (var tick = 0; tick < 40; tick++)
            {
                World.Process(w);
                Assert.Equal(100, Total(w, fire));
            }

            Assert.True(World.Query(w, 0, fire, 32, 32) < 100);
            Assert.True(World.Query(w, 0, fire, 34, 32) > 0);
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public void DecayLosesTheRoundedUpShareAndReachesZero()
    {
        var w = World.New();
        try
        {
            Grid.New(w, Power, 0f, 0f, Size);
            var source = Layer.New(w);
            var heat = Layer.Spread(w, source, Flow(4, 0, Layer.Flow.One / 4));
            var puff = World.Place(w, source, 10.5f, 10.5f, Stamp.Box(w, 1, 1, 100), 1);
            World.Process(w);
            World.Remove(w, puff);
            var expected = 100;
            for (var tick = 0; tick < 30; tick++)
            {
                World.Process(w);
                expected -= (expected + 3) / 4;
                Assert.Equal(expected, World.Query(w, 0, heat, 10, 10));
            }

            Assert.Equal(0, Total(w, heat));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public void WindCarriesMassDownwindAndTheEdgeHoldsIt()
    {
        var w = World.New();
        try
        {
            Grid.New(w, Power, 0f, 0f, Size);
            var source = Layer.New(w);
            var smoke = Layer.Spread(w, source, Flow(4, 0, 0, Layer.Flow.One));
            var puff = World.Place(w, source, 3.5f, 7.5f, Stamp.Box(w, 1, 1, 90), 1);
            World.Process(w);
            World.Remove(w, puff);
            for (var tick = 1; tick <= 20; tick++)
            {
                World.Process(w);
                Assert.Equal(90, World.Query(w, 0, smoke, 3 + tick, 7));
            }

            for (var tick = 0; tick < 60; tick++) World.Process(w);
            Assert.Equal(90, World.Query(w, 0, smoke, Size - 1, 7));
            Assert.Equal(90, Total(w, smoke));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public void MaskedCellsNeitherReceiveNorPass()
    {
        var w = World.New();
        try
        {
            Grid.New(w, Power, 0f, 0f, Size);
            var source = Layer.New(w);
            var water = Layer.New(w);
            var fire = Layer.Spread(w, source, Flow(8, Layer.Flow.One / 16), water, 1);
            var wall = Stamp.Box(w, 1, 64, 50);
            World.Place(w, water, 20.5f, 32f, wall, 1);
            World.Place(w, source, 10.5f, 32.5f, Stamp.Box(w, 1, 1, 120), 1);
            for (var tick = 0; tick < 200; tick++) World.Process(w);
            for (var y = 0; y < Size; y++)
            {
                Assert.Equal(0, World.Query(w, 0, fire, 20, y));
                for (var x = 21; x < Size; x++) Assert.Equal(0, World.Query(w, 0, fire, x, y));
            }

            Assert.True(World.Query(w, 0, fire, 19, 32) > 0);
        }
        finally
        {
            World.Free(w);
        }
    }

    [Theory]
    [InlineData(4, 4000, 300, 9000, -7000, 1)]
    [InlineData(8, 2000, 0, -30000, 12000, 2)]
    [InlineData(8, 8192, 0, 0, 0, 3)]
    [InlineData(4, 1000, 60000, 0, 0, 4)]
    public void StepMatchesTheReferenceLoopBitForBit(int neighbours, int share, int decay, int windX, int windY, int seed)
    {
        var flow = Flow(neighbours, share, decay, windX, windY);
        var random = new Random(seed);
        var w = World.New();
        try
        {
            Grid.New(w, Power, 0f, 0f, Size);
            var source = Layer.New(w);
            var wall = Layer.New(w);
            var field = Layer.Spread(w, source, flow, wall, 30);
            var ids = new List<World.SourceId>();
            for (var i = 0; i < 6; i++)
                World.Place(w, wall, random.Next(Size), random.Next(Size), Stamp.Box(w, (ushort)random.Next(1, 9), (ushort)random.Next(1, 9),
                    (sbyte)random.Next(10, 60)), 1);
            var state = new int[Size, Size];
            for (var tick = 0; tick < 120; tick++)
            {
                if (tick % 7 == 0 && ids.Count < 12)
                    ids.Add(World.Place(w, source, random.Next(Size) + 0.5f, random.Next(Size) + 0.5f,
                        Stamp.Box(w, (ushort)random.Next(1, 4), (ushort)random.Next(1, 4), (sbyte)random.Next(-120, 127)), (sbyte)random.Next(1, 9)));
                if (tick % 11 == 5 && ids.Count > 0)
                {
                    World.Remove(w, ids[0]);
                    ids.RemoveAt(0);
                }

                World.Process(w);
                var feed = new int[Size, Size];
                var open = new bool[Size, Size];
                for (var x = 0; x < Size; x++)
                for (var y = 0; y < Size; y++)
                {
                    feed[x, y] = World.Query(w, 0, source, x, y);
                    open[x, y] = World.Query(w, 0, wall, x, y) < 30;
                }

                state = Reference(state, feed, open, flow);
                for (var x = 0; x < Size; x++)
                for (var y = 0; y < Size; y++)
                    Assert.Equal(state[x, y], World.Query(w, 0, field, x, y));
            }
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public void SnapshotMidBurnResumesLikeATwin()
    {
        var a = World.New();
        var b = World.New();
        try
        {
            Grid.New(a, Power, 0f, 0f, Size);
            var source = Layer.New(a);
            var water = Layer.New(a);
            var fire = Layer.Spread(a, source, Flow(8, 4000, 200, 3000, -2000), water, 1);
            World.Place(a, water, 40f, 32f, Stamp.Box(a, 2, 64, 9), 1);
            var ember = World.Place(a, source, 12.5f, 30.5f, Stamp.Box(a, 2, 2, 120), 4);
            for (var tick = 0; tick < 25; tick++) World.Process(a);
            var bytes = new byte[World.SnapshotSize(a)];
            Assert.True(World.TrySnapshot(a, bytes, out var written));
            Assert.True(World.TryRestore(b, bytes.AsSpan(0, written)));
            Assert.True(Layer.TryGetFlow(b, fire, out var flow));
            Assert.Equal(4000, flow.Share);
            Assert.Equal(-2000, flow.WindY);
            Assert.Equal(World.LayerHash(a, 0, fire), World.LayerHash(b, 0, fire));
            World.Remove(a, ember);
            World.Remove(b, ember);
            for (var tick = 0; tick < 40; tick++)
            {
                World.Process(a);
                World.Process(b);
                Assert.Equal(World.LayerHash(a, 0, fire), World.LayerHash(b, 0, fire));
            }

            Assert.NotEqual(0UL, World.LayerHash(a, 0, fire));
        }
        finally
        {
            World.Free(a);
            World.Free(b);
        }
    }

    [Fact]
    public void RewindReplaysSeveralGridsAndChainedLayersExactlyOnce()
    {
        var a = World.New();
        var b = World.New();
        try
        {
            Grid.New(a, Power, 0, 0, Size);
            Grid.New(a, Power - 1, 0, 0, Size);
            var source = Layer.New(a);
            var fire = Layer.Spread(a, source, Flow(8, 3200, 300, -7000, 9000));
            var smoke = Layer.Spread(a, fire, Flow(4, 0, 0, Layer.Flow.One));
            var sum = Layer.Sum(a, fire, 1, smoke, -1);
            var id = World.Place(a, source, 30.5f, 31.5f, Stamp.Box(a, 3, 3, 120), 8);
            World.Fade(a, id, 0, 30);
            for (var i = 0; i < 8; i++) World.Process(a);
            var checkpoint = new byte[World.SnapshotSize(a)];
            Assert.True(World.TrySnapshot(a, checkpoint, out _));
            Assert.True(World.TryRestore(b, checkpoint));

            World.Record(a);
            World.Move(a, id, 60f, 2f);
            for (var i = 0; i < 55; i++) World.Process(a);
            Assert.NotEqual(World.LayerHash(a, 0, smoke), World.LayerHash(b, 0, smoke));
            World.Rewind(a);
            for (var i = 0; i < 35; i++)
            {
                var pieces = World.BeginProcess(a, 4);
                for (var piece = pieces - 1; piece >= 0; piece--) World.ProcessPiece(a, piece);
                World.FinishProcess(a);
                World.Process(b);
                for (byte g = 0; g < 2; g++)
                for (var layer = source; layer <= sum; layer++)
                    Assert.Equal(World.LayerHash(b, g, layer), World.LayerHash(a, g, layer));
            }
        }
        finally
        {
            World.Free(a);
            World.Free(b);
        }
    }

    [Fact]
    public unsafe void RewindRestoresDroppedTilesAndReportsAbandonedTilesAsChanged()
    {
        var w = World.New();
        try
        {
            var g = Grid.New(w, Power, 0, 0, Size);
            var source = Layer.New(w);
            var smoke = Layer.Spread(w, source, Flow(4, 0, 0, Layer.Flow.One));
            var id = World.Place(w, source, 27.5f, 1.5f, Stamp.Box(w, 1, 1, 50), 1);
            World.Process(w);
            World.Remove(w, id);
            World.Process(w);
            World.Record(w);
            for (var i = 0; i < 8; i++) World.Process(w);
            Assert.Equal(50, World.Query(w, g, smoke, 36, 1));
            World.Rewind(w);
            Assert.Equal(0, World.SnapshotSize(w));
            World.Process(w);
            Assert.Equal(50, World.Query(w, g, smoke, 29, 1));
            Assert.Equal(0, World.Query(w, g, smoke, 36, 1));
            Assert.Equal(2, World.ChangedTiles(w, g, smoke, null));
            World.Record(w);
            World.Process(w);
            World.StopRecording(w);
            World.Rewind(w);
            World.Process(w);
            Assert.Equal(50, World.Query(w, g, smoke, 31, 1));
            World.Record(w);
            World.Process(w);
            World.Clear(w);
            World.Rewind(w);
            World.Process(w);
            Assert.Equal(0UL, World.LayerHash(w, g, smoke));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public unsafe void TransientFeedSaturatesAndNewWallsEraseHistory()
    {
        var w = World.New();
        try
        {
            var source = Layer.New(w, Layer.Residency.Transient, Layer.Precision.Exact);
            var wall = Layer.New(w);
            var fire = Layer.Spread(w, source, Flow(4, 0, 0, 0, -Layer.Flow.One), wall, 1);
            var g = Grid.New(w, Power, 0, 0, Size);
            var stamp = Stamp.Box(w, 1, 1, 120);
            var xs = Enumerable.Repeat(31.5f, 18).ToArray();
            var ys = Enumerable.Repeat(32.5f, 18).ToArray();
            Assert.Equal(xs.Length, World.Splat(w, source, xs, ys, stamp, -16));
            World.Process(w);
            Assert.Equal(-32767, World.Query(w, g, fire, 31, 32));
            World.Process(w);
            Assert.Equal(-32767, World.Query(w, g, fire, 31, 31));
            Assert.Equal(-32767, Total(w, fire));
            World.Place(w, wall, 31.5f, 31.5f, stamp, 1);
            World.Process(w);
            Assert.Equal(0UL, World.LayerHash(w, g, fire));
            Assert.Equal(1, World.ChangedTiles(w, g, fire, null));
            World.Process(w);
            Assert.Equal(0, World.ChangedTiles(w, g, fire, null));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void SecondRewindReturnsSpreadAndSourcesToTheSamePublishedTick(int path)
    {
        var worlds = new[] { World.New(), World.New(), World.New() };
        try
        {
            byte source = 0;
            byte fire = 0;
            var ids = new World.SourceId[3];
            for (var k = 0; k < 3; k++)
            {
                Grid.New(worlds[k], Power, 0, 0, Size);
                source = Layer.New(worlds[k]);
                fire = Layer.Spread(worlds[k], source, Flow(8, 3000, 200, 6000, -4000));
                ids[k] = World.Place(worlds[k], source, 20.5f, 30.5f, Stamp.Box(worlds[k], 2, 2, 90), 4);
                for (var i = 0; i < 8; i++) World.Process(worlds[k]);
            }

            var (a, b, c) = (worlds[0], worlds[1], worlds[2]);
            World.Record(a);
            World.Move(a, ids[0], 44f, 12f);
            World.Move(b, ids[1], 44f, 12f);
            for (var i = 0; i < 10; i++)
            {
                World.Process(a);
                World.Process(b);
            }

            World.Rewind(a);
            if (path != 2) World.Record(a);
            if (path == 1)
                for (var i = 0; i < 5; i++)
                {
                    World.Process(a);
                    World.Process(c);
                    Assert.Equal(World.LayerHash(c, 0, source), World.LayerHash(a, 0, source));
                    Assert.Equal(World.LayerHash(c, 0, fire), World.LayerHash(a, 0, fire));
                }

            World.Rewind(a);
            for (var i = 0; i < 12; i++)
            {
                World.Process(a);
                World.Process(b);
                Assert.Equal(World.LayerHash(b, 0, source), World.LayerHash(a, 0, source));
                Assert.Equal(World.LayerHash(b, 0, fire), World.LayerHash(a, 0, fire));
            }
        }
        finally
        {
            foreach (var w in worlds) World.Free(w);
        }
    }

    [Fact]
    public void InvalidFlowAndCorruptWindLeaveLayerTableUntouched()
    {
        var w = World.New();
        var copy = World.New();
        try
        {
            var source = Layer.New(w);
            var flow = Flow(4, 0, Layer.Flow.One);
            Assert.Throws<ArgumentOutOfRangeException>(() => Layer.Spread(w, source, default));
            Assert.Throws<ArgumentOutOfRangeException>(() => Layer.Spread(w, source, flow, source, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => Layer.Spread(w, source, flow, 1, 1));
            Assert.Equal(1, Layer.Count(w));
            Assert.False(Layer.TryGetFlow(w, source, out _));
            var layer = Layer.Spread(w, source, flow);
            var bytes = new byte[World.SnapshotSize(w)];
            Assert.True(World.TrySnapshot(w, bytes, out _));
            const int windOffset = 32 + 2 * 32;
            bytes[windOffset] = 1;
            Assert.False(World.TryRestore(copy, bytes));
            Assert.Equal(0, Layer.Count(copy));
            bytes[windOffset] = 0;
            Assert.True(World.TryRestore(copy, bytes));
            Assert.True(Layer.TryGetFlow(copy, layer, out var restored));
            Assert.Equal(flow.Decay, restored.Decay);
        }
        finally
        {
            World.Free(w);
            World.Free(copy);
        }
    }

    [Fact]
    public void WarmProcessAndQueryAllocateNothing()
    {
        var w = World.New();
        try
        {
            var g = Grid.New(w, Power, 0, 0, Size);
            var source = Layer.New(w);
            var heat = Layer.Spread(w, source, Flow(8, 3000, 512, 100, -900));
            World.Place(w, source, 32, 32, Stamp.Box(w, 16, 16, 120), 4);
            for (var i = 0; i < 50; i++) World.Process(w);
            var native = NativeHeap.Calls;
            var managed = GC.GetAllocatedBytesForCurrentThread();
            long sum = 0;
            for (var i = 0; i < 100; i++)
            {
                World.Process(w);
                sum += World.Query(w, g, heat, 32, 32);
            }

            var bytes = GC.GetAllocatedBytesForCurrentThread() - managed;
            Assert.Equal(0, bytes);
            Assert.Equal(native, NativeHeap.Calls);
            Assert.True(sum > 0);
        }
        finally
        {
            World.Free(w);
        }
    }
}
