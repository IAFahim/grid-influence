using System.Runtime.CompilerServices;
#if NET && ENABLE_CORECLR
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
#endif

namespace Gi;

public static unsafe partial class World
{
    [MethodImpl(Jit.Hot)]
    private static bool FlatGradient(in ColumnField f, short* flat, float* xs, float* ys, short* values,
        float* gradientXs, float* gradientYs, ulong* whole, int from, int to)
    {
        var buffer = stackalloc int[3 * BlockLanes];
        var block = new ColumnBlock
        {
            Tiles = buffer,
            Locals = buffer + BlockLanes,
            Windows = buffer + 2 * BlockLanes
        };
        var complete = true;
        var start = from;
#if NET && ENABLE_CORECLR
        if (Avx2.IsSupported) start = FlatGradientWide(f, flat, xs, ys, values, gradientXs, gradientYs, whole, from, to, ref complete);
#endif
        for (var at = start; at < to; at += block.Count)
        {
            block.Count = Math.Min(BlockLanes, to - at);
            QuantizeBlock(f, xs + at, ys + at, &block);
            FlatGradientLanes(f, flat, &block, at, values, gradientXs, gradientYs);
            if (whole != null) OrBits(whole, at, block.Interior);
            if (block.Interior != LaneMask(block.Count)) complete = false;
        }

        return complete;
    }

    [MethodImpl(Jit.Hot)]
    private static int FlatSense(in ColumnField f, short* flat, float* xs, float* ys, short* values, ulong* whole,
        int from, int to)
    {
        var buffer = stackalloc int[3 * BlockLanes];
        var block = new ColumnBlock
        {
            Tiles = buffer,
            Locals = buffer + BlockLanes,
            Windows = buffer + 2 * BlockLanes
        };
        var gaps = 0;
        var start = from;
#if NET && ENABLE_CORECLR
        if (Avx2.IsSupported) start = FlatSenseWide(f, flat, xs, ys, values, whole, from, to, ref gaps);
#endif
        for (var at = start; at < to; at += block.Count)
        {
            block.Count = Math.Min(BlockLanes, to - at);
            QuantizeBlock(f, xs + at, ys + at, &block);
            FlatSenseLanes(f, flat, &block, at, values);
            if (whole != null) OrBits(whole, at, block.Accepted);
            gaps += block.Count - CountBits(block.Accepted);
        }

        return gaps;
    }

    [MethodImpl(Jit.Inline)]
    private static int FlatIndex(in ColumnField f, int tile, int local)
    {
        var cx = ((tile & (f.TilesPerSide - 1)) << TileBake.TileBits) + (local & (TileBake.TileSize - 1));
        var cy = ((tile >> f.TileShift) << TileBake.TileBits) + (local >> TileBake.TileBits);
        return (cy + 1) * (f.Size + 2) + cx + 1;
    }

    [MethodImpl(Jit.Hot)]
    private static void FlatGradientLanes(in ColumnField f, short* flat, ColumnBlock* b, int at, short* values,
        float* gradientXs, float* gradientYs)
    {
        var count = b->Count;
        var accepted = b->Accepted;
        var tiles = b->Tiles;
        var locals = b->Locals;
        var unit = f.Unit;
        var stride = f.Size + 2;
        for (var l = 0; l < count; l++)
        {
            var o = at + l;
            if (((accepted >> l) & 1) == 0)
            {
                if (values != null) values[o] = 0;
                gradientXs[o] = 0f;
                gradientYs[o] = 0f;
                continue;
            }

            var p = flat + FlatIndex(f, tiles[l], locals[l]);
            if (values != null) values[o] = *p;
            gradientXs[o] = (p[1] - p[-1]) * unit;
            gradientYs[o] = (p[stride] - p[-stride]) * unit;
        }
    }

    [MethodImpl(Jit.Hot)]
    private static void FlatSenseLanes(in ColumnField f, short* flat, ColumnBlock* b, int at, short* values)
    {
        var count = b->Count;
        var accepted = b->Accepted;
        var tiles = b->Tiles;
        var locals = b->Locals;
        for (var l = 0; l < count; l++)
        {
            var o = at + l;
            values[o] = ((accepted >> l) & 1) == 0 ? (short)0 : flat[FlatIndex(f, tiles[l], locals[l])];
        }
    }

#if NET && ENABLE_CORECLR
    private struct FlatLanes
    {
        public Vector256<int> Bytes;
        public Vector256<int> InsideLanes;
        public uint InteriorLanes;
    }

    [MethodImpl(Jit.Inline)]
    private static FlatLanes QuantizeFlat(in ColumnField f, float* xs, float* ys, int i)
    {
        var cx = Vector256.ShiftRightArithmetic(
            SimdOps.TruncateToInt32OrMin(Vector256.Floor((Vector256.Load(xs + i) - Vector256.Create(f.OriginX)) *
                                                         Vector256.Create(f.ScaleF))), 8);
        var cy = Vector256.ShiftRightArithmetic(
            SimdOps.TruncateToInt32OrMin(Vector256.Floor((Vector256.Load(ys + i) - Vector256.Create(f.OriginY)) *
                                                         Vector256.Create(f.ScaleF))), 8);
        var zero = Vector256<int>.Zero;
        var last = Vector256.Create(f.Size - 1);
        var inside = Vector256.Equals((cx | cy) & Vector256.Create(~(f.Size - 1)), zero);
        var border = Vector256.Equals(cx, zero) | Vector256.Equals(cx, last) | Vector256.Equals(cy, zero) |
                     Vector256.Equals(cy, last);
        var index = (cy * Vector256.Create(f.Size + 2) + cx) & inside;
        return new FlatLanes
        {
            Bytes = Vector256.ShiftLeft(index, 1),
            InsideLanes = inside,
            InteriorLanes = Vector256.AndNot(inside, border).AsSingle().ExtractMostSignificantBits()
        };
    }

    [MethodImpl(Jit.Hot)]
    private static int FlatGradientWide(in ColumnField f, short* flat, float* xs, float* ys, short* values,
        float* gradientXs, float* gradientYs, ulong* whole, int from, int to, ref bool complete)
    {
        var origin = (byte*)(flat + f.Size + 3);
        var pairs = (int*)(origin - sizeof(short));
        var rights = (int*)(origin + sizeof(short));
        var aboves = (int*)(origin - (f.Size + 2) * sizeof(short));
        var belows = (int*)(origin + (f.Size + 2) * sizeof(short));
        var unit = Vector256.Create(f.Unit);
        var everyLane = true;
        var i = from;
        for (; i + 8 <= to; i += 8)
        {
            var lanes = QuantizeFlat(f, xs, ys, i);
            var pair = GatherOffsets(pairs, lanes.Bytes);
            var centre = Vector256.ShiftRightArithmetic(pair, 16) & lanes.InsideLanes;
            var left = Vector256.ShiftRightArithmetic(Vector256.ShiftLeft(pair, 16), 16);
            var right = FlatTap(rights, lanes.Bytes);
            var above = FlatTap(aboves, lanes.Bytes);
            var below = FlatTap(belows, lanes.Bytes);
            if (values != null) Vector256.Narrow(centre, centre).GetLower().Store(values + i);
            (Vector256.ConvertToSingle((right - left) & lanes.InsideLanes) * unit).Store(gradientXs + i);
            (Vector256.ConvertToSingle((below - above) & lanes.InsideLanes) * unit).Store(gradientYs + i);
            if (whole != null) OrBits(whole, i, lanes.InteriorLanes);
            everyLane &= lanes.InteriorLanes == 0xFFu;
        }

        if (!everyLane) complete = false;
        return i;
    }

    [MethodImpl(Jit.Hot)]
    private static int FlatSenseWide(in ColumnField f, short* flat, float* xs, float* ys, short* values,
        ulong* whole, int from, int to, ref int gaps)
    {
        var words = (int*)(flat + f.Size + 3);
        var missing = 0;
        var i = from;
        for (; i + 8 <= to; i += 8)
        {
            var lanes = QuantizeFlat(f, xs, ys, i);
            var centre = FlatTap(words, lanes.Bytes) & lanes.InsideLanes;
            Vector256.Narrow(centre, centre).GetLower().Store(values + i);
            var accepted = lanes.InsideLanes.AsSingle().ExtractMostSignificantBits();
            if (whole != null) OrBits(whole, i, accepted);
            missing += 8 - CountBits(accepted);
        }

        gaps += missing;
        return i;
    }

    [MethodImpl(Jit.Inline)]
    private static Vector256<int> FlatTap(int* flat, Vector256<int> bytes)
    {
        var raw = GatherOffsets(flat, bytes);
        return Vector256.ShiftRightArithmetic(Vector256.ShiftLeft(raw, 16), 16);
    }
#endif
}
