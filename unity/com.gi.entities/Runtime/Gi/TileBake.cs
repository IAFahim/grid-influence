using System.Runtime.CompilerServices;
#if NET && ENABLE_CORECLR
using System.Runtime.Intrinsics;
#endif

namespace Gi;

[Flags]
internal enum ResolveOutcome : byte
{
    None = 0,
    Empty = 1,
    Changed = 2
}

internal static unsafe partial class TileBake
{
    internal const int TileBits = 5;
    internal const int TileSize = 32;
    internal const int DiffPitch = 33;
    internal const int DiffRows = 33;

    internal const int LaneCount = 8;

    internal const long MaxExtent = 1L << 30;
    private const float MaxPositionQ8 = 1073741824f;
    private const long MaxTentExtent = (1L << 23) - 2;

#if NET && ENABLE_CORECLR
    private static bool Vector => Vector128.IsHardwareAccelerated;
#endif

    internal static bool LanesSupported
    {
        [MethodImpl(Jit.Inline)]
        get
        {
#if NET && ENABLE_CORECLR
            return Vector256.IsHardwareAccelerated || Vector128.IsHardwareAccelerated;
#else
            return false;
#endif
        }
    }

    internal const int FuseLaneCount = 12;

    [MethodImpl(Jit.Inline)]
    internal static int RoundQ16(int value)
    {
        return (value + 32768 + (value >> 31)) >> 16;
    }

    [MethodImpl(Jit.Inline)]
    internal static void LaneWeights(int* lo, int* hi, int* weight, int live, int column, int* output)
    {
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated)
        {
            var iota = Vector256.Create(0, 1, 2, 3, 4, 5, 6, 7);
            var lanes = Vector256<int>.Zero;
            for (var band = 0; band < live; band++)
            {
                var inside = Vector256.GreaterThanOrEqual(iota, Vector256.Create(lo[band] - column))
                             & Vector256.LessThan(iota, Vector256.Create(hi[band] - column));
                lanes = Vector256.ConditionalSelect(inside, Vector256.Create(weight[band]), lanes);
            }

            lanes.Store(output);
            return;
        }

        if (Vector128.IsHardwareAccelerated)
        {
            var iota0 = Vector128.Create(0, 1, 2, 3);
            var iota1 = Vector128.Create(4, 5, 6, 7);
            var l0 = Vector128<int>.Zero;
            var l1 = Vector128<int>.Zero;
            for (var band = 0; band < live; band++)
            {
                var bLo = Vector128.Create(lo[band] - column);
                var bHi = Vector128.Create(hi[band] - column);
                var w = Vector128.Create(weight[band]);
                l0 = Vector128.ConditionalSelect(
                    Vector128.GreaterThanOrEqual(iota0, bLo) & Vector128.LessThan(iota0, bHi), w, l0);
                l1 = Vector128.ConditionalSelect(
                    Vector128.GreaterThanOrEqual(iota1, bLo) & Vector128.LessThan(iota1, bHi), w, l1);
            }

            l0.Store(output);
            l1.Store(output + 4);
            return;
        }
#endif
        for (var lane = 0; lane < LaneCount; lane++) output[lane] = 0;
        for (var band = 0; band < live; band++)
        for (var lane = lo[band] - column; lane < hi[band] - column; lane++)
            output[lane] = weight[band];
    }

    [MethodImpl(Jit.Inline)]
    internal static void LaneWeights3(
        int column, int lo0, int hi0, int w0, int lo1, int hi1, int w1, int lo2, int hi2, int w2, int* output)
    {
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated)
        {
            var iota = Vector256.Create(0, 1, 2, 3, 4, 5, 6, 7);
            var lanes = Vector256.ConditionalSelect(
                Vector256.GreaterThanOrEqual(iota, Vector256.Create(lo0 - column)) &
                Vector256.LessThan(iota, Vector256.Create(hi0 - column)),
                Vector256.Create(w0), Vector256<int>.Zero);
            lanes = Vector256.ConditionalSelect(
                Vector256.GreaterThanOrEqual(iota, Vector256.Create(lo1 - column)) &
                Vector256.LessThan(iota, Vector256.Create(hi1 - column)),
                Vector256.Create(w1), lanes);
            lanes = Vector256.ConditionalSelect(
                Vector256.GreaterThanOrEqual(iota, Vector256.Create(lo2 - column)) &
                Vector256.LessThan(iota, Vector256.Create(hi2 - column)),
                Vector256.Create(w2), lanes);
            lanes.Store(output);
            return;
        }

        if (Vector128.IsHardwareAccelerated)
        {
            var iota0 = Vector128.Create(0, 1, 2, 3);
            var iota1 = Vector128.Create(4, 5, 6, 7);
            var c0Lo = Vector128.Create(lo0 - column);
            var c0Hi = Vector128.Create(hi0 - column);
            var c1Lo = Vector128.Create(lo1 - column);
            var c1Hi = Vector128.Create(hi1 - column);
            var c2Lo = Vector128.Create(lo2 - column);
            var c2Hi = Vector128.Create(hi2 - column);
            var vw0 = Vector128.Create(w0);
            var vw1 = Vector128.Create(w1);
            var vw2 = Vector128.Create(w2);
            var l0 = Vector128.ConditionalSelect(
                Vector128.GreaterThanOrEqual(iota0, c0Lo) & Vector128.LessThan(iota0, c0Hi),
                vw0, Vector128<int>.Zero);
            var l1 = Vector128.ConditionalSelect(
                Vector128.GreaterThanOrEqual(iota1, c0Lo) & Vector128.LessThan(iota1, c0Hi),
                vw0, Vector128<int>.Zero);
            l0 = Vector128.ConditionalSelect(
                Vector128.GreaterThanOrEqual(iota0, c1Lo) & Vector128.LessThan(iota0, c1Hi), vw1, l0);
            l1 = Vector128.ConditionalSelect(
                Vector128.GreaterThanOrEqual(iota1, c1Lo) & Vector128.LessThan(iota1, c1Hi), vw1, l1);
            l0 = Vector128.ConditionalSelect(
                Vector128.GreaterThanOrEqual(iota0, c2Lo) & Vector128.LessThan(iota0, c2Hi), vw2, l0);
            l1 = Vector128.ConditionalSelect(
                Vector128.GreaterThanOrEqual(iota1, c2Lo) & Vector128.LessThan(iota1, c2Hi), vw2, l1);
            l0.Store(output);
            l1.Store(output + 4);
            return;
        }
#endif
        for (var lane = 0; lane < LaneCount; lane++)
        {
            var at = column + lane;
            output[lane] = at >= lo2 && at < hi2 ? w2 : at >= lo1 && at < hi1 ? w1 : at >= lo0 && at < hi0 ? w0 : 0;
        }
    }

    [MethodImpl(Jit.Inline)]
    internal static bool BandLanes(int* weights, int scaled, int gain, int* lanes)
    {
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated)
        {
            var product = Vector256.Load(weights) * Vector256.Create(scaled);
            var rounded = Vector256.ShiftRightArithmetic(
                              product + Vector256.Create(32768) + Vector256.ShiftRightArithmetic(product, 31), 16) *
                          Vector256.Create(gain);
            rounded.Store(lanes);
            return !Vector256.EqualsAll(rounded, Vector256<int>.Zero);
        }

        if (Vector128.IsHardwareAccelerated)
        {
            var vScaled = Vector128.Create(scaled);
            var vHalf = Vector128.Create(32768);
            var vGain = Vector128.Create(gain);
            var p0 = Vector128.Load(weights) * vScaled;
            var p1 = Vector128.Load(weights + 4) * vScaled;
            var r0 = Vector128.ShiftRightArithmetic(p0 + vHalf + Vector128.ShiftRightArithmetic(p0, 31), 16) * vGain;
            var r1 = Vector128.ShiftRightArithmetic(p1 + vHalf + Vector128.ShiftRightArithmetic(p1, 31), 16) * vGain;
            r0.Store(lanes);
            r1.Store(lanes + 4);
            return !Vector128.EqualsAll(r0 | r1, Vector128<int>.Zero);
        }
#endif
        var any = 0;
        for (var lane = 0; lane < LaneCount; lane++)
        {
            lanes[lane] = RoundQ16(weights[lane] * scaled) * gain;
            any |= lanes[lane];
        }

        return any != 0;
    }

    [MethodImpl(Jit.Inline)]
    internal static void AddRows(int* plane, int rowFirst, int rowEnd, int column, int* lanes)
    {
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated)
        {
            var add = Vector256.Load(lanes);
            for (var row = rowFirst; row < rowEnd; row++)
            {
                var at = plane + row * TileSize + column;
                (Vector256.Load(at) + add).Store(at);
            }

            return;
        }

        if (Vector128.IsHardwareAccelerated)
        {
            var add0 = Vector128.Load(lanes);
            var add1 = Vector128.Load(lanes + 4);
            for (var row = rowFirst; row < rowEnd; row++)
            {
                var at = plane + row * TileSize + column;
                (Vector128.Load(at) + add0).Store(at);
                (Vector128.Load(at + 4) + add1).Store(at + 4);
            }

            return;
        }
#endif
        for (var row = rowFirst; row < rowEnd; row++)
        for (var lane = 0; lane < LaneCount; lane++)
            plane[row * TileSize + column + lane] += lanes[lane];
    }

#if NET && ENABLE_CORECLR
    [MethodImpl(Jit.Inline)]
    internal static void LaneWeights3Wide(
        int column, int lo0, int hi0, int w0, int lo1, int hi1, int w1, int lo2, int hi2, int w2,
        out Vector128<int> v0, out Vector128<int> v1, out Vector128<int> v2)
    {
        var i0 = Vector128.Create(0, 1, 2, 3);
        var i1 = Vector128.Create(4, 5, 6, 7);
        var i2 = Vector128.Create(8, 9, 10, 11);
        var zero = Vector128<int>.Zero;
        var l0 = Vector128.Create(lo0 - column);
        var r0 = Vector128.Create(hi0 - column);
        var vw0 = Vector128.Create(w0);
        v0 = Vector128.ConditionalSelect(Vector128.GreaterThanOrEqual(i0, l0) & Vector128.LessThan(i0, r0), vw0, zero);
        v1 = Vector128.ConditionalSelect(Vector128.GreaterThanOrEqual(i1, l0) & Vector128.LessThan(i1, r0), vw0, zero);
        v2 = Vector128.ConditionalSelect(Vector128.GreaterThanOrEqual(i2, l0) & Vector128.LessThan(i2, r0), vw0, zero);
        var l1 = Vector128.Create(lo1 - column);
        var r1 = Vector128.Create(hi1 - column);
        var vw1 = Vector128.Create(w1);
        v0 = Vector128.ConditionalSelect(Vector128.GreaterThanOrEqual(i0, l1) & Vector128.LessThan(i0, r1), vw1, v0);
        v1 = Vector128.ConditionalSelect(Vector128.GreaterThanOrEqual(i1, l1) & Vector128.LessThan(i1, r1), vw1, v1);
        v2 = Vector128.ConditionalSelect(Vector128.GreaterThanOrEqual(i2, l1) & Vector128.LessThan(i2, r1), vw1, v2);
        var l2 = Vector128.Create(lo2 - column);
        var r2 = Vector128.Create(hi2 - column);
        var vw2 = Vector128.Create(w2);
        v0 = Vector128.ConditionalSelect(Vector128.GreaterThanOrEqual(i0, l2) & Vector128.LessThan(i0, r2), vw2, v0);
        v1 = Vector128.ConditionalSelect(Vector128.GreaterThanOrEqual(i1, l2) & Vector128.LessThan(i1, r2), vw2, v1);
        v2 = Vector128.ConditionalSelect(Vector128.GreaterThanOrEqual(i2, l2) & Vector128.LessThan(i2, r2), vw2, v2);
    }

    [MethodImpl(Jit.Inline)]
    internal static void BandLanesWide(
        Vector128<int> w0, Vector128<int> w1, Vector128<int> w2, int scaled, int gain,
        out Vector128<int> d0, out Vector128<int> d1, out Vector128<int> d2)
    {
        var vScaled = Vector128.Create(scaled);
        var vHalf = Vector128.Create(32768);
        var vGain = Vector128.Create(gain);
        var p0 = w0 * vScaled;
        var p1 = w1 * vScaled;
        var p2 = w2 * vScaled;
        d0 = Vector128.ShiftRightArithmetic(p0 + vHalf + Vector128.ShiftRightArithmetic(p0, 31), 16) * vGain;
        d1 = Vector128.ShiftRightArithmetic(p1 + vHalf + Vector128.ShiftRightArithmetic(p1, 31), 16) * vGain;
        d2 = Vector128.ShiftRightArithmetic(p2 + vHalf + Vector128.ShiftRightArithmetic(p2, 31), 16) * vGain;
    }

    [MethodImpl(Jit.Inline)]
    internal static void AddRowsWide(
        int* plane, int rowFirst, int rowEnd, int column, Vector128<int> a0, Vector128<int> a1, Vector128<int> a2)
    {
        for (var row = rowFirst; row < rowEnd; row++)
        {
            var at = plane + row * TileSize + column;
            (Vector128.Load(at) + a0).Store(at);
            (Vector128.Load(at + 4) + a1).Store(at + 4);
            (Vector128.Load(at + 8) + a2).Store(at + 8);
        }
    }
#endif

    [MethodImpl(Jit.Hot)]
    internal static bool AnyNonZero(int* values, int count)
    {
        for (var i = 0; i < count; i++)
            if (values[i] != 0)
                return true;

        return false;
    }

    [MethodImpl(Jit.Hot)]
    internal static bool AnyNonZero(long* values, int count)
    {
        for (var i = 0; i < count; i++)
            if (values[i] != 0)
                return true;

        return false;
    }

    [MethodImpl(Jit.Hot)]
    internal static void AddScaledRow(int* destination, int* source, int count, int gain)
    {
        var i = 0;
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated)
        {
            var scale = Vector256.Create(gain);
            for (; i + 8 <= count; i += 8)
                (Vector256.Load(destination + i) + Vector256.Load(source + i) * scale).Store(destination + i);
        }
        else if (Vector128.IsHardwareAccelerated)
        {
            var scale = Vector128.Create(gain);
            for (; i + 4 <= count; i += 4)
                (Vector128.Load(destination + i) + Vector128.Load(source + i) * scale).Store(destination + i);
        }
#endif
        for (; i < count; i++) destination[i] += source[i] * gain;
    }

    [MethodImpl(Jit.Inline)]
    internal static void AddConstant(int* cells, int first, int end, int value)
    {
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated)
        {
            var add = Vector256.Create(value);
            var i = first;
            var limit = end - 8;
            for (; i <= limit; i += 8)
            {
                var current = Vector256.Load(cells + i);
                (current + add).Store(cells + i);
            }

            for (; i < end; i++) cells[i] += value;
            return;
        }

        if (Vector128.IsHardwareAccelerated)
        {
            var add = Vector128.Create(value);
            var i = first;
            var limit = end - 4;
            for (; i <= limit; i += 4)
            {
                var current = Vector128.Load(cells + i);
                (current + add).Store(cells + i);
            }

            for (; i < end; i++) cells[i] += value;
            return;
        }
#endif
        for (var i = first; i < end; i++) cells[i] += value;
    }

    [MethodImpl(Jit.Inline)]
    internal static int RoundQ40(long value)
    {
        return (int)((value + 549755813888L + (value >> 63)) >> 40);
    }

    [MethodImpl(Jit.Inline)]
    internal static int AnchorQ8(float value, float origin, int scaleQ8, int anchorMask)
    {
        var position = (value - origin) * scaleQ8;
        var bounded = MathF.Abs(position) <= MaxPositionQ8
            ? position
            : position > 0f
                ? MaxPositionQ8
                : -MaxPositionQ8;
        return (int)MathF.Floor(bounded) & anchorMask;
    }

    [MethodImpl(Jit.Inline)]
    internal static bool AnchorsChanged(
        float oldX, float oldY, float newX, float newY, float originX, float originY, int scaleQ8, int anchorMask)
    {
        return ((AnchorQ8(oldX, originX, scaleQ8, anchorMask) ^ AnchorQ8(newX, originX, scaleQ8, anchorMask)) |
            (AnchorQ8(oldY, originY, scaleQ8, anchorMask) ^ AnchorQ8(newY, originY, scaleQ8, anchorMask))) != 0;
    }

    [MethodImpl(Jit.Inline)]
    private static void FootprintAnchored(
        int anchorX, int anchorY, int sampling, int size, StampVariant* v, bool clip,
        out int px, out int py, out int fx, out int fy,
        out int extentX, out int extentY,
        out int x0, out int y0, out int x1, out int y1)
    {
        var cap = v->Kind == StampKind.Tent ? MaxTentExtent : MaxExtent;
        SpanAnchored(anchorX, v->OriginQ8X, v->Width, sampling, size, clip, cap, out px, out fx, out extentX, out x0,
            out x1);
        SpanAnchored(anchorY, v->OriginQ8Y, v->Height, sampling, size, clip, cap, out py, out fy, out extentY, out y0,
            out y1);
    }

    [MethodImpl(Jit.Inline)]
    internal static void SpanAnchored(
        int anchor, int originQ8, int length, int sampling, int size, bool clip, long cap,
        out int cell, out int phase, out int extent, out int first, out int end)
    {
        var lead = anchor + (((long)originQ8 * sampling) >> 8);
        var full = Math.Min((long)length * sampling, cap);
        if (clip)
        {
            var last = Math.Min(lead + full, ((long)size << 8) + 256);
            lead = Math.Max(lead, -256);
            full = Math.Max(last - lead, 0);
        }

        cell = (int)(lead >> 8);
        phase = (int)(lead & 255);
        extent = (int)full;
        first = cell;
        end = (int)Math.Min(cell + ((phase + full + 255) >> 8), size + 1L);
    }

    [MethodImpl(Jit.Inline)]
    internal static bool Unclipped(StampVariant* v, Placement* p)
    {
        var cap = v->Kind == StampKind.Tent ? MaxTentExtent : MaxExtent;
        return p->ExtentX == (int)Math.Min((long)v->Width * p->Sampling, cap)
               && p->ExtentY == (int)Math.Min((long)v->Height * p->Sampling, cap);
    }

    [MethodImpl(Jit.Hot)]
    internal static void EmitBox(
        int* difference, int tileX0, int tileY0,
        int px, int py, int fx, int fy, int extentX, int extentY, StampVariant* v, int gain)
    {
        if (gain == 0) return;

        var tx1 = tileX0 + TileSize;
        var ty1 = tileY0 + TileSize;

        var bxLo = stackalloc int[3];
        var bxHi = stackalloc int[3];
        var bxWeight = stackalloc int[3];
        var liveX = ClipBands(px, fx, extentX, tileX0, tx1, bxLo, bxHi, bxWeight);

        var byLo = stackalloc int[3];
        var byHi = stackalloc int[3];
        var byWeight = stackalloc int[3];
        var liveY = ClipBands(py, fy, extentY, tileY0, ty1, byLo, byHi, byWeight);

        var constant = v->Constant;
        for (var y = 0; y < liveY; y++)
        {
            var rowTop = byLo[y] * DiffPitch;
            var rowBottom = byHi[y] * DiffPitch;
            var wy = byWeight[y];
            for (var x = 0; x < liveX; x++)
            {
                var value = RoundQ16(constant * bxWeight[x] * wy) * gain;
                if (value == 0) continue;

                var lx0 = bxLo[x];
                var lx1 = bxHi[x];
                difference[rowTop + lx0] += value;
                difference[rowTop + lx1] -= value;
                difference[rowBottom + lx0] -= value;
                difference[rowBottom + lx1] += value;
            }
        }
    }

    [MethodImpl(Jit.Inline)]
    internal static int ClipBands(
        int origin, int phase, int extent, int tileLo, int tileHi,
        int* bandLo, int* bandHi, int* bandWeight)
    {
        var end = phase + extent;
        if (phase != 0 && end < 256)
            return Band(origin, 0, 1, extent, tileLo, tileHi, bandLo, bandHi, bandWeight, 0);

        var full = end >> 8;
        var tail = end & 255;
        var live = 0;
        if (phase == 0)
        {
            live = Band(origin, 0, full, 256, tileLo, tileHi, bandLo, bandHi, bandWeight, live);
        }
        else
        {
            live = Band(origin, 0, 1, 256 - phase, tileLo, tileHi, bandLo, bandHi, bandWeight, live);
            live = Band(origin, 1, full, 256, tileLo, tileHi, bandLo, bandHi, bandWeight, live);
        }

        if (tail != 0)
            live = Band(origin, full, full + 1, tail, tileLo, tileHi, bandLo, bandHi, bandWeight, live);
        return live;
    }

    [MethodImpl(Jit.Inline)]
    private static int Band(
        int origin, int start, int end, int weight, int tileLo, int tileHi,
        int* bandLo, int* bandHi, int* bandWeight, int live)
    {
        if (end <= start) return live;

        var lo = Math.Max(origin + start, tileLo) - tileLo;
        var hi = Math.Min(origin + end, tileHi) - tileLo;
        if (hi <= lo) return live;

        bandLo[live] = lo;
        bandHi[live] = hi;
        bandWeight[live] = weight;
        return live + 1;
    }

    [MethodImpl(Jit.Hot)]
    internal static void EmitTent(
        long* tent, int tileX0, int tileY0,
        int px, int py, int fx, int fy, int extentX, int extentY, StampVariant* v, int gain)
    {
        EmitSmooth(tent, StampKind.Tent, tileX0, tileY0, px, py, fx, fy, extentX, extentY, v, gain);
    }

    [MethodImpl(Jit.Hot)]
    internal static void EmitBell(
        long* bell, int tileX0, int tileY0,
        int px, int py, int fx, int fy, int extentX, int extentY, StampVariant* v, int gain)
    {
        EmitSmooth(bell, StampKind.Bell, tileX0, tileY0, px, py, fx, fy, extentX, extentY, v, gain);
    }

    [MethodImpl(Jit.Hot)]
    internal static void EmitRaster(
        int* dense, int tileX0, int tileY0,
        int px, int py, int fx, int fy, int x1, int y1, int scaleQ8,
        StampVariant* v, int gain)
    {
        if (gain == 0) return;

        var tx1 = tileX0 + TileSize;
        var ty1 = tileY0 + TileSize;
        var gx0 = Math.Max(px, tileX0);
        var gy0 = Math.Max(py, tileY0);
        var gx1 = Math.Min(x1, tx1);
        var gy1 = Math.Min(y1, ty1);
        if (gx1 <= gx0 || gy1 <= gy0) return;

        if (scaleQ8 == 256)
        {
            EmitRasterNative(dense, tileX0, tileY0, px, py, fx, fy, gx0, gy0, gx1, gy1, v, gain);
            return;
        }

        var step = 256L * 65536 / scaleQ8;
        var level = 0;
        while (level < v->MipCount && step >> (level + 1) >= 65536) level++;
        var data = v->Data;
        var w = v->Width;
        var h = v->Height;
        if (level > 0)
        {
            var block = v->Mips;
            for (var i = 0; i < level; i++)
            {
                w = (w + 1) >> 1;
                h = (h + 1) >> 1;
                data = block + (w + 2) + 1;
                block += (w + 2) * (h + 2);
            }
        }

        var pitch = w + 2;
        var u0 = -(long)fx * 65536 / scaleQ8;
        var v0 = -(long)fy * 65536 / scaleQ8;
        for (var gy = gy0; gy < gy1; gy++)
        {
            var vq = (v0 + (gy - py) * step) >> level;
            var iy = (int)(vq >> 16);
            if (iy < -1 || iy >= h) continue;
            var fy2 = (int)((vq >> 8) & 255);
            var row0 = data + iy * pitch;
            var row1 = row0 + pitch;
            var dst = dense + (gy - tileY0) * TileSize + (gx0 - tileX0);
            for (var gx = gx0; gx < gx1; gx++)
            {
                var uq = (u0 + (gx - px) * step) >> level;
                var ix = (int)(uq >> 16);
                if (ix < -1 || ix >= w) continue;
                var fx2 = (int)((uq >> 8) & 255);
                var top = row0[ix] * (256 - fx2) + row0[ix + 1] * fx2;
                var bottom = row1[ix] * (256 - fx2) + row1[ix + 1] * fx2;
                dst[gx - gx0] += RoundQ16(top * (256 - fy2) + bottom * fy2) * gain;
            }
        }
    }

    [MethodImpl(Jit.Hot)]
    private static void EmitRasterNative(
        int* dense, int tileX0, int tileY0,
        int px, int py, int fx, int fy, int gx0, int gy0, int gx1, int gy1,
        StampVariant* v, int gain)
    {
        var w00 = (256 - fx) * (256 - fy);
        var w10 = fx * (256 - fy);
        var w01 = (256 - fx) * fy;
        var w11 = fx * fy;
        var pitch = v->Pitch;

        var sx = gx0 - px;
        var sy = gy0 - py;
        var source = v->Data + sy * pitch + sx;
        var destination = dense + (gy0 - tileY0) * TileSize + (gx0 - tileX0);
        var width = gx1 - gx0;
        var height = gy1 - gy0;

#if NET && ENABLE_CORECLR
        var vector = Vector;
        var vw00 = Vector128.Create(w00);
        var vw10 = Vector128.Create(w10);
        var vw01 = Vector128.Create(w01);
        var vw11 = Vector128.Create(w11);
        var vhalf = Vector128.Create(32768);
        var vgain = Vector128.Create(gain);
#endif
        for (var y = 0; y < height; y++)
        {
            var src = source + y * pitch;
            var upper = src - pitch;
            var dst = destination + y * TileSize;
            var x = 0;
#if NET && ENABLE_CORECLR
            if (vector)
                for (; x + 4 <= width; x += 4)
                {
                    var numerator =
                        Tap4(src + x) * vw00 +
                        Tap4(src + x - 1) * vw10 +
                        Tap4(upper + x) * vw01 +
                        Tap4(upper + x - 1) * vw11;
                    var rounded = Vector128.ShiftRightArithmetic(
                        numerator + Vector128.ShiftRightArithmetic(numerator, 31) + vhalf, 16);
                    Store128(dst + x, Load128(dst + x) + rounded * vgain);
                }
#endif

            for (; x < width; x++)
            {
                var numerator =
                    src[x] * w00 +
                    src[x - 1] * w10 +
                    upper[x] * w01 +
                    upper[x - 1] * w11;
                dst[x] += RoundQ16(numerator) * gain;
            }
        }
    }

#if NET && ENABLE_CORECLR
    [MethodImpl(Jit.Inline)]
    private static Vector128<int> Tap4(sbyte* p)
    {
        return Vector128.Widen(Vector128.Widen(Vector128.CreateScalarUnsafe(*(int*)p).AsSByte()).Item1).Item1;
    }
#endif

    [MethodImpl(Jit.Inline)]
    private static void SmoothRow(long* sums, int y, int* output)
    {
        var row = sums + y * TileSize;
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated)
        {
            var half = Vector256.Create(549755813888L);
            for (var x = 0; x < TileSize; x += 4)
            {
                var value = Vector256.Load(row + x);
                var rounded =
                    Vector256.ShiftRightArithmetic(value + half + Vector256.ShiftRightArithmetic(value, 63), 40);
                Vector128.Narrow(rounded.GetLower(), rounded.GetUpper()).Store(output + x);
            }

            return;
        }

        if (Vector128.IsHardwareAccelerated)
        {
            var half = Vector128.Create(549755813888L);
            for (var x = 0; x < TileSize; x += 4)
            {
                var v0 = Vector128.Load(row + x);
                var v1 = Vector128.Load(row + x + 2);
                var r0 = Vector128.ShiftRightArithmetic(v0 + half + Vector128.ShiftRightArithmetic(v0, 63), 40);
                var r1 = Vector128.ShiftRightArithmetic(v1 + half + Vector128.ShiftRightArithmetic(v1, 63), 40);
                Vector128.Narrow(r0, r1).Store(output + x);
            }

            return;
        }
#endif
        for (var x = 0; x < TileSize; x++) output[x] = RoundQ40(row[x]);
    }

    [MethodImpl(Jit.Hot)]
    internal static ResolveOutcome Outcome(bool any, bool changed)
    {
        return (any ? ResolveOutcome.None : ResolveOutcome.Empty) |
               (changed ? ResolveOutcome.Changed : ResolveOutcome.None);
    }

#if NET && ENABLE_CORECLR
    private const int ExactBound = 1 << 29;
    private const int ExactMask = int.MinValue | (1 << 30);
#endif

#if NET && ENABLE_CORECLR
    [MethodImpl(Jit.Inline)]
    private static Vector128<int> Load128(int* p)
    {
        return Vector128.Load(p);
    }

    [MethodImpl(Jit.Inline)]
    private static void Store128(int* p, Vector128<int> v)
    {
        v.Store(p);
    }

    [MethodImpl(Jit.Inline)]
    private static Vector128<short> LoadShorts(short* p)
    {
        return Vector128.Load(p);
    }

    [MethodImpl(Jit.Inline)]
    private static void StoreShorts(short* p, Vector128<short> v)
    {
        v.Store(p);
    }

#endif
}
