using System.Runtime.CompilerServices;
#if NET && ENABLE_CORECLR
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
#endif

namespace Gi;

internal unsafe struct AreaBand
{
    public int* Cells;
    public short* Extents;
    public LayerData* Layer;
    public int TilesPerSide;
    public int FirstColumn;
    public int Columns;
    public int RowMask;
    public int RowCells;
    public int Filled;
}

public static unsafe partial class World
{
    private const int AreaReachFloorQ8 = 1 << 8;
    private const int AreaReachCapQ8 = 180 << 8;
    private const int AreaRowFloor = 1 << 14;
    private const int AreaCellsPerRow = 12;
    private const int AreaDigitBits = 12;
    private const int AreaDigits = 1 << AreaDigitBits;
    private const int AreaTileBits = ValidationRules.MaxPower - TileBake.TileBits;
    private const int AreaPanelBits = 4;
    private const int AreaPanel = 1 << AreaPanelBits;
    private const int AreaKeyShift = 32;
#if NET && ENABLE_CORECLR
    private const int AreaColumnAhead = 24;
    private const int AreaSourceAhead = 12;
#endif

    [MethodImpl(Jit.Hot)]
    public static long AreaScratchLength(byte world, int count, float reach)
    {
        fixed (GiRoot* root = &Runtime.Root) return AreaScratchLength(root, world, count, reach);
    }

    [MethodImpl(Jit.Hot)]
    internal static long AreaScratchLength(GiRoot* root, byte world, int count, float reach)
    {
        var w = GetContext(root, world);
        if (w == null || count <= 0 || !float.IsFinite(reach)) return 0;
        var band = 0L;
        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            var radius = Math.Min(ReachQ8(reach, g->ScaleQ8), AreaReachCapQ8);
            if (g->ScaleQ8 == 0 || radius < AreaReachFloorQ8) continue;
            band = Math.Max(band, AreaBandWords(AreaTileReach(radius)));
        }

        var side = DenseAreaSide(w, count);
        return side == 0 ? 2L * count + band : DenseAreaPrefix(count, side) + Math.Max(DenseAreaRanks(count), band);
    }

    [MethodImpl(Jit.Hot)]
    private static long AreaRows(WorldCtx* w, float* reaches, int count)
    {
        var scale = 0;
        for (var gi = 0; gi < w->GridCount; gi++) scale = Math.Max(scale, w->Grids[gi].ScaleQ8);
        var longest = 0f;
        for (var i = 0; i < count; i++)
            if (reaches[i] > longest)
                longest = reaches[i];
        return Math.Max(count, 0) * (2 * (Math.Min(ReachQ8(longest, scale), AreaReachCapQ8) >> 8) + 1);
    }

    [MethodImpl(Jit.Inline)]
    private static int AreaTileReach(long radiusQ8)
    {
        return (int)(((radiusQ8 + 128) >> 8) + TileBake.TileSize - 1) >> TileBake.TileBits;
    }

    [MethodImpl(Jit.Inline)]
    private static int AreaBandRows(int tileReach)
    {
        var rows = 1;
        while (rows < 2 * tileReach + 1) rows <<= 1;
        return rows;
    }

    [MethodImpl(Jit.Inline)]
    private static long AreaBandWords(int tileReach)
    {
        return (AreaPanel + 2L * tileReach + 1) * AreaBandRows(tileReach) * (Cells / 2 + 1);
    }

    [MethodImpl(Jit.Hot)]
    internal static bool SenseAreaColumnCore(GiRoot* root, byte world, byte layer, float* xs, float* ys, float* reaches,
        SourceId* excludes, int count, long* totals, ulong* whole, ulong* scratch, long scratchLength)
    {
        var w = GetContext(root, world);
        if (w == null || layer >= w->LayerCount || xs == null || ys == null || reaches == null || totals == null ||
            scratch == null)
            return SenseAreaColumnCore(root, world, layer, xs, ys, reaches, excludes, count, totals, whole);

        var side = DenseAreaSide(w, count);
        var dense = side != 0 && scratchLength >= DenseAreaPrefix(count, side) + DenseAreaRanks(count);
        if ((!dense && scratchLength < 2L * count) || AreaRows(w, reaches, count) < AreaRowFloor)
            return SenseAreaColumnCore(root, world, layer, xs, ys, reaches, excludes, count, totals, whole);
        if (dense)
            return SenseDenseAreaCore(root, w, world, layer, xs, ys, reaches, excludes, count, totals, whole, scratch, scratchLength, side);

        ClearBits(whole, count);
        var caps = stackalloc long[MaxGrids];
        new Span<long>(caps, MaxGrids).Clear();
        var complete = true;
        var order = scratch;
        var ordered = 0;
        var bandWords = scratchLength - 2L * count;
        for (var i = 0; i < count; i++)
        {
            if (!PickDisk(w, xs[i], ys[i], reaches[i], out var gi, out _, out var disk))
            {
                totals[i] = 0;
                complete = false;
                continue;
            }

            if (disk.R <= AreaReachCapQ8) caps[gi] = Math.Max(caps[gi], disk.R);
            order[ordered++] = ((ulong)AreaKey(gi, disk.Cx >> TileBake.TileBits, disk.Cy >> TileBake.TileBits) << AreaKeyShift) |
                               (uint)i;
        }

        SortAreaOrder(order, scratch + count, ordered);

        for (var from = 0; from < ordered;)
        {
            var panel = order[from] >> (AreaKeyShift + AreaPanelBits + AreaTileBits);
            var to = from + 1;
            while (to < ordered && order[to] >> (AreaKeyShift + AreaPanelBits + AreaTileBits) == panel) to++;
            var gi = (int)(panel >> (AreaTileBits - AreaPanelBits));
            var cap = caps[gi];
            while (cap >= AreaReachFloorQ8 && AreaBandWords(AreaTileReach(cap)) > bandWords) cap >>= 1;
            complete &= SenseAreaPanel(root, w, world, layer, w->Grids + gi, order + from, to - from, cap, xs, ys, reaches,
                excludes, totals, whole, scratch + 2L * count);
            from = to;
        }

        return complete;
    }

    [MethodImpl(Jit.Inline)]
    private static uint AreaKey(int grid, int tileX, int tileY)
    {
        return ((uint)grid << (2 * AreaTileBits)) | ((uint)(tileX >> AreaPanelBits) << (AreaPanelBits + AreaTileBits)) |
               ((uint)tileY << AreaPanelBits) | (uint)(tileX & (AreaPanel - 1));
    }

    [MethodImpl(Jit.Inline)]
    private static int DenseAreaSide(WorldCtx* w, int count)
    {
        var side = w->GridCount == 1 ? w->Grids->TilesPerSide : 0;
        return side >= AreaPanel && side <= 128 && count >= 4 * side * side ? side : 0;
    }

    [MethodImpl(Jit.Inline)]
    private static long DenseAreaIndices(int count) => (count + 1L) >> 1;

    [MethodImpl(Jit.Inline)]
    private static long DenseAreaRanks(int count) => (count + 3L) >> 2;

    [MethodImpl(Jit.Inline)]
    private static long DenseAreaPrefix(int count, int side) => DenseAreaIndices(count) + side * side / 2;

    [MethodImpl(Jit.Hot)]
    private static bool SenseDenseAreaCore(GiRoot* root, WorldCtx* w, byte world, byte layer, float* xs, float* ys,
        float* reaches, SourceId* excludes, int count, long* totals, ulong* whole, ulong* scratch, long scratchLength, int side)
    {
        ClearBits(whole, count);
        var indices = (uint*)scratch;
        var ends = (int*)(scratch + DenseAreaIndices(count));
        var storage = scratch + DenseAreaPrefix(count, side);
        var complete = DenseAreaOrder(w->Grids, xs, ys, reaches, totals, count, indices, ends, (ushort*)storage, out var cap);
        var bandWords = scratchLength - DenseAreaPrefix(count, side);
        while (cap >= AreaReachFloorQ8 && AreaBandWords(AreaTileReach(cap)) > bandWords) cap >>= 1;
        var panelSize = side * AreaPanel;
        var from = 0;
        for (var panel = 0; panel < side / AreaPanel; panel++)
        {
            var offsets = ends + panel * panelSize;
            var to = offsets[panelSize - 1];
            if (to != from)
            {
                complete &= SenseDenseAreaPanel(root, w, world, layer, w->Grids, indices, offsets, from, to, panel,
                    cap, xs, ys, reaches, excludes, totals, whole, storage);
            }

            from = to;
        }

        return complete;
    }

    [MethodImpl(Jit.Hot)]
    private static bool DenseAreaOrder(GridCtx* g, float* xs, float* ys, float* reaches, long* totals, int count,
        uint* sorted, int* bins, ushort* ranks, out long cap)
    {
        var side = g->TilesPerSide;
        var length = side * side;
        new Span<int>(bins, length).Clear();
        var complete = true;
        cap = 0;
        for (var i = 0; i < count; i++)
        {
            if (!float.IsFinite(reaches[i]) || g->ScaleQ8 == 0)
            {
                ranks[i] = ushort.MaxValue;
                totals[i] = 0;
                complete = false;
                continue;
            }

            var x = CellQ8(xs[i], g->OriginX, g->ScaleQ8);
            var y = CellQ8(ys[i], g->OriginY, g->ScaleQ8);
            var radius = ReachQ8(reaches[i], g->ScaleQ8);
            if (!Contains(g, x, y) || radius > (long)ValidationRules.MaxReachCells << 8)
            {
                ranks[i] = ushort.MaxValue;
                totals[i] = 0;
                complete = false;
                continue;
            }

            if (radius <= AreaReachCapQ8) cap = Math.Max(cap, radius);
            var tx = (int)(x >> (8 + TileBake.TileBits));
            var ty = (int)(y >> (8 + TileBake.TileBits));
            var rank = ((tx >> AreaPanelBits) * side + ty) * AreaPanel + (tx & (AreaPanel - 1));
            ranks[i] = (ushort)rank;
            bins[rank]++;
        }

        var offset = 0;
        for (var i = 0; i < length; i++)
        {
            var n = bins[i];
            bins[i] = offset;
            offset += n;
        }

        for (var i = 0; i < count; i++)
        {
            var rank = ranks[i];
            if (rank != ushort.MaxValue) sorted[bins[rank]++] = (uint)i;
        }

        return complete;
    }

    [MethodImpl(Jit.Hot)]
    private static bool SenseDenseAreaPanel(GiRoot* root, WorldCtx* w, byte world, byte layer, GridCtx* g,
        uint* indices, int* ends, int start, int end, int panel, long cap, float* xs, float* ys, float* reaches,
        SourceId* excludes, long* totals, ulong* whole, ulong* storage)
    {
        var firstColumn = AreaPanel;
        var lastColumn = 0;
        var previous = start;
        var length = g->TilesPerSide * AreaPanel;
        for (var i = 0; i < length; i++)
        {
            var next = ends[i];
            if (next != previous)
            {
                var column = i & (AreaPanel - 1);
                firstColumn = Math.Min(firstColumn, column);
                lastColumn = Math.Max(lastColumn, column);
            }

            previous = next;
        }

        var tileReach = AreaTileReach(cap);
        var band = PrepareAreaBand(g, layer, panel * AreaPanel, firstColumn, lastColumn, tileReach, storage);
        var complete = true;
        var from = start;
        for (var row = 0; row < g->TilesPerSide && from < end; row++)
        {
            var to = ends[(row + 1) * AreaPanel - 1];
            if (to == from) continue;
            var banded = FillAreaBand(&band, row, to - from, cap, tileReach);
            for (var i = from; i < to; i++)
            {
#if NET && ENABLE_CORECLR
                if (Sse.IsSupported) PrefetchAreaRead(w, g, indices + start, i - start, end - start, xs, ys, reaches, excludes, totals);
#endif
                var index = indices[i];
                var filled = AreaRead(w, g, layer, banded ? &band : null, cap, xs[index], ys[index], reaches[index],
                    excludes == null ? default : excludes[index], root, world, out totals[index]);
                complete &= filled;
                if (filled && whole != null) whole[index >> 6] |= 1ul << (int)(index & 63);
            }

            from = to;
        }

        return complete;
    }

    [MethodImpl(Jit.Hot)]
    private static void SortAreaOrder(ulong* order, ulong* spare, int count)
    {
        var counts = stackalloc int[2 * AreaDigits];
        new Span<int>(counts, 2 * AreaDigits).Clear();
        for (var i = 0; i < count; i++)
        {
            var key = (uint)(order[i] >> AreaKeyShift);
            counts[key & (AreaDigits - 1)]++;
            counts[AreaDigits + (key >> AreaDigitBits)]++;
        }

        var low = 0;
        var high = 0;
        for (var d = 0; d < AreaDigits; d++)
        {
            var lowCount = counts[d];
            var highCount = counts[AreaDigits + d];
            counts[d] = low;
            counts[AreaDigits + d] = high;
            low += lowCount;
            high += highCount;
        }

        for (var i = 0; i < count; i++)
        {
            var item = order[i];
            spare[counts[(uint)(item >> AreaKeyShift) & (AreaDigits - 1)]++] = item;
        }

        for (var i = 0; i < count; i++)
        {
            var item = spare[i];
            order[counts[AreaDigits + (int)(item >> (AreaKeyShift + AreaDigitBits))]++] = item;
        }
    }

    [MethodImpl(Jit.Hot)]
    private static bool SenseAreaPanel(GiRoot* root, WorldCtx* w, byte world, byte layer, GridCtx* g, ulong* order, int count,
        long cap, float* xs, float* ys, float* reaches, SourceId* excludes, long* totals, ulong* whole, ulong* storage)
    {
        var tileReach = AreaTileReach(cap);
        var firstPanelTile = ((int)(order[0] >> (AreaKeyShift + AreaPanelBits + AreaTileBits)) &
                              ((1 << (AreaTileBits - AreaPanelBits)) - 1)) << AreaPanelBits;
        var firstColumn = AreaPanel;
        var lastColumn = 0;
        for (var i = 0; i < count; i++)
        {
            var column = (int)(order[i] >> AreaKeyShift) & (AreaPanel - 1);
            firstColumn = Math.Min(firstColumn, column);
            lastColumn = Math.Max(lastColumn, column);
        }

        var band = PrepareAreaBand(g, layer, firstPanelTile, firstColumn, lastColumn, tileReach, storage);
        var complete = true;
        for (var from = 0; from < count;)
        {
            var row = AreaRow(order[from]);
            var to = from + 1;
            while (to < count && AreaRow(order[to]) == row) to++;
            var banded = FillAreaBand(&band, row, to - from, cap, tileReach);

            for (var i = from; i < to; i++)
            {
#if NET && ENABLE_CORECLR
                if (Sse.IsSupported) PrefetchAreaRead(w, g, order, i, count, xs, ys, reaches, excludes, totals);
#endif
                var index = (uint)order[i];
                var filled = AreaRead(w, g, layer, banded ? &band : null, cap, xs[index], ys[index], reaches[index],
                    excludes == null ? default : excludes[index], root, world, out totals[index]);
                complete &= filled;
                if (filled && whole != null) whole[index >> 6] |= 1ul << (int)(index & 63);
            }

            from = to;
        }

        return complete;
    }

    [MethodImpl(Jit.Inline)]
    private static AreaBand PrepareAreaBand(GridCtx* g, byte layer, int firstPanelTile, int firstColumn, int lastColumn,
        int tileReach, ulong* storage)
    {
        var rows = AreaBandRows(tileReach);
        var band = new AreaBand
        {
            Cells = (int*)storage,
            Layer = g->Layers + layer,
            TilesPerSide = g->TilesPerSide,
            FirstColumn = Math.Max(firstPanelTile + firstColumn - tileReach, 0),
            RowMask = rows - 1,
            RowCells = rows * TileBake.TileSize
        };
        band.Columns = Math.Min(firstPanelTile + lastColumn + tileReach, g->TilesPerSide - 1) - band.FirstColumn + 1;
        band.Extents = (short*)(storage + (band.Columns + 1L) * rows * (Cells / 2));
        return band;
    }

    [MethodImpl(Jit.Inline)]
    private static bool FillAreaBand(AreaBand* band, int row, int count, long cap, int tileReach)
    {
        if (cap < AreaReachFloorQ8) return false;
        var first = Math.Max(band->Filled, Math.Max(row - tileReach, 0));
        var end = Math.Min(row + tileReach + 1, band->TilesPerSide);
        var fill = Math.Max(end - first, 0) * (long)band->Columns * Cells;
        if (count * (2 * (cap >> 8) + 1) * AreaCellsPerRow < fill) return false;
        for (var tile = first; tile < end; tile++) FillAreaRow(band, tile);
        band->Filled = Math.Max(band->Filled, end);
        return true;
    }

    [MethodImpl(Jit.Inline)]
    private static int AreaRow(ulong item)
    {
        return (int)(item >> (AreaKeyShift + AreaPanelBits)) & ((1 << AreaTileBits) - 1);
    }

    [MethodImpl(Jit.Hot)]
    private static bool AreaRead(WorldCtx* w, GridCtx* g, byte layer, AreaBand* band, long cap, float x, float y, float reach,
        SourceId exclude, GiRoot* root, byte world, out long total)
    {
        var radius = ReachQ8(reach, g->ScaleQ8);
        if (band == null || radius > cap || radius < AreaReachFloorQ8)
            return SenseArea(root, world, layer, x, y, reach, exclude, default, out total);

        var disk = Disk(g, x, y, reach);
        var sum = BandSum(band, disk);
        if (exclude.Generation != 0 && Applied(w, g, exclude, layer, out var source))
        {
            var shape = ShapeOf(w, g, source);
            if (IsDerived(w, layer)) sum += ExcludedMix(w, g, layer, source.Layer, disk, &shape);
            else sum += TryBandBox(band, g, disk, &shape, out var box) ? box : ExcludedArea(g, layer, disk, &shape);
        }

        total = WorldArea(sum, g->ScaleQ8);
        return !disk.Clipped;
    }

    [MethodImpl(Jit.Hot)]
    private static bool TryBandBox(AreaBand* band, GridCtx* g, in Circle disk, Shape* s, out long delta)
    {
        delta = 0;
        var p = &s->P;
        if (s->HasTaps != 0 || p->Plane != Plane.Difference) return false;
        var fullX = (p->Fx + p->ExtentX) >> 8;
        var fullY = (p->Fy + p->ExtentY) >> 8;
        if ((p->Fx != 0 && fullX == 0) || (p->Fy != 0 && fullY == 0)) return false;
        if (p->X0 < 0 || p->Y0 < 0 || p->X1 > g->Size || p->Y1 > g->Size || p->X1 <= p->X0 || p->Y1 <= p->Y0) return false;
        if (!Within(disk, p->X0, p->Y0) || !Within(disk, p->X1 - 1, p->Y0) || !Within(disk, p->X0, p->Y1 - 1) ||
            !Within(disk, p->X1 - 1, p->Y1 - 1))
            return false;

        var peak = Math.Abs((long)p->V->Constant * s->Gain) + Math.Abs(s->Gain);
        for (var ty = p->Y0 >> TileBake.TileBits; ty <= (p->Y1 - 1) >> TileBake.TileBits; ty++)
        for (var tx = p->X0 >> TileBake.TileBits; tx <= (p->X1 - 1) >> TileBake.TileBits; tx++)
        {
            var extent = band->Extents + 2 * ((tx - band->FirstColumn) * (band->RowMask + 1) + (ty & band->RowMask));
            if (extent[0] - peak <= short.MinValue || extent[1] + peak >= short.MaxValue) return false;
        }

        var constant = p->V->Constant;
        var tailX = (p->Fx + p->ExtentX) & 255;
        var tailY = (p->Fy + p->ExtentY) & 255;
        var leadX = p->Fx == 0 ? 0 : 256 - p->Fx;
        var leadY = p->Fy == 0 ? 0 : 256 - p->Fy;
        var cellsX = p->Fx == 0 ? fullX : fullX - 1;
        var cellsY = p->Fy == 0 ? fullY : fullY - 1;
        var sum = BoxRow(constant * leadY, leadX, cellsX, tailX) + cellsY * BoxRow(constant * 256, leadX, cellsX, tailX) +
                  BoxRow(constant * tailY, leadX, cellsX, tailX);
        delta = -sum * s->Gain;
        return true;
    }

    [MethodImpl(Jit.Inline)]
    private static long BoxRow(int weight, int lead, int cells, int tail)
    {
        return TileBake.RoundQ16(weight * lead) + (long)cells * TileBake.RoundQ16(weight * 256) +
               TileBake.RoundQ16(weight * tail);
    }

    [MethodImpl(Jit.Hot)]
    private static void FillAreaRow(AreaBand* band, int tileRow)
    {
        const int n = TileBake.TileSize;
        var carry = stackalloc int[n];
        for (var r = 0; r < n; r++) carry[r] = 0;
        var stride = band->RowCells * n;
        var target = band->Cells + (tileRow & band->RowMask) * Cells;
        var tile = tileRow * band->TilesPerSide + band->FirstColumn;
        for (var c = 0; c < band->Columns; c++)
        {
            FillAreaTile(band->Layer->PageOf(tile + c), target, carry,
                band->Extents + 2 * (c * (band->RowMask + 1) + (tileRow & band->RowMask)));
            target += stride;
        }

        for (var r = 0; r < n; r++) target[r * n] = carry[r];
    }

    [MethodImpl(Jit.Hot)]
    private static void FillAreaTile(short* page, int* target, int* carry, short* extent)
    {
        const int n = TileBake.TileSize;
        if (page == null)
        {
            extent[0] = 0;
            extent[1] = 0;
            for (var r = 0; r < n; r++) new Span<int>(target + r * n, n).Fill(carry[r]);
            return;
        }

#if NET && ENABLE_CORECLR
        if (Avx2.IsSupported)
        {
            var last = Vector256.Create(7);
            var lows = Vector256.Create(short.MaxValue);
            var highs = Vector256.Create(short.MinValue);
            for (var r = 0; r < n; r++)
            {
                var left = Vector256.Load(page + r * n);
                var right = Vector256.Load(page + r * n + n / 2);
                lows = Vector256.Min(lows, Vector256.Min(left, right));
                highs = Vector256.Max(highs, Vector256.Max(left, right));
                var before = Vector256.Create(carry[r]);
                for (var c = 0; c < n; c += 8)
                {
                    var cells = Avx2.ConvertToVector256Int32(page + r * n + c);
                    var pairs = cells + Avx2.ShiftLeftLogical128BitLane(cells, 4);
                    var quads = pairs + Avx2.ShiftLeftLogical128BitLane(pairs, 8);
                    var lower = Avx2.Permute2x128(quads, quads, 0x08);
                    var sums = quads + Avx2.Shuffle(lower, 0xFF) + before;
                    (sums - cells).Store(target + r * n + c);
                    before = Avx2.PermuteVar8x32(sums, last);
                }

                carry[r] = before.GetElement(0);
            }

            var low = Vector128.Min(lows.GetLower(), lows.GetUpper());
            var high = Vector128.Max(highs.GetLower(), highs.GetUpper());
            extent[0] = low.GetElement(0);
            extent[1] = high.GetElement(0);
            for (var i = 1; i < Vector128<short>.Count; i++)
            {
                extent[0] = Math.Min(extent[0], low.GetElement(i));
                extent[1] = Math.Max(extent[1], high.GetElement(i));
            }

            return;
        }
#endif
        var least = short.MaxValue;
        var most = short.MinValue;
        for (var r = 0; r < n; r++)
        {
            var sum = carry[r];
            for (var c = 0; c < n; c++)
            {
                var cell = page[r * n + c];
                least = Math.Min(least, cell);
                most = Math.Max(most, cell);
                target[r * n + c] = sum;
                sum += cell;
            }

            carry[r] = sum;
        }

        extent[0] = least;
        extent[1] = most;
    }

    [MethodImpl(Jit.Hot)]
    private static long BandSum(AreaBand* band, in Circle disk)
    {
        const int n = TileBake.TileSize;
        var first = band->FirstColumn * n;
#if NET && ENABLE_CORECLR
        if (Avx2.IsSupported)
        {
            var step = Vector256.Create(8);
            var rowOffset = Vector256.Create(band->RowCells - 1);
            var ring = Vector256.Create(band->RowCells - 1);
            var tileBase = Vector256.Create(-n);
            var squared = Vector256.Create((int)(disk.R * disk.R));
            var px = Vector256.Create((int)disk.Px - (first << 8));
            var left = px + Vector256.Create(127);
            var right = px + Vector256.Create(128);
            var low = Vector256.Create(disk.X0 - first);
            var high = Vector256.Create(disk.X1 + 1 - first);
            var end = Vector256.Create(disk.Y1 + 1);
            var row = Vector256.Create(disk.Y0) + Vector256.Create(0, 1, 2, 3, 4, 5, 6, 7);
            var bias = Vector256.Create(128 - (int)disk.Py);
            var one = Vector256<int>.One;
            var total = Vector256<int>.Zero;
            for (var y = disk.Y0; y <= disk.Y1; y += 8)
            {
                var live = Vector256.LessThan(row, end);
                var dy = Vector256.ShiftLeft(row, 8) + bias;
                var rest = (squared - dy * dy) & live;
                var root = Avx.ConvertToVector256Int32WithTruncation(Avx.Sqrt(Avx.ConvertToVector256Single(rest)));
                root += Vector256.GreaterThan(root * root, rest);
                var next = root + one;
                root -= Vector256.LessThanOrEqual(next * next, rest);
                var lo = Vector256.Max(Vector256.ShiftRightArithmetic(left - root, 8), low);
                var hi = Vector256.Min(Vector256.ShiftRightArithmetic(right + root, 8), high);
                var line = Vector256.ShiftLeft(row & ring, TileBake.TileBits);
                var from = Avx2.GatherVector256(band->Cells, lo + (lo & tileBase) * rowOffset + line, 4);
                var to = Avx2.GatherVector256(band->Cells, hi + (hi & tileBase) * rowOffset + line, 4);
                total += (to - from) & live;
                row += step;
            }

            var (lower, upper) = Vector256.Widen(total);
            return Vector256.Sum(lower + upper);
        }
#endif
        var sum = 0L;
        var r2 = disk.R * disk.R;
        var stride = band->RowCells * n;
        for (var y = disk.Y0; y <= disk.Y1; y++)
        {
            var dy = ((long)y << 8) + 128 - disk.Py;
            var root = SquareRoot(r2 - dy * dy);
            var lo = (int)Math.Max((disk.Px + 127 - root) >> 8, disk.X0) - first;
            var hi = (int)Math.Min((disk.Px + 128 + root) >> 8, disk.X1 + 1) - first;
            var line = band->Cells + (y & (band->RowCells - 1)) * n;
            sum += line[(hi >> TileBake.TileBits) * stride + (hi & (n - 1))] -
                   line[(lo >> TileBake.TileBits) * stride + (lo & (n - 1))];
        }

        return sum;
    }

#if NET && ENABLE_CORECLR
    [MethodImpl(Jit.Inline)]
    private static void PrefetchAreaRead(WorldCtx* w, GridCtx* g, ulong* order, int at, int count, float* xs, float* ys,
        float* reaches, SourceId* excludes, long* totals)
    {
        if (count - at > AreaColumnAhead) PrefetchAreaColumns((uint)order[at + AreaColumnAhead], xs, ys, reaches, excludes, totals);
        if (excludes != null && count - at > AreaSourceAhead)
            PrefetchAreaSource(w, g, excludes[(uint)order[at + AreaSourceAhead]].Slot);
    }

    [MethodImpl(Jit.Inline)]
    private static void PrefetchAreaRead(WorldCtx* w, GridCtx* g, uint* order, int at, int count, float* xs, float* ys,
        float* reaches, SourceId* excludes, long* totals)
    {
        if (count - at > AreaColumnAhead) PrefetchAreaColumns(order[at + AreaColumnAhead], xs, ys, reaches, excludes, totals);
        if (excludes != null && count - at > AreaSourceAhead)
            PrefetchAreaSource(w, g, excludes[order[at + AreaSourceAhead]].Slot);
    }

    [MethodImpl(Jit.Inline)]
    private static void PrefetchAreaColumns(uint index, float* xs, float* ys, float* reaches, SourceId* excludes, long* totals)
    {
        Sse.Prefetch0(xs + index);
        Sse.Prefetch0(ys + index);
        Sse.Prefetch0(reaches + index);
        Sse.Prefetch0(totals + index);
        if (excludes != null) Sse.Prefetch0(excludes + index);
    }

    [MethodImpl(Jit.Inline)]
    private static void PrefetchAreaSource(WorldCtx* w, GridCtx* g, uint slot)
    {
        if (slot >= (uint)w->Sources.Count) return;
        Sse.Prefetch0(Unsafe.AsPointer(ref w->Sources.Mark[(int)slot]));
        Sse.Prefetch0(Unsafe.AsPointer(ref w->Sources.Gen[(int)slot]));
        Sse.Prefetch0(RecordOf(g, (int)slot));
    }
#endif
}
