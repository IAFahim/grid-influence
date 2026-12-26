using System.Runtime.CompilerServices;
#if NET && ENABLE_CORECLR
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
#endif

namespace Gi;

internal static unsafe partial class TileBake
{
    private const int PublishWholeTile = TileSize * TileSize / 2;

    [MethodImpl(Jit.Hot)]
    internal static ResolveOutcome Publish(PlaneStore* store, TilePlanes* tile, int x0, int y0, int x1, int y1,
        int tick)
    {
        var cells = store->Cells(*tile);
        if ((cells.Summary->CarryI | cells.Summary->HighT | cells.Summary->HighB) != 0)
            return PublishWide(store, tile, x0, y0, x1, y1, tick);
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated) return Publish256(cells, x0, y0, x1, y1, tick);
        if (Vector) return Publish128(cells, x0, y0, x1, y1, tick);
#endif
        return PublishScalar(cells, x0, y0, x1, y1, tick);
    }

    [MethodImpl(Jit.Hot)]
    internal static ResolveOutcome PublishScalar(PlaneCells t, int x0, int y0, int x1, int y1, int tick)
    {
        if ((x1 - x0) * (y1 - y0) >= PublishWholeTile)
        {
            x0 = 0;
            y0 = 0;
            x1 = TileSize;
            y1 = TileSize;
        }

        var tentOut = stackalloc int[TileSize];
        var bellOut = stackalloc int[TileSize];
        if (t.T == null) new Span<int>(tentOut, TileSize).Clear();
        if (t.B == null) new Span<int>(bellOut, TileSize).Clear();

        var changed = false;
        for (var y = y0; y < y1; y++)
        {
            if (t.T != null) SmoothRow(t.T, y, tentOut);
            if (t.B != null) SmoothRow(t.B, y, bellOut);
            var row = y * TileSize;
            changed |= RowScalar(t.I + row, tentOut, bellOut, t.Page + row, x0, x1);
        }

        UpdateSummaries(t, x0, y0, x1, y1);
        if (changed) t.Summary->Epoch = tick;
        return Outcome(Occupied(t.Summary), changed);
    }

    [MethodImpl(Jit.Hot)]
    private static bool RowScalar(int* i, int* tentOut, int* bellOut, short* page, int x0, int x1)
    {
        var changed = false;
        for (var x = x0; x < x1; x++)
        {
            var total = (long)i[x] + tentOut[x] + bellOut[x];
            var cell = (short)Math.Clamp(total, short.MinValue, short.MaxValue);
            if (cell != page[x]) changed = true;
            page[x] = cell;
        }

        return changed;
    }

    [MethodImpl(Jit.Hot)]
    internal static bool AllZero(int* values, int count)
    {
        var i = 0;
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated)
        {
            var seen = Vector256<int>.Zero;
            for (; i + 8 <= count; i += 8) seen |= Vector256.Load(values + i);
            if (!Vector256.EqualsAll(seen, Vector256<int>.Zero)) return false;
        }
        else if (Vector128.IsHardwareAccelerated)
        {
            var seen = Vector128<int>.Zero;
            for (; i + 16 <= count; i += 16)
                seen |= (Vector128.Load(values + i) | Vector128.Load(values + i + 4)) |
                        (Vector128.Load(values + i + 8) | Vector128.Load(values + i + 12));
            for (; i + 4 <= count; i += 4) seen |= Vector128.Load(values + i);
            if (!Vector128.EqualsAll(seen, Vector128<int>.Zero)) return false;
        }
#endif
        for (; i < count; i++)
            if (values[i] != 0)
                return false;

        return true;
    }

    [MethodImpl(Jit.Hot)]
    internal static bool AllZero(long* values, int count)
    {
        var i = 0;
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated)
        {
            var seen = Vector256<long>.Zero;
            for (; i + 4 <= count; i += 4) seen |= Vector256.Load(values + i);
            if (!Vector256.EqualsAll(seen, Vector256<long>.Zero)) return false;
        }
        else if (Vector128.IsHardwareAccelerated)
        {
            var seen = Vector128<long>.Zero;
            for (; i + 8 <= count; i += 8)
                seen |= (Vector128.Load(values + i) | Vector128.Load(values + i + 2)) |
                        (Vector128.Load(values + i + 4) | Vector128.Load(values + i + 6));
            for (; i + 2 <= count; i += 2) seen |= Vector128.Load(values + i);
            if (!Vector128.EqualsAll(seen, Vector128<long>.Zero)) return false;
        }
#endif
        for (; i < count; i++)
            if (values[i] != 0)
                return false;

        return true;
    }

    [MethodImpl(Jit.Hot)]
    internal static bool PageAny(short* page)
    {
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated)
        {
            var a = Vector256<short>.Zero;
            var b = Vector256<short>.Zero;
            var c = Vector256<short>.Zero;
            var d = Vector256<short>.Zero;
            for (var i = 0; i < TileSize * TileSize; i += 64)
            {
                a |= Vector256.Load(page + i);
                b |= Vector256.Load(page + i + 16);
                c |= Vector256.Load(page + i + 32);
                d |= Vector256.Load(page + i + 48);
            }

            return !Vector256.EqualsAll((a | b) | (c | d), Vector256<short>.Zero);
        }

        if (Vector)
        {
            var a = Vector128<short>.Zero;
            var b = Vector128<short>.Zero;
            var c = Vector128<short>.Zero;
            var d = Vector128<short>.Zero;
            for (var i = 0; i < TileSize * TileSize; i += 32)
            {
                a |= LoadShorts(page + i);
                b |= LoadShorts(page + i + 8);
                c |= LoadShorts(page + i + 16);
                d |= LoadShorts(page + i + 24);
            }

            return !Vector128.EqualsAll((a | b) | (c | d), Vector128<short>.Zero);
        }
#endif
        var any = false;
        for (var i = 0; i < TileSize * TileSize; i++) any |= page[i] != 0;
        return any;
    }

#if NET && ENABLE_CORECLR
    [MethodImpl(Jit.Hot)]
    internal static ResolveOutcome Publish128(PlaneCells t, int x0, int y0, int x1, int y1, int tick)
    {
        if ((x1 - x0) * (y1 - y0) >= PublishWholeTile)
        {
            x0 = 0;
            y0 = 0;
            x1 = TileSize;
            y1 = TileSize;
        }

        var planes = t.T != null || t.B != null;
        if (!planes && x0 == 0 && x1 == TileSize) return PublishRows128(t, y0, y1, tick);
        if (planes && x0 == 0 && x1 == TileSize) return PublishPlanes128(t, y0, y1, tick);
        if (!planes) return PublishRect128(t, x0, y0, x1, y1, tick);

        var tentOut = stackalloc int[TileSize];
        var bellOut = stackalloc int[TileSize];
        if (t.T == null) new Span<int>(tentOut, TileSize).Clear();
        if (t.B == null) new Span<int>(bellOut, TileSize).Clear();

        var differs = Vector128<short>.Zero;
        var bound = Vector128.Create(ExactBound);
        var guard = Vector128.Create(ExactMask);
        var changed = false;
        for (var y = y0; y < y1; y++)
        {
            if (t.T != null) SmoothRow(t.T, y, tentOut);
            if (t.B != null) SmoothRow(t.B, y, bellOut);
            var row = y * TileSize;
            var iRow = t.I + row;
            var pageRow = t.Page + row;
            var vectorEnd = x1 - ((x1 - x0) & 7);

            var wide = Vector128<int>.Zero;
            for (var x = x0; x < vectorEnd; x += 4) wide |= Load128(iRow + x) + bound;
            if (!Vector128.EqualsAll(wide & guard, Vector128<int>.Zero))
            {
                changed |= RowScalar(iRow, tentOut, bellOut, pageRow, x0, x1);
                continue;
            }

            for (var x = x0; x < vectorEnd; x += 8)
            {
                var totalA = Load128(iRow + x) + Load128(tentOut + x) + Load128(bellOut + x);
                var totalB = Load128(iRow + x + 4) + Load128(tentOut + x + 4) + Load128(bellOut + x + 4);
                var cells = PackCells(totalA, totalB);
                var published = LoadShorts(pageRow + x);
                differs |= published ^ cells;
                StoreShorts(pageRow + x, cells);
            }

            changed |= RowScalar(iRow, tentOut, bellOut, pageRow, vectorEnd, x1);
        }

        UpdateSummaries(t, x0, y0, x1, y1);
        changed |= !Vector128.EqualsAll(differs, Vector128<short>.Zero);
        if (changed) t.Summary->Epoch = tick;
        return Outcome(Occupied(t.Summary), changed);
    }

    [MethodImpl(Jit.Hot)]
    private static ResolveOutcome PublishRect128(PlaneCells t, int x0, int y0, int x1, int y1, int tick)
    {
        var differs = Vector128<short>.Zero;
        var changed = false;
        var vectorEnd = x1 - ((x1 - x0) & 7);
        for (var y = y0; y < y1; y++)
        {
            var row = y * TileSize;
            var iRow = t.I + row;
            var pageRow = t.Page + row;
            for (var x = x0; x < vectorEnd; x += 8)
            {
                var cells = PackCells(Load128(iRow + x), Load128(iRow + x + 4));
                var published = LoadShorts(pageRow + x);
                differs |= published ^ cells;
                StoreShorts(pageRow + x, cells);
            }

            for (var x = vectorEnd; x < x1; x++)
            {
                var cell = (short)Math.Clamp(iRow[x], short.MinValue, short.MaxValue);
                if (cell != pageRow[x]) changed = true;
                pageRow[x] = cell;
            }
        }

        UpdateSummaries(t, x0, y0, x1, y1);
        changed |= !Vector128.EqualsAll(differs, Vector128<short>.Zero);
        if (changed) t.Summary->Epoch = tick;
        return Outcome(Occupied(t.Summary), changed);
    }

    [MethodImpl(Jit.Hot)]
    private static ResolveOutcome PublishRows128(PlaneCells t, int y0, int y1, int tick)
    {
        var summary = t.Summary;
        var differs = Vector128<short>.Zero;
        var delta = 0L;
        for (var y = y0; y < y1; y++)
        {
            var iRow = t.I + y * TileSize;
            var pageRow = t.Page + y * TileSize;
            PackRow128(
                Load128(iRow), Load128(iRow + 4), Load128(iRow + 8), Load128(iRow + 12),
                Load128(iRow + 16), Load128(iRow + 20), Load128(iRow + 24), Load128(iRow + 28),
                pageRow, ref differs, out var rowSum, out var rowMax);
            delta += rowSum - summary->RowSums[y];
            summary->RowSums[y] = rowSum;
            summary->RowMaxima[y] = rowMax;
        }

        CommitSummaries(t, 0, y0, TileSize, y1, summary->Sum + delta);
        var changed = !Vector128.EqualsAll(differs, Vector128<short>.Zero);
        if (changed) summary->Epoch = tick;
        return Outcome(Occupied(summary), changed);
    }

    [MethodImpl(Jit.Hot)]
    private static ResolveOutcome PublishPlanes128(PlaneCells t, int y0, int y1, int tick)
    {
        var summary = t.Summary;
        var tentOut = stackalloc int[TileSize];
        var bellOut = stackalloc int[TileSize];
        if (t.T == null) new Span<int>(tentOut, TileSize).Clear();
        if (t.B == null) new Span<int>(bellOut, TileSize).Clear();

        var differs = Vector128<short>.Zero;
        var bound = Vector128.Create(ExactBound);
        var guard = Vector128.Create(ExactMask);
        var changed = false;
        var sum = summary->Sum;
        for (var y = y0; y < y1; y++)
        {
            if (t.T != null) SmoothRow(t.T, y, tentOut);
            if (t.B != null) SmoothRow(t.B, y, bellOut);
            var iRow = t.I + y * TileSize;
            var pageRow = t.Page + y * TileSize;

            var wide = Vector128<int>.Zero;
            for (var x = 0; x < TileSize; x += 4) wide |= Load128(iRow + x) + bound;
            if (!Vector128.EqualsAll(wide & guard, Vector128<int>.Zero))
            {
                changed |= RowScalar(iRow, tentOut, bellOut, pageRow, 0, TileSize);
                RowStats(pageRow, out var scalarSum, out var scalarMax);
                sum += scalarSum - summary->RowSums[y];
                summary->RowSums[y] = scalarSum;
                summary->RowMaxima[y] = scalarMax;
                continue;
            }

            PackRow128(
                Load128(iRow) + Load128(tentOut) + Load128(bellOut),
                Load128(iRow + 4) + Load128(tentOut + 4) + Load128(bellOut + 4),
                Load128(iRow + 8) + Load128(tentOut + 8) + Load128(bellOut + 8),
                Load128(iRow + 12) + Load128(tentOut + 12) + Load128(bellOut + 12),
                Load128(iRow + 16) + Load128(tentOut + 16) + Load128(bellOut + 16),
                Load128(iRow + 20) + Load128(tentOut + 20) + Load128(bellOut + 20),
                Load128(iRow + 24) + Load128(tentOut + 24) + Load128(bellOut + 24),
                Load128(iRow + 28) + Load128(tentOut + 28) + Load128(bellOut + 28),
                pageRow, ref differs, out var rowSum, out var rowMax);
            sum += rowSum - summary->RowSums[y];
            summary->RowSums[y] = rowSum;
            summary->RowMaxima[y] = rowMax;
        }

        if (y1 > y0) CommitSummaries(t, 0, y0, TileSize, y1, sum);
        changed |= !Vector128.EqualsAll(differs, Vector128<short>.Zero);
        if (changed) summary->Epoch = tick;
        return Outcome(Occupied(summary), changed);
    }

    [MethodImpl(Jit.Inline)]
    private static void PackRow128(
        Vector128<int> i0, Vector128<int> i1, Vector128<int> i2, Vector128<int> i3,
        Vector128<int> i4, Vector128<int> i5, Vector128<int> i6, Vector128<int> i7,
        short* pageRow, ref Vector128<short> differs, out int rowSum, out short rowMax)
    {
        var p0 = PackCells(i0, i1);
        var p1 = PackCells(i2, i3);
        var p2 = PackCells(i4, i5);
        var p3 = PackCells(i6, i7);
        differs |= (p0 ^ LoadShorts(pageRow)) | (p1 ^ LoadShorts(pageRow + 8)) |
                   (p2 ^ LoadShorts(pageRow + 16)) | (p3 ^ LoadShorts(pageRow + 24));
        StoreShorts(pageRow, p0);
        StoreShorts(pageRow + 8, p1);
        StoreShorts(pageRow + 16, p2);
        StoreShorts(pageRow + 24, p3);
        var peak = Vector128.Max(Vector128.Max(p0, p1), Vector128.Max(p2, p3));
        if (AdvSimd.Arm64.IsSupported)
        {
            var acc = AdvSimd.AddPairwiseWidening(p0);
            acc = AdvSimd.AddPairwiseWideningAndAdd(acc, p1);
            acc = AdvSimd.AddPairwiseWideningAndAdd(acc, p2);
            acc = AdvSimd.AddPairwiseWideningAndAdd(acc, p3);
            rowSum = AdvSimd.Arm64.AddAcross(acc).ToScalar();
            rowMax = AdvSimd.Arm64.MaxAcross(peak).ToScalar();
            return;
        }

        var (w0, w1) = Vector128.Widen(p0);
        var (w2, w3) = Vector128.Widen(p1);
        var (w4, w5) = Vector128.Widen(p2);
        var (w6, w7) = Vector128.Widen(p3);
        rowSum = Vector128.Sum((w0 + w1) + (w2 + w3) + (w4 + w5) + (w6 + w7));
        rowMax = RowMaximum(peak);
    }

    [MethodImpl(Jit.Hot)]
    internal static ResolveOutcome Publish256(PlaneCells t, int x0, int y0, int x1, int y1, int tick)
    {
        if ((x1 - x0) * (y1 - y0) >= PublishWholeTile)
        {
            x0 = 0;
            y0 = 0;
            x1 = TileSize;
            y1 = TileSize;
        }

        var planes = t.T != null || t.B != null;
        if (!planes && x0 == 0 && x1 == TileSize) return PublishRows256(t, y0, y1, tick);
        if (planes && x0 == 0 && x1 == TileSize) return PublishPlanes256(t, y0, y1, tick);

        var tentOut = stackalloc int[TileSize];
        var bellOut = stackalloc int[TileSize];
        if (t.T == null) new Span<int>(tentOut, TileSize).Clear();
        if (t.B == null) new Span<int>(bellOut, TileSize).Clear();

        var differs = Vector128<short>.Zero;
        var bound = Vector256.Create(ExactBound);
        var guard = Vector256.Create(ExactMask);
        var changed = false;
        for (var y = y0; y < y1; y++)
        {
            if (t.T != null) SmoothRow(t.T, y, tentOut);
            if (t.B != null) SmoothRow(t.B, y, bellOut);
            var row = y * TileSize;
            var iRow = t.I + row;
            var pageRow = t.Page + row;
            var vectorEnd = x1 - ((x1 - x0) & 7);

            if (planes)
            {
                var wide = Vector256<int>.Zero;
                for (var x = x0; x < vectorEnd; x += 8) wide |= Vector256.Load(iRow + x) + bound;
                if (!Vector256.EqualsAll(wide & guard, Vector256<int>.Zero))
                {
                    changed |= RowScalar(iRow, tentOut, bellOut, pageRow, x0, x1);
                    continue;
                }
            }

            for (var x = x0; x < vectorEnd; x += 8)
            {
                var total =
                    Vector256.Load(iRow + x) + Vector256.Load(tentOut + x) + Vector256.Load(bellOut + x);
                var cells = SimdOps.PackSaturate(total, total).GetLower();
                var published = Vector128.Load(pageRow + x);
                differs |= published ^ cells;
                cells.Store(pageRow + x);
            }

            if (vectorEnd < x1) changed |= RowScalar(iRow, tentOut, bellOut, pageRow, vectorEnd, x1);
        }

        UpdateSummaries(t, x0, y0, x1, y1);
        changed |= !Vector128.EqualsAll(differs, Vector128<short>.Zero);
        if (changed) t.Summary->Epoch = tick;
        return Outcome(Occupied(t.Summary), changed);
    }

    [MethodImpl(Jit.Hot)]
    private static ResolveOutcome PublishPlanes256(PlaneCells t, int y0, int y1, int tick)
    {
        var summary = t.Summary;
        var tentOut = stackalloc int[TileSize];
        var bellOut = stackalloc int[TileSize];
        if (t.T == null) new Span<int>(tentOut, TileSize).Clear();
        if (t.B == null) new Span<int>(bellOut, TileSize).Clear();

        var differs = Vector256<short>.Zero;
        var bound = Vector256.Create(ExactBound);
        var guard = Vector256.Create(ExactMask);
        var changed = false;
        var sum = summary->Sum;
        for (var y = y0; y < y1; y++)
        {
            if (t.T != null) SmoothRow(t.T, y, tentOut);
            if (t.B != null) SmoothRow(t.B, y, bellOut);
            var iRow = t.I + y * TileSize;
            var pageRow = t.Page + y * TileSize;

            var wide = Vector256<int>.Zero;
            for (var x = 0; x < TileSize; x += 8) wide |= Vector256.Load(iRow + x) + bound;
            if (!Vector256.EqualsAll(wide & guard, Vector256<int>.Zero))
            {
                changed |= RowScalar(iRow, tentOut, bellOut, pageRow, 0, TileSize);
                RowStats(pageRow, out var scalarSum, out var scalarMax);
                sum += scalarSum - summary->RowSums[y];
                summary->RowSums[y] = scalarSum;
                summary->RowMaxima[y] = scalarMax;
                continue;
            }

            PublishPlaneRow(iRow, tentOut, bellOut, pageRow, ref differs, out var rowSum, out var rowMax);
            sum += rowSum - summary->RowSums[y];
            summary->RowSums[y] = rowSum;
            summary->RowMaxima[y] = rowMax;
        }

        if (y1 > y0) CommitSummaries(t, 0, y0, TileSize, y1, sum);
        changed |= !Vector256.EqualsAll(differs, Vector256<short>.Zero);
        if (changed) summary->Epoch = tick;
        return Outcome(Occupied(summary), changed);
    }

    [MethodImpl(Jit.Inline)]
    private static void PublishPlaneRow(int* iRow, int* tentOut, int* bellOut, short* pageRow,
        ref Vector256<short> differs, out int rowSum, out short rowMax)
    {
        var low = PackSixteen(
            Vector256.Load(iRow) + Vector256.Load(tentOut) + Vector256.Load(bellOut),
            Vector256.Load(iRow + 8) + Vector256.Load(tentOut + 8) + Vector256.Load(bellOut + 8));
        var high = PackSixteen(
            Vector256.Load(iRow + 16) + Vector256.Load(tentOut + 16) + Vector256.Load(bellOut + 16),
            Vector256.Load(iRow + 24) + Vector256.Load(tentOut + 24) + Vector256.Load(bellOut + 24));
        differs |= (low ^ Vector256.Load(pageRow)) | (high ^ Vector256.Load(pageRow + 16));
        low.Store(pageRow);
        high.Store(pageRow + 16);
        var (low0, low1) = Vector256.Widen(low);
        var (high0, high1) = Vector256.Widen(high);
        rowSum = Vector256.Sum(low0 + low1 + high0 + high1);
        var widest = Vector256.Max(low, high);
        rowMax = RowMaximum(Vector128.Max(widest.GetLower(), widest.GetUpper()));
    }

    [MethodImpl(Jit.Hot)]
    private static ResolveOutcome PublishRows256(PlaneCells t, int y0, int y1, int tick)
    {
        var summary = t.Summary;
        var differs = Vector256<short>.Zero;
        var delta = Vector128<int>.Zero;
        var tail = 0L;
        var y = y0;
        for (; y + 4 <= y1; y += 4)
        {
            PackRow(t.I + y * TileSize, t.Page + y * TileSize, ref differs, out var sums0, out var maxima0);
            PackRow(t.I + (y + 1) * TileSize, t.Page + (y + 1) * TileSize, ref differs, out var sums1,
                out var maxima1);
            PackRow(t.I + (y + 2) * TileSize, t.Page + (y + 2) * TileSize, ref differs, out var sums2,
                out var maxima2);
            PackRow(t.I + (y + 3) * TileSize, t.Page + (y + 3) * TileSize, ref differs, out var sums3,
                out var maxima3);
            var rowSums = Vector128.Create(Vector256.Sum(sums0), Vector256.Sum(sums1), Vector256.Sum(sums2), Vector256.Sum(sums3));
            var previous = Vector128.Load(summary->RowSums + y);
            rowSums.Store(summary->RowSums + y);
            delta += rowSums - previous;
            summary->RowMaxima[y] = RowMaximum(maxima0);
            summary->RowMaxima[y + 1] = RowMaximum(maxima1);
            summary->RowMaxima[y + 2] = RowMaximum(maxima2);
            summary->RowMaxima[y + 3] = RowMaximum(maxima3);
        }

        for (; y < y1; y++)
        {
            PackRow(t.I + y * TileSize, t.Page + y * TileSize, ref differs, out var sums, out var maxima);
            var rowSum = Vector256.Sum(sums);
            tail += rowSum - summary->RowSums[y];
            summary->RowSums[y] = rowSum;
            summary->RowMaxima[y] = RowMaximum(maxima);
        }

        CommitSummaries(t, 0, y0, TileSize, y1, summary->Sum + Vector128.Sum(delta) + tail);
        var changed = !Vector256.EqualsAll(differs, Vector256<short>.Zero);
        if (changed) summary->Epoch = tick;
        return Outcome(Occupied(summary), changed);
    }

    [MethodImpl(Jit.Inline)]
    private static void PackRow(int* iRow, short* pageRow, ref Vector256<short> differs, out Vector256<int> sums,
        out Vector128<short> maxima)
    {
        var low = PackSixteen(Vector256.Load(iRow), Vector256.Load(iRow + 8));
        var high = PackSixteen(Vector256.Load(iRow + 16), Vector256.Load(iRow + 24));
        differs |= (low ^ Vector256.Load(pageRow)) | (high ^ Vector256.Load(pageRow + 16));
        low.Store(pageRow);
        high.Store(pageRow + 16);
        var (low0, low1) = Vector256.Widen(low);
        var (high0, high1) = Vector256.Widen(high);
        sums = low0 + low1 + high0 + high1;
        var widest = Vector256.Max(low, high);
        maxima = Vector128.Max(widest.GetLower(), widest.GetUpper());
    }

    [MethodImpl(Jit.Inline)]
    private static Vector256<short> PackSixteen(Vector256<int> first, Vector256<int> second)
    {
        return SimdOps.PackSaturate(first, second);
    }

    [MethodImpl(Jit.Inline)]
    private static short RowMaximum(Vector128<short> maxima)
    {
        if (AdvSimd.Arm64.IsSupported) return AdvSimd.Arm64.MaxAcross(maxima).ToScalar();

        var narrow = Vector128.Max(maxima, Vector128.Shuffle(maxima, Vector128.Create(4, 5, 6, 7, 0, 1, 2, 3)));
        narrow = Vector128.Max(narrow, Vector128.Shuffle(narrow, Vector128.Create(2, 3, 0, 1, 6, 7, 4, 5)));
        narrow = Vector128.Max(narrow, Vector128.Shuffle(narrow, Vector128.Create(1, 0, 3, 2, 5, 4, 7, 6)));
        return narrow.ToScalar();
    }

    [MethodImpl(Jit.Inline)]
    private static Vector128<short> PackCells(Vector128<int> lower, Vector128<int> upper)
    {
        return SimdOps.PackSaturate(lower, upper);
    }
#endif
}
