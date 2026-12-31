#if NET && ENABLE_CORECLR
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Gi;

public static unsafe partial class World
{
    private const int BulkFloor = 4096;
    private const int BulkPerTile = 16;
    private const int BulkLeastPerTile = 4;
    private const int BulkSamples = 512;
    private const int BulkLanes = 16;
    private const int BulkSlotBits = 24;
    private const int BulkSlotMask = (1 << BulkSlotBits) - 1;
    private const int BulkBatch = 1 << 18;
    private const int BulkAhead = 16;
    private const int CanvasMargin = 8;
    private const int CanvasSide = 2 * TileBake.TileSize;

    private struct BulkBox
    {
        public int Key;
        public bool Boxed;
        public long LeadX;
        public long LeadY;
        public int ExtentX;
        public int ExtentY;
        public int Constant;
    }

    [MethodImpl(Jit.Hot)]
    private static int SweepBulk(GiRoot* root, WorldCtx* w, int* slots, int count)
    {
        if (!Vector256.IsHardwareAccelerated) return count;
        if (w->GridCount == 1) return SweepBulkGrid(root, w, w->Grids, slots, count, true);

        for (var gi = 0; gi < w->GridCount; gi++) SweepBulkGrid(root, w, w->Grids + gi, slots, count, false);
        return count;
    }

    [MethodImpl(Jit.Hot)]
    private static int SweepBulkGrid(GiRoot* root, WorldCtx* w, GridCtx* g, int* slots, int count, bool only)
    {
        if (g->ScaleQ8 == 0 || (w->BulkFloor == 0 && !IsCrowded(w, g, slots, count))) return count;

        var s = &w->Sources;
        var layers = stackalloc int[MaxLayers];
        new Span<int>(layers, MaxLayers).Clear();
        var box = new BulkBox { Key = -1 };
        var kept = 0;
        for (var i = 0; i < count; i++)
        {
            var slot = slots[i];
            var entry = EntryOf(s, slot);
            var target = TargetOf(w, &entry);
            var key = KeyOf(w, g, &entry, in target);
            var record = RecordOf(g, slot);
            var tag = 0;
            if (Same(record, in key))
            {
                if (only) continue;
            }
            else if (IsBulkMove(w, g, record, in key, ref box))
            {
                tag = (key.Layer + 1) << BulkSlotBits;
                layers[key.Layer]++;
            }

            slots[kept++] = slot | tag;
        }

        var floor = w->BulkFloor == 0 ? BulkFloor : w->BulkFloor;
        for (var layer = 0; layer < w->LayerCount; layer++)
            if (layers[layer] >= floor && SweepBulkLayer(root, w, g, (byte)layer, slots, kept, layers[layer]))
                layers[layer] = 0;

        var rest = 0;
        for (var i = 0; i < kept; i++)
        {
            var layer = (slots[i] >> BulkSlotBits) - 1;
            if (!only || layer < 0 || layers[layer] != 0) slots[rest++] = slots[i] & BulkSlotMask;
        }

        return rest;
    }

    [MethodImpl(Jit.Hot)]
    private static bool IsCrowded(WorldCtx* w, GridCtx* g, int* slots, int count)
    {
        const int shift = 8 + TileBake.TileBits;
        var s = &w->Sources;
        var box = new BulkBox { Key = -1 };
        var x0 = long.MaxValue;
        var y0 = long.MaxValue;
        var x1 = long.MinValue;
        var y1 = long.MinValue;
        var stride = count / BulkSamples;
        var moves = 0L;
        for (var i = 0; i < BulkSamples; i++)
        {
            var slot = slots[i * stride];
            var entry = EntryOf(s, slot);
            var target = TargetOf(w, &entry);
            var key = KeyOf(w, g, &entry, in target);
            var record = RecordOf(g, slot);
            if (Same(record, in key) || !IsBulkMove(w, g, record, in key, ref box)) continue;

            var x = (key.Ax + box.LeadX) >> shift;
            var y = (key.Ay + box.LeadY) >> shift;
            x0 = Math.Min(x0, x);
            y0 = Math.Min(y0, y);
            x1 = Math.Max(x1, x);
            y1 = Math.Max(y1, y);
            moves += stride;
        }

        return moves != 0 && moves >= (x1 - x0 + 1) * (y1 - y0 + 1) * BulkPerTile;
    }

    [MethodImpl(Jit.Inline)]
    private static bool IsBulkMove(WorldCtx* w, GridCtx* g, DepositRecord* record, in DepositRecord key, ref BulkBox box)
    {
        fixed (DepositRecord* next = &key)
        {
            if (*(ulong*)record != *(ulong*)next || key.Alive == 0 || key.Angle != 0 || key.Gain == 0) return false;
        }

        LoadBulkBox(w, g, in key, ref box);
        if (!box.Boxed) return false;

        var limit = (long)g->Size << 8;
        var oldX = record->Ax + box.LeadX;
        var oldY = record->Ay + box.LeadY;
        var newX = key.Ax + box.LeadX;
        var newY = key.Ay + box.LeadY;
        if (Math.Min(Math.Min(oldX, oldY), Math.Min(newX, newY)) < 0) return false;
        if (Math.Max(oldX, newX) + box.ExtentX > limit || Math.Max(oldY, newY) + box.ExtentY > limit) return false;
        if (Math.Abs(newX - oldX) > CanvasMargin << 8 || Math.Abs(newY - oldY) > CanvasMargin << 8) return false;
        return ((Math.Max(oldX, newX) + box.ExtentX + 255) >> 8) - (Math.Min(oldX, newX) >> 8) <= BulkLanes &&
               ((Math.Max(oldY, newY) + box.ExtentY + 255) >> 8) - (Math.Min(oldY, newY) >> 8) <= BulkLanes;
    }

    [MethodImpl(Jit.Inline)]
    private static void LoadBulkBox(WorldCtx* w, GridCtx* g, in DepositRecord record, ref BulkBox box)
    {
        var key = record.Stamp | (record.Scale << 8);
        if (box.Key == key) return;

        box.Key = key;
        box.Boxed = false;
        var v = StampCatalog.Get(w, record.Stamp);
        var sampling = ((long)g->ScaleQ8 * record.Scale) >> 8;
        if (v->Kind != StampKind.ConstantRectangle || sampling == 0 ||
            Math.Max(v->Width, v->Height) * sampling > (BulkLanes - 1) << 8)
            return;

        box.Boxed = true;
        box.LeadX = (v->OriginQ8X * sampling) >> 8;
        box.LeadY = (v->OriginQ8Y * sampling) >> 8;
        box.ExtentX = (int)(v->Width * sampling);
        box.ExtentY = (int)(v->Height * sampling);
        box.Constant = v->Constant;
    }

    [MethodImpl(Jit.Hot)]
    private static bool SweepBulkLayer(GiRoot* root, WorldCtx* w, GridCtx* g, byte layer, int* slots, int count, int moves)
    {
        var tag = layer + 1;
        var tiles = g->TileCount;
        var tps = g->TilesPerSide;
        w->MoveEnds.ResizeUninitialized(root, tiles);
        var ends = w->MoveEnds.Pointer;
        new Span<int>(ends, tiles).Clear();
        var box = new BulkBox { Key = -1 };
        for (var i = 0; i < count; i++)
        {
            if (Sse.IsSupported && i + BulkAhead < count) Sse.Prefetch0(RecordOf(g, slots[i + BulkAhead] & BulkSlotMask));
            if (slots[i] >> BulkSlotBits != tag) continue;

            var record = RecordOf(g, slots[i] & BulkSlotMask);
            LoadBulkBox(w, g, in *record, ref box);
            ends[BulkTile(record, in box, tps)]++;
        }

        var touched = 0;
        var sum = 0;
        for (var tile = 0; tile < tiles; tile++)
        {
            var n = ends[tile];
            if (n != 0) touched++;
            ends[tile] = sum;
            sum += n;
        }

        if (w->BulkFloor == 0 && moves < (long)touched * BulkLeastPerTile) return false;

        w->Moves.ResizeUninitialized(root, moves);
        var sorted = w->Moves.Pointer;
        var s = &w->Sources;
        for (var i = 0; i < count; i++)
        {
            if (Sse.IsSupported && i + BulkAhead < count)
            {
                var next = slots[i + BulkAhead] & BulkSlotMask;
                Sse.Prefetch0(RecordOf(g, next));
                Sse.Prefetch0(Unsafe.AsPointer(ref s->X[next]));
                Sse.Prefetch0(Unsafe.AsPointer(ref s->Y[next]));
            }

            if (slots[i] >> BulkSlotBits != tag) continue;

            var slot = slots[i] & BulkSlotMask;
            var record = RecordOf(g, slot);
            LoadBulkBox(w, g, in *record, ref box);
            sorted[ends[BulkTile(record, in box, tps)]++] = new SweepMove { Slot = slot, Ax = record->Ax, Ay = record->Ay };
            var mask = w->Recipes[layer].AnchorMask;
            record->Ax = TileBake.AnchorQ8(s->X[slot], g->OriginX, g->ScaleQ8, mask);
            record->Ay = TileBake.AnchorQ8(s->Y[slot], g->OriginY, g->ScaleQ8, mask);
        }

        EmitBulkMoves(root, w, g, layer, sorted, ends);
        return true;
    }

    [MethodImpl(Jit.Inline)]
    private static int BulkTile(DepositRecord* record, in BulkBox box, int tilesPerSide)
    {
        const int shift = 8 + TileBake.TileBits;
        return (int)((record->Ay + box.LeadY) >> shift) * tilesPerSide + (int)((record->Ax + box.LeadX) >> shift);
    }

    [MethodImpl(Jit.Hot)]
    private static void EmitBulkMoves(GiRoot* root, WorldCtx* w, GridCtx* g, byte layer, SweepMove* sorted, int* ends)
    {
        var raw = stackalloc int[CanvasSide * CanvasSide + BulkLanes];
        var canvas = (int*)(((nuint)raw + 63) & ~(nuint)63);
        new Span<int>(canvas, CanvasSide * CanvasSide).Clear();
        var ld = EnsureDirty(root, g, layer);
        EnsureEpochs(root, g, ld);
        var tps = g->TilesPerSide;
        var box = new BulkBox { Key = -1 };
        var total = ends[g->TileCount - 1];
        var from = 0;
        for (var tile = 0; from < total; tile++)
        {
            var end = ends[tile];
            while (from < end)
            {
                var to = Math.Min(end, from + BulkBatch);
                var tileX = tile % tps;
                var tileY = tile / tps;
                var originX = (((long)tileX << TileBake.TileBits) - CanvasMargin) << 8;
                var originY = (((long)tileY << TileBake.TileBits) - CanvasMargin) << 8;
                var rect = new TileRect { X0 = CanvasSide, Y0 = CanvasSide };
                for (var i = from; i < to; i++)
                {
                    if (Sse.IsSupported && i + BulkAhead < total) Sse.Prefetch0(RecordOf(g, sorted[i + BulkAhead].Slot));
                    var record = RecordOf(g, sorted[i].Slot);
                    LoadBulkBox(w, g, in *record, ref box);
                    DrawBulkMove(canvas, &rect, (int)(sorted[i].Ax + box.LeadX - originX),
                        (int)(sorted[i].Ay + box.LeadY - originY), (int)(record->Ax + box.LeadX - originX),
                        (int)(record->Ay + box.LeadY - originY), in box, record->Gain);
                }

                FlushCanvas(root, g, ld, canvas, in rect, tileX, tileY);
                from = to;
            }
        }
    }

    [MethodImpl(Jit.Inline)]
    private static Vector256<int> BulkWeights(Vector256<int> edges, int lead, int extent, Vector256<int> constant)
    {
        var from = Vector256.Max(edges, Vector256.Create(lead));
        var to = Vector256.Min(edges + Vector256.Create(256), Vector256.Create(lead + extent));
        return Vector256.Max(to - from, Vector256<int>.Zero) * constant;
    }

    [MethodImpl(Jit.Inline)]
    private static Vector256<int> BulkLane(Vector256<int> weights, int weight)
    {
        var product = weights * Vector256.Create(weight);
        return Vector256.ShiftRightArithmetic(
            product + Vector256.Create(32768) + Vector256.ShiftRightArithmetic(product, 31), 16);
    }

    [MethodImpl(Jit.Inline)]
    private static int RowWeight(int row, int lead, int extent)
    {
        return Math.Max(Math.Min(lead + extent, (row + 1) << 8) - Math.Max(lead, row << 8), 0);
    }

    [MethodImpl(Jit.Hot)]
    private static void DrawBulkMove(int* canvas, TileRect* rect, int oldX, int oldY, int newX, int newY, in BulkBox box, int gain)
    {
        var left = Math.Min(oldX, newX) >> 8;
        var right = (Math.Max(oldX, newX) + box.ExtentX + 255) >> 8;
        var top = Math.Min(oldY, newY) >> 8;
        var bottom = (Math.Max(oldY, newY) + box.ExtentY + 255) >> 8;
        rect->X0 = Math.Min(rect->X0, left);
        rect->Y0 = Math.Min(rect->Y0, top);
        rect->X1 = Math.Max(rect->X1, right);
        rect->Y1 = Math.Max(rect->Y1, bottom);

        var gains = Vector256.Create(gain);
        var constant = Vector256.Create(box.Constant);
        var edges = Vector256.Create(left << 8) + Vector256.Create(0, 256, 512, 768, 1024, 1280, 1536, 1792);
        var was0 = BulkWeights(edges, oldX, box.ExtentX, constant);
        var now0 = BulkWeights(edges, newX, box.ExtentX, constant);
        var wide = right - left > Vector256<int>.Count;
        var was1 = Vector256<int>.Zero;
        var now1 = Vector256<int>.Zero;
        if (wide)
        {
            edges += Vector256.Create(2048);
            was1 = BulkWeights(edges, oldX, box.ExtentX, constant);
            now1 = BulkWeights(edges, newX, box.ExtentX, constant);
        }

        var full = (Math.Max(oldY, newY) + 255) >> 8;
        var tail = Math.Max((Math.Min(oldY, newY) + box.ExtentY) >> 8, full);
        var at = canvas + top * CanvasSide + left;
        var row = top;
        for (; row < full; row++, at += CanvasSide)
            DrawBulkRow(at, was0, was1, now0, now1, RowWeight(row, oldY, box.ExtentY), RowWeight(row, newY, box.ExtentY), gains, wide);

        if (row < tail)
        {
            var add0 = (BulkLane(now0, 256) - BulkLane(was0, 256)) * gains;
            if (wide)
            {
                var add1 = (BulkLane(now1, 256) - BulkLane(was1, 256)) * gains;
                for (; row < tail; row++, at += CanvasSide)
                {
                    (Vector256.Load(at) + add0).Store(at);
                    (Vector256.Load(at + 8) + add1).Store(at + 8);
                }
            }
            else
            {
                for (; row < tail; row++, at += CanvasSide) (Vector256.Load(at) + add0).Store(at);
            }
        }

        for (; row < bottom; row++, at += CanvasSide)
            DrawBulkRow(at, was0, was1, now0, now1, RowWeight(row, oldY, box.ExtentY), RowWeight(row, newY, box.ExtentY), gains, wide);
    }

    [MethodImpl(Jit.Inline)]
    private static void DrawBulkRow(int* at, Vector256<int> was0, Vector256<int> was1, Vector256<int> now0, Vector256<int> now1,
        int was, int now, Vector256<int> gains, bool wide)
    {
        (Vector256.Load(at) + (BulkLane(now0, now) - BulkLane(was0, was)) * gains).Store(at);
        if (wide) (Vector256.Load(at + 8) + (BulkLane(now1, now) - BulkLane(was1, was)) * gains).Store(at + 8);
    }

    [MethodImpl(Jit.Hot)]
    private static void FlushCanvas(GiRoot* root, GridCtx* g, LayerData* ld, int* canvas, in TileRect rect, int homeX, int homeY)
    {
        const int n = TileBake.TileSize;
        var x0 = rect.X0 - CanvasMargin;
        var y0 = rect.Y0 - CanvasMargin;
        var x1 = rect.X1 - CanvasMargin;
        var y1 = rect.Y1 - CanvasMargin;
        for (var ty = y0 >> TileBake.TileBits; ty <= (y1 - 1) >> TileBake.TileBits; ty++)
        for (var tx = x0 >> TileBake.TileBits; tx <= (x1 - 1) >> TileBake.TileBits; tx++)
        {
            var left = Math.Max(x0 - tx * n, 0);
            var top = Math.Max(y0 - ty * n, 0);
            var right = Math.Min(x1 - tx * n, n);
            var bottom = Math.Min(y1 - ty * n, n);
            var first = left & ~7;
            var source = canvas + (ty * n + CanvasMargin) * CanvasSide + tx * n + CanvasMargin;
            var least = Vector256<int>.Zero;
            var most = Vector256<int>.Zero;
            for (var y = top; y < bottom; y++)
            for (var x = first; x < right; x += 8)
            {
                var cells = Vector256.Load(source + y * CanvasSide + x);
                least = Vector256.Min(least, cells);
                most = Vector256.Max(most, cells);
            }

            var peak = 0;
            var range = Vector256.Max(most, -least);
            for (var i = 0; i < Vector256<int>.Count; i++) peak = Math.Max(peak, range.GetElement(i));
            if (peak == 0) continue;

            var tile = (homeY + ty) * g->TilesPerSide + homeX + tx;
            var set = EnsureSet(root, g, ld, tile);
            PrepareTransientSet(root, ld, set);
            PlaneFold.ChargeI(root, &ld->Store, set, peak);
            var plane = (int*)ld->Store.Int32Planes.Unit(set->I);
            for (var y = top; y < bottom; y++)
            for (var x = first; x < right; x += 8)
            {
                var from = source + y * CanvasSide + x;
                var to = plane + y * n + x;
                (Vector256.Load(to) + Vector256.Load(from)).Store(to);
            }

            var dirty = DirtyIndex(root, g, ld, tile);
            IncludeRect(ld->Rects.Pointer + dirty, left, top, right, bottom);
        }

        for (var y = rect.Y0; y < rect.Y1; y++)
            new Span<int>(canvas + y * CanvasSide + rect.X0, rect.X1 - rect.X0).Clear();
    }
}
#endif
