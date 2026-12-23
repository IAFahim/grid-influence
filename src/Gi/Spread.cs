using System.Runtime.CompilerServices;

namespace Gi;

public static unsafe partial class World
{
    private const int FlowOne = ValidationRules.FlowOne;
    private const int SpreadLimit = short.MaxValue;
    private const int SpreadSide = TileBake.TileSize + 2;
    private const int SpreadCells = SpreadSide * SpreadSide;

    [MethodImpl(Jit.Hot)]
    internal static byte AddSpread(byte world, byte source, byte mask, short blocking, in Layer.Flow flow)
    {
        var w = GetContext(world);
        if (w == null) throw new ArgumentOutOfRangeException(nameof(world));
        if (source >= w->LayerCount) throw new ArgumentOutOfRangeException(nameof(source));
        if (mask >= w->LayerCount) throw new ArgumentOutOfRangeException(nameof(mask));
        if (blocking < 0) throw new ArgumentOutOfRangeException(nameof(blocking));
        if (!ValidationRules.IsFlow(flow.Neighbours, flow.Share, flow.Decay, flow.WindX, flow.WindY))
            throw new ArgumentOutOfRangeException(nameof(flow));

        var id = AddLayer(world, Layer.Precision.Exact);
        for (var gi = 0; gi < w->GridCount; gi++) w->Grids[gi].Layers[id].Derived = 1;
        w->Recipes[id] = new LayerRecipe
        {
            Op = LayerOp.Spread,
            A = source,
            B = mask,
            Shift = flow.Neighbours,
            WeightA = flow.Share,
            WeightB = flow.Decay,
            Low = blocking,
            Reads = 1u << id
        };
        SetWind(w, id, flow.WindX, flow.WindY);
        w->DerivedCount++;
        return id;
    }

    [MethodImpl(Jit.Hot)]
    private static void SetWind(WorldCtx* w, int layer, int x, int y)
    {
        if (w->Spread == null) w->Spread = (SpreadState*)NativeHeap.AllocZeroed((nuint)sizeof(SpreadState));
        w->Spread->WindX[layer] = x;
        w->Spread->WindY[layer] = y;
    }

    [MethodImpl(Jit.Hot)]
    internal static bool TryGetFlow(byte world, byte layer, out Layer.Flow flow)
    {
        flow = default;
        var w = GetContext(world);
        if (w == null || layer >= w->LayerCount || w->Recipes[layer].Op != LayerOp.Spread) return false;

        var r = w->Recipes + layer;
        flow = new Layer.Flow(r->Shift, r->WeightA, r->WeightB, w->Spread->WindX[layer], w->Spread->WindY[layer]);
        return true;
    }

    [MethodImpl(Jit.Hot)]
    private static void SpreadGrid(GiRoot* root, WorldCtx* w, int gi, byte layer, LayerRecipe* r)
    {
        var g = w->Grids + gi;
        var spread = w->Spread;
        var own = g->Layers + layer;
        var input = g->Layers + r->A;
        var index = own->LivePages == 0 ? null : own->PageIndex;
        var pages = (short*)own->Store.Pages.Region;
        if (spread->Rewinding)
        {
            var slot = layer * MaxGrids + gi;
            var saved = slot < spread->Saved.Length ? spread->Saved.Pointer[slot] : default;
            index = saved.Index.Length == 0 ? null : saved.Index.Pointer;
            pages = saved.Pages.Pointer;
        }

        if (own->LivePages == 0 && input->LivePages == 0 && index == null) return;
        var ld = EnsureDirty(root, g, layer);
        var side = g->TilesPerSide;
        for (var tile = 0; tile < g->TileCount; tile++)
        {
            if (input->PageOf(tile) != null || (spread->Rewinding && own->PageOf(tile) != null))
                MarkDirty(root, g, ld, tile);
            if (index == null || index[tile] < 0) continue;
            var tx = tile % side;
            var ty = tile / side;
            var y0 = Math.Max(ty - 1, 0);
            var y1 = Math.Min(ty + 1, side - 1);
            var x0 = Math.Max(tx - 1, 0);
            var x1 = Math.Min(tx + 1, side - 1);
            for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
                MarkDirty(root, g, ld, y * side + x);
        }

        var count = ld->Dirty.Length;
        spread->Next.ResizeUninitialized(root, count * Cells);
        var next = spread->Next.Pointer;
        var state = stackalloc int[SpreadCells];
        var open = stackalloc int[SpreadCells];
        var dirty = ld->Dirty.Pointer;
        for (var i = 0; i < count; i++)
        {
            var tile = dirty[i];
            Gather(g, index, pages, g->Layers + r->B, r->Low, tile, state, open);
            var feed = input->PageOf(tile);
            StepTile(r, spread->WindX[layer], spread->WindY[layer], state, open, feed == null ? (short*)root->ZeroDense : feed, next + (long)i * Cells);
        }

        var kept = 0;
        for (var i = 0; i < count; i++)
        {
            var tile = dirty[i];
            ld->InDirty[tile] = 0;
            if (Commit(root, g, ld, tile, next + (long)i * Cells)) dirty[kept++] = tile;
        }

        ld->Dirty.Resize(root, kept);
        ld->Rects.Resize(root, 0);
    }

    [MethodImpl(Jit.Hot)]
    private static void Gather(GridCtx* g, int* pageIndex, short* pages, LayerData* mask, short blocking, int tile,
        int* state, int* open)
    {
        var side = g->TilesPerSide;
        var tx = tile % side;
        var ty = tile / side;
        for (var wy = 0; wy < SpreadSide; wy++)
        {
            var cy = (ty << TileBake.TileBits) + wy - 1;
            var row = wy * SpreadSide;
            for (var wx = 0; wx < SpreadSide; wx++)
            {
                var cx = (tx << TileBake.TileBits) + wx - 1;
                var inside = (uint)cx < (uint)g->Size && (uint)cy < (uint)g->Size;
                var at = row + wx;
                if (!inside)
                {
                    state[at] = 0;
                    open[at] = 0;
                    continue;
                }

                var index = (cy >> TileBake.TileBits) * side + (cx >> TileBake.TileBits);
                var cell = (cy & (TileBake.TileSize - 1)) * TileBake.TileSize + (cx & (TileBake.TileSize - 1));
                var page = pageIndex == null || pageIndex[index] < 0 ? null : pages + pageIndex[index] * Cells;
                var value = page == null ? 0 : Math.Max((int)page[cell], -SpreadLimit);
                var pass = 1;
                if (blocking > 0)
                {
                    var wall = mask->PageOf(index);
                    pass = wall != null && wall[cell] >= blocking ? 0 : 1;
                }

                open[at] = pass;
                state[at] = value * pass;
            }
        }
    }

    [MethodImpl(Jit.Inline)]
    internal static int FlowPart(int value, int rate)
    {
        var sign = value >> 31;
        var magnitude = (value ^ sign) - sign;
        var part = (magnitude * rate) >> 16;
        return (part ^ sign) - sign;
    }

    [MethodImpl(Jit.Inline)]
    internal static int FlowLoss(int value, int rate)
    {
        var sign = value >> 31;
        var magnitude = (value ^ sign) - sign;
        var part = (magnitude * rate + (FlowOne - 1)) >> 16;
        return (part ^ sign) - sign;
    }

    [MethodImpl(Jit.Hot)]
    private static void StepTile(LayerRecipe* r, int windX, int windY, int* state, int* open, short* feed, short* output)
    {
        var share = r->WeightA;
        var decay = r->WeightB;
        var eight = r->Shift == 8;
        var rateX = Math.Abs(windX);
        var rateY = Math.Abs(windY);
        var dx = Math.Sign(windX);
        var dy = Math.Sign(windY) * SpreadSide;
        for (var y = 0; y < TileBake.TileSize; y++)
        {
            var row = (y + 1) * SpreadSide + 1;
            for (var x = 0; x < TileBake.TileSize; x++)
            {
                var c = row + x;
                var s = state[c];
                var n = open[c - SpreadSide] + open[c + SpreadSide] + open[c - 1] + open[c + 1];
                var gain = FlowPart(state[c - SpreadSide], share) + FlowPart(state[c + SpreadSide], share) +
                           FlowPart(state[c - 1], share) + FlowPart(state[c + 1], share);
                if (eight)
                {
                    n += open[c - SpreadSide - 1] + open[c - SpreadSide + 1] + open[c + SpreadSide - 1] + open[c + SpreadSide + 1];
                    gain += FlowPart(state[c - SpreadSide - 1], share) + FlowPart(state[c - SpreadSide + 1], share) +
                            FlowPart(state[c + SpreadSide - 1], share) + FlowPart(state[c + SpreadSide + 1], share);
                }

                var lose = n * FlowPart(s, share) + open[c + dx] * FlowPart(s, rateX) + open[c + dy] * FlowPart(s, rateY) +
                           FlowLoss(s, decay);
                gain += FlowPart(state[c - dx], rateX) + FlowPart(state[c - dy], rateY);
                var value = s - lose + gain + feed[y * TileBake.TileSize + x];
                value = Math.Clamp(value, -SpreadLimit, SpreadLimit);
                output[y * TileBake.TileSize + x] = (short)(value * open[c]);
            }
        }
    }

    [MethodImpl(Jit.Hot)]
    private static bool Commit(GiRoot* root, GridCtx* g, LayerData* ld, int tile, short* next)
    {
        var any = false;
        for (var i = 0; i < Cells; i++) any |= next[i] != 0;
        var set = ld->SetOf(tile);
        if (!any)
        {
            if (set == null) return false;
            var changed = TileBake.PageAny(ld->Store.Cells(*set).Page);
            DropPage(root, ld, tile);
            ld->Max.Update(root, g->TilesPerSide, tile, 0);
            RefreshTileHash(root, g, ld, tile);
            return changed;
        }

        if (set == null) set = EnsureSet(root, g, ld, tile);
        var cells = ld->Store.Cells(*set);
        var page = cells.Page;
        var differ = false;
        var sum = 0L;
        var max = short.MinValue;
        for (var i = 0; i < Cells; i++)
        {
            var v = next[i];
            differ |= v != page[i];
            page[i] = v;
            sum += v;
            if (v > max) max = v;
        }

        cells.Summary->Sum = sum;
        cells.Summary->Max = max;
        ld->Max.Update(root, g->TilesPerSide, tile, max);
        if (differ) RefreshTileHash(root, g, ld, tile);
        return differ;
    }
}
