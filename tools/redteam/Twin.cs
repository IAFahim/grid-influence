using Gi;

sealed unsafe class Twin
{
    readonly Random _rng;
    readonly int _seed;
    readonly List<(int power, float x, float y, float size)> _grids = new();
    readonly List<(int kind, byte a, byte b, int wa, int wb, int shift, short lo, short hi, Layer.Precision p)> _layers = new();
    readonly List<byte> _stamps = new();
    readonly List<World.SourceId> _ids = new();
    readonly List<World.SourceId> _twinIds = new();
    readonly HashSet<int> _retired = new();
    int _recordStart;
    public bool RetireRewound;
    byte _a;
    byte _b;
    bool _twin;
    bool _recording;
    int _frames;
    public string Log = "";
    public bool Verbose;
    public int OpsPerFrame = 12;
    public int Frames = 40;
    public bool UseBatch = true;
    public bool UseSnapshot = true;
    public bool UseRewind = true;
    public bool UseLateGrid = true;
    public bool UseFadeExpire = true;
    public bool UseTurnScale = true;
    public bool UseSync = true;
    public bool IgnoreIds;
    public bool DigestMode;
    public ulong Digest = 1469598103934665603ul;
    public ulong FieldDigest = 1469598103934665603ul;
    readonly Random _reads = new(12345);

    void Fold(ulong v)
    {
        Digest = (Digest ^ v) * 1099511628211ul;
    }

    void FoldF(float f)
    {
        Fold((uint)BitConverter.SingleToInt32Bits(f));
    }

    void ReadDigest()
    {
        for (var g = 0; g < _grids.Count; g++)
        for (var l = 0; l < _layers.Count; l++)
            FieldDigest = (FieldDigest ^ World.LayerHash(_a, (byte)g, (byte)l)) * 1099511628211ul;

        const int n = 37;
        var xs = new float[n];
        var ys = new float[n];
        var reaches = new float[n];
        var thresholds = new short[n];
        for (var i = 0; i < n; i++)
        {
            var g = _reads.Next(_grids.Count);
            var (_, ox, oy, size) = _grids[g];
            xs[i] = ox + (float)(_reads.NextDouble() * size * 1.1 - size * 0.05);
            ys[i] = oy + (float)(_reads.NextDouble() * size * 1.1 - size * 0.05);
            reaches[i] = (float)(_reads.NextDouble() * 12);
            thresholds[i] = (short)_reads.Next(-50, 100);
        }

        var values = new short[n];
        var gxs = new float[n];
        var gys = new float[n];
        var bx = new float[n];
        var by = new float[n];
        var totals = new long[n];
        var whole = new ulong[1];
        for (var l = 0; l < _layers.Count; l++)
        {
            var layer = (byte)l;
            for (var i = 0; i < n; i++)
            {
                Fold(World.TrySense(_a, layer, xs[i], ys[i], out var v) ? 1u : 0u);
                Fold((ulong)(ushort)v);
                Fold(World.TrySenseGradient(_a, layer, xs[i], ys[i], out var gx, out var gy) ? 1u : 0u);
                FoldF(gx);
                FoldF(gy);
                Fold(World.TrySenseArea(_a, layer, xs[i], ys[i], reaches[i], out var total) ? 1u : 0u);
                Fold((ulong)total);
                Fold(World.TrySenseMax(_a, layer, xs[i], ys[i], reaches[i], out var best, out var mx, out var my) ? 1u : 0u);
                Fold((ulong)(ushort)best);
                FoldF(mx);
                FoldF(my);
                Fold(World.TrySenseNearest(_a, layer, xs[i], ys[i], reaches[i], thresholds[i], out var near, out var nx, out var ny) ? 1u : 0u);
                Fold((ulong)(ushort)near);
                FoldF(nx);
                FoldF(ny);
                Fold(World.Changed(_a, layer, xs[i], ys[i], reaches[i], _frames - 2) ? 1u : 0u);
                if (_ids.Count > 0)
                {
                    var ex = _ids[_reads.Next(_ids.Count)];
                    Fold(World.TrySense(_a, layer, xs[i], ys[i], ex, out var ev) ? 1u : 0u);
                    Fold((ulong)(ushort)ev);
                    Fold(World.TrySenseGradient(_a, layer, xs[i], ys[i], ex, out var egx, out var egy) ? 1u : 0u);
                    FoldF(egx);
                    FoldF(egy);
                    Fold(World.TrySenseArea(_a, layer, xs[i], ys[i], reaches[i], ex, out var et) ? 1u : 0u);
                    Fold((ulong)et);
                }

                var st = _stamps[_reads.Next(_stamps.Count)];
                Fold(World.TrySense(_a, layer, xs[i], ys[i], st, 3, out var sv) ? 1u : 0u);
                Fold((ulong)(ushort)sv);
                Fold(World.TrySenseGradient(_a, layer, xs[i], ys[i], st, 3, out var sgx, out var sgy) ? 1u : 0u);
                FoldF(sgx);
                FoldF(sgy);
            }

            fixed (float* px = xs, py = ys, pr = reaches, pgx = gxs, pgy = gys, pbx = bx, pby = by)
            fixed (short* pv = values, pt = thresholds)
            fixed (long* ptot = totals)
            fixed (ulong* pw = whole)
            {
                Fold((ulong)World.SenseColumn(_a, layer, px, py, n, pv, pw));
                foreach (var v in values) Fold((ulong)(ushort)v);
                Fold(whole[0]);
                Fold((ulong)World.SenseGradientColumn(_a, layer, px, py, null, n, pv, pgx, pgy, pw));
                for (var i = 0; i < n; i++)
                {
                    Fold((ulong)(ushort)values[i]);
                    FoldF(gxs[i]);
                    FoldF(gys[i]);
                }

                Fold(whole[0]);
                Fold((ulong)World.SenseAreaColumn(_a, layer, px, py, pr, null, n, ptot, pw));
                foreach (var t in totals) Fold((ulong)t);
                Fold((ulong)World.SenseMaxColumn(_a, layer, px, py, pr, n, pv, pbx, pby, pw));
                for (var i = 0; i < n; i++)
                {
                    Fold((ulong)(ushort)values[i]);
                    FoldF(bx[i]);
                    FoldF(by[i]);
                }

                Fold((ulong)World.SenseNearestColumn(_a, layer, px, py, pr, pt, n, pv, pbx, pby, pw));
                for (var i = 0; i < n; i++)
                {
                    Fold((ulong)(ushort)values[i]);
                    FoldF(bx[i]);
                    FoldF(by[i]);
                }

                Fold(whole[0]);
                Fold((ulong)World.ChangedMask(_a, layer, px, py, 6f, _frames - 2, n, pw));
                Fold(whole[0]);
            }

            for (var g = 0; g < _grids.Count; g++)
            {
                World.QueryGradient(_a, (byte)g, layer, xs[0], ys[0], out var qgx, out var qgy);
                Fold((ulong)qgx);
                Fold((ulong)qgy);
                Fold((ulong)World.QueryAt(_a, (byte)g, layer, xs[1], ys[1]));
                Fold((ulong)World.Query(_a, (byte)g, layer, 0, 0, 1 << _grids[g].power, 1 << _grids[g].power));
                Fold((ulong)World.QueryMax(_a, (byte)g, layer, out var qx, out var qy));
                Fold((ulong)qx);
                Fold((ulong)qy);
            }
        }
    }

    public Twin(int seed)
    {
        _seed = seed;
        _rng = new Random(seed);
    }

    void Note(string s)
    {
        if (Verbose) Console.WriteLine(s);
        Log += s + "\n";
        if (Log.Length > 200_000) Log = Log[^100_000..];
    }

    byte PickStamp()
    {
        return _stamps[_rng.Next(_stamps.Count)];
    }

    float Coord(int g)
    {
        var (_, x, _, size) = _grids[g];
        var r = _rng.Next(10);
        if (r == 0) return x - size * 0.25f + (float)_rng.NextDouble() * size * 0.2f;
        if (r == 1) return x + size * (1f + (float)_rng.NextDouble() * 0.1f);
        return x + (float)(_rng.NextDouble() * size);
    }

    public string? Run()
    {
        try
        {
            return RunInner();
        }
        finally
        {
            World.Free(_a);
            if (_twin) World.Free(_b);
            foreach (var s in _stamps) Stamp.Free(s);
        }
    }

    string? RunInner()
    {
        Setup();
        return RunFrames();
    }

    public void Teardown()
    {
        World.Free(_a);
        if (_twin) World.Free(_b);
        foreach (var s in _stamps) Stamp.Free(s);
    }

    public void Setup()
    {
        _a = World.New();
        var gridCount = _rng.Next(1, 4);
        for (var g = 0; g < gridCount; g++) AddGridSpec();
        foreach (var spec in _grids) Grid.New(_a, spec.power, spec.x, spec.y, spec.size);

        var baseCount = _rng.Next(1, 4);
        for (var l = 0; l < baseCount; l++)
        {
            var p = _rng.Next(4) switch
            {
                0 => Layer.Precision.Exact,
                1 => Layer.Precision.Cell,
                2 => Layer.Precision.Half,
                _ => MixedPrecision()
            };
            _layers.Add((0, 0, 0, 0, 0, 0, 0, 0, p));
            Layer.New(_a, p);
        }

        var derived = _rng.Next(0, 3);
        for (var d = 0; d < derived; d++) AddDerived(_a, true);

        var stampCount = _rng.Next(3, 8);
        for (var s = 0; s < stampCount; s++) _stamps.Add(NewStamp());
    }

    public string? RunFrames()
    {
        for (var frame = 0; frame < Frames; frame++)
        {
            var ops = _rng.Next(1, OpsPerFrame);
            for (var o = 0; o < ops; o++) Mutate();
            ProcessBoth();
            if (DigestMode)
            {
                ReadDigest();
                continue;
            }

            var err = Check();
            if (err != null) return err;
            if (UseSnapshot && !_twin && !_recording && _rng.Next(6) == 0)
            {
                err = StartTwin();
                if (err != null) return err;
            }
        }

        return null;
    }

    Layer.Precision MixedPrecision()
    {
        Layer.Precision.TryCreate(_rng.Next(0, 9), _rng.Next(0, 17), out var p);
        return p;
    }

    void AddGridSpec()
    {
        var power = _rng.Next(5, 8);
        var cells = 1 << power;
        var divisor = _rng.Next(5) switch { 0 => 1f, 1 => 2f, 2 => 0.5f, 3 => 3f, _ => 1.37f };
        var size = cells / divisor;
        var x = _rng.Next(-3, 4) * 8f + (_rng.Next(3) == 0 ? 0.3f : 0f);
        var y = _rng.Next(-3, 4) * 8f;
        _grids.Add((power, x, y, size));
    }

    void AddDerived(byte world, bool record)
    {
        var count = _layers.Count;
        var a = (byte)_rng.Next(count);
        var b = (byte)_rng.Next(count);
        var kind = _rng.Next(1, 5);
        var wa = _rng.Next(-3, 4);
        var wb = _rng.Next(-3, 4);
        var shift = _rng.Next(3) == 0 ? _rng.Next(1, 3) : 0;
        var lo = (short)_rng.Next(-200, 200);
        var hi = (short)(lo + _rng.Next(0, 400));
        if (record) _layers.Add((kind, a, b, wa, wb, shift, lo, hi, default));
        CreateDerived(world, _layers[^1]);
    }

    static byte CreateDerived(byte world, (int kind, byte a, byte b, int wa, int wb, int shift, short lo, short hi, Layer.Precision p) d)
    {
        return d.kind switch
        {
            1 => Layer.Sum(world, d.a, d.wa, d.b, d.wb, d.shift),
            2 => Layer.Min(world, d.a, d.b),
            3 => Layer.Max(world, d.a, d.b),
            _ => Layer.Mask(world, d.a, d.b, d.lo, d.hi)
        };
    }

    byte NewStamp()
    {
        var v = (sbyte)(_rng.Next(2) == 0 ? _rng.Next(8, 128) : -_rng.Next(8, 129));
        switch (_rng.Next(7))
        {
            case 0: return Stamp.Box((ushort)_rng.Next(1, 9), (ushort)_rng.Next(1, 9), v);
            case 1: return Stamp.Tent((ushort)_rng.Next(1, 9), (ushort)_rng.Next(1, 9), v);
            case 2: return Stamp.Bell((ushort)_rng.Next(1, 9), (ushort)_rng.Next(1, 9), v);
            case 3: return Stamp.Disk((ushort)_rng.Next(1, 6), v, (ushort)(_rng.Next(3) == 0 ? _rng.Next(1, 360) : 360));
            case 4: return Stamp.Cone((ushort)_rng.Next(1, 6), v, (ushort)(_rng.Next(3) == 0 ? _rng.Next(1, 360) : 360));
            case 5: return Stamp.Dome((ushort)_rng.Next(1, 6), v, (ushort)(_rng.Next(3) == 0 ? _rng.Next(1, 360) : 360));
            default:
                var w = _rng.Next(1, 7);
                var h = _rng.Next(1, 7);
                var data = new sbyte[w * h];
                for (var i = 0; i < data.Length; i++) data[i] = (sbyte)_rng.Next(-128, 128);
                return Stamp.New(data, (ushort)w, (ushort)h);
        }
    }

    World.SourceId PickId(out World.SourceId twinId)
    {
        twinId = default;
        if (_ids.Count == 0) return default;
        var k = _rng.Next(_ids.Count);
        if (RetireRewound && _retired.Contains(k)) return default;
        twinId = _twin ? _twinIds[k] : default;
        return _ids[k];
    }

    void Mutate()
    {
        var r = _rng.Next(100);
        var g = _rng.Next(_grids.Count);
        var baseLayers = 0;
        foreach (var l in _layers)
            if (l.kind == 0) baseLayers++;
        if (r < 25 || _ids.Count == 0)
        {
            var layer = (byte)_rng.Next(baseLayers);
            var x = Coord(g);
            var y = Coord(g);
            var stamp = PickStamp();
            var gain = (sbyte)_rng.Next(-20, 21);
            if (UseBatch && _rng.Next(3) == 0)
            {
                var heading = UseTurnScale ? (float)(_rng.NextDouble() * 7 - 1) : 0f;
                var scale = UseTurnScale && _rng.Next(2) == 0 ? (float)(0.25 + _rng.NextDouble() * 2) : 1f;
                var cmd = new[] { World.SourceCommand.Place(layer, x, y, stamp, gain, heading, scale) };
                var res = new World.SourceResult[1];
                World.ApplyBatch(_a, cmd, res);
                _ids.Add(res[0].SourceId);
                Note($"batch place l{layer} ({x},{y}) s{stamp} g{gain} h{heading} sc{scale} -> {res[0].Status} {res[0].SourceId}");
                if (_twin)
                {
                    var res2 = new World.SourceResult[1];
                    World.ApplyBatch(_b, cmd, res2);
                    _twinIds.Add(res2[0].SourceId);
                    if ((!IgnoreIds && !res2[0].SourceId.Equals(res[0].SourceId)) || res2[0].Status != res[0].Status)
                        throw new TwinMismatch($"batch place id {res[0].SourceId} vs twin {res2[0].SourceId}");
                }
            }
            else
            {
                var id = World.Place(_a, layer, x, y, stamp, gain);
                _ids.Add(id);
                Note($"place l{layer} ({x},{y}) s{stamp} g{gain} -> {id}");
                if (_twin)
                {
                    var id2 = World.Place(_b, layer, x, y, stamp, gain);
                    _twinIds.Add(id2);
                    if (!IgnoreIds && !id2.Equals(id)) throw new TwinMismatch($"place id {id} vs twin {id2}");
                }
            }

            return;
        }

        var src = PickId(out var twinSrc);
        if (r < 45)
        {
            var x = Coord(g);
            var y = Coord(g);
            Note($"move {src} ({x},{y})");
            Both(w => World.Move(w, w == _a ? src : twinSrc, x, y));
        }
        else if (r < 52 && UseTurnScale)
        {
            var angle = (float)(_rng.NextDouble() * 14 - 7);
            Note($"turn {src} {angle}");
            Both(w => World.Turn(w, w == _a ? src : twinSrc, angle));
        }
        else if (r < 57 && UseTurnScale)
        {
            var scale = (float)(0.1 + _rng.NextDouble() * 3);
            Note($"scale {src} {scale}");
            Both(w => World.Scale(w, w == _a ? src : twinSrc, scale));
        }
        else if (r < 63)
        {
            var gain = (sbyte)_rng.Next(-20, 21);
            Note($"gain {src} {gain}");
            Both(w => World.SetGain(w, w == _a ? src : twinSrc, gain));
        }
        else if (r < 71)
        {
            Note($"remove {src}");
            Both(w => World.Remove(w, w == _a ? src : twinSrc));
        }
        else if (r < 77 && UseFadeExpire)
        {
            var gain = (sbyte)_rng.Next(-20, 21);
            var ticks = _rng.Next(0, 12);
            Note($"fade {src} {gain} {ticks}");
            Both(w => World.Fade(w, w == _a ? src : twinSrc, gain, ticks));
        }
        else if (r < 81 && UseFadeExpire)
        {
            var ticks = _rng.Next(0, 10);
            Note($"expire {src} {ticks}");
            Both(w => World.Expire(w, w == _a ? src : twinSrc, ticks));
        }
        else if (r < 86 && UseBatch)
        {
            BatchUpdate();
        }
        else if (r < 89 && UseSync)
        {
            SyncRows(g);
        }
        else if (r < 93 && UseRewind)
        {
            if (!_recording)
            {
                Note("record");
                BothVoid(w => World.Record(w));
                _recording = true;
                _recordStart = _ids.Count;
            }
            else if (_rng.Next(3) == 0)
            {
                Note("stop");
                BothVoid(w => World.StopRecording(w));
                _recording = false;
            }
            else
            {
                Note("rewind");
                BothVoid(w => World.Rewind(w));
                for (var q = _recordStart; q < _ids.Count; q++) _retired.Add(q);
                _recording = false;
            }
        }
        else if (r < 94 && UseLateGrid && _grids.Count < 4)
        {
            AddGridSpec();
            var spec = _grids[^1];
            Note($"late grid {spec}");
            BothVoid(w => Grid.New(w, spec.power, spec.x, spec.y, spec.size));
        }
        else if (r < 95 && _layers.Count < 8)
        {
            AddDerived(_a, true);
            Note($"late derived {_layers[^1]}");
            if (_twin) CreateDerived(_b, _layers[^1]);
        }
        else if (r < 97 && UseClear)
        {
            Note("clear");
            BothVoid(w => World.Clear(w));
        }
    }

    public bool UseClear;

    void BatchUpdate()
    {
        var n = _rng.Next(1, 6);
        var cmds = new World.SourceCommand[n];
        var cmds2 = new World.SourceCommand[n];
        var g = _rng.Next(_grids.Count);
        for (var i = 0; i < n; i++)
        {
            var src = PickId(out var twinSrc);
            var x = Coord(g);
            var y = Coord(g);
            var heading = (float)(_rng.NextDouble() * 7);
            var scale = (float)(0.25 + _rng.NextDouble() * 2);
            var gain = (sbyte)_rng.Next(-20, 21);
            var ticks = _rng.Next(0, 8);
            switch (_rng.Next(UseTurnScale ? 9 : 5))
            {
                case 0:
                    cmds[i] = World.SourceCommand.Move(src, x, y);
                    cmds2[i] = World.SourceCommand.Move(twinSrc, x, y);
                    break;
                case 1:
                    cmds[i] = World.SourceCommand.SetGain(src, gain);
                    cmds2[i] = World.SourceCommand.SetGain(twinSrc, gain);
                    break;
                case 2:
                    cmds[i] = World.SourceCommand.Remove(src);
                    cmds2[i] = World.SourceCommand.Remove(twinSrc);
                    break;
                case 3:
                    cmds[i] = UseFadeExpire ? World.SourceCommand.Fade(src, gain, ticks) : World.SourceCommand.SetGain(src, gain);
                    cmds2[i] = UseFadeExpire ? World.SourceCommand.Fade(twinSrc, gain, ticks) : World.SourceCommand.SetGain(twinSrc, gain);
                    break;
                case 4:
                    cmds[i] = UseFadeExpire ? World.SourceCommand.Expire(src, ticks) : World.SourceCommand.Move(src, x, y);
                    cmds2[i] = UseFadeExpire ? World.SourceCommand.Expire(twinSrc, ticks) : World.SourceCommand.Move(twinSrc, x, y);
                    break;
                case 5:
                    cmds[i] = World.SourceCommand.Turn(src, heading);
                    cmds2[i] = World.SourceCommand.Turn(twinSrc, heading);
                    break;
                case 6:
                    cmds[i] = World.SourceCommand.Scale(src, scale);
                    cmds2[i] = World.SourceCommand.Scale(twinSrc, scale);
                    break;
                case 7:
                    cmds[i] = World.SourceCommand.UpdateTransform(src, x, y, heading, scale);
                    cmds2[i] = World.SourceCommand.UpdateTransform(twinSrc, x, y, heading, scale);
                    break;
                default:
                    cmds[i] = World.SourceCommand.Update(src, x, y, heading, scale, gain);
                    cmds2[i] = World.SourceCommand.Update(twinSrc, x, y, heading, scale, gain);
                    break;
            }

            Note($"  batch[{i}] {src} x{x} y{y} h{heading} sc{scale} g{gain} t{ticks}");
        }

        var res = new World.SourceResult[n];
        var st = World.ApplyBatch(_a, cmds, res);
        Note($"batch {n} -> {st}");
        if (_twin)
        {
            var res2 = new World.SourceResult[n];
            var st2 = World.ApplyBatch(_b, cmds2, res2);
            if (st != st2) throw new TwinMismatch($"batch status {st} vs {st2}");
            for (var i = 0; i < n; i++)
                if (res[i].Status != res2[i].Status)
                    throw new TwinMismatch($"batch row {i} {res[i].Status} vs {res2[i].Status}");
        }
    }

    void SyncRows(int g)
    {
        var n = _rng.Next(1, 6);
        var ids = new World.SourceId[n];
        var ids2 = new World.SourceId[n];
        var xs = new float[n];
        var ys = new float[n];
        var hs = new float[n];
        var ss = new float[n];
        var useT = _rng.Next(3) == 0;
        for (var i = 0; i < n; i++)
        {
            ids[i] = PickId(out ids2[i]);
            xs[i] = Coord(g);
            ys[i] = Coord(g);
            hs[i] = (float)(_rng.NextDouble() * 7);
            ss[i] = (float)(0.25 + _rng.NextDouble() * 2);
        }

        Note($"sync{(useT ? "T" : "")} {string.Join(",", ids)} xs {string.Join(",", xs)} ys {string.Join(",", ys)} hs {string.Join(",", hs)} ss {string.Join(",", ss)}");
        fixed (World.SourceId* pi = ids, pi2 = ids2)
        fixed (float* px = xs, py = ys, ph = hs, ps = ss)
        {
            if (useT && UseTurnScale)
            {
                var range = new World.TransformRange { Sources = pi, Xs = px, Ys = py, Headings = ph, Scales = ps, Count = n };
                World.SyncTransforms(World.Capture(_a), new[] { range });
                if (_twin)
                {
                    range.Sources = pi2;
                    World.SyncTransforms(World.Capture(_b), new[] { range });
                }
            }
            else
            {
                World.Sync(_a, pi, px, py, n);
                if (_twin) World.Sync(_b, pi2, px, py, n);
            }
        }
    }

    void Both(Func<byte, World.WriteStatus> op)
    {
        var s1 = op(_a);
        if (_twin)
        {
            var s2 = op(_b);
            if (s1 != s2) throw new TwinMismatch($"status {s1} vs twin {s2}");
        }
    }

    void BothVoid(Action<byte> op)
    {
        op(_a);
        if (_twin) op(_b);
    }

    void ProcessBoth()
    {
        World.Process(_a);
        if (_twin) World.Process(_b);
        _frames++;
        Note($"process f{_frames}");
    }

    string? StartTwin()
    {
        var size = World.SnapshotSize(_a);
        if (size == 0) return null;
        var buffer = new byte[size];
        if (!World.TrySnapshot(_a, buffer, out _)) return "snapshot failed";
        _b = World.New();
        if (!World.TryRestore(_b, buffer)) return $"restore failed f{_frames}";
        _twin = true;
        _twinIds.Clear();
        _twinIds.AddRange(_ids);
        Note($"twin restored f{_frames} size {size}");
        return Compare(_a, _b, "restore");
    }

    string? Check()
    {
        try
        {
            if (_twin)
            {
                var e = Compare(_a, _b, "twin");
                if (e != null) return e;
            }

            return Rebuild();
        }
        catch (TwinMismatch m)
        {
            return m.Message;
        }
    }

    string? Compare(byte a, byte b, string what)
    {
        if (World.Tick(a) != World.Tick(b)) return $"{what} tick {World.Tick(a)} vs {World.Tick(b)}";
        for (var g = 0; g < _grids.Count; g++)
        {
            var cells = 1 << _grids[g].power;
            var pa = new short[cells * cells];
            var pb = new short[cells * cells];
            for (var l = 0; l < _layers.Count; l++)
            {
                fixed (short* p1 = pa, p2 = pb)
                {
                    World.QueryRegion(a, (byte)g, (byte)l, 0, 0, cells, cells, p1);
                    World.QueryRegion(b, (byte)g, (byte)l, 0, 0, cells, cells, p2);
                }

                for (var c = 0; c < pa.Length; c++)
                    if (pa[c] != pb[c])
                        return $"{what} f{_frames} g{g} l{l} cell ({c % cells},{c / cells}) {pa[c]} vs {pb[c]}";
                if (World.LayerHash(a, (byte)g, (byte)l) != World.LayerHash(b, (byte)g, (byte)l))
                    return $"{what} f{_frames} g{g} l{l} layer hash differs";
                if (World.Query(a, (byte)g, (byte)l, 0, 0, cells, cells) != World.Query(b, (byte)g, (byte)l, 0, 0, cells, cells))
                    return $"{what} f{_frames} g{g} l{l} sum differs";
                var m1 = World.QueryMax(a, (byte)g, (byte)l, out var x1, out var y1);
                var m2 = World.QueryMax(b, (byte)g, (byte)l, out var x2, out var y2);
                if (m1 != m2 || x1 != x2 || y1 != y2) return $"{what} f{_frames} g{g} l{l} max {m1}@{x1},{y1} vs {m2}@{x2},{y2}";
                var t1 = new int[4096];
                var t2 = new int[4096];
                for (var since = _frames - 3; since < _frames; since++)
                {
                    int n1, n2;
                    fixed (int* q1 = t1, q2 = t2)
                    {
                        n1 = World.ChangedTiles(a, (byte)g, (byte)l, since, q1);
                        n2 = World.ChangedTiles(b, (byte)g, (byte)l, since, q2);
                    }

                    if (n1 != n2) return $"{what} f{_frames} g{g} l{l} changed since {since}: {n1} vs {n2}";
                }
            }
        }

        var lastA = new Dictionary<World.SourceId, int>();
        var lastB = new Dictionary<World.SourceId, int>();
        for (var k = 0; k < _ids.Count; k++)
        {
            lastA[_ids[k]] = k;
            if (what != "restore") lastB[_twinIds[k]] = k;
        }

        for (var k = 0; k < _ids.Count; k++)
        {
            if (lastA[_ids[k]] != k || (what != "restore" && lastB[_twinIds[k]] != k)) continue;
            var fa = World.TryGetSourceSpec(a, _ids[k], out var sa);
            var fb = World.TryGetSourceSpec(b, what == "restore" ? _ids[k] : _twinIds[k], out var sb);
            if (fa != fb || (fa && !sa.Equals(sb))) return $"{what} f{_frames} source k{k} {_ids[k]} / {(what == "restore" ? _ids[k] : _twinIds[k])} spec differs {fa} {fb}: ({sa.X},{sa.Y},{sa.HeadingRadians},{sa.Scale},{sa.Gain},{sa.Layer},{sa.Stamp}) vs ({sb.X},{sb.Y},{sb.HeadingRadians},{sb.Scale},{sb.Gain},{sb.Layer},{sb.Stamp})";
            var ga = World.TryGetSchedule(a, _ids[k], out var g1, out var t1a, out var e1, out var x1, out var y1, out var z1);
            var gb = World.TryGetSchedule(b, what == "restore" ? _ids[k] : _twinIds[k], out var g2, out var t2a, out var e2, out var x2, out var y2, out var z2);
            if (ga != gb || g1 != g2 || t1a != t2a || e1 != e2 || x1 != x2 || y1 != y2 || z1 != z2)
                return $"{what} f{_frames} source {_ids[k]} schedule differs";
        }

        return null;
    }

    string? Rebuild()
    {
        var r = World.New();
        try
        {
            foreach (var spec in _grids) Grid.New(r, spec.power, spec.x, spec.y, spec.size);
            foreach (var l in _layers)
            {
                if (l.kind == 0) Layer.New(r, l.p);
                else CreateDerived(r, l);
            }

            var cmds = new List<World.SourceCommand>();
            var seen = new HashSet<World.SourceId>();
            foreach (var id in _ids)
            {
                if (!seen.Add(id)) continue;
                if (!World.TryGetSourceSpec(_a, id, out var spec)) continue;
                cmds.Add(World.SourceCommand.Place(spec.Layer, spec.X, spec.Y, spec.Stamp, spec.Gain,
                    spec.HeadingRadians + MathF.PI / 65536f, spec.Scale));
            }

            var res = new World.SourceResult[cmds.Count];
            World.ApplyBatch(r, cmds.ToArray(), res);
            for (var i = 0; i < res.Length; i++)
                if (res[i].Status != World.SourceResultStatus.Applied)
                    return $"rebuild place {i} {res[i].Status}";
            World.Process(r);

            for (var g = 0; g < _grids.Count; g++)
            {
                var cells = 1 << _grids[g].power;
                var pa = new short[cells * cells];
                var pb = new short[cells * cells];
                for (var l = 0; l < _layers.Count; l++)
                {
                    fixed (short* p1 = pa, p2 = pb)
                    {
                        World.QueryRegion(_a, (byte)g, (byte)l, 0, 0, cells, cells, p1);
                        World.QueryRegion(r, (byte)g, (byte)l, 0, 0, cells, cells, p2);
                    }

                    for (var c = 0; c < pa.Length; c++)
                        if (pa[c] != pb[c])
                            return $"rebuild f{_frames} g{g} l{l} cell ({c % cells},{c / cells}) {pa[c]} vs rebuilt {pb[c]}";
                    if (World.Query(_a, (byte)g, (byte)l, 0, 0, cells, cells) != World.Query(r, (byte)g, (byte)l, 0, 0, cells, cells))
                        return $"rebuild f{_frames} g{g} l{l} sum differs";
                    var m1 = World.QueryMax(_a, (byte)g, (byte)l, out var x1, out var y1);
                    var m2 = World.QueryMax(r, (byte)g, (byte)l, out var x2, out var y2);
                    if (m1 != m2 || x1 != x2 || y1 != y2) return $"rebuild f{_frames} g{g} l{l} max {m1}@{x1},{y1} vs {m2}@{x2},{y2}";
                    if (World.LayerHash(_a, (byte)g, (byte)l) != World.LayerHash(r, (byte)g, (byte)l))
                        return $"rebuild f{_frames} g{g} l{l} layer hash differs";
                }
            }
        }
        finally
        {
            World.Free(r);
        }

        return null;
    }
}

sealed class TwinMismatch(string message) : Exception(message);
