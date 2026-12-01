using Gi;

static unsafe class Alloc
{
    const int Agents = 256;
    static byte _world;
    static byte _grid;
    static byte _coarse;
    static byte _persistent;
    static byte _cell;
    static byte _transient;
    static byte _derived;
    static byte _box;
    static byte _tent;
    static byte _cone;
    static byte _raster;
    static World.SourceId[] _ids = new World.SourceId[Agents];
    static float[] _xs = new float[Agents];
    static float[] _ys = new float[Agents];
    static float[] _hs = new float[Agents];
    static float[] _ss = new float[Agents];
    static float[] _reaches = new float[Agents];
    static short[] _thresholds = new short[Agents];
    static short[] _values = new short[Agents];
    static float[] _gx = new float[Agents];
    static float[] _gy = new float[Agents];
    static long[] _totals = new long[Agents];
    static ulong[] _words = new ulong[Agents / 64];
    static World.SourceId[] _excludes = new World.SourceId[Agents];
    static World.SourceCommand[] _commands = new World.SourceCommand[Agents];
    static World.SourceResult[] _results = new World.SourceResult[Agents];
    static World.TransformRange[] _ranges = new World.TransformRange[1];
    static short[] _region = new short[128 * 128];
    static int[] _tiles = new int[4096];
    static byte[] _snapshot = [];
    static byte[] _stampsColumn = new byte[Agents];
    static sbyte[] _gainsColumn = new sbyte[Agents];
    static int _tick;
    static long Sink;

    public static void Run()
    {
        _world = World.New();
        _grid = Grid.New(_world, 8, 0f, 0f, 256f);
        _coarse = Grid.New(_world, 6, 0f, 0f, 256f);
        _persistent = Layer.New(_world);
        _cell = Layer.New(_world, Layer.Precision.Cell);
        _transient = Layer.New(_world, Layer.Residency.Transient, Layer.Precision.Cell);
        _derived = Layer.Sum(_world, _persistent, 1, _cell, -2);
        Layer.Max(_world, _derived, _transient);
        _box = Stamp.Box(4, 4, 30);
        _tent = Stamp.Tent(6, 6, 40);
        _cone = Stamp.Cone(5, 50, 90);
        var data = new sbyte[25];
        for (var i = 0; i < data.Length; i++) data[i] = (sbyte)(i * 5 - 60);
        _raster = Stamp.New(data, 5, 5);
        var rng = new Random(5);
        var stamps = new[] { _box, _tent, _cone, _raster };
        for (var i = 0; i < Agents; i++)
        {
            _xs[i] = (float)(rng.NextDouble() * 256);
            _ys[i] = (float)(rng.NextDouble() * 256);
            _reaches[i] = (float)(rng.NextDouble() * 20);
            _thresholds[i] = (short)rng.Next(0, 60);
            _ids[i] = World.Place(_world, i % 2 == 0 ? _persistent : _cell, _xs[i], _ys[i], stamps[i % 4], 3);
            _excludes[i] = _ids[i];
            _stampsColumn[i] = stamps[i % 4];
            _gainsColumn[i] = (sbyte)(i % 7 - 3);
        }

        World.Process(_world);
        var cases = new (string name, Action body)[]
        {
            ("Process idle", () => World.Process(_world)),
            ("Move+Turn+Scale+SetGain+Process", MoveAll),
            ("Fade+Expire+Remove+Place+Process", Churn),
            ("ApplyBatch Update+Process", Batch),
            ("SyncTransforms+Process", SyncTransforms),
            ("Sync+Process", Sync),
            ("Splat span+Process", SplatSpan),
            ("Splat per-element+Process", SplatColumns),
            ("SplatWriter+Process", SplatWriter),
            ("Record+Move+Rewind+Process", RecordRewind),
            ("Query/QueryAt/QueryMax/QueryGradient/QueryRegion", Queries),
            ("TrySense family", Senses),
            ("TrySense exclude family", SenseExcludes),
            ("Changed/ChangedTiles/ChangedMask", Changes),
            ("Column reads", Columns),
            ("FieldView", View),
            ("LayerHash/Memory/Revision/Capture", Meta),
            ("SnapshotSize+TrySnapshot", Snapshot),
            ("TryRestore into fresh world+Free", Restore),
            ("Grid.SpatialKeys", Keys)
        };

        _snapshot = new byte[World.SnapshotSize(_world) * 2 + 1024];
        foreach (var (name, body) in cases)
        {
            for (var i = 0; i < 300; i++) body();
            long worst = 0;
            for (var round = 0; round < 50; round++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                body();
                var delta = GC.GetAllocatedBytesForCurrentThread() - before;
                if (delta > worst) worst = delta;
            }

            Console.WriteLine($"{(worst == 0 ? "ok  " : "ALLOC")} {worst,6} B  {name}");
        }

        World.Free(_world);
        Stamp.Free(_box);
        Stamp.Free(_tent);
        Stamp.Free(_cone);
        Stamp.Free(_raster);
    }

    static void MoveAll()
    {
        _tick++;
        for (var i = 0; i < Agents; i++)
        {
            World.Move(_world, _ids[i], _xs[i] + (_tick & 7) * 0.3f, _ys[i]);
            World.Turn(_world, _ids[i], _tick * 0.1f);
            World.Scale(_world, _ids[i], 1f + (_tick & 3) * 0.25f);
            World.SetGain(_world, _ids[i], (sbyte)(1 + (_tick & 3)));
        }

        World.Process(_world);
    }

    static void Churn()
    {
        _tick++;
        for (var i = 0; i < 16; i++)
        {
            var k = (_tick * 16 + i) % Agents;
            World.Fade(_world, _ids[k], 0, 5);
            World.Expire(_world, _ids[k], 5);
            World.Remove(_world, _ids[(k + 128) % Agents]);
            _ids[(k + 128) % Agents] = World.Place(_world, _persistent, _xs[k], _ys[k], _tent, 2);
        }

        World.Process(_world);
        for (var i = 0; i < Agents; i++)
            if (!World.TryGetSourceSpec(_world, _ids[i], out _))
                _ids[i] = World.Place(_world, _cell, _xs[i], _ys[i], _box, 2);
        World.Process(_world);
    }

    static void Batch()
    {
        _tick++;
        for (var i = 0; i < Agents; i++)
            _commands[i] = World.SourceCommand.Update(_ids[i], _xs[i] + (_tick & 3), _ys[i], _tick * 0.05f, 1f, 2);
        World.ApplyBatch(World.Capture(_world), _commands, _results);
        World.Process(_world);
    }

    static void SyncTransforms()
    {
        _tick++;
        for (var i = 0; i < Agents; i++)
        {
            _hs[i] = _tick * 0.07f;
            _ss[i] = 1f + (_tick & 1) * 0.5f;
        }

        fixed (World.SourceId* ids = _ids)
        fixed (float* xs = _xs, ys = _ys, hs = _hs, ss = _ss)
        fixed (ulong* words = _words)
        {
            _ranges[0] = new World.TransformRange
            {
                Sources = ids, Xs = xs, Ys = ys, Headings = hs, Scales = ss, Invalid = words, Count = Agents,
                InvalidWords = _words.Length
            };
            World.SyncTransforms(World.Capture(_world), _ranges);
        }

        World.Process(_world);
    }

    static void Sync()
    {
        _tick++;
        for (var i = 0; i < Agents; i++) _xs[i] += (_tick & 1) == 0 ? 0.5f : -0.5f;
        fixed (World.SourceId* ids = _ids)
        fixed (float* xs = _xs, ys = _ys)
            World.Sync(_world, ids, xs, ys, Agents);
        World.Process(_world);
    }

    static void SplatSpan()
    {
        World.Splat(_world, _transient, _xs, _ys, _box, 3);
        World.Process(_world);
    }

    static void SplatColumns()
    {
        World.Splat(_world, _transient, _xs, _ys, _stampsColumn, _gainsColumn);
        World.Process(_world);
    }

    static void SplatWriter()
    {
        var writer = World.BeginSplat(_world, _transient);
        for (var i = 0; i < Agents; i++) writer.Add(_xs[i], _ys[i], _stampsColumn[i], 2);
        World.Process(_world);
    }

    static void RecordRewind()
    {
        World.Record(_world);
        for (var i = 0; i < 32; i++) World.Move(_world, _ids[i], _xs[i] + 3f, _ys[i] + 1f);
        World.Process(_world);
        World.Rewind(_world);
        World.Process(_world);
    }

    static void Queries()
    {
        long sum = 0;
        sum += World.Query(_world, _grid, _derived, 10, 10);
        sum += World.Query(_world, _grid, _persistent, 3, 3, 200, 100);
        sum += World.QueryAt(_world, _coarse, _cell, 33.3f, 77.7f);
        sum += World.QueryMax(_world, _grid, _derived, out var x, out var y) + x + y;
        sum += World.QueryMax(_world, _grid, _persistent, 5, 5, 100, 90, out x, out y);
        World.QueryGradient(_world, _grid, _derived, 50f, 60f, out var gx, out var gy);
        fixed (short* region = _region) World.QueryRegion(_world, _grid, _derived, 7, 9, 128, 128, region);
        Sink += sum + gx + gy;
    }

    static void Senses()
    {
        for (var i = 0; i < 32; i++)
        {
            World.TrySense(_world, _derived, _xs[i], _ys[i], out _);
            World.TrySenseGradient(_world, _persistent, _xs[i], _ys[i], out _, out _);
            World.TrySenseArea(_world, _cell, _xs[i], _ys[i], _reaches[i], out _);
            World.TrySenseMax(_world, _derived, _xs[i], _ys[i], _reaches[i], out _, out _, out _);
            World.TrySenseNearest(_world, _persistent, _xs[i], _ys[i], _reaches[i], _thresholds[i], out _, out _, out _);
            World.TrySense(_world, _transient, _xs[i], _ys[i], _box, 3, out _);
            World.TrySenseGradient(_world, _transient, _xs[i], _ys[i], _box, 3, out _, out _);
            World.TrySenseArea(_world, _transient, _xs[i], _ys[i], 8f, _box, 3, out _);
            World.Covers(_world, _xs[i], _ys[i]);
        }
    }

    static void SenseExcludes()
    {
        for (var i = 0; i < 32; i++)
        {
            World.TrySense(_world, _derived, _xs[i], _ys[i], _ids[i], out _);
            World.TrySenseGradient(_world, _derived, _xs[i], _ys[i], _ids[i], out _, out _);
            World.TrySenseArea(_world, _derived, _xs[i], _ys[i], _reaches[i], _ids[i], out _);
        }
    }

    static void Changes()
    {
        var since = World.Tick(_world) - 3;
        for (var i = 0; i < 32; i++) World.Changed(_world, _derived, _xs[i], _ys[i], _reaches[i], since);
        fixed (int* tiles = _tiles)
        {
            World.ChangedTiles(_world, _grid, _derived, since, tiles);
            World.ChangedTiles(_world, _grid, _persistent, tiles);
        }

        fixed (float* xs = _xs, ys = _ys)
        fixed (ulong* words = _words)
            World.ChangedMask(_world, _derived, xs, ys, 12f, since, Agents, words);
    }

    static void Columns()
    {
        fixed (float* xs = _xs, ys = _ys, reaches = _reaches, gx = _gx, gy = _gy)
        fixed (short* values = _values, thresholds = _thresholds)
        fixed (long* totals = _totals)
        fixed (ulong* words = _words)
        fixed (World.SourceId* excludes = _excludes)
        {
            World.SenseColumn(_world, _derived, xs, ys, Agents, values, words);
            World.SenseColumn(_world, _derived, xs, ys, excludes, Agents, values, words);
            World.SenseGradientColumn(_world, _derived, xs, ys, excludes, Agents, gx, gy, words);
            World.SenseGradientColumn(_world, _persistent, xs, ys, null, Agents, values, gx, gy, words);
            World.SenseAreaColumn(_world, _cell, xs, ys, reaches, excludes, Agents, totals, words);
            World.SenseMaxColumn(_world, _derived, xs, ys, reaches, Agents, values, gx, gy, words);
            World.SenseNearestColumn(_world, _persistent, xs, ys, reaches, thresholds, Agents, values, gx, gy, words);
        }
    }

    static void View()
    {
        var view = World.View(_world, _grid, _derived);
        long sum = 0;
        for (var y = 0; y < 256; y += 3)
        for (var x = 0; x < 256; x += 5)
            sum += view[x, y];
        sum += view.At(100.5f, 20.25f);
        Sink += sum;
    }

    static void Meta()
    {
        long sum = 0;
        sum += (long)World.LayerHash(_world, _grid, _derived);
        World.Memory(_world, out var store, out var live, out var pages, out var kernels, out var sources);
        sum += store + live + pages + kernels + sources;
        sum += World.Revision(_world);
        sum += World.Capture(_world).IsValid ? 1 : 0;
        sum += World.Tick(_world);
        Sink += sum;
    }

    static void Snapshot()
    {
        var size = World.SnapshotSize(_world);
        if (size > _snapshot.Length) return;
        World.TrySnapshot(_world, _snapshot, out _);
    }

    static void Restore()
    {
        var size = World.SnapshotSize(_world);
        if (size > _snapshot.Length || !World.TrySnapshot(_world, _snapshot, out var written)) return;
        var target = World.New();
        World.TryRestore(target, _snapshot.AsSpan(0, written));
        World.Process(target);
        World.Free(target);
    }

    static readonly uint[] KeysBuffer = new uint[Agents];

    static void Keys()
    {
        Grid.SpatialKeys(_world, _grid, _xs, _ys, KeysBuffer);
    }
}
