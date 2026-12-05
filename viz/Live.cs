using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using Gi;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

internal static class Live
{
    internal const float WorldUnits = 256f;
    private const int CellCount = 256;
    private const int SheepCount = 120;
    private const int WolfCount = 8;
    private const int FoodClusterCount = 6;
    internal const double TickSeconds = 0.05;
    private const int PaintFadeTicks = 300;

    private const float CrowdReach = 4f;
    internal const long Crowded = 4000;

    internal static byte WorldId;
    private static byte _gridOne;
    private static byte _gridHalf;
    internal static byte Food;
    internal static byte Threat;
    internal static byte Herd;
    private static byte _calm;

    private static byte _foodCrumb;
    private static byte _wolfAura;
    private static byte _fearBrush;
    private static byte _herdPing;

    private static Random _rng = new(42);
    private static LiveSheep[] _sheep = [];
    private static LiveWolf[] _wolves = [];
    private static World.SourceId _fearSource;
    private static float _lastPaintX = -99f;
    private static float _lastPaintY = -99f;
    private static int _eaten;
    private static double _time;
    private static long _tick;
    private static long _queries;
    private static long _queriesAtStat;
    private static double _simMs;
    private static long _maxAlloc;
    private static volatile bool _running = true;
    private static readonly Stopwatch Watch = new();
    private static int _recordTicks;
    private static int _snapTicks;
    private static int _snapSlot;
    private static readonly float[] SheepSnaps = new float[6 * SheepCount * 2];
    private static readonly float[] WolfSnaps = new float[6 * WolfCount * 2];

    private static readonly ConcurrentQueue<ClientOp> Ops = new();
    private static readonly List<WebSocket> Sockets = [];

    private static readonly byte[] Frame =
        new byte[16 + 8 * (SheepCount + WolfCount) + 6 * CellCount * CellCount];

    internal static int CrowdedSheep;

    internal static void Run(string[] args)
    {
        var port = 8740;
        foreach (var a in args)
            if (int.TryParse(a, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) && p is > 0 and < 65536)
                port = p;

        WorldId = World.New();
        _foodCrumb = Stamp.Box(WorldId, 3, 3, 40);
        _wolfAura = Stamp.Cone(WorldId, 20, 110, 100);
        _fearBrush = Gaussian(WorldId, 15, 140);
        _herdPing = Stamp.Tent(WorldId, 9, 9, 60);
        _gridOne = Grid.New(WorldId, 8, 0f, 0f, WorldUnits);
        _gridHalf = Grid.New(WorldId, 7, 0f, 0f, WorldUnits);
        Food = Layer.New(WorldId);
        Threat = Layer.New(WorldId);
        Herd = Layer.New(WorldId);
        _calm = Layer.Sum(WorldId, Food, 1, Threat, -2);
        SpawnFood();
        SpawnAgents();

        var sim = new Thread(SimLoop) { IsBackground = true };
        sim.Start();

        var builder = WebApplication.CreateBuilder([]);
        builder.WebHost.UseUrls("http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture));
        var app = builder.Build();
        app.UseWebSockets();
        app.MapGet("/", () => Results.Content(LiveTemplate.Html, "text/html; charset=utf-8"));
        app.MapGet("/ws", async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                ctx.Response.StatusCode = 400;
                return;
            }

            var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            lock (Sockets)
            {
                Sockets.Add(socket);
            }

            var buffer = new byte[16];
            try
            {
                while (true)
                {
                    var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), ctx.RequestAborted);
                    if (result.MessageType == WebSocketMessageType.Close) break;
                    if (result.Count < 9) continue;
                    Ops.Enqueue(new ClientOp(
                        buffer[0],
                        BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(1))),
                        BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(5)))));
                }
            }
            catch (WebSocketException)
            {
            }
            catch (OperationCanceledException)
            {
            }

            lock (Sockets)
            {
                Sockets.Remove(socket);
            }
        });

        Console.WriteLine("live field on http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + "/");
        app.Run();
        _running = false;
        sim.Join(TimeSpan.FromSeconds(2));
    }

    internal static short Sense(byte layer, float x, float y)
    {
        _queries++;
        World.TrySense(WorldId, layer, x, y, out var value);
        return value;
    }

    internal static void Gradient(byte layer, float x, float y, World.SourceId exclude, out float gx, out float gy)
    {
        _queries++;
        World.TrySenseGradient(WorldId, layer, x, y, exclude, out gx, out gy);
    }

    internal static long Crowd(float x, float y, World.SourceId self)
    {
        _queries++;
        World.TrySenseArea(WorldId, Herd, x, y, CrowdReach, self, out var crowd);
        return crowd;
    }

    private static void SimLoop()
    {
        var clock = Stopwatch.StartNew();
        var next = clock.ElapsedMilliseconds;
        while (_running)
        {
            Tick();
            next += 50;
            var wait = next - clock.ElapsedMilliseconds;
            if (wait > 0) Thread.Sleep((int)wait);
            else if (wait < -1000) next = clock.ElapsedMilliseconds;
        }
    }

    private static void Tick()
    {
        var gc0 = GC.GetAllocatedBytesForCurrentThread();
        Watch.Restart();

        UpdateWolves();
        DrainOps();
        World.Process(WorldId);

        if (++_recordTicks >= 100)
        {
            _recordTicks = 0;
            World.Record(WorldId);
        }

        CrowdedSheep = 0;
        for (var i = 0; i < _sheep.Length; i++) _sheep[i].Update((float)_time);
        _time += TickSeconds;

        if (++_snapTicks >= 20)
        {
            _snapTicks = 0;
            _snapSlot = (_snapSlot + 1) % 6;
            for (var i = 0; i < _sheep.Length; i++)
            {
                SheepSnaps[_snapSlot * SheepCount * 2 + i * 2] = _sheep[i].X;
                SheepSnaps[_snapSlot * SheepCount * 2 + i * 2 + 1] = _sheep[i].Y;
            }

            for (var i = 0; i < _wolves.Length; i++)
            {
                WolfSnaps[_snapSlot * WolfCount * 2 + i * 2] = _wolves[i].X;
                WolfSnaps[_snapSlot * WolfCount * 2 + i * 2 + 1] = _wolves[i].Y;
            }
        }

        PackFrame();
        _tick++;
        _simMs = _simMs * 0.9 + Watch.Elapsed.TotalMilliseconds * 0.1;
        var alloc = GC.GetAllocatedBytesForCurrentThread() - gc0;
        if (alloc > _maxAlloc) _maxAlloc = alloc;

        SendFrame(_tick % 20 == 0 ? BuildStats() : null);
    }

    private static void DrainOps()
    {
        while (Ops.TryDequeue(out var op))
        {
            var x = Math.Clamp(op.X, 2f, WorldUnits - 2f);
            var y = Math.Clamp(op.Y, 2f, WorldUnits - 2f);
            if (op.Op == 0)
            {
                if (_fearSource == default) _fearSource = World.Place(WorldId, Threat, x, y, _fearBrush, 11);
                else World.Move(WorldId, _fearSource, x, y);
            }
            else if (op.Op == 1)
            {
                if (_fearSource != default)
                {
                    World.Remove(WorldId, _fearSource);
                    _fearSource = default;
                }
            }
            else if (op.Op == 2)
            {
                var sx = SnapFood(x);
                var sy = SnapFood(y);
                var dx = sx - _lastPaintX;
                var dy = sy - _lastPaintY;
                if (dx * dx + dy * dy >= 4f)
                {
                    var painted = World.Place(WorldId, Food, sx, sy, _foodCrumb, 4);
                    World.Fade(WorldId, painted, 0, PaintFadeTicks);
                    World.Expire(WorldId, painted, PaintFadeTicks);
                    _lastPaintX = sx;
                    _lastPaintY = sy;
                }
            }
            else if (op.Op == 3)
            {
                Reset();
            }
            else if (op.Op == 4)
            {
                Rewind();
            }
        }
    }

    private static void Rewind()
    {
        World.Rewind(WorldId);
        World.Process(WorldId);

        var slot = (_snapSlot + 1) % 6;
        for (var i = 0; i < _sheep.Length; i++)
        {
            var sx = SheepSnaps[slot * SheepCount * 2 + i * 2];
            var sy = SheepSnaps[slot * SheepCount * 2 + i * 2 + 1];
            if (sx < 0.01f && sy < 0.01f)
            {
                _sheep[i].Respawn(_rng);
                continue;
            }

            _sheep[i].X = sx;
            _sheep[i].Y = sy;
            _sheep[i].Vx = 0f;
            _sheep[i].Vy = 0f;
        }

        for (var i = 0; i < _wolves.Length; i++)
        {
            var wx = WolfSnaps[slot * WolfCount * 2 + i * 2];
            var wy = WolfSnaps[slot * WolfCount * 2 + i * 2 + 1];
            if (wx < 0.01f && wy < 0.01f)
            {
                wx = 24f + (float)_rng.NextDouble() * 208f;
                wy = 24f + (float)_rng.NextDouble() * 208f;
            }

            _wolves[i].X = wx;
            _wolves[i].Y = wy;
            _wolves[i].Vx = 0f;
            _wolves[i].Vy = 0f;
            _wolves[i].Hunting = false;
            _wolves[i].RetryClock = 0f;
        }

        if (_fearSource != default)
        {
            World.Remove(WorldId, _fearSource);
            _fearSource = default;
        }
    }

    private static void UpdateWolves()
    {
        var dt = (float)TickSeconds;
        for (var i = 0; i < _wolves.Length; i++)
        {
            var w = _wolves[i];
            w.RetryClock -= dt;
            if (w.RetryClock <= 0f)
            {
                w.RetryClock = 0.25f;
                _queries++;
                World.TrySenseNearest(WorldId, Herd, w.X, w.Y, 48f, 8, out var peak, out var hx, out var hy);
                w.Hunting = peak >= 8;
                if (w.Hunting)
                {
                    w.HuntX = hx;
                    w.HuntY = hy;
                }
            }

            if (w.Hunting)
            {
                var toX = w.HuntX - w.X;
                var toY = w.HuntY - w.Y;
                var dist = MathF.Sqrt(toX * toX + toY * toY);
                if (dist > 1.1f)
                {
                    w.Vx = toX / dist * 3.6f;
                    w.Vy = toY / dist * 3.6f;
                }
                else
                {
                    var nearest = -1;
                    var bestSq = 16f;
                    for (var s = 0; s < _sheep.Length; s++)
                    {
                        var dx = _sheep[s].X - w.X;
                        var dy = _sheep[s].Y - w.Y;
                        var sq = dx * dx + dy * dy;
                        if (sq >= bestSq) continue;
                        bestSq = sq;
                        nearest = s;
                    }

                    if (nearest >= 0)
                    {
                        _eaten++;
                        _sheep[nearest].Respawn(_rng);
                    }

                    w.Hunting = false;
                    w.Vx *= 0.4f;
                    w.Vy *= 0.4f;
                }
            }
            else
            {
                w.Vx *= 0.94f;
                w.Vy *= 0.94f;
            }

            w.X = Math.Clamp(w.X + w.Vx * dt, 3f, WorldUnits - 3f);
            w.Y = Math.Clamp(w.Y + w.Vy * dt, 3f, WorldUnits - 3f);
            World.Move(WorldId, w.Source, w.X, w.Y);
            if (w.Vx * w.Vx + w.Vy * w.Vy > 0.04f) w.Facing = MathF.Atan2(w.Vy, w.Vx);
            World.Turn(WorldId, w.Source, w.Facing);

            var gain = (sbyte)(w.Hunting ? 12 : 7);
            if (gain == w.Gain) continue;
            World.SetGain(WorldId, w.Source, gain);
            w.Gain = gain;
        }
    }

    private static unsafe void PackFrame()
    {
        fixed (byte* fp = Frame)
        {
            ((int*)fp)[0] = (int)_tick;
            ((int*)fp)[1] = _sheep.Length;
            ((int*)fp)[2] = _wolves.Length;
            ((int*)fp)[3] = _eaten;
            var p = (float*)(fp + 16);
            for (var i = 0; i < _sheep.Length; i++)
            {
                *p++ = _sheep[i].X;
                *p++ = _sheep[i].Y;
            }

            for (var i = 0; i < _wolves.Length; i++)
            {
                *p++ = _wolves[i].X;
                *p++ = _wolves[i].Y;
            }

            var s = (short*)p;
            World.QueryRegion(WorldId, _gridOne, Threat, 0, 0, CellCount, CellCount, s);
            s += CellCount * CellCount;
            World.QueryRegion(WorldId, _gridOne, Food, 0, 0, CellCount, CellCount, s);
            s += CellCount * CellCount;
            World.QueryRegion(WorldId, _gridOne, Herd, 0, 0, CellCount, CellCount, s);
        }
    }

    private static void SendFrame(string stats)
    {
        WebSocket[] snapshot;
        lock (Sockets)
        {
            snapshot = [.. Sockets];
        }

        if (snapshot.Length == 0) return;

        List<WebSocket> dead = null;
        foreach (var socket in snapshot)
            try
            {
                socket.SendAsync(new ArraySegment<byte>(Frame), WebSocketMessageType.Binary, true,
                        CancellationToken.None)
                    .GetAwaiter().GetResult();
                if (stats != null)
                    socket.SendAsync(Encoding.UTF8.GetBytes(stats), WebSocketMessageType.Text, true,
                            CancellationToken.None)
                        .GetAwaiter().GetResult();
            }
            catch (Exception)
            {
                dead ??= [];
                dead.Add(socket);
            }

        if (dead == null) return;
        lock (Sockets)
        {
            foreach (var socket in dead) Sockets.Remove(socket);
        }
    }

    private static string BuildStats()
    {
        var full = World.Query(WorldId, _gridOne, Food, 0, 0, CellCount, CellCount);
        var half = World.Query(WorldId, _gridHalf, Food, 0, 0, CellCount >> 1, CellCount >> 1);
        var conservation = full == 4 * half
            ? "food 1x " + full.ToString(CultureInfo.InvariantCulture) + " == 4 x half " +
              half.ToString(CultureInfo.InvariantCulture)
            : "food 1x " + full.ToString(CultureInfo.InvariantCulture) + " != 4 x half " +
              half.ToString(CultureInfo.InvariantCulture);
        var queries = _queries - _queriesAtStat;
        _queriesAtStat = _queries;

        var sb = new StringBuilder();
        sb.Append("sim+pack ").Append(_simMs.ToString("F2", CultureInfo.InvariantCulture))
            .Append(" ms/tick · 20 ticks/s\n");
        sb.Append("sheep ").Append(_sheep.Length).Append(" · wolves ").Append(_wolves.Length)
            .Append(" · eaten ").Append(_eaten.ToString(CultureInfo.InvariantCulture)).Append('\n');
        sb.Append("field queries/s ").Append(queries.ToString("N0", CultureInfo.InvariantCulture))
            .Append(" · tick managed alloc max ").Append(_maxAlloc.ToString("N0", CultureInfo.InvariantCulture))
            .Append(" B\n");
        sb.Append("crowded sheep ").Append(CrowdedSheep.ToString(CultureInfo.InvariantCulture))
            .Append(" · herd sensed excluding self (TrySenseArea exclude)\n");
        var calm = World.QueryMax(WorldId, _gridOne, _calm, out var calmX, out var calmY);
        sb.Append("calmest cell (").Append(calmX.ToString(CultureInfo.InvariantCulture)).Append(',')
            .Append(calmY.ToString(CultureInfo.InvariantCulture)).Append(") reads ")
            .Append(calm.ToString(CultureInfo.InvariantCulture))
            .Append(" — comfort = food − 2 × threat (derived, maintained by Process)\n");
        sb.Append("—\n");
        sb.Append(conservation).Append('\n');
        sb.Append("stream ").Append(Frame.Length.ToString("N0", CultureInfo.InvariantCulture))
            .Append(" B/frame · QueryRegion into a pinned buffer");
        return sb.ToString();
    }

    private static void Reset()
    {
        World.Clear(WorldId);
        _fearSource = default;
        _lastPaintX = -99f;
        _lastPaintY = -99f;
        _eaten = 0;
        _recordTicks = 0;
        _snapTicks = 0;
        _snapSlot = 0;
        Array.Clear(SheepSnaps);
        Array.Clear(WolfSnaps);
        _rng = new Random(42);
        SpawnFood();
        SpawnAgents();
    }

    private static void SpawnFood()
    {
        for (var c = 0; c < FoodClusterCount; c++)
        {
            var cx = 34f + (float)(_rng.NextDouble() * 188);
            var cy = 34f + (float)(_rng.NextDouble() * 188);
            for (var i = 0; i < 12; i++)
                World.Place(WorldId, Food,
                    SnapFood(cx + (float)(_rng.NextDouble() * 18 - 9)),
                    SnapFood(cy + (float)(_rng.NextDouble() * 18 - 9)), _foodCrumb, 5);
        }
    }

    private static float SnapFood(float v)
    {
        return 1.5f + 2f * MathF.Floor(Math.Clamp(v, 3f, 251.5f) / 2f);
    }

    private static void SpawnAgents()
    {
        _sheep = new LiveSheep[SheepCount];
        for (var i = 0; i < SheepCount; i++)
        {
            var x = 12f + (float)_rng.NextDouble() * 232f;
            var y = 12f + (float)_rng.NextDouble() * 232f;
            _sheep[i] = new LiveSheep
            {
                X = x,
                Y = y,
                Phase = (float)_rng.NextDouble() * 10f,
                Source = World.Place(WorldId, Herd, x, y, _herdPing, 5)
            };
        }

        _wolves = new LiveWolf[WolfCount];
        for (var i = 0; i < WolfCount; i++)
        {
            var x = 24f + (float)_rng.NextDouble() * 208f;
            var y = 24f + (float)_rng.NextDouble() * 208f;
            _wolves[i] = new LiveWolf
            {
                X = x,
                Y = y,
                Source = World.Place(WorldId, Threat, x, y, _wolfAura, 7)
            };
        }
    }

    private static byte Gaussian(byte world, int size, int peak)
    {
        var samples = new sbyte[size * size];
        double c = (size - 1) / 2.0, sigma = size / 5.0;
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            double dx = x - c, dy = y - c;
            var v = peak * Math.Exp(-(dx * dx + dy * dy) / (2 * sigma * sigma));
            samples[y * size + x] = (sbyte)Math.Clamp((int)Math.Round(v), -128, 127);
        }

        return Stamp.New(world, samples, (ushort)size, (ushort)size);
    }

    private readonly record struct ClientOp(byte Op, float X, float Y);
}

internal sealed class LiveSheep
{
    public World.SourceId Source;
    public float X, Y, Vx, Vy, Phase;

    public void Update(float t)
    {
        var threat = Live.Sense(Live.Threat, X, Y);
        var food = Live.Sense(Live.Food, X, Y);

        var escapeX = 0f;
        var escapeY = 0f;
        if (threat > 60)
        {
            Live.Gradient(Live.Threat, X, Y, default, out var gx, out var gy);
            escapeX = -gx * 0.28f;
            escapeY = -gy * 0.28f;
        }

        var seekX = 0f;
        var seekY = 0f;
        if (food > 40 && threat < 400)
        {
            Live.Gradient(Live.Food, X, Y, default, out var gx, out var gy);
            seekX = gx * 0.08f;
            seekY = gy * 0.08f;
        }

        var spaceX = 0f;
        var spaceY = 0f;
        if (Live.Crowd(X, Y, Source) > Live.Crowded)
        {
            Live.CrowdedSheep++;
            Live.Gradient(Live.Herd, X, Y, Source, out var gx, out var gy);
            spaceX = -gx * 0.012f;
            spaceY = -gy * 0.012f;
        }

        var wanderX = MathF.Sin(t * 0.7f + Phase) * 0.4f;
        var wanderY = MathF.Cos(t * 0.6f + Phase * 1.3f) * 0.4f;
        var desiredX = escapeX + seekX + spaceX + wanderX;
        var desiredY = escapeY + seekY + spaceY + wanderY;
        var mag2 = desiredX * desiredX + desiredY * desiredY;
        if (mag2 > 1f)
        {
            var inv = 1f / MathF.Sqrt(mag2);
            desiredX *= inv;
            desiredY *= inv;
        }

        var speed = threat > 900 ? 5.6f : 2.1f;
        if (food > 450 && threat < 60) speed *= 0.15f;

        Vx += (desiredX * speed - Vx) * 0.25f;
        Vy += (desiredY * speed - Vy) * 0.25f;
        var dt = (float)Live.TickSeconds;
        X = Math.Clamp(X + Vx * dt, 3f, Live.WorldUnits - 3f);
        Y = Math.Clamp(Y + Vy * dt, 3f, Live.WorldUnits - 3f);
        World.Move(Live.WorldId, Source, X, Y);
    }

    public void Respawn(Random rng)
    {
        X = 8f + (float)rng.NextDouble() * 240f;
        Y = 8f + (float)rng.NextDouble() * 240f;
        Vx = 0f;
        Vy = 0f;
        World.Move(Live.WorldId, Source, X, Y);
    }
}

internal sealed class LiveWolf
{
    public float Facing;
    public int Gain = 7;
    public float HuntX, HuntY;
    public bool Hunting;
    public float RetryClock;
    public World.SourceId Source;
    public float X, Y, Vx, Vy;
}
