using System.Runtime.CompilerServices;
#if NET && ENABLE_CORECLR
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
#endif

namespace Gi;

internal unsafe struct FusedClass
{
    public int* Directory;
    public int Value;
    public int OffsetX;
    public int OffsetY;
    public int Width;
    public int Height;
    public byte Stamp;
}

internal unsafe struct FusedPlan
{
    public FusedClass* Classes;
    public int ClassCount;
    public int* Region;
    public int* ZeroPage;
    public int TilesPerSide;
    public int Tick;
}

internal unsafe struct FusedTile
{
    public int Tile;
    public short* Page;
    public TileSummary* Summary;
    public ResolveOutcome Outcome;
    public ulong Hash;
    public byte Fallback;
    public short Max;
}

internal static unsafe class FusedBox
{
    internal const int Edge = 8;
    internal const int StageStride = Edge + TileBake.TileSize + Edge;

    private const int Size = TileBake.TileSize;
    private const long Limit = short.MaxValue - 1;

    [MethodImpl(Jit.Inline)]
    internal static bool Supports(in FusedClass c)
    {
        return c.OffsetX + c.Width - 1 <= Edge && -c.OffsetX <= Edge;
    }

    [MethodImpl(Jit.Hot)]
    internal static void RunAll(FusedPlan* plan, FusedTile* tasks, int count)
    {
        var pending = stackalloc FusedTile*[4];
        var held = 0;
        for (var t = 0; t < count; t++)
        {
#if NET && ENABLE_CORECLR
            if (t + 1 < count) Prefetch(tasks[t + 1].Page);
#endif
            var task = tasks + t;
            Run(plan, task);
            if (task->Fallback != 0 || (task->Outcome & ResolveOutcome.Empty) != 0) continue;

            pending[held++] = task;
            if (held < 4) continue;

            Hash4(pending);
            held = 0;
        }

        for (var p = 0; p < held; p++) pending[p]->Hash = PageHash.Of(pending[p]->Tile, pending[p]->Page);
    }

#if NET && ENABLE_CORECLR
    [MethodImpl(Jit.Inline)]
    private static void Prefetch(short* page)
    {
        if (!Sse.IsSupported) return;

        var bytes = (byte*)page;
        for (var line = 0; line < Size * Size * sizeof(short); line += 64) Sse.Prefetch0(bytes + line);
    }
#endif

    [MethodImpl(Jit.Hot)]
    private static void Hash4(FusedTile** tasks)
    {
        var w0 = (ulong*)tasks[0]->Page;
        var w1 = (ulong*)tasks[1]->Page;
        var w2 = (ulong*)tasks[2]->Page;
        var w3 = (ulong*)tasks[3]->Page;
        var h0 = (PageHash.Offset ^ (ulong)tasks[0]->Tile) * PageHash.Prime;
        var h1 = (PageHash.Offset ^ (ulong)tasks[1]->Tile) * PageHash.Prime;
        var h2 = (PageHash.Offset ^ (ulong)tasks[2]->Tile) * PageHash.Prime;
        var h3 = (PageHash.Offset ^ (ulong)tasks[3]->Tile) * PageHash.Prime;
        for (var i = 0; i < Size * Size * sizeof(short) / sizeof(ulong); i++)
        {
            h0 = (h0 ^ w0[i]) * PageHash.Prime;
            h1 = (h1 ^ w1[i]) * PageHash.Prime;
            h2 = (h2 ^ w2[i]) * PageHash.Prime;
            h3 = (h3 ^ w3[i]) * PageHash.Prime;
        }

        tasks[0]->Hash = h0;
        tasks[1]->Hash = h1;
        tasks[2]->Hash = h2;
        tasks[3]->Hash = h3;
    }

    [MethodImpl(Jit.Hot)]
    private static void Run(FusedPlan* plan, FusedTile* task)
    {
        var stage = stackalloc int[Size * StageStride];
        var pages = stackalloc int*[9];
        var tps = plan->TilesPerSide;
        var tx = task->Tile % tps;
        var ty = task->Tile / tps;
        var page = task->Page;
        var count = plan->ClassCount;
        long bound = 0;
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated)
        {
            var difference = Vector256<short>.Zero;
            for (var c = 0; c < count; c++)
            {
                var cl = plan->Classes + c;
                Locate(plan, cl->Directory, tx, ty, pages);
                var peak = Vertical(pages, stage, cl->OffsetY, cl->Height);
                bound += (long)peak * cl->Width * Math.Abs((long)cl->Value);
                if (bound > Limit)
                {
                    task->Fallback = 1;
                    return;
                }

                if (c == count - 1)
                {
                    ApplyLastWide(stage, page, cl->OffsetX, cl->Width, cl->Value, c == 0, task, plan->Tick, difference);
                    return;
                }

                difference |= ApplyWide(stage, page, cl->OffsetX, cl->Width, cl->Value, c == 0);
            }

            return;
        }

        if (Vector128.IsHardwareAccelerated)
        {
            var difference = Vector128<short>.Zero;
            for (var c = 0; c < count; c++)
            {
                var cl = plan->Classes + c;
                Locate(plan, cl->Directory, tx, ty, pages);
                var peak = Vertical(pages, stage, cl->OffsetY, cl->Height);
                bound += (long)peak * cl->Width * Math.Abs((long)cl->Value);
                if (bound > Limit)
                {
                    task->Fallback = 1;
                    return;
                }

                if (c == count - 1)
                {
                    ApplyLast128(stage, page, cl->OffsetX, cl->Width, cl->Value, c == 0, task, plan->Tick, ref difference);
                    return;
                }

                difference |= Apply128(stage, page, cl->OffsetX, cl->Width, cl->Value, c == 0);
            }

            return;
        }
#endif
        var scalarDifference = false;
        for (var c = 0; c < count; c++)
        {
            var cl = plan->Classes + c;
            Locate(plan, cl->Directory, tx, ty, pages);
            var peak = Vertical(pages, stage, cl->OffsetY, cl->Height);
            bound += (long)peak * cl->Width * Math.Abs((long)cl->Value);
            if (bound > Limit)
            {
                task->Fallback = 1;
                return;
            }

            if (c == count - 1)
            {
                ApplyLastScalar(stage, page, cl->OffsetX, cl->Width, cl->Value, c == 0, task, plan->Tick, ref scalarDifference);
                return;
            }

            scalarDifference |= ApplyScalar(stage, page, cl->OffsetX, cl->Width, cl->Value, c == 0);
        }
    }

    [MethodImpl(Jit.Hot)]
    private static void Locate(FusedPlan* plan, int* directory, int tx, int ty, int** pages)
    {
        var tps = plan->TilesPerSide;
        for (var row = 0; row < 3; row++)
        for (var column = 0; column < 3; column++)
        {
            var x = tx + column - 1;
            var y = ty + row - 1;
            var entry = (uint)x < (uint)tps && (uint)y < (uint)tps ? directory[y * tps + x] : 0;
            pages[row * 3 + column] = entry == 0 ? plan->ZeroPage : plan->Region + (entry - 1) * HistState.PageInts;
        }
    }

    [MethodImpl(Jit.Hot)]
    private static int Vertical(int** pages, int* stage, int offsetY, int height)
    {
        var first = -offsetY - height + 1;
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated) return VerticalWide(pages, stage, first, height);
        if (Vector128.IsHardwareAccelerated) return Vertical128(pages, stage, first, height);
#endif
        return VerticalScalar(pages, stage, first, height);
    }

    [MethodImpl(Jit.Inline)]
    private static void RowsOf(int** pages, int q, out int* left, out int* center, out int* right)
    {
        var band = pages + ((q >> TileBake.TileBits) + 1) * 3;
        var offset = (q & (Size - 1)) * Size;
        left = band[0] + offset + Size - Edge;
        center = band[1] + offset;
        right = band[2] + offset;
    }

#if NET && ENABLE_CORECLR
    [MethodImpl(Jit.Inline)]
    private static int* RowOf(int** pages, int column, int q)
    {
        return pages[((q >> TileBake.TileBits) + 1) * 3 + column] + (q & (Size - 1)) * Size;
    }

    [MethodImpl(Jit.Hot)]
    private static int VerticalWide(int** pages, int* stage, int first, int height)
    {
        var peak = Vector256<int>.Zero;
        var l = Vector256<int>.Zero;
        var c0 = Vector256<int>.Zero;
        var c1 = Vector256<int>.Zero;
        var c2 = Vector256<int>.Zero;
        var c3 = Vector256<int>.Zero;
        var r = Vector256<int>.Zero;
        for (var j = 0; j < height; j++)
        {
            var left = RowOf(pages, 0, first + j) + Size - Edge;
            var center = RowOf(pages, 1, first + j);
            var right = RowOf(pages, 2, first + j);
            l += Vector256.Load(left);
            c0 += Vector256.Load(center);
            c1 += Vector256.Load(center + 8);
            c2 += Vector256.Load(center + 16);
            c3 += Vector256.Load(center + 24);
            r += Vector256.Load(right);
        }

        var add = first + height;
        var drop = first;
        RowsOf(pages, add, out var addLeft, out var addCenter, out var addRight);
        RowsOf(pages, drop, out var dropLeft, out var dropCenter, out var dropRight);
        for (var y = 0;;)
        {
            var row = stage + y * StageStride;
            l.Store(row);
            c0.Store(row + Edge);
            c1.Store(row + Edge + 8);
            c2.Store(row + Edge + 16);
            c3.Store(row + Edge + 24);
            r.Store(row + Edge + Size);
            peak = Vector256.Max(peak, Vector256.Max(Vector256.Max(Vector256.Abs(l), Vector256.Abs(r)),
                Vector256.Max(Vector256.Max(Vector256.Abs(c0), Vector256.Abs(c1)),
                    Vector256.Max(Vector256.Abs(c2), Vector256.Abs(c3)))));
            if (++y == Size) break;

            if (y != 1)
            {
                if ((++add & (Size - 1)) == 0) RowsOf(pages, add, out addLeft, out addCenter, out addRight);
                else
                {
                    addLeft += Size;
                    addCenter += Size;
                    addRight += Size;
                }

                if ((++drop & (Size - 1)) == 0) RowsOf(pages, drop, out dropLeft, out dropCenter, out dropRight);
                else
                {
                    dropLeft += Size;
                    dropCenter += Size;
                    dropRight += Size;
                }
            }

            l += Vector256.Load(addLeft) - Vector256.Load(dropLeft);
            c0 += Vector256.Load(addCenter) - Vector256.Load(dropCenter);
            c1 += Vector256.Load(addCenter + 8) - Vector256.Load(dropCenter + 8);
            c2 += Vector256.Load(addCenter + 16) - Vector256.Load(dropCenter + 16);
            c3 += Vector256.Load(addCenter + 24) - Vector256.Load(dropCenter + 24);
            r += Vector256.Load(addRight) - Vector256.Load(dropRight);
        }

        var best = 0;
        for (var lane = 0; lane < 8; lane++) best = Math.Max(best, peak.GetElement(lane));
        return best;
    }
#endif

    [MethodImpl(Jit.Hot)]
    private static int VerticalScalar(int** pages, int* stage, int first, int height)
    {
        for (var slot = 0; slot < StageStride; slot++) stage[slot] = 0;
        for (var j = 0; j < height; j++)
        {
            RowsOf(pages, first + j, out var left, out var center, out var right);
            AddRow(stage, left, center, right);
        }

        var peak = PeakOf(stage);
        var add = first + height;
        var drop = first;
        for (var y = 1; y < Size; y++, add++, drop++)
        {
            var row = stage + y * StageStride;
            RowsOf(pages, add, out var addLeft, out var addCenter, out var addRight);
            RowsOf(pages, drop, out var dropLeft, out var dropCenter, out var dropRight);
            Slide(row - StageStride, row, addLeft, dropLeft, Edge);
            Slide(row - StageStride + Edge, row + Edge, addCenter, dropCenter, Size);
            Slide(row - StageStride + Edge + Size, row + Edge + Size, addRight, dropRight, Edge);
            var rowPeak = PeakOf(row);
            peak = rowPeak > peak ? rowPeak : peak;
        }

        return peak;
    }

    [MethodImpl(Jit.Inline)]
    private static void AddRow(int* row, int* left, int* center, int* right)
    {
        for (var i = 0; i < Edge; i++) row[i] += left[i];
        for (var i = 0; i < Size; i++) row[Edge + i] += center[i];
        for (var i = 0; i < Edge; i++) row[Edge + Size + i] += right[i];
    }

    [MethodImpl(Jit.Inline)]
    private static void Slide(int* prior, int* row, int* add, int* drop, int count)
    {
        for (var i = 0; i < count; i++) row[i] = prior[i] + add[i] - drop[i];
    }

    [MethodImpl(Jit.Inline)]
    private static int PeakOf(int* row)
    {
        var peak = 0;
        for (var i = 0; i < StageStride; i++)
        {
            var value = row[i];
            var sign = value >> 31;
            var magnitude = (value ^ sign) - sign;
            peak = magnitude > peak ? magnitude : peak;
        }

        return peak;
    }

#if NET && ENABLE_CORECLR
    [MethodImpl(Jit.Hot)]
    private static Vector256<short> ApplyWide(int* stage, short* page, int offsetX, int width, int value, bool initial)
    {
        var start = Edge - offsetX - width + 1;
        var scale = Vector256.Create(value);
        var difference = Vector256<short>.Zero;
        for (var y = 0; y < Size; y++)
        {
            var target = page + y * Size;
            Window(stage + y * StageStride + start, width, out var a, out var b, out var c, out var d);
            var low = SimdOps.PackSaturate(a * scale, b * scale);
            var high = SimdOps.PackSaturate(c * scale, d * scale);
            if (initial)
            {
                difference |= (low ^ Vector256.Load(target)) | (high ^ Vector256.Load(target + 16));
                low.Store(target);
                high.Store(target + 16);
            }
            else
            {
                var priorLow = Vector256.Load(target);
                var priorHigh = Vector256.Load(target + 16);
                low += priorLow;
                high += priorHigh;
                difference |= (priorLow ^ low) | (priorHigh ^ high);
                low.Store(target);
                high.Store(target + 16);
            }
        }

        return difference;
    }

    [MethodImpl(Jit.Hot)]
    private static void ApplyLastWide(int* stage, short* page, int offsetX, int width, int value, bool initial,
        FusedTile* task, int tick, Vector256<short> difference)
    {
        var start = Edge - offsetX - width + 1;
        var scale = Vector256.Create(value);
        var seen = Vector256<short>.Zero;
        var summary = task->Summary;
        for (var y = 0; y < Size; y++)
        {
            var target = page + y * Size;
            Window(stage + y * StageStride + start, width, out var a, out var b, out var c, out var d);
            var low = SimdOps.PackSaturate(a * scale, b * scale);
            var high = SimdOps.PackSaturate(c * scale, d * scale);
            var priorLow = Vector256.Load(target);
            var priorHigh = Vector256.Load(target + 16);
            if (!initial)
            {
                low += priorLow;
                high += priorHigh;
            }

            difference |= (priorLow ^ low) | (priorHigh ^ high);
            low.Store(target);
            high.Store(target + 16);
            seen |= low | high;
            summary->RowSums[y] = SimdOps.SumWidened(low, high);
            summary->RowMaxima[y] = SimdOps.HorizontalMax(Vector256.Max(low, high));
        }

        FinishTile(page, summary, task, tick, !Vector256.EqualsAll(seen, Vector256<short>.Zero),
            !Vector256.EqualsAll(difference, Vector256<short>.Zero));
    }

    [MethodImpl(Jit.Inline)]
    private static void Window(int* source, int width, out Vector256<int> a, out Vector256<int> b,
        out Vector256<int> c, out Vector256<int> d)
    {
        a = Vector256.Load(source);
        b = Vector256.Load(source + 8);
        c = Vector256.Load(source + 16);
        d = Vector256.Load(source + 24);
        if (width == 4)
        {
            a += Vector256.Load(source + 1) + Vector256.Load(source + 2) + Vector256.Load(source + 3);
            b += Vector256.Load(source + 9) + Vector256.Load(source + 10) + Vector256.Load(source + 11);
            c += Vector256.Load(source + 17) + Vector256.Load(source + 18) + Vector256.Load(source + 19);
            d += Vector256.Load(source + 25) + Vector256.Load(source + 26) + Vector256.Load(source + 27);
            return;
        }

        for (var k = 1; k < width; k++)
        {
            a += Vector256.Load(source + k);
            b += Vector256.Load(source + 8 + k);
            c += Vector256.Load(source + 16 + k);
            d += Vector256.Load(source + 24 + k);
        }
    }

    [MethodImpl(Jit.Hot)]
    private static int Vertical128(int** pages, int* stage, int first, int height)
    {
        var peak = Vector128<int>.Zero;
        var l0 = Vector128<int>.Zero;
        var l1 = Vector128<int>.Zero;
        var c0 = Vector128<int>.Zero;
        var c1 = Vector128<int>.Zero;
        var c2 = Vector128<int>.Zero;
        var c3 = Vector128<int>.Zero;
        var c4 = Vector128<int>.Zero;
        var c5 = Vector128<int>.Zero;
        var c6 = Vector128<int>.Zero;
        var c7 = Vector128<int>.Zero;
        var r0 = Vector128<int>.Zero;
        var r1 = Vector128<int>.Zero;
        for (var j = 0; j < height; j++)
        {
            var left = RowOf(pages, 0, first + j) + Size - Edge;
            var center = RowOf(pages, 1, first + j);
            var right = RowOf(pages, 2, first + j);
            l0 += Vector128.Load(left);
            l1 += Vector128.Load(left + 4);
            c0 += Vector128.Load(center);
            c1 += Vector128.Load(center + 4);
            c2 += Vector128.Load(center + 8);
            c3 += Vector128.Load(center + 12);
            c4 += Vector128.Load(center + 16);
            c5 += Vector128.Load(center + 20);
            c6 += Vector128.Load(center + 24);
            c7 += Vector128.Load(center + 28);
            r0 += Vector128.Load(right);
            r1 += Vector128.Load(right + 4);
        }

        for (var y = 0;;)
        {
            var row = stage + y * StageStride;
            l0.Store(row);
            l1.Store(row + 4);
            c0.Store(row + Edge);
            c1.Store(row + Edge + 4);
            c2.Store(row + Edge + 8);
            c3.Store(row + Edge + 12);
            c4.Store(row + Edge + 16);
            c5.Store(row + Edge + 20);
            c6.Store(row + Edge + 24);
            c7.Store(row + Edge + 28);
            r0.Store(row + Edge + Size);
            r1.Store(row + Edge + Size + 4);
            var pL = Vector128.Max(Vector128.Abs(l0), Vector128.Abs(l1));
            var pR = Vector128.Max(Vector128.Abs(r0), Vector128.Abs(r1));
            var pC0 = Vector128.Max(Vector128.Max(Vector128.Abs(c0), Vector128.Abs(c1)),
                Vector128.Max(Vector128.Abs(c2), Vector128.Abs(c3)));
            var pC1 = Vector128.Max(Vector128.Max(Vector128.Abs(c4), Vector128.Abs(c5)),
                Vector128.Max(Vector128.Abs(c6), Vector128.Abs(c7)));
            peak = Vector128.Max(peak, Vector128.Max(Vector128.Max(pL, pR), Vector128.Max(pC0, pC1)));
            if (++y == Size) break;

            var add = first + y + height - 1;
            var drop = first + y - 1;
            var addLeft = RowOf(pages, 0, add) + Size - Edge;
            var dropLeft = RowOf(pages, 0, drop) + Size - Edge;
            var addCenter = RowOf(pages, 1, add);
            var dropCenter = RowOf(pages, 1, drop);
            var addRight = RowOf(pages, 2, add);
            var dropRight = RowOf(pages, 2, drop);
            l0 += Vector128.Load(addLeft) - Vector128.Load(dropLeft);
            l1 += Vector128.Load(addLeft + 4) - Vector128.Load(dropLeft + 4);
            c0 += Vector128.Load(addCenter) - Vector128.Load(dropCenter);
            c1 += Vector128.Load(addCenter + 4) - Vector128.Load(dropCenter + 4);
            c2 += Vector128.Load(addCenter + 8) - Vector128.Load(dropCenter + 8);
            c3 += Vector128.Load(addCenter + 12) - Vector128.Load(dropCenter + 12);
            c4 += Vector128.Load(addCenter + 16) - Vector128.Load(dropCenter + 16);
            c5 += Vector128.Load(addCenter + 20) - Vector128.Load(dropCenter + 20);
            c6 += Vector128.Load(addCenter + 24) - Vector128.Load(dropCenter + 24);
            c7 += Vector128.Load(addCenter + 28) - Vector128.Load(dropCenter + 28);
            r0 += Vector128.Load(addRight) - Vector128.Load(dropRight);
            r1 += Vector128.Load(addRight + 4) - Vector128.Load(dropRight + 4);
        }

        if (AdvSimd.Arm64.IsSupported) return AdvSimd.Arm64.MaxAcross(peak).ToScalar();

        var best = 0;
        for (var lane = 0; lane < 4; lane++) best = Math.Max(best, peak.GetElement(lane));
        return best;
    }

    [MethodImpl(Jit.Hot)]
    private static Vector128<short> Apply128(int* stage, short* page, int offsetX, int width, int value, bool initial)
    {
        var start = Edge - offsetX - width + 1;
        var scale = Vector128.Create(value);
        var difference = Vector128<short>.Zero;
        for (var y = 0; y < Size; y++)
        {
            var source = stage + y * StageStride + start;
            var target = page + y * Size;
            var a0 = Vector128.Load(source);
            var a1 = Vector128.Load(source + 4);
            var b0 = Vector128.Load(source + 8);
            var b1 = Vector128.Load(source + 12);
            var c0 = Vector128.Load(source + 16);
            var c1 = Vector128.Load(source + 20);
            var d0 = Vector128.Load(source + 24);
            var d1 = Vector128.Load(source + 28);
            for (var k = 1; k < width; k++)
            {
                a0 += Vector128.Load(source + k);
                a1 += Vector128.Load(source + 4 + k);
                b0 += Vector128.Load(source + 8 + k);
                b1 += Vector128.Load(source + 12 + k);
                c0 += Vector128.Load(source + 16 + k);
                c1 += Vector128.Load(source + 20 + k);
                d0 += Vector128.Load(source + 24 + k);
                d1 += Vector128.Load(source + 28 + k);
            }

            var s0 = SimdOps.PackSaturate(a0 * scale, a1 * scale);
            var s1 = SimdOps.PackSaturate(b0 * scale, b1 * scale);
            var s2 = SimdOps.PackSaturate(c0 * scale, c1 * scale);
            var s3 = SimdOps.PackSaturate(d0 * scale, d1 * scale);
            if (initial)
            {
                difference |= (s0 ^ Vector128.Load(target)) | (s1 ^ Vector128.Load(target + 8)) |
                              (s2 ^ Vector128.Load(target + 16)) | (s3 ^ Vector128.Load(target + 24));
            }
            else
            {
                var p0 = Vector128.Load(target);
                var p1 = Vector128.Load(target + 8);
                var p2 = Vector128.Load(target + 16);
                var p3 = Vector128.Load(target + 24);
                s0 += p0;
                s1 += p1;
                s2 += p2;
                s3 += p3;
                difference |= (p0 ^ s0) | (p1 ^ s1) | (p2 ^ s2) | (p3 ^ s3);
            }

            s0.Store(target);
            s1.Store(target + 8);
            s2.Store(target + 16);
            s3.Store(target + 24);
        }

        return difference;
    }

    [MethodImpl(Jit.Hot)]
    private static void ApplyLast128(int* stage, short* page, int offsetX, int width, int value, bool initial,
        FusedTile* task, int tick, ref Vector128<short> difference)
    {
        var start = Edge - offsetX - width + 1;
        var scale = Vector128.Create(value);
        var seen = Vector128<short>.Zero;
        var summary = task->Summary;
        var arm = AdvSimd.Arm64.IsSupported;
        for (var y = 0; y < Size; y++)
        {
            var source = stage + y * StageStride + start;
            var target = page + y * Size;
            var a0 = Vector128.Load(source);
            var a1 = Vector128.Load(source + 4);
            var b0 = Vector128.Load(source + 8);
            var b1 = Vector128.Load(source + 12);
            var c0 = Vector128.Load(source + 16);
            var c1 = Vector128.Load(source + 20);
            var d0 = Vector128.Load(source + 24);
            var d1 = Vector128.Load(source + 28);
            for (var k = 1; k < width; k++)
            {
                a0 += Vector128.Load(source + k);
                a1 += Vector128.Load(source + 4 + k);
                b0 += Vector128.Load(source + 8 + k);
                b1 += Vector128.Load(source + 12 + k);
                c0 += Vector128.Load(source + 16 + k);
                c1 += Vector128.Load(source + 20 + k);
                d0 += Vector128.Load(source + 24 + k);
                d1 += Vector128.Load(source + 28 + k);
            }

            var s0 = SimdOps.PackSaturate(a0 * scale, a1 * scale);
            var s1 = SimdOps.PackSaturate(b0 * scale, b1 * scale);
            var s2 = SimdOps.PackSaturate(c0 * scale, c1 * scale);
            var s3 = SimdOps.PackSaturate(d0 * scale, d1 * scale);
            if (initial)
            {
                difference |= (s0 ^ Vector128.Load(target)) | (s1 ^ Vector128.Load(target + 8)) |
                              (s2 ^ Vector128.Load(target + 16)) | (s3 ^ Vector128.Load(target + 24));
            }
            else
            {
                var p0 = Vector128.Load(target);
                var p1 = Vector128.Load(target + 8);
                var p2 = Vector128.Load(target + 16);
                var p3 = Vector128.Load(target + 24);
                s0 += p0;
                s1 += p1;
                s2 += p2;
                s3 += p3;
                difference |= (p0 ^ s0) | (p1 ^ s1) | (p2 ^ s2) | (p3 ^ s3);
            }

            s0.Store(target);
            s1.Store(target + 8);
            s2.Store(target + 16);
            s3.Store(target + 24);
            seen |= (s0 | s1) | (s2 | s3);

            var peak = Vector128.Max(Vector128.Max(s0, s1), Vector128.Max(s2, s3));
            if (arm)
            {
                var acc = AdvSimd.AddPairwiseWidening(s0);
                acc = AdvSimd.AddPairwiseWideningAndAdd(acc, s1);
                acc = AdvSimd.AddPairwiseWideningAndAdd(acc, s2);
                acc = AdvSimd.AddPairwiseWideningAndAdd(acc, s3);
                summary->RowSums[y] = AdvSimd.Arm64.AddAcross(acc).ToScalar();
                summary->RowMaxima[y] = AdvSimd.Arm64.MaxAcross(peak).ToScalar();
            }
            else
            {
                var (w0, w1) = Vector128.Widen(s0);
                var (w2, w3) = Vector128.Widen(s1);
                var (w4, w5) = Vector128.Widen(s2);
                var (w6, w7) = Vector128.Widen(s3);
                summary->RowSums[y] = Vector128.Sum((w0 + w1) + (w2 + w3) + (w4 + w5) + (w6 + w7));
                summary->RowMaxima[y] = SimdOps.HorizontalMax(peak);
            }
        }

        FinishTile(page, summary, task, tick, !Vector128.EqualsAll(seen, Vector128<short>.Zero), !Vector128.EqualsAll(difference, Vector128<short>.Zero));
    }
#endif

    [MethodImpl(Jit.Hot)]
    private static bool ApplyScalar(int* stage, short* page, int offsetX, int width, int value, bool initial)
    {
        var start = Edge - offsetX - width + 1;
        var window = stackalloc int[Size];
        var keep = initial ? 0 : -1;
        var difference = 0;
        for (var y = 0; y < Size; y++)
        {
            var target = page + y * Size;
            WindowSums(stage + y * StageStride + start, width, window);
            for (var x = 0; x < Size; x++)
            {
                int prior = target[x];
                var final = Merge(window[x], value, prior, keep);
                target[x] = (short)final;
                difference |= prior ^ final;
            }
        }

        return difference != 0;
    }

    [MethodImpl(Jit.Hot)]
    private static void ApplyLastScalar(int* stage, short* page, int offsetX, int width, int value, bool initial,
        FusedTile* task, int tick, ref bool changed)
    {
        var start = Edge - offsetX - width + 1;
        var window = stackalloc int[Size];
        var keep = initial ? 0 : -1;
        var difference = 0;
        var seen = 0;
        var summary = task->Summary;
        for (var y = 0; y < Size; y++)
        {
            var target = page + y * Size;
            WindowSums(stage + y * StageStride + start, width, window);
            var rowSum = 0;
            var best = (int)short.MinValue;
            for (var x = 0; x < Size; x++)
            {
                int prior = target[x];
                var final = Merge(window[x], value, prior, keep);
                target[x] = (short)final;
                difference |= prior ^ final;
                seen |= final;
                rowSum += final;
                best = final > best ? final : best;
            }

            summary->RowSums[y] = rowSum;
            summary->RowMaxima[y] = (short)best;
        }

        changed |= difference != 0;
        FinishTile(page, summary, task, tick, seen != 0, changed);
    }

    [MethodImpl(Jit.Inline)]
    private static void WindowSums(int* source, int width, int* window)
    {
        if (width == 4)
        {
            for (var x = 0; x < Size; x++) window[x] = source[x] + source[x + 1] + source[x + 2] + source[x + 3];
            return;
        }

        for (var x = 0; x < Size; x++) window[x] = source[x];
        for (var k = 1; k < width; k++)
        for (var x = 0; x < Size; x++)
            window[x] += source[x + k];
    }

    [MethodImpl(Jit.Inline)]
    private static int Merge(int sum, int value, int prior, int keep)
    {
        var cell = sum * value;
        cell = cell < short.MinValue ? short.MinValue : cell;
        cell = cell > short.MaxValue ? short.MaxValue : cell;
        return (short)((prior & keep) + cell);
    }

    [MethodImpl(Jit.Hot)]
    private static void FinishTile(short* page, TileSummary* summary, FusedTile* task, int tick, bool any,
        bool changed)
    {
        long total = 0;
        var best = summary->RowMaxima[0];
        var row = 0;
        for (var y = 0; y < Size; y++)
        {
            total += summary->RowSums[y];
            if (summary->RowMaxima[y] > best)
            {
                best = summary->RowMaxima[y];
                row = y;
            }
        }

        var column = 0;
        while (page[row * Size + column] != best) column++;
        summary->Sum = total;
        summary->Max = best;
        summary->ArgMaxX = (short)column;
        summary->ArgMaxY = (short)row;
        if (changed) summary->Epoch = tick;
        task->Hash = 0;
        task->Max = best;
        task->Outcome = TileBake.Outcome(any, changed);
    }
}
