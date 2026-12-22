using Xunit;

namespace Gi.Tests;

public sealed unsafe class ProcessPieceTests
{
    private const int Grids = 3;
    private const int Frames = 70;

    public enum Mode
    {
        Shuffled,
        Threads,
        Partial,
        Repeated,
        None
    }

    private sealed class Scene
    {
        public byte World;
        public byte[] Stamps = [];
        public byte PersistentExact;
        public byte PersistentCell;
        public byte TransientCell;
        public byte TransientExact;
        public byte TransientWide;
        public byte TransientMixed;
        public int LayerCount;
        public readonly List<World.SourceId> Live = [];
    }

    private static Scene Build()
    {
        var s = new Scene { World = World.New() };
        var w = s.World;
        World.ConfigureFoldLimits(w, 1 << 20, 1L << 52);
        Grid.New(w, 7, 0f, 0f, 128f);
        Grid.New(w, 6, -9.5f, 4.25f, 150f);
        Grid.New(w, 8, 3f, 3f, 96f);
        s.PersistentExact = Layer.New(w, Layer.Precision.Exact);
        s.PersistentCell = Layer.New(w, Layer.Precision.Cell);
        s.TransientCell = Layer.New(w, Layer.Residency.Transient, Layer.Precision.Cell);
        s.TransientExact = Layer.New(w, Layer.Residency.Transient, Layer.Precision.Half);
        s.TransientWide = Layer.New(w, Layer.Residency.Transient, Layer.Precision.Cell);
        s.TransientMixed = Layer.New(w, Layer.Residency.Transient, Layer.Precision.Cell);
        World.ConfigureConvolveCost(w, s.TransientCell, 1);
        World.ConfigureConvolveCost(w, s.TransientWide, 1);
        Layer.Sum(w, s.PersistentCell, 1, s.TransientCell, 2);
        var max = Layer.Max(w, s.PersistentExact, s.TransientExact);
        Layer.Mask(w, max, s.TransientWide, -40, 9000);
        s.LayerCount = Layer.Count(w);
        s.Stamps =
        [
            Stamp.Box(w, 4, 4, 90),
            Stamp.Box(w, 3, 5, -70),
            Stamp.Box(w, 6, 6, 127),
            Stamp.Tent(w, 7, 7, 100),
            Stamp.Bell(w, 9, 9, -128),
            Stamp.Disk(w, 4, 60),
            Stamp.Cone(w, 5, 45, 90),
            Stamp.Dome(w, 6, -50, 270)
        ];
        return s;
    }

    private static float Coordinate(Random rng)
    {
        return rng.Next(20) == 0 ? (float)(rng.NextDouble() * 300 - 80) : (float)(rng.NextDouble() * 140 - 6);
    }

    private static void Step(Scene s, Random rng, int frame)
    {
        var w = s.World;
        var writes = rng.Next(0, 40);
        for (var i = 0; i < writes; i++)
        {
            var roll = rng.Next(10);
            if (roll < 4 || s.Live.Count == 0)
            {
                var layer = rng.Next(2) == 0 ? s.PersistentExact : s.PersistentCell;
                var id = World.Place(w, layer, Coordinate(rng), Coordinate(rng), s.Stamps[rng.Next(s.Stamps.Length)],
                    (sbyte)rng.Next(-16, 17));
                if (id != default) s.Live.Add(id);
                continue;
            }

            var pick = rng.Next(s.Live.Count);
            var source = s.Live[pick];
            switch (roll)
            {
                case 4:
                case 5:
                    World.Move(w, source, Coordinate(rng), Coordinate(rng));
                    break;
                case 6:
                    World.Turn(w, source, (float)(rng.NextDouble() * 7));
                    break;
                case 7:
                    World.SetGain(w, source, (sbyte)rng.Next(-16, 17));
                    break;
                default:
                    World.Remove(w, source);
                    s.Live[pick] = s.Live[^1];
                    s.Live.RemoveAt(s.Live.Count - 1);
                    break;
            }
        }

        for (var i = 0; i < 24 && frame < 40; i++)
        {
            var id = World.Place(w, s.PersistentCell, 40f + (float)rng.NextDouble(), 50f + (float)rng.NextDouble(), s.Stamps[2], 16);
            if (id != default) s.Live.Add(id);
        }

        if (frame % 9 != 4) Splats(s, rng, s.TransientCell, 0, 400, frame % 4 == 0);
        if (frame % 5 != 2) Splats(s, rng, s.TransientExact, 0, 60, true);
        if (frame % 6 != 1) Splats(s, rng, s.TransientMixed, 0, 200, true);
        if (frame % 7 < 3) Hotspot(s, rng);
    }

    private static void Splats(Scene s, Random rng, byte layer, int min, int max, bool mixed)
    {
        var count = rng.Next(min, max);
        var xs = new float[count];
        var ys = new float[count];
        var stamps = new byte[count];
        var gains = new sbyte[count];
        for (var i = 0; i < count; i++)
        {
            xs[i] = Coordinate(rng);
            ys[i] = Coordinate(rng);
            stamps[i] = mixed && rng.Next(3) == 0 ? s.Stamps[rng.Next(s.Stamps.Length)] : s.Stamps[rng.Next(2)];
            gains[i] = (sbyte)rng.Next(-16, 17);
        }

        World.Splat(s.World, layer, xs, ys, stamps, gains);
    }

    private static void Hotspot(Scene s, Random rng)
    {
        var count = rng.Next(200, 900);
        var xs = new float[count];
        var ys = new float[count];
        var cx = (float)(rng.NextDouble() * 100 + 10);
        var cy = (float)(rng.NextDouble() * 100 + 10);
        for (var i = 0; i < count; i++)
        {
            xs[i] = cx + (float)(rng.NextDouble() * 6);
            ys[i] = cy + (float)(rng.NextDouble() * 6);
        }

        World.Splat(s.World, s.TransientWide, xs, ys, s.Stamps[2], 16);
        if (rng.Next(3) == 0) World.Splat(s.World, s.TransientWide, xs.AsSpan(0, count / 3), ys.AsSpan(0, count / 3), s.Stamps[3], 16);
    }

    private static void RunPieces(byte world, int count, Mode mode, Random rng)
    {
        var order = Enumerable.Range(0, count).ToArray();
        for (var i = order.Length - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }

        switch (mode)
        {
            case Mode.Shuffled:
                foreach (var piece in order) World.ProcessPiece(world, piece);
                break;
            case Mode.Repeated:
                foreach (var piece in order) World.ProcessPiece(world, piece);
                foreach (var piece in order) World.ProcessPiece(world, piece);
                World.ProcessPiece(world, -1);
                World.ProcessPiece(world, count);
                break;
            case Mode.Partial:
                for (var i = 0; i < order.Length / 2; i++) World.ProcessPiece(world, order[i]);
                break;
            case Mode.Threads:
                var next = -1;
                var threads = new Thread[4];
                for (var t = 0; t < threads.Length; t++)
                {
                    threads[t] = new Thread(() =>
                    {
                        int index;
                        while ((index = Interlocked.Increment(ref next)) < order.Length) World.ProcessPiece(world, order[index]);
                    });
                    threads[t].Start();
                }

                foreach (var thread in threads) thread.Join();
                break;
            case Mode.None:
                break;
        }
    }

    private static void AssertSame(Scene a, Scene b, int frame)
    {
        var wa = World.GetContext(a.World);
        var wb = World.GetContext(b.World);
        Assert.Equal(wa->Tick, wb->Tick);
        Assert.Equal(0, wb->Pieces);
        var changedA = new int[1 << 12];
        var changedB = new int[1 << 12];
        for (var gi = 0; gi < Grids; gi++)
        {
            var ga = wa->Grids + gi;
            var gb = wb->Grids + gi;
            for (var l = 0; l < a.LayerCount; l++)
            {
                var la = ga->Layers + l;
                var lb = gb->Layers + l;
                var where = $"frame {frame} grid {gi} layer {l}";
                Assert.True(World.LayerHash(a.World, (byte)gi, (byte)l) == World.LayerHash(b.World, (byte)gi, (byte)l), where);
                int countA, countB;
                fixed (int* da = changedA)
                fixed (int* db = changedB)
                {
                    countA = World.ChangedTiles(a.World, (byte)gi, (byte)l, da);
                    countB = World.ChangedTiles(b.World, (byte)gi, (byte)l, db);
                }

                Assert.True(countA == countB, where + " changed count");
                Assert.True(changedA.AsSpan(0, countA).SequenceEqual(changedB.AsSpan(0, countB)), where + " changed tiles");
                Assert.True(la->LivePages == lb->LivePages, where + " live pages");
                Assert.True(la->Stale.Length == lb->Stale.Length, where + " stale");
                Assert.True(new Span<int>(la->Stale.Pointer, la->Stale.Length).SequenceEqual(new Span<int>(lb->Stale.Pointer, lb->Stale.Length)), where + " stale order");
                Assert.True(World.QueryMax(a.World, (byte)gi, (byte)l, out var ax, out var ay) ==
                            World.QueryMax(b.World, (byte)gi, (byte)l, out var bx, out var by), where + " max");
                Assert.True(ax == bx && ay == by, where + " argmax");
                for (var tile = 0; tile < ga->TileCount; tile++)
                {
                    var at = $"{where} tile {tile}";
                    Assert.True(World.TileHash(a.World, (byte)gi, (byte)l, tile) == World.TileHash(b.World, (byte)gi, (byte)l, tile), at + " hash");
                    Assert.True((la->Epochs == null ? 0 : la->Epochs[tile]) == (lb->Epochs == null ? 0 : lb->Epochs[tile]), at + " epoch");
                    var pa = la->PageOf(tile);
                    var pb = lb->PageOf(tile);
                    Assert.True(pa == null == (pb == null), at + " page presence");
                    if (pa == null) continue;

                    Assert.True(new Span<byte>(pa, World.PageBytes).SequenceEqual(new Span<byte>(pb, World.PageBytes)), at + " page");
                    var sa = la->SummaryOf(tile);
                    var sb = lb->SummaryOf(tile);
                    Assert.True(sa->Sum == sb->Sum && sa->Max == sb->Max && sa->ArgMaxX == sb->ArgMaxX &&
                                sa->ArgMaxY == sb->ArgMaxY && sa->Epoch == sb->Epoch, at + " summary");
                    Assert.True(new Span<byte>(sa->RowSums, TileBake.TileSize * sizeof(int))
                        .SequenceEqual(new Span<byte>(sb->RowSums, TileBake.TileSize * sizeof(int))), at + " row sums");
                    Assert.True(new Span<byte>(sa->RowMaxima, TileBake.TileSize * sizeof(short))
                        .SequenceEqual(new Span<byte>(sb->RowMaxima, TileBake.TileSize * sizeof(short))), at + " row maxima");
                }
            }
        }

        World.Memory(a.World, out var bytesA, out var tilesA, out var pagesA, out _, out var sourcesA);
        World.Memory(b.World, out var bytesB, out var tilesB, out var pagesB, out _, out var sourcesB);
        Assert.Equal((bytesA, tilesA, pagesA, sourcesA), (bytesB, tilesB, pagesB, sourcesB));
    }

    [Theory]
    [InlineData(1, Mode.Shuffled, 1)]
    [InlineData(2, Mode.Shuffled, 3)]
    [InlineData(3, Mode.Shuffled, 64)]
    [InlineData(4, Mode.Threads, 4)]
    [InlineData(5, Mode.Threads, 17)]
    [InlineData(6, Mode.Threads, 1000)]
    [InlineData(7, Mode.Partial, 8)]
    [InlineData(8, Mode.Repeated, 5)]
    [InlineData(9, Mode.None, 6)]
    public void PiecesMatchProcessEveryFrame(int seed, Mode mode, int requested)
    {
        var a = Build();
        var b = Build();
        try
        {
            var rngA = new Random(seed);
            var rngB = new Random(seed);
            var order = new Random(seed * 7919);
            var opened = 0;
            for (var frame = 0; frame < Frames; frame++)
            {
                Step(a, rngA, frame);
                Step(b, rngB, frame);
                World.Process(a.World);
                var count = World.BeginProcess(b.World, requested);
                Assert.InRange(count, 0, requested);
                if (count > 0) opened++;
                Assert.Equal(0, World.BeginProcess(b.World, requested));
                RunPieces(b.World, count, mode, order);
                World.FinishProcess(b.World);
                World.FinishProcess(b.World);
                AssertSame(a, b, frame);
            }

            Assert.True(opened > Frames / 2);
        }
        finally
        {
            World.Free(a.World);
            World.Free(b.World);
        }
    }

    [Fact]
    public void PiecesWithoutBeginDoNothing()
    {
        var a = Build();
        var b = Build();
        try
        {
            var rngA = new Random(41);
            var rngB = new Random(41);
            for (var frame = 0; frame < 6; frame++)
            {
                Step(a, rngA, frame);
                Step(b, rngB, frame);
                World.ProcessPiece(b.World, 0);
                World.FinishProcess(b.World);
                World.Process(a.World);
                World.Process(b.World);
                AssertSame(a, b, frame);
            }

            Assert.Equal(0, World.BeginProcess(250, 4));
            World.ProcessPiece(250, 0);
            World.FinishProcess(250);
        }
        finally
        {
            World.Free(a.World);
            World.Free(b.World);
        }
    }

    [Fact]
    public void ClearClosesOpenPieces()
    {
        var s = Build();
        try
        {
            var rng = new Random(5);
            Step(s, rng, 0);
            World.BeginProcess(s.World, 4);
            World.Clear(s.World);
            Assert.Equal(0, World.GetContext(s.World)->Pieces);
            World.FinishProcess(s.World);
            World.Process(s.World);
            for (var gi = 0; gi < Grids; gi++)
            for (var l = 0; l < s.LayerCount; l++)
                Assert.Equal(0ul, World.LayerHash(s.World, (byte)gi, (byte)l));
        }
        finally
        {
            World.Free(s.World);
        }
    }

    [Fact]
    public void WarmPiecesAllocateZeroBytes()
    {
        var s = Build();
        try
        {
            var rng = new Random(77);
            var xs = new float[600];
            var ys = new float[600];
            for (var i = 0; i < xs.Length; i++)
            {
                xs[i] = (float)(rng.NextDouble() * 128);
                ys[i] = (float)(rng.NextDouble() * 128);
            }

            var ids = new World.SourceId[64];
            for (var i = 0; i < ids.Length; i++)
                ids[i] = World.Place(s.World, s.PersistentExact, xs[i], ys[i], s.Stamps[i % s.Stamps.Length], 3);
            var before = 0L;
            for (var frame = 0; frame < 40; frame++)
            {
                if (frame == 20) before = GC.GetAllocatedBytesForCurrentThread();
                World.Splat(s.World, s.TransientCell, xs, ys, s.Stamps[0], 2);
                World.Splat(s.World, s.TransientExact, xs.AsSpan(0, 50), ys.AsSpan(0, 50), s.Stamps[3], 2);
                for (var i = 0; i < ids.Length; i++)
                    World.Move(s.World, ids[i], xs[(i + frame) % xs.Length], ys[(i + 3 * frame) % ys.Length]);
                var count = World.BeginProcess(s.World, 8);
                for (var p = count - 1; p >= 0; p--) World.ProcessPiece(s.World, p);
                World.FinishProcess(s.World);
            }

            Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        finally
        {
            World.Free(s.World);
        }
    }
}
