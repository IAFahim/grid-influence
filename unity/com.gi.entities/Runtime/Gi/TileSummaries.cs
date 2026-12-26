using System.Runtime.CompilerServices;
#if NET && ENABLE_CORECLR
using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
#endif

namespace Gi;

internal static unsafe partial class TileBake
{
    [MethodImpl(Jit.Inline)]
    internal static bool Occupied(TileSummary* summary)
    {
        return summary->Max != 0 || summary->Sum != 0;
    }

    [MethodImpl(Jit.Hot)]
    internal static void UpdateSummaries(PlaneCells t, int x0, int y0, int x1, int y1)
    {
        if (y1 <= y0) return;

        var summary = t.Summary;
        var page = t.Page;
        var sum = summary->Sum;
        for (var y = y0; y < y1; y++)
        {
            RowStats(page + y * TileSize, out var rowSum, out var rowMax);
            sum += rowSum - summary->RowSums[y];
            summary->RowSums[y] = rowSum;
            summary->RowMaxima[y] = rowMax;
        }

        CommitSummaries(t, x0, y0, x1, y1, sum);
    }

    [MethodImpl(Jit.Hot)]
    internal static void CommitSummaries(PlaneCells t, int x0, int y0, int x1, int y1, long sum)
    {
        var summary = t.Summary;
        var page = t.Page;
        summary->Sum = sum;
        var candidate = summary->RowMaxima[y0];
        var cy = y0;
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated && y0 == 0 && y1 == TileSize)
        {
            var low = Vector256.Load(summary->RowMaxima);
            var high = Vector256.Load(summary->RowMaxima + 16);
            candidate = MaxLane(Vector256.Max(low, high));
            var target = Vector256.Create(candidate);
            var bits = Vector256.Equals(low, target).ExtractMostSignificantBits() |
                       (Vector256.Equals(high, target).ExtractMostSignificantBits() << 16);
            cy = BitOperations.TrailingZeroCount(bits);
        }
        else if (Vector128.IsHardwareAccelerated && y0 == 0 && y1 == TileSize)
        {
            var m0 = Vector128.Load(summary->RowMaxima);
            var m1 = Vector128.Load(summary->RowMaxima + 8);
            var m2 = Vector128.Load(summary->RowMaxima + 16);
            var m3 = Vector128.Load(summary->RowMaxima + 24);
            candidate = MaxLane(Vector128.Max(Vector128.Max(m0, m1), Vector128.Max(m2, m3)));
            cy = FirstEqual(summary->RowMaxima, candidate);
        }
        else
#endif
        {
            for (var y = y0 + 1; y < y1; y++)
            {
                var rowMax = summary->RowMaxima[y];
                if (rowMax <= candidate) continue;

                candidate = rowMax;
                cy = y;
            }
        }

        var max = summary->Max;
        var ax = (int)summary->ArgMaxX;
        var ay = (int)summary->ArgMaxY;
        if (ay >= y0 && ay < y1 && ax >= x0 && ax < x1 && page[ay * TileSize + ax] < max)
        {
            RescanMax(t, out max, out ax, out ay);
            summary->Max = max;
            summary->ArgMaxX = (short)ax;
            summary->ArgMaxY = (short)ay;
            return;
        }

        if (candidate > max)
        {
            summary->Max = candidate;
            summary->ArgMaxX = (short)FirstEqual(page + cy * TileSize, candidate);
            summary->ArgMaxY = (short)cy;
        }
        else if (candidate == max)
        {
            var cx = FirstEqual(page + cy * TileSize, candidate);
            if (cy < ay || (cy == ay && cx < ax))
            {
                summary->ArgMaxX = (short)cx;
                summary->ArgMaxY = (short)cy;
            }
        }
    }

    [MethodImpl(Jit.Hot)]
    private static void RescanMax(PlaneCells t, out short max, out int ax, out int ay)
    {
        var maxima = t.Summary->RowMaxima;
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated)
        {
            var low = Vector256.Load(maxima);
            var high = Vector256.Load(maxima + 16);
            max = MaxLane(Vector256.Max(low, high));
            var target = Vector256.Create(max);
            var bits = Vector256.Equals(low, target).ExtractMostSignificantBits() |
                       (Vector256.Equals(high, target).ExtractMostSignificantBits() << 16);
            ay = BitOperations.TrailingZeroCount(bits);
            ax = FirstEqual(t.Page + ay * TileSize, max);
            return;
        }

        if (Vector128.IsHardwareAccelerated)
        {
            var m0 = Vector128.Load(maxima);
            var m1 = Vector128.Load(maxima + 8);
            var m2 = Vector128.Load(maxima + 16);
            var m3 = Vector128.Load(maxima + 24);
            max = MaxLane(Vector128.Max(Vector128.Max(m0, m1), Vector128.Max(m2, m3)));
            ay = FirstEqual(maxima, max);
            ax = FirstEqual(t.Page + ay * TileSize, max);
            return;
        }
#endif
        max = maxima[0];
        ay = 0;
        for (var y = 1; y < TileSize; y++)
            if (maxima[y] > max)
            {
                max = maxima[y];
                ay = y;
            }

        ax = FirstEqual(t.Page + ay * TileSize, max);
    }

    [MethodImpl(Jit.Inline)]
    private static void RowStats(short* row, out int sum, out short max)
    {
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated)
        {
            var a = Vector256.Load(row);
            var b = Vector256.Load(row + 16);
            var (aLow, aHigh) = Vector256.Widen(a);
            var (bLow, bHigh) = Vector256.Widen(b);
            sum = Vector256.Sum(aLow + aHigh + (bLow + bHigh));
            max = MaxLane(Vector256.Max(a, b));
            return;
        }

        if (Vector128.IsHardwareAccelerated)
        {
            var a = Vector128.Load(row);
            var b = Vector128.Load(row + 8);
            var c = Vector128.Load(row + 16);
            var d = Vector128.Load(row + 24);
            var peak = Vector128.Max(Vector128.Max(a, b), Vector128.Max(c, d));
            if (AdvSimd.Arm64.IsSupported)
            {
                var acc = AdvSimd.AddPairwiseWidening(a);
                acc = AdvSimd.AddPairwiseWideningAndAdd(acc, b);
                acc = AdvSimd.AddPairwiseWideningAndAdd(acc, c);
                acc = AdvSimd.AddPairwiseWideningAndAdd(acc, d);
                sum = AdvSimd.Arm64.AddAcross(acc).ToScalar();
                max = AdvSimd.Arm64.MaxAcross(peak).ToScalar();
                return;
            }

            var (aLow, aHigh) = Vector128.Widen(a);
            var (bLow, bHigh) = Vector128.Widen(b);
            var (cLow, cHigh) = Vector128.Widen(c);
            var (dLow, dHigh) = Vector128.Widen(d);
            sum = Vector128.Sum(aLow + aHigh + (bLow + bHigh) + (cLow + cHigh + (dLow + dHigh)));
            max = MaxLane(peak);
            return;
        }
#endif
        var total = 0;
        var best = short.MinValue;
        for (var x = 0; x < TileSize; x++)
        {
            total += row[x];
            if (row[x] > best) best = row[x];
        }

        sum = total;
        max = best;
    }

    [MethodImpl(Jit.Inline)]
    private static int FirstEqual(short* row, short value)
    {
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated)
        {
            var target = Vector256.Create(value);
            var low = Vector256.Equals(Vector256.Load(row), target).ExtractMostSignificantBits();
            var high = Vector256.Equals(Vector256.Load(row + 16), target).ExtractMostSignificantBits();
            return BitOperations.TrailingZeroCount(low | (high << 16));
        }

        if (Vector128.IsHardwareAccelerated)
        {
            var target = Vector128.Create(value);
            var bits = Vector128.Equals(Vector128.Load(row), target).ExtractMostSignificantBits()
                       | (Vector128.Equals(Vector128.Load(row + 8), target).ExtractMostSignificantBits() << 8)
                       | (Vector128.Equals(Vector128.Load(row + 16), target).ExtractMostSignificantBits() << 16)
                       | (Vector128.Equals(Vector128.Load(row + 24), target).ExtractMostSignificantBits() << 24);
            return BitOperations.TrailingZeroCount(bits);
        }
#endif
        var x = 0;
        while (row[x] != value) x++;
        return x;
    }

#if NET && ENABLE_CORECLR
    [MethodImpl(Jit.Inline)]
    private static short MaxLane(Vector256<short> v)
    {
        return MaxLane(Vector128.Max(v.GetLower(), v.GetUpper()));
    }

    [MethodImpl(Jit.Inline)]
    private static short MaxLane(Vector128<short> v)
    {
        if (AdvSimd.Arm64.IsSupported) return AdvSimd.Arm64.MaxAcross(v).ToScalar();

        v = Vector128.Max(v, Vector128.Shuffle(v, Vector128.Create(4, 5, 6, 7, 0, 1, 2, 3)));
        v = Vector128.Max(v, Vector128.Shuffle(v, Vector128.Create(2, 3, 0, 1, 6, 7, 4, 5)));
        v = Vector128.Max(v, Vector128.Shuffle(v, Vector128.Create(1, 0, 3, 2, 5, 4, 7, 6)));
        return v.ToScalar();
    }
#endif
}
