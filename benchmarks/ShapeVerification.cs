using System.Numerics;
using Gi;

internal static partial class Verification
{
    private const int KindBox = 0;
    private const int KindRaster = 1;
    private const int KindTent = 2;
    private const int KindBell = 3;
    private const int KindDisk = 4;
    private const int KindCone = 5;
    private const int KindDome = 6;

    private static int SpecAngle(float radians)
    {
        var turns = radians * (1.0 / (2 * Math.PI));
        turns -= Math.Floor(turns);
        return (int)(turns * 65536.0) & 0xFFFF;
    }

    private static int OracleSin(int angle)
    {
        var a = angle & 0xFFFF;
        var quadrant = a >> 14;
        var t = a & 16383;
        if ((quadrant & 1) != 0) t = 16384 - t;
        var x2 = (t * t) >> 14;
        var s = (t * (25736 + ((x2 * (-10583 + ((x2 * 1231) >> 14))) >> 14))) >> 14;
        return quadrant >= 2 ? -s : s;
    }

    private static int OracleCos(int angle)
    {
        return OracleSin(angle + 16384);
    }

    private static long OracleRoot(long value)
    {
        long root = 0;
        for (var bit = 1L << 31; bit > 0; bit >>= 1)
            if ((root + bit) * (root + bit) <= value)
                root += bit;
        return root;
    }

    private static long OracleFloorDiv(long a, long b)
    {
        return (long)Math.Floor((decimal)a / b);
    }

    private static long OracleCeilDiv(long a, long b)
    {
        return (long)Math.Ceiling((decimal)a / b);
    }

    private static int OracleRoundShift(long value, int bits)
    {
        return (int)((value + (1L << (bits - 1)) + (value >> 63)) >> bits);
    }

    private static (long lead, long extent) OracleAxis(float position, float origin, int scaleQ8, int sampling,
        int length)
    {
        var originQ8 = -(length * 128);
        var lead = (int)MathF.Floor((position - origin) * scaleQ8) + (((long)originQ8 * sampling) >> 8);
        var extent = Math.Min((long)length * sampling, 1L << 30);
        return (lead, extent);
    }

    private static void OracleDeposit(OracleSource s, GridSpec g, int[] dense, long[] tents, long[] bells)
    {
        var sampling = (int)Math.Min(((long)g.ScaleQ8 * s.Scale) >> 8, int.MaxValue);
        if (sampling == 0) return;
        var (leadX, extentX) = OracleAxis(s.X, g.X, g.ScaleQ8, sampling, s.Width);
        var (leadY, extentY) = OracleAxis(s.Y, g.Y, g.ScaleQ8, sampling, s.Height);
        var centreX = 2 * leadX + extentX;
        var centreY = 2 * leadY + extentY;
        var cos = (long)OracleCos(s.Angle);
        var sin = (long)OracleSin(s.Angle);
        var bell = s.Kind == KindBell;
        long halfU = 0, halfV = 0, curve = 0;
        int shiftU = 0, shiftV = 0;
        if (s.Kind is KindTent or KindBell)
        {
            var hu = Math.Max(256L, extentX >> 1);
            var hv = Math.Max(256L, extentY >> 1);
            shiftU = Math.Clamp(64 - BitOperations.LeadingZeroCount((ulong)hu) - (bell ? 8 : 15), 0, 7);
            shiftV = Math.Clamp(64 - BitOperations.LeadingZeroCount((ulong)hv) - (bell ? 8 : 15), 0, 7);
            halfU = hu >> shiftU;
            halfV = hv >> shiftV;
            var peak = (bell ? halfU * halfU : halfU) * (bell ? halfV * halfV : halfV);
            curve = ((1L << 40) + peak / 2) / peak;
        }

        var reach = s.Kind == KindDisk ? extentX : Math.Max(extentX, 512);
        var arcCos = OracleCos(s.Arc);
        var arcSin = OracleSin(s.Arc);
        for (var cy = 0; cy < g.Cells; cy++)
        for (var cx = 0; cx < g.Cells; cx++)
        {
            var dx = cx * 512L + 256 - centreX;
            var dy = cy * 512L + 256 - centreY;
            var u = (dx * cos + dy * sin) >> 14;
            var v = (dy * cos - dx * sin) >> 14;
            var i = cy * g.Cells + cx;
            switch (s.Kind)
            {
                case KindBox:
                {
                    var wu = (int)(Math.Clamp(Math.Min(extentX, u + 256) - Math.Max(-extentX, u - 256), 0, 512) >> 1);
                    var wv = (int)(Math.Clamp(Math.Min(extentY, v + 256) - Math.Max(-extentY, v - 256), 0, 512) >> 1);
                    dense[i] += RoundQ16(s.Value * wu * wv) * s.Gain;
                    break;
                }
                case KindRaster:
                {
                    var ux = OracleFloorDiv(cos << 33, sampling);
                    var uy = OracleFloorDiv(sin << 33, sampling);
                    var vx = OracleFloorDiv(-sin << 33, sampling);
                    var vy = OracleFloorDiv(cos << 33, sampling);
                    var u0 = ((long)s.Width << 47) - OracleFloorDiv(1L << 55, sampling);
                    var v0 = ((long)s.Height << 47) - OracleFloorDiv(1L << 55, sampling);
                    var tx = (dx * ux + dy * uy + u0) >> 32;
                    var ty = (dx * vx + dy * vy + v0) >> 32;
                    var ix = (int)(tx >> 16);
                    var iy = (int)(ty >> 16);
                    if (ix < -1 || iy < -1 || ix >= s.Width || iy >= s.Height) break;
                    var fx = (int)((tx >> 8) & 255);
                    var fy = (int)((ty >> 8) & 255);

                    int Sample(int x, int y)
                    {
                        return x < 0 || y < 0 || x >= s.Width || y >= s.Height ? 0 : s.Samples![y * s.Width + x];
                    }

                    var top = Sample(ix, iy) * (256 - fx) + Sample(ix + 1, iy) * fx;
                    var bottom = Sample(ix, iy + 1) * (256 - fx) + Sample(ix + 1, iy + 1) * fx;
                    dense[i] += RoundQ16(top * (256 - fy) + bottom * fy) * s.Gain;
                    break;
                }
                case KindTent or KindBell:
                {
                    var du = u >> (shiftU + 1);
                    var dv = v >> (shiftV + 1);
                    var wu = bell ? halfU * halfU - du * du : halfU - Math.Abs(du);
                    var wv = bell ? halfV * halfV - dv * dv : halfV - Math.Abs(dv);
                    if (wu <= 0 || wv <= 0) break;
                    var product = (long)s.Value * s.Gain * curve * wu * wv;
                    if (bell) bells[i] += product;
                    else tents[i] += product;
                    break;
                }
                default:
                {
                    var d2 = dx * dx + dy * dy;
                    long weight;
                    if (s.Kind == KindDisk)
                    {
                        var edge = reach - OracleRoot(d2) + 256;
                        if (edge <= 0) break;
                        weight = Math.Min(Math.Min(edge, 512), 2 * reach) << 7;
                    }
                    else
                    {
                        if (d2 >= reach * reach) break;
                        if (s.Kind == KindCone)
                        {
                            weight = ((reach - OracleRoot(d2)) * OracleCeilDiv(1L << 48, reach)) >> 32;
                        }
                        else
                        {
                            var r2 = reach * reach;
                            var reduce = Math.Max(0, 64 - BitOperations.LeadingZeroCount((ulong)r2) - 46);
                            weight = (((r2 - d2) >> reduce) * OracleCeilDiv(1L << 62, r2 >> reduce)) >> 46;
                        }
                    }

                    var cover = 256L;
                    if (s.Arc != 0)
                    {
                        var outside = (Math.Abs(v) * arcCos - u * arcSin) >> 14;
                        cover = Math.Clamp(256 - outside, 0, 512) >> 1;
                    }

                    dense[i] += OracleRoundShift(s.Value * weight * cover, 24) * s.Gain;
                    break;
                }
            }
        }
    }

    private static short[] OracleField(IEnumerable<OracleSource> sources, GridSpec g)
    {
        var n = g.Cells * g.Cells;
        var dense = new int[n];
        var tents = new long[n];
        var bells = new long[n];
        foreach (var s in sources) OracleDeposit(s, g, dense, tents, bells);
        var field = new short[n];
        for (var i = 0; i < n; i++)
            field[i] = (short)Math.Clamp(dense[i] + (long)OracleRoundQ40(tents[i]) + OracleRoundQ40(bells[i]),
                short.MinValue, short.MaxValue);
        return field;
    }

    private static byte ShapeStamp(byte world, OracleSource s)
    {
        return s.Kind switch
        {
            KindBox => Stamp.Box(world, (ushort)s.Width, (ushort)s.Height, s.Value),
            KindRaster => Stamp.New(world, s.Samples!, (ushort)s.Width, (ushort)s.Height),
            KindTent => Stamp.Tent(world, (ushort)s.Width, (ushort)s.Height, s.Value),
            KindBell => Stamp.Bell(world, (ushort)s.Width, (ushort)s.Height, s.Value),
            KindDisk => Stamp.Disk(world, (ushort)(s.Width / 2), s.Value, (ushort)s.ArcDegrees),
            KindCone => Stamp.Cone(world, (ushort)(s.Width / 2), s.Value, (ushort)s.ArcDegrees),
            KindDome => Stamp.Dome(world, (ushort)(s.Width / 2), s.Value, (ushort)s.ArcDegrees),
            _ => throw new ArgumentOutOfRangeException(nameof(s))
        };
    }

    private static float TurnedRadians(Random rng, int kind)
    {
        while (true)
        {
            var binary = rng.Next(4) == 0 ? rng.Next(4) * 16384 : rng.Next(65536);
            var radians = (float)(binary * (2 * Math.PI / 65536.0));
            if (kind >= KindDisk || SpecAngle(radians) != 0) return radians;
        }
    }

    private static OracleSource RandomShape(Random rng, int kind, float size)
    {
        var radius = rng.Next(1, 20);
        var width = kind >= KindDisk ? 2 * radius : rng.Next(1, 30);
        var height = kind >= KindDisk ? 2 * radius : rng.Next(1, 30);
        sbyte[]? samples = null;
        if (kind == KindRaster)
        {
            samples = new sbyte[width * height];
            for (var i = 0; i < samples.Length; i++) samples[i] = (sbyte)rng.Next(-90, 120);
        }

        return new OracleSource(kind, (float)(rng.NextDouble() * (size + 20) - 10),
            (float)(rng.NextDouble() * (size + 20) - 10),
            width, height, (sbyte)rng.Next(-100, 127), rng.Next(-16, 17), TurnedRadians(rng, kind),
            rng.Next(4) == 0 ? 256 : rng.Next(256, 640), rng.Next(3) == 0 ? 360 : rng.Next(10, 300), samples);
    }

    private static bool TurnedAndRoundStampsMatchOracle()
    {
        var w = World.New();
        GridSpec[] grids = [new(0, 7, 0f, 0f, 128f), new(1, 8, 0f, 0f, 128f), new(2, 6, 16f, 8f, 96f)];
        foreach (var g in grids) Grid.New(w, g.Power, g.X, g.Y, g.Size);
        var l = Layer.New(w);
        var rng = new Random(1212);
        var live = new List<(World.SourceId Id, OracleSource Source)>();
        var palette = new List<(OracleSource Shape, byte Stamp)>();
        for (var i = 0; i < 21; i++)
        {
            var shape = RandomShape(rng, i % 7, 128f);
            palette.Add((shape, ShapeStamp(w, shape)));
        }

        OracleSource Pick()
        {
            var (shape, _) = palette[rng.Next(palette.Count)];
            return shape with
            {
                X = (float)(rng.NextDouble() * 148 - 10), Y = (float)(rng.NextDouble() * 148 - 10),
                Gain = rng.Next(-16, 17), Radians = TurnedRadians(rng, shape.Kind),
                Scale = rng.Next(4) == 0 ? 256 : rng.Next(256, 640)
            };
        }

        void Add(OracleSource s)
        {
            var id = World.Place(w, l, s.X, s.Y, palette.First(p =>
                p.Shape.Kind == s.Kind && p.Shape.Width == s.Width &&
                p.Shape.Height == s.Height && p.Shape.Value == s.Value && p.Shape.ArcDegrees == s.ArcDegrees &&
                p.Shape.Samples == s.Samples).Stamp, (sbyte)s.Gain);
            World.Turn(w, id, s.Radians);
            World.Scale(w, id, s.Scale / 256f);
            live.Add((id, s));
        }

        for (var i = 0; i < 30; i++) Add(Pick());
        for (var round = 0; round < 3; round++)
        {
            World.Process(w);
            foreach (var g in grids)
            {
                var expected = OracleField(live.Select(e => e.Source), g);
                var actual = Read(w, g.Id, l, g.Cells);
                for (var c = 0; c < expected.Length; c++)
                    if (actual[c] != expected[c])
                    {
                        Console.WriteLine(
                            $"  shape mismatch round {round} grid {g.Id} cell ({c % g.Cells},{c / g.Cells}): {actual[c]} vs {expected[c]}");
                        return false;
                    }
            }

            for (var k = 0; k < 14; k++)
            {
                var index = rng.Next(live.Count);
                var (id, s) = live[index];
                switch (rng.Next(5))
                {
                    case 0:
                        World.Remove(w, id);
                        live.RemoveAt(index);
                        Add(Pick());
                        break;
                    case 1:
                    {
                        var turned = s with { Radians = TurnedRadians(rng, s.Kind) };
                        World.Turn(w, id, turned.Radians);
                        live[index] = (id, turned);
                        break;
                    }
                    case 2:
                    {
                        var scaled = s with { Scale = rng.Next(256, 768) };
                        World.Scale(w, id, scaled.Scale / 256f);
                        live[index] = (id, scaled);
                        break;
                    }
                    case 3:
                    {
                        var moved = s with
                        {
                            X = (float)(rng.NextDouble() * 140 - 6), Y = (float)(rng.NextDouble() * 140 - 6)
                        };
                        World.Move(w, id, moved.X, moved.Y);
                        live[index] = (id, moved);
                        break;
                    }
                    default:
                    {
                        var gained = s with { Gain = rng.Next(-16, 17) };
                        World.SetGain(w, id, (sbyte)gained.Gain);
                        live[index] = (id, gained);
                        break;
                    }
                }
            }
        }

        return ReleaseStamps(w, palette.Select(p => p.Stamp));
    }

    private static bool ReleaseStamps(byte w, IEnumerable<byte> stamps)
    {
        var held = stamps.Distinct().ToArray();
        World.Clear(w);
        foreach (var stamp in held)
            if (!Stamp.Free(w, stamp))
            {
                Console.WriteLine($"  stamp {stamp} did not free after Clear");
                return false;
            }

        return !Stamp.Free(w, held[0]);
    }

    private static bool RoundKernelsShareBoxUnitsAndCentre()
    {
        var w = World.New();
        var g = Grid.New(w, 9, 0f, 0f, 512f);
        var l = Layer.New(w);
        foreach (var radius in new ushort[] { 1, 2, 3, 7, 16, 41, 90, 128 })
        foreach (var make in new Func<ushort, sbyte, byte>[]
                     { (r, v) => Stamp.Disk(w, r, v), (r, v) => Stamp.Cone(w, r, v), (r, v) => Stamp.Dome(w, r, v) })
        {
            var stamp = make(radius, 90);
            if (!RoundKernelHoldsCentre(w, g, l, stamp, radius) || !Stamp.Free(w, stamp)) return false;
        }

        return World.Query(w, g, l, 0, 0, 512, 512) == 0;
    }

    private static bool RoundKernelHoldsCentre(byte w, byte g, byte l, byte stamp, int radius)
    {
        foreach (var gain in new sbyte[] { 16, -7 })
        {
            var id = World.Place(w, l, 256.5f, 256.5f, stamp, gain);
            World.Process(w);
            var centre = World.Query(w, g, l, 256, 256);
            if (centre != 90 * gain) return Fail(radius, gain, stamp, centre);
            var support = 0;
            for (var d = 0; d <= radius + 2; d++)
            {
                var right = World.Query(w, g, l, 256 + d, 256);
                if (right != World.Query(w, g, l, 256 - d, 256) || right != World.Query(w, g, l, 256, 256 + d) ||
                    right != World.Query(w, g, l, 256, 256 - d)) return Fail(radius, gain, stamp, d);
                if (Math.Abs(right) > Math.Abs(centre)) return Fail(radius, gain, stamp, right);
                if (d > 0 && Math.Abs(right) > Math.Abs(World.Query(w, g, l, 256 + d - 1, 256)))
                    return Fail(radius, gain, stamp, -d);
                if (right != 0) support = d;
            }

            for (var d = 1; d < radius; d++)
                if (World.Query(w, g, l, 256 + d, 256 + d) != World.Query(w, g, l, 256 - d, 256 - d))
                    return Fail(radius, gain, stamp, -100 - d);
            if (support > radius) return Fail(radius, gain, stamp, support);
            World.Remove(w, id);
            World.Process(w);
        }

        return true;
    }

    private static bool StampsTurnAndScaleSmoothly()
    {
        var w = World.New();
        var g = Grid.New(w, 8, 0f, 0f, 256f);
        var l = Layer.New(w);
        var samples = new sbyte[20 * 12];
        for (var y = 0; y < 12; y++)
        for (var x = 0; x < 20; x++)
            samples[y * 20 + x] = (sbyte)(60 + 40 * Math.Sin(x * 0.4) * Math.Cos(y * 0.5));
        var stamps = new (byte Stamp, double Slope, double Radius)[]
        {
            (Stamp.Box(w, 24, 10, 100), 100, 14),
            (Stamp.Tent(w, 24, 16, 100), 100.0 / 8, 15),
            (Stamp.Bell(w, 24, 16, 100), 200.0 / 8, 15),
            (Stamp.New(w, samples, 20, 12), 100, 12),
            (Stamp.Disk(w, 12, 100, 90), 100, 13),
            (Stamp.Cone(w, 14, 100, 120), 100, 15),
            (Stamp.Dome(w, 14, 100, 60), 100, 15)
        };
        const int steps = 256;
        foreach (var (stamp, slope, radius) in stamps)
        {
            var id = World.Place(w, l, 128.3f, 127.6f, stamp, 1);
            World.Turn(w, id, 0.001f);
            World.Process(w);
            var previous = Read(w, g, l, 256);
            var turnBound = (int)Math.Ceiling(slope * radius * 1.5 * (2 * Math.PI / steps)) + 2;
            for (var step = 1; step <= steps; step++)
            {
                World.Turn(w, id, (float)(step * 2 * Math.PI / steps) + 0.001f);
                World.Process(w);
                var field = Read(w, g, l, 256);
                for (var c = 0; c < field.Length; c++)
                    if (Math.Abs(field[c] - previous[c]) > turnBound)
                        return Fail(stamp, step, field[c] - previous[c], turnBound);
                previous = field;
            }

            const int scaleSteps = 64;
            var scaleBound = (int)Math.Ceiling(slope * radius * 2 * 1.5 / scaleSteps) + 2;
            for (var step = 1; step <= scaleSteps; step++)
            {
                World.Scale(w, id, 1f + (float)step / scaleSteps);
                World.Process(w);
                var field = Read(w, g, l, 256);
                for (var c = 0; c < field.Length; c++)
                    if (Math.Abs(field[c] - previous[c]) > scaleBound)
                        return Fail(stamp, 1000 + step, field[c] - previous[c], scaleBound);
                previous = field;
            }

            World.Remove(w, id);
            World.Process(w);
        }

        return ReleaseStamps(w, stamps.Select(s => s.Stamp));
    }

    private static bool Fail(byte stamp, int step, int delta, int bound)
    {
        Console.WriteLine($"  stamp {stamp} step {step}: cell moved {delta} (bound {bound})");
        return false;
    }

    private static bool TurnAndScaleRoundTripExactly()
    {
        var w = World.New();
        var g = Grid.New(w, 8, 0f, 0f, 256f);
        var l = Layer.New(w);
        var samples = new sbyte[9 * 7];
        for (var i = 0; i < samples.Length; i++) samples[i] = (sbyte)(i * 13 % 70 - 20);
        byte[] stamps =
            [Stamp.Box(w, 14, 9, 70), Stamp.Tent(w, 17, 11, 80), Stamp.Bell(w, 13, 19, 60), Stamp.New(w, samples, 9, 7)];
        var ids = new World.SourceId[stamps.Length * 6];
        for (var i = 0; i < ids.Length; i++)
            ids[i] = World.Place(w, l, 20f + i * 9.3f, 30f + i * 7.1f, stamps[i % stamps.Length], (sbyte)(5 + i % 4));
        World.Process(w);
        var baseline = Read(w, g, l, 256);
        for (var i = 0; i < ids.Length; i++)
        {
            World.Turn(w, ids[i], 0.3f + i);
            World.Scale(w, ids[i], 0.5f + i * 0.1f);
        }

        World.Process(w);
        if (Read(w, g, l, 256).AsSpan().SequenceEqual(baseline)) return false;
        for (var i = 0; i < ids.Length; i++)
        {
            World.Turn(w, ids[i], (float)(2 * Math.PI * (i % 3)));
            World.Scale(w, ids[i], 1f);
        }

        World.Process(w);
        if (!Read(w, g, l, 256).AsSpan().SequenceEqual(baseline)) return false;

        byte[] small = [Stamp.Box(w, 8, 8, 50), Stamp.Tent(w, 8, 6, 50), Stamp.Disk(w, 4, 50)];
        var box = World.Place(w, l, 100.25f, 100.75f, small[0], 3);
        var tent = World.Place(w, l, 150.5f, 60.5f, small[1], 3);
        var disk = World.Place(w, l, 60.5f, 160.5f, small[2], 3);
        stamps = [.. stamps, .. small];
        World.Scale(w, box, 2f);
        World.Scale(w, tent, 2f);
        World.Scale(w, disk, 2f);
        World.Process(w);
        var scaled = Read(w, g, l, 256);
        World.Remove(w, box);
        World.Remove(w, tent);
        World.Remove(w, disk);
        byte[] resized = [Stamp.Box(w, 16, 16, 50), Stamp.Tent(w, 16, 12, 50), Stamp.Disk(w, 8, 50)];
        World.Place(w, l, 100.25f, 100.75f, resized[0], 3);
        World.Place(w, l, 150.5f, 60.5f, resized[1], 3);
        World.Place(w, l, 60.5f, 160.5f, resized[2], 3);
        World.Process(w);
        return Read(w, g, l, 256).AsSpan().SequenceEqual(scaled) && ReleaseStamps(w, stamps.Concat(resized));
    }

    private static bool StampsWiderThanGridCoverIt()
    {
        var w = World.New();
        var g = Grid.New(w, 5, 0f, 0f, 32f);
        var l = Layer.New(w);
        var wide = Stamp.Box(w, 64, 64, 40);
        var id = World.Place(w, l, 4f, 28f, wide, 2);
        World.Process(w);
        if (World.Query(w, g, l, 0, 0, 32, 32) != 32 * 32 * 80) return false;
        World.Scale(w, id, 6f);
        World.Move(w, id, 100f, -100f);
        World.Process(w);
        if (World.Query(w, g, l, 0, 0, 32, 32) != 32 * 32 * 80) return false;
        World.Remove(w, id);
        var samples = new sbyte[48 * 48];
        Array.Fill(samples, (sbyte)30);
        samples[0] = 31;
        var sheet = Stamp.New(w, samples, 48, 48);
        var raster = World.Place(w, l, 16f, 16f, sheet, 1);
        World.Process(w);
        for (var y = 0; y < 32; y++)
        for (var x = 0; x < 32; x++)
            if (World.Query(w, g, l, x, y) != 30)
                return false;
        World.Remove(w, raster);
        World.Process(w);
        return World.Query(w, g, l, 0, 0, 32, 32) == 0 && ReleaseStamps(w, [wide, sheet]);
    }

    private static bool TurnedExcludeMatchesRemoval()
    {
        var w = World.New();
        Grid.New(w, 8, 0f, 0f, 256f);
        Grid.New(w, 7, 0f, 0f, 256f);
        Grid.New(w, 10, 64f, 64f, 128f);
        var l = Layer.New(w);
        var mix = Layer.Sum(w, l, 2);
        var rng = new Random(1313);
        var palette = new List<byte>();
        for (var i = 0; i < 14; i++) palette.Add(ShapeStamp(w, RandomShape(rng, i % 7, 256f)));
        var dome = Stamp.Dome(w, 9, 120);
        palette.Add(dome);
        var ids = new List<World.SourceId>();
        for (var i = 0; i < 160; i++)
        {
            var s = RandomShape(rng, i % 7, 256f);
            var id = World.Place(w, l, s.X, s.Y, palette[i % 14], (sbyte)s.Gain);
            if (i % 5 != 0) World.Turn(w, id, s.Radians);
            World.Scale(w, id, s.Scale / 256f);
            ids.Add(id);
        }

        var pile = new List<World.SourceId>();
        for (var i = 0; i < 30; i++)
        {
            var id = World.Place(w, l, 120.3f, 90.6f, dome, 16);
            World.Turn(w, id, i * 0.2f);
            pile.Add(id);
        }

        ids.AddRange(pile);
        World.Process(w);
        byte[] layers = [l, mix];
        for (var trial = 0; trial < 50; trial++)
        {
            var id = trial < 6 ? pile[trial * 4] : ids[rng.Next(ids.Count)];
            var ax = trial < 6 ? 120.3f : (float)(rng.NextDouble() * 256);
            var ay = trial < 6 ? 90.6f : (float)(rng.NextDouble() * 256);
            var points = new (float x, float y, float r)[10];
            for (var p = 0; p < points.Length; p++)
                points[p] = (ax + (float)(rng.NextDouble() * 24 - 12), ay + (float)(rng.NextDouble() * 24 - 12),
                    (float)(rng.NextDouble() * 20));
            var excluded = new (short v, long a, float gx, float gy)[layers.Length, points.Length];
            for (var k = 0; k < layers.Length; k++)
            for (var p = 0; p < points.Length; p++)
            {
                World.TrySense(w, layers[k], points[p].x, points[p].y, id, out var v);
                World.TrySenseArea(w, layers[k], points[p].x, points[p].y, points[p].r, id, out var a);
                World.TrySenseGradient(w, layers[k], points[p].x, points[p].y, id, out var gx, out var gy);
                excluded[k, p] = (v, a, gx, gy);
            }

            World.Record(w);
            World.Remove(w, id);
            World.Process(w);
            for (var k = 0; k < layers.Length; k++)
            for (var p = 0; p < points.Length; p++)
            {
                World.TrySense(w, layers[k], points[p].x, points[p].y, out var v);
                World.TrySenseArea(w, layers[k], points[p].x, points[p].y, points[p].r, out var a);
                World.TrySenseGradient(w, layers[k], points[p].x, points[p].y, out var gx, out var gy);
                if ((v, a, gx, gy) != excluded[k, p])
                {
                    Console.WriteLine(
                        $"  turned exclusion trial {trial} layer {layers[k]} point {p}: {(v, a, gx, gy)} vs {excluded[k, p]}");
                    return false;
                }
            }

            World.Rewind(w);
            World.Process(w);
        }

        return ReleaseStamps(w, palette);
    }

    private static bool WarmTurnedProcessAllocationFree()
    {
        var w = World.New();
        Grid.New(w, 9, 0f, 0f, 512f);
        var l = Layer.New(w);
        byte[] stamps =
        [
            Stamp.Box(w, 12, 6, 50), Stamp.Tent(w, 16, 10, 60), Stamp.Cone(w, 10, 70, 90), Stamp.Dome(w, 8, 60),
            Stamp.Disk(w, 6, 40, 200)
        ];
        var ids = new World.SourceId[200];
        for (var i = 0; i < ids.Length; i++)
            ids[i] = World.Place(w, l, i * 2.3f % 500f, i * 4.7f % 500f, stamps[i % stamps.Length], 4);

        void Frame(int f)
        {
            for (var i = 0; i < ids.Length; i++)
            {
                World.Turn(w, ids[i], f * 0.05f + i);
                if (i % 3 == 0) World.Scale(w, ids[i], 1f + (f + i) % 8 / 8f);
                if (i % 2 == 0) World.Move(w, ids[i], (i * 2.3f + f * 0.4f) % 500f, i * 4.7f % 500f);
            }

            World.Process(w);
        }

        for (var f = 0; f < 32; f++) Frame(f);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var f = 32; f < 96; f++) Frame(f);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Console.WriteLine($"  warm turn/scale/move process over 64 frames: {bytes} B");
        return bytes == 0 && ReleaseStamps(w, stamps);
    }

    private sealed record OracleSource(
        int Kind,
        float X,
        float Y,
        int Width,
        int Height,
        sbyte Value,
        int Gain,
        float Radians,
        int Scale,
        int ArcDegrees,
        sbyte[]? Samples)
    {
        public int Angle => SpecAngle(Radians);
        public int Arc => ArcDegrees >= 360 ? 0 : ArcDegrees * 32768 / 360;
    }
}
