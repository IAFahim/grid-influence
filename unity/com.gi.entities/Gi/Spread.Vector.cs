#if NET && ENABLE_CORECLR
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Gi;

public static unsafe partial class World
{
    [MethodImpl(Jit.Inline)]
    private static void GatherRow256(short* page, short* wall, short blocking, bool inside, int start, int* state, int* open)
    {
        for (var x = 0; x < TileBake.TileSize; x += 16)
        {
            var pass = Vector256.Create(inside ? (short)1 : (short)0);
            if (wall != null) pass &= Vector256.LessThan(Vector256.Load(wall + start + x), Vector256.Create(blocking));
            var v = page == null ? Vector256<short>.Zero : Vector256.Load(page + start + x);
            var (lo, hi) = Vector256.Widen(Vector256.Max(v, Vector256.Create((short)-SpreadLimit)) * pass);
            var (a, b) = Vector256.Widen(pass);
            lo.Store(state + x);
            hi.Store(state + x + 8);
            a.Store(open + x);
            b.Store(open + x + 8);
        }
    }

    [MethodImpl(Jit.Inline)]
    private static Vector256<int> FlowPart256(Vector256<int> value, Vector256<int> rate, int bias = 0)
    {
        var sign = Vector256.ShiftRightArithmetic(value, 31);
        var magnitude = (value ^ sign) - sign;
        var part = Vector256.ShiftRightArithmetic(magnitude * rate + Vector256.Create(bias), 16);
        return (part ^ sign) - sign;
    }

    [MethodImpl(Jit.Inline)]
    private static Vector256<int> NeighbourSum256(int* p, bool eight)
    {
        var sum = Vector256.Load(p - SpreadSide) + Vector256.Load(p + SpreadSide) + Vector256.Load(p - 1) + Vector256.Load(p + 1);
        if (eight)
            sum += Vector256.Load(p - SpreadSide - 1) + Vector256.Load(p - SpreadSide + 1) +
                   Vector256.Load(p + SpreadSide - 1) + Vector256.Load(p + SpreadSide + 1);
        return sum;
    }

    [MethodImpl(Jit.Hot)]
    private static void StepTile256(in Layer.Flow flow, int* state, int* open, int* shares, short* feed, short* output)
    {
        var share = Vector256.Create(flow.Share);
        var at = 0;
        for (; at <= SpreadCells - 8; at += 8) FlowPart256(Vector256.Load(state + at), share).Store(shares + at);
        for (; at < SpreadCells; at++) shares[at] = FlowPart(state[at], flow.Share);
        var eight = flow.Neighbours == 8;
        var rateX = Vector256.Create(Math.Abs(flow.WindX));
        var rateY = Vector256.Create(Math.Abs(flow.WindY));
        var decay = Vector256.Create(flow.Decay);
        var dx = Math.Sign(flow.WindX);
        var dy = Math.Sign(flow.WindY) * SpreadSide;
        for (var y = 0; y < TileBake.TileSize; y++)
        for (var x = 0; x < TileBake.TileSize; x += 8)
        {
            var c = (y + 1) * SpreadSide + 1 + x;
            var i = y * TileBake.TileSize + x;
            var s = Vector256.Load(state + c);
            var loss = NeighbourSum256(open + c, eight) * Vector256.Load(shares + c) +
                       Vector256.Load(open + c + dx) * FlowPart256(s, rateX) +
                       Vector256.Load(open + c + dy) * FlowPart256(s, rateY) + FlowPart256(s, decay, FlowOne - 1);
            var gain = NeighbourSum256(shares + c, eight) + FlowPart256(Vector256.Load(state + c - dx), rateX) +
                       FlowPart256(Vector256.Load(state + c - dy), rateY);
            var (lo, hi) = Vector128.Widen(Vector128.Load(feed + i));
            var value = (s - loss + gain + Vector256.Create(lo, hi)) * Vector256.Load(open + c);
            var cells = Vector256.Max(SimdOps.PackSaturate(value, value), Vector256.Create((short)-SpreadLimit));
            cells.GetLower().Store(output + i);
        }
    }

    [MethodImpl(Jit.Hot)]
    private static bool PublishSpread256(short* next, short* page, TileSummary* summary)
    {
        var differs = Vector256<short>.Zero;
        var sum = Vector256<int>.Zero;
        var max = Vector256.Create(short.MinValue);
        for (var i = 0; i < Cells; i += 16)
        {
            var cells = Vector256.Load(next + i);
            differs |= Vector256.Load(page + i) ^ cells;
            cells.Store(page + i);
            var (lo, hi) = Vector256.Widen(cells);
            sum += lo + hi;
            max = Vector256.Max(max, cells);
        }

        summary->Sum = Vector256.Sum(sum);
        summary->Max = SimdOps.HorizontalMax(max);
        return !Vector256.EqualsAll(differs, Vector256<short>.Zero);
    }
}
#endif
