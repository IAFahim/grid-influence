using System.Diagnostics;
using Gi;

internal sealed unsafe class Crowd : IDisposable
{
    private const int Power = 10;
    private const int Cells = 1 << Power;
    private const float Low = 64f;
    private const float High = 960f;
    private const float Speed = 0.25f;
    private const float Tau = 12f;
    private const float TauNow = 4f;
    private const int Patch = 4;
    private const int PatchNow = 2;
    private const int Body = 5;
    private const sbyte BodyValue = 8;
    private const int KernelHalf = 8;
    private const int KernelSide = 2 * KernelHalf + 1;
    private const sbyte Core = 100;
    private const float WeightPreferred = 1f / (Speed * Speed);
    private const float WeightSmooth = 0.25f / (Speed * Speed);
    private const float WeightAhead = 1.5f / BodyValue;
    private const float WeightNow = 3f / BodyValue;
    private const float WeightWall = 4f / Core;
    private const int CandidateCount = 9;
    private const int SortEvery = 32;

    private static readonly float[] Cos = [1f, 0.8660254f, 0.8660254f, 0.5f, 0.5f, 1f, 0.70710677f, 0.70710677f, 1f];
    private static readonly float[] Sin = [0f, -0.5f, 0.5f, -0.8660254f, 0.8660254f, 0f, -0.70710677f, 0.70710677f, 0f];
    private static readonly float[] Scale = [1f, 1f, 1f, 1f, 1f, 0.5f, 0.5f, 0.5f, 0f];
    private static readonly float[] LeftBias = [0f, 0f, 0.1f, 0f, 0.1f, 0f, 0f, 0.1f, 0f];

    private readonly int _n;
    private readonly bool _steer;
    private readonly byte _world;
    private readonly byte _grid;
    private readonly byte _ahead;
    private readonly byte _now;
    private readonly byte _walls;
    private readonly byte _body;
    private readonly short[] _kernel = new short[KernelSide * KernelSide];
    private readonly float[] _x, _y, _vx, _vy, _px, _py, _nextX, _nextY, _aheadX, _aheadY, _goalX, _goalY;
    private readonly int[] _bucketStart = new int[Cells * Cells + 1];
    private readonly int[] _bucketOrder;
    private readonly uint[] _keys;
    private readonly int[] _permutation;
    private readonly ulong[] _sortScratch;
    private readonly float[] _gather;
    private readonly Workers _workers;
    private readonly Action<int, int> _score;
    private ulong _rng = 0x9E3779B97F4A7C15ul;
    private int _frame;

    public Crowd(int n, int threads, bool steer)
    {
        _n = n;
        _steer = steer;
        _x = new float[n];
        _y = new float[n];
        _vx = new float[n];
        _vy = new float[n];
        _px = new float[n];
        _py = new float[n];
        _nextX = new float[n];
        _nextY = new float[n];
        _aheadX = new float[n];
        _aheadY = new float[n];
        _goalX = new float[n];
        _goalY = new float[n];
        _bucketOrder = new int[n];
        _keys = new uint[n];
        _permutation = new int[n];
        _sortScratch = new ulong[2 * n];
        _gather = new float[n];
        _world = World.New();
        _grid = Grid.New(_world, Power, 0f, 0f, Cells);
        _ahead = Layer.New(_world, Layer.Residency.Transient, Layer.Precision.Cell);
        _now = Layer.New(_world, Layer.Residency.Transient, Layer.Precision.Cell);
        _walls = Layer.New(_world, Layer.Precision.Cell);
        _body = Stamp.Box(_world, Body, Body, BodyValue);
        BuildArena();
        ProbeKernel();
        for (var i = 0; i < n; i++)
        {
            Spot(out _x[i], out _y[i]);
            Spot(out _goalX[i], out _goalY[i]);
        }

        _workers = new Workers(threads);
        _score = (worker, workers) =>
        {
            var per = (_n + workers - 1) / workers;
            var start = Math.Min(_n, worker * per);
            Score(start, Math.Min(_n, start + per));
        };
    }

    public long[] Ticks { get; } = new long[4];

    public long GuardStops { get; private set; }

    public long WorkerAllocated => _workers.Allocated;

    public void Frame()
    {
        var start = Stopwatch.GetTimestamp();
        if (_frame++ % SortEvery == 0) Sort();
        Prefer();
        if (_steer)
        {
            for (var i = 0; i < _n; i++)
            {
                _aheadX[i] = _x[i] + _vx[i] * Tau;
                _aheadY[i] = _y[i] + _vy[i] * Tau;
            }

            World.Splat(_world, _ahead, _aheadX, _aheadY, _body, 1);
            World.Splat(_world, _now, _x, _y, _body, 1);
            var splatted = Stopwatch.GetTimestamp();
            World.Process(_world);
            var processed = Stopwatch.GetTimestamp();
            _workers.Run(_score);
            var scored = Stopwatch.GetTimestamp();
            Ticks[0] += splatted - start;
            Ticks[1] += processed - splatted;
            Ticks[2] += scored - processed;
            start = scored;
        }
        else
        {
            _px.CopyTo(_nextX, 0);
            _py.CopyTo(_nextY, 0);
        }

        Integrate();
        Ticks[3] += Stopwatch.GetTimestamp() - start;
    }

    private void BuildArena()
    {
        var side = Stamp.Wall(_world, 224, 2, 3, Core, oneSided: true);
        var inner = Stamp.Wall(_world, 160, 2, 3, Core);
        for (var s = 0; s < 4; s++)
        {
            var along = Low + (s + 0.5f) * 224f;
            Place(side, along, Low, 0);
            Place(side, High, along, 1);
            Place(side, Low + High - along, High, 2);
            Place(side, Low, Low + High - along, 3);
        }

        for (var r = 0; r < 3; r++)
        for (var c = 0; c < 3; c++)
            Place(inner, 288f + c * 224f, 288f + r * 224f, (r + c) % 2);
        World.Process(_world);
    }

    private void Sort()
    {
        Grid.SpatialKeys(_world, _grid, _x, _y, _keys);
        Grid.SortByKeys(_keys, _permutation, _sortScratch);
        foreach (var column in (ReadOnlySpan<float[]>)[_x, _y, _vx, _vy, _goalX, _goalY])
        {
            for (var i = 0; i < _n; i++) _gather[i] = column[_permutation[i]];
            _gather.CopyTo(column, 0);
        }
    }

    private void Place(byte stamp, float x, float y, int quarterTurns)
    {
        var id = World.Place(_world, _walls, x, y, stamp, 1);
        if (quarterTurns != 0) World.Turn(_world, id, quarterTurns * (MathF.PI / 2f));
    }

    private void ProbeKernel()
    {
        var probe = World.New();
        var grid = Grid.New(probe, 6, 0f, 0f, 64f);
        var layer = Layer.New(probe, Layer.Residency.Transient, Layer.Precision.Cell);
        var body = Stamp.Box(probe, Body, Body, BodyValue);
        World.Splat(probe, layer, [32.5f], [32.5f], body, 1);
        World.Process(probe);
        var view = World.View(probe, grid, layer);
        for (var dy = -KernelHalf; dy <= KernelHalf; dy++)
        for (var dx = -KernelHalf; dx <= KernelHalf; dx++)
            _kernel[(dy + KernelHalf) * KernelSide + dx + KernelHalf] = view[32 + dx, 32 + dy];
        World.Free(probe);
    }

    public bool OwnSplatMatchesTrySense()
    {
        Prefer();
        for (var i = 0; i < _n; i++)
        {
            _aheadX[i] = _x[i] + _px[i] * Tau;
            _aheadY[i] = _y[i] + _py[i] * Tau;
        }

        World.Splat(_world, _ahead, _aheadX, _aheadY, _body, 1);
        World.Process(_world);
        var view = World.View(_world, _grid, _ahead);
        for (var i = 0; i < Math.Min(_n, 2_000); i++)
        {
            var ax = (int)MathF.Floor(_aheadX[i]);
            var ay = (int)MathF.Floor(_aheadY[i]);
            for (var j = 0; j < CandidateCount; j++)
            {
                var sx = (int)MathF.Floor(_x[i] + Candidate(_px[i], _py[i], j, out var ky) * Tau);
                var sy = (int)MathF.Floor(_y[i] + ky * Tau);
                if (!World.TrySense(_world, _ahead, sx + 0.5f, sy + 0.5f, _body, 1, _aheadX[i], _aheadY[i], out var others) ||
                    others != view[sx, sy] - Kernel(sx - ax, sy - ay)) return false;
            }
        }

        World.Process(_world);
        return true;
    }

    private void Score(int start, int end)
    {
        var ahead = World.View(_world, _grid, _ahead);
        var now = World.View(_world, _grid, _now);
        var walls = World.View(_world, _grid, _walls);
        for (var i = start; i < end; i++)
        {
            var x = _x[i];
            var y = _y[i];
            var px = _px[i];
            var py = _py[i];
            var cx = (int)MathF.Floor(x);
            var cy = (int)MathF.Floor(y);
            var ax = (int)MathF.Floor(_aheadX[i]);
            var ay = (int)MathF.Floor(_aheadY[i]);
            var aheadPage = ahead.TryWindow(cx, cy, Patch, out var aheadCells, out var aheadStride);
            var nowPage = now.TryWindow(cx, cy, PatchNow, out var nowCells, out var nowStride);
            var wallPage = walls.TryWindow(cx, cy, PatchNow, out var wallCells, out var wallStride);
            var best = float.MaxValue;
            var bestX = 0f;
            var bestY = 0f;
            for (var j = 0; j < CandidateCount; j++)
            {
                var kx = Candidate(px, py, j, out var ky);
                var cost = WeightPreferred * (Square(kx - px) + Square(ky - py)) +
                           WeightSmooth * (Square(kx - _vx[i]) + Square(ky - _vy[i])) + LeftBias[j];
                var sx = (int)MathF.Floor(x + kx * Tau);
                var sy = (int)MathF.Floor(y + ky * Tau);
                var others = aheadPage ? aheadCells[(sy - cy) * aheadStride + sx - cx] : ahead[sx, sy];
                cost += WeightAhead * (others - Kernel(sx - ax, sy - ay));
                var qx = (int)MathF.Floor(x + kx * TauNow);
                var qy = (int)MathF.Floor(y + ky * TauNow);
                var near = nowPage ? nowCells[(qy - cy) * nowStride + qx - cx] : now[qx, qy];
                var wall = wallPage ? wallCells[(qy - cy) * wallStride + qx - cx] : walls[qx, qy];
                cost += WeightNow * (near - Kernel(qx - cx, qy - cy)) + WeightWall * wall;
                if (cost >= best) continue;
                best = cost;
                bestX = kx;
                bestY = ky;
            }

            _nextX[i] = bestX;
            _nextY[i] = bestY;
        }
    }

    private void Prefer()
    {
        for (var i = 0; i < _n; i++)
        {
            var dx = _goalX[i] - _x[i];
            var dy = _goalY[i] - _y[i];
            var d2 = dx * dx + dy * dy;
            if (d2 < 1f)
            {
                Spot(out _goalX[i], out _goalY[i]);
                dx = _goalX[i] - _x[i];
                dy = _goalY[i] - _y[i];
                d2 = dx * dx + dy * dy;
            }

            var d = MathF.Sqrt(d2);
            var s = d > 0f ? MathF.Min(Speed, d) / d : 0f;
            _px[i] = dx * s;
            _py[i] = dy * s;
        }
    }

    private void Integrate()
    {
        var walls = World.View(_world, _grid, _walls);
        for (var i = 0; i < _n; i++)
        {
            var vx = _nextX[i];
            var vy = _nextY[i];
            var s = MathF.Sqrt(vx * vx + vy * vy);
            if (s > 0f && walls.Raycast(_x[i], _y[i], vx, vy, s, Core, out _, out _, out _))
            {
                vx = 0f;
                vy = 0f;
                GuardStops++;
            }

            _vx[i] = vx;
            _vy[i] = vy;
            _x[i] += vx;
            _y[i] += vy;
        }
    }

    private void Spot(out float x, out float y)
    {
        var walls = World.View(_world, _grid, _walls);
        do
        {
            x = Low + 8f + Unit() * (High - Low - 16f);
            y = Low + 8f + Unit() * (High - Low - 16f);
        } while (walls.At(x, y) != 0);
    }

    public long DeepOverlaps()
    {
        Array.Clear(_bucketStart);
        for (var i = 0; i < _n; i++) _bucketStart[Bucket(_x[i], _y[i]) + 1]++;
        for (var b = 0; b < Cells * Cells; b++) _bucketStart[b + 1] += _bucketStart[b];
        for (var i = 0; i < _n; i++) _bucketOrder[_bucketStart[Bucket(_x[i], _y[i])]++] = i;
        for (var b = Cells * Cells; b > 0; b--) _bucketStart[b] = _bucketStart[b - 1];
        _bucketStart[0] = 0;
        long pairs = 0;
        for (var i = 0; i < _n; i++)
        {
            var bx = (int)_x[i];
            var by = (int)_y[i];
            for (var y = Math.Max(0, by - 1); y <= Math.Min(Cells - 1, by + 1); y++)
            for (var x = Math.Max(0, bx - 1); x <= Math.Min(Cells - 1, bx + 1); x++)
            for (var p = _bucketStart[y * Cells + x]; p < _bucketStart[y * Cells + x + 1]; p++)
            {
                var j = _bucketOrder[p];
                if (j > i && Square(_x[j] - _x[i]) + Square(_y[j] - _y[i]) < 1f) pairs++;
            }
        }

        return pairs;
    }

    public int Escapes()
    {
        var escaped = 0;
        for (var i = 0; i < _n; i++)
            if (_x[i] < Low || _x[i] > High || _y[i] < Low || _y[i] > High) escaped++;
        return escaped;
    }

    public ulong Hash()
    {
        var h = 14695981039346656037ul;
        for (var i = 0; i < _n; i++)
        {
            h = (h ^ BitConverter.SingleToUInt32Bits(_x[i])) * 1099511628211ul;
            h = (h ^ BitConverter.SingleToUInt32Bits(_y[i])) * 1099511628211ul;
        }

        return h;
    }

    public void ResetCounters()
    {
        GuardStops = 0;
        Array.Clear(Ticks);
        _workers.ResetAllocated();
    }

    public void Dispose()
    {
        _workers.Dispose();
        World.Free(_world);
    }

    private static float Candidate(float px, float py, int j, out float ky)
    {
        ky = (px * Sin[j] + py * Cos[j]) * Scale[j];
        return (px * Cos[j] - py * Sin[j]) * Scale[j];
    }

    private short Kernel(int dx, int dy) => _kernel[(dy + KernelHalf) * KernelSide + dx + KernelHalf];

    private static int Bucket(float x, float y) => Math.Clamp((int)y, 0, Cells - 1) * Cells + Math.Clamp((int)x, 0, Cells - 1);

    private static float Square(float v) => v * v;

    private float Unit()
    {
        _rng += 0x9E3779B97F4A7C15ul;
        var z = _rng;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9ul;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBul;
        return ((z ^ (z >> 31)) >> 40) * (1f / (1 << 24));
    }
}
