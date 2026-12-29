using System.Runtime.CompilerServices;

namespace Gi;

public static unsafe partial class World
{
    private const int ScanTiles = 16;

    [MethodImpl(Jit.Hot)]
    internal static bool SenseColumnCore(GiRoot* root, byte world, byte layer, float* xs, float* ys, int count, short* values,
        ulong* whole)
    {
        var w = GetContext(root, world);
        if (w == null || layer >= w->LayerCount) return Unfilled(values, whole, count);
        if (count <= 0) return true;
        if (xs == null || ys == null || values == null) return Unfilled(values, whole, count);
        ClearBits(whole, count);
        return SenseRange(w, layer, xs, ys, values, whole, 0, count) == 0;
    }

    [MethodImpl(Jit.Hot)]
    public static int ChangedMask(byte world, byte layer, float* xs, float* ys, float reach, int since, int count,
        ulong* words)
    {
        fixed (GiRoot* root = &Runtime.Root) return ChangedMask(root, world, layer, xs, ys, reach, since, count, words);
    }
    [MethodImpl(Jit.Hot)]
    internal static int ChangedMask(GiRoot* root, byte world, byte layer, float* xs, float* ys, float reach, int since, int count,
        ulong* words)
    {
        var w = GetContext(root, world);
        if (w == null || layer >= w->LayerCount || xs == null || ys == null || words == null || !float.IsFinite(reach))
        {
            ClearBits(words, count);
            return 0;
        }
        if (count <= 0) return 0;
        ClearBits(words, count);
        return ChangedRange(w, layer, xs, ys, reach, since, words, 0, count);
    }

    [MethodImpl(Jit.Hot)]
    public static void Sync(byte world, SourceId* sources, float* xs, float* ys, int count)
    {
        fixed (GiRoot* root = &Runtime.Root) Sync(root, world, sources, xs, ys, count);
    }
    [MethodImpl(Jit.Hot)]
    internal static void Sync(GiRoot* root, byte world, SourceId* sources, float* xs, float* ys, int count)
    {
        var w = GetContext(root, world);
        if (w == null) return;
        SyncColumns(root, w, sources, xs, ys, count);
    }

    [MethodImpl(Jit.Hot)]
    private static void SyncColumns(GiRoot* root, WorldCtx* w, SourceId* sources, float* xs, float* ys, int count)
    {
        if (count <= 0 || sources == null || xs == null || ys == null) return;

        var s = &w->Sources;
        if (w->GridCount == 1)
        {
            var g0 = w->Grids;
            var ox = g0->OriginX;
            var oy = g0->OriginY;
            var scaleQ8 = g0->ScaleQ8;
            if (scaleQ8 != 0)
            {
                var recipes = w->Recipes;
                for (var i = 0; i < count; i++)
                {
                    var id = sources[i];
                    var slot = (int)id.Slot;
                    if ((uint)slot >= (uint)s->Count || s->Alive[slot] == 0) continue;
                    if (id.Generation != s->Gen[slot]) continue;

                    var x = xs[i];
                    var y = ys[i];
                    var oldX = s->X[slot];
                    var oldY = s->Y[slot];
                    if (*(int*)&x == *(int*)&oldX && *(int*)&y == *(int*)&oldY) continue;
                    if (!float.IsFinite(x) || !float.IsFinite(y)) continue;
                    var mask = recipes[s->Layer[slot]].AnchorMask;
                    var dx = TileBake.AnchorQ8(oldX, ox, scaleQ8, mask) ^ TileBake.AnchorQ8(x, ox, scaleQ8, mask);
                    var dy = TileBake.AnchorQ8(oldY, oy, scaleQ8, mask) ^ TileBake.AnchorQ8(y, oy, scaleQ8, mask);
                    var changed = (dx | dy) != 0;
                    if (changed) BeforeWrite(root, w, s, slot);
                    else JournalUnsnapshotted(root, w, s, slot);
                    s->X[slot] = x;
                    s->Y[slot] = y;
                    if (changed) MarkChanged(root, w, s, slot);
                }

                return;
            }
        }

        for (var i = 0; i < count; i++)
        {
            var id = sources[i];
            var slot = (int)id.Slot;
            if ((uint)slot >= (uint)s->Count || s->Alive[slot] == 0) continue;
            if (id.Generation != s->Gen[slot]) continue;

            var x = xs[i];
            var y = ys[i];
            var oldX = s->X[slot];
            var oldY = s->Y[slot];
            if (*(int*)&x == *(int*)&oldX && *(int*)&y == *(int*)&oldY) continue;
            if (!float.IsFinite(x) || !float.IsFinite(y)) continue;
            var changed = PositionChanged(w, s->Layer[slot], oldX, oldY, x, y);
            if (changed) BeforeWrite(root, w, s, slot);
            else JournalUnsnapshotted(root, w, s, slot);
            s->X[slot] = x;
            s->Y[slot] = y;
            if (changed) MarkChanged(root, w, s, slot);
        }
    }

    [MethodImpl(Jit.Hot)]
    private static int SenseRange(WorldCtx* w, byte layer, float* xs, float* ys, short* values, ulong* whole, int from,
        int to)
    {
        var gaps = 0;
        if (w->GridCount == 1)
        {
            var only = w->Grids;
            if (only->ScaleQ8 != 0)
            {
                var flat = only->Layers[layer].Flat;
                return flat != null
                    ? FlatSense(FieldOf(only, only->Layers + layer), flat, xs, ys, values, whole, from, to)
                    : SenseSingle(FieldOf(only, only->Layers + layer), xs, ys, values, whole, from, to);
            }
        }

        for (var i = from; i < to; i++)
        {
            var x = xs[i];
            var y = ys[i];
            GridCtx* picked = null;
            var bestScale = 0;
            var qx = 0L;
            var qy = 0L;
            for (var gi = 0; gi < w->GridCount; gi++)
            {
                var g = w->Grids + gi;
                if (g->ScaleQ8 == 0) continue;

                var ax = CellQ8(x, g->OriginX, g->ScaleQ8);
                var ay = CellQ8(y, g->OriginY, g->ScaleQ8);
                if (!Contains(g, ax, ay)) continue;
                if (picked != null && g->ScaleQ8 <= bestScale) continue;

                picked = g;
                bestScale = g->ScaleQ8;
                qx = ax;
                qy = ay;
            }

            short value = 0;
            if (picked != null)
            {
                var cx = (int)(qx >> 8);
                var cy = (int)(qy >> 8);
                var page = picked->Layers[layer].PageOf(
                    (cy >> TileBake.TileBits) * picked->TilesPerSide + (cx >> TileBake.TileBits));
                if (page != null)
                    value = page[(cy & (TileBake.TileSize - 1)) * TileBake.TileSize + (cx & (TileBake.TileSize - 1))];
            }

            values[i] = value;
            if (picked == null)
            {
                gaps++;
                continue;
            }

            if (whole != null) whole[i >> 6] |= 1ul << (i & 63);
        }

        return gaps;
    }

    [MethodImpl(Jit.Hot)]
    private static int ChangedRange(WorldCtx* w, byte layer, float* xs, float* ys, float reach, int since,
        ulong* words, int from, int to)
    {
        if (w->GridCount == 1 && w->Grids->ScaleQ8 != 0)
        {
            var only = w->Grids;
            var ld = only->Layers + layer;
            var reachQ8 = ReachQ8(reach, only->ScaleQ8);
            if (reachQ8 > (long)ValidationRules.MaxReachCells << 8 || ld->Epochs == null || ld->EpochTree.Levels == 0)
                return 0;
            return reachQ8 == 0
                ? ChangedCells(only, ld, xs, ys, since, words, from, to)
                : ChangedDisks(only, ld, xs, ys, reach, since, words, from, to);
        }

        var hits = 0;
        for (var i = from; i < to; i++)
        {
            if (!ChangedOne(w, layer, xs[i], ys[i], reach, since)) continue;
            words[i >> 6] |= 1ul << (i & 63);
            hits++;
        }

        return hits;
    }

    [MethodImpl(Jit.Hot)]
    private static int ChangedCells(GridCtx* g, LayerData* ld, float* xs, float* ys, int since, ulong* words,
        int from, int to)
    {
        var f = FieldOf(g, ld);
        var buffer = stackalloc int[3 * BlockLanes];
        var block = new ColumnBlock
        {
            Tiles = buffer,
            Locals = buffer + BlockLanes,
            Windows = buffer + 2 * BlockLanes
        };
        var column = (1 << f.TileShift) - 1;
        var hits = 0;
        var cachedTile = -1;
        var cachedNewer = false;
        for (var at = from; at < to; at += block.Count)
        {
            block.Count = Math.Min(BlockLanes, to - at);
            QuantizeBlock(f, xs + at, ys + at, &block);
            var accepted = block.Accepted;
            var newer = 0ul;
            for (var lane = 0; lane < block.Count; lane++)
            {
                if ((accepted & (1ul << lane)) == 0) continue;

                var tile = block.Tiles[lane];
                if (tile != cachedTile)
                {
                    cachedTile = tile;
                    cachedNewer = MaxQueries.NewerAtTile(ld->EpochTree, tile & column, tile >> f.TileShift, since);
                }

                if (cachedNewer) newer |= 1ul << lane;
            }

            if (newer == 0) continue;

            OrBits(words, at, newer);
            hits += CountBits(newer);
        }

        return hits;
    }

    [MethodImpl(Jit.Hot)]
    private static int ChangedDisks(GridCtx* g, LayerData* ld, float* xs, float* ys, float reach, int since,
        ulong* words, int from, int to)
    {
        var hits = 0;
        for (var i = from; i < to; i++)
        {
            var x = xs[i];
            var y = ys[i];
            if (!Contains(g, CellQ8(x, g->OriginX, g->ScaleQ8), CellQ8(y, g->OriginY, g->ScaleQ8))) continue;
            if (!NewerInDisk(g, ld, Disk(g, x, y, reach), since)) continue;

            words[i >> 6] |= 1ul << (i & 63);
            hits++;
        }

        return hits;
    }

    [MethodImpl(Jit.Hot)]
    private static bool NewerInDisk(GridCtx* g, LayerData* ld, in Circle disk, int since)
    {
        var tx0 = disk.X0 >> TileBake.TileBits;
        var ty0 = disk.Y0 >> TileBake.TileBits;
        var tx1 = disk.X1 >> TileBake.TileBits;
        var ty1 = disk.Y1 >> TileBake.TileBits;
        if ((tx1 - tx0 + 1) * (ty1 - ty0 + 1) > ScanTiles) return MaxQueries.AnyNewerInDisk(g, ld, disk, since);

        for (var ty = ty0; ty <= ty1; ty++)
        for (var tx = tx0; tx <= tx1; tx++)
            if (MaxQueries.NewerAtTile(ld->EpochTree, tx, ty, since) && HoldsDiskCell(disk, tx, ty))
                return true;
        return false;
    }

    [MethodImpl(Jit.Hot)]
    private static bool ChangedOne(WorldCtx* w, byte layer, float x, float y, float reach, int since)
    {
        if (!Pick(w, x, y, reach, 0, true, out var gi, out _)) return false;

        var g = w->Grids + gi;
        var epochs = g->Layers[layer].Epochs;
        if (epochs == null) return false;

        return MaxQueries.AnyNewerInDisk(g, g->Layers + layer, Disk(g, x, y, reach), since);
    }
}
