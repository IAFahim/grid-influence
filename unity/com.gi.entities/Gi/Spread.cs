using System.Runtime.CompilerServices;
#if NET && ENABLE_CORECLR
using System.Runtime.Intrinsics;
#endif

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
            var saved = slot < spread->Replay.Length ? spread->Replay.Pointer[slot] : default;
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
        var shares = stackalloc int[SpreadCells];
        var flow = new Layer.Flow(r->Shift, r->WeightA, r->WeightB, spread->WindX[layer], spread->WindY[layer]);
        var dirty = ld->Dirty.Pointer;
        for (var i = 0; i < count; i++)
        {
            var tile = dirty[i];
            Gather(g, index, pages, g->Layers + r->B, r->Low, tile, state, open);
            var feed = input->PageOf(tile);
            StepTile(flow, state, open, shares, feed == null ? (short*)root->ZeroDense : feed, next + i * Cells);
        }

        var kept = 0;
        for (var i = 0; i < count; i++)
        {
            var tile = dirty[i];
            ld->InDirty[tile] = 0;
            if (CommitSpread(root, g, ld, tile, next + i * Cells)) dirty[kept++] = tile;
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
        const int width = TileBake.TileSize;
        for (var oy = -1; oy <= 1; oy++)
        for (var ox = -1; ox <= 1; ox++)
        {
            var inside = (uint)(tx + ox) < (uint)side && (uint)(ty + oy) < (uint)side;
            var index = tile + oy * side + ox;
            var page = inside && pageIndex != null && pageIndex[index] >= 0 ? pages + pageIndex[index] * Cells : null;
            var wall = inside && blocking > 0 ? mask->PageOf(index) : null;
            var start = (oy < 0 ? width - 1 : 0) * width + (ox < 0 ? width - 1 : 0);
            var row = (oy < 0 ? 0 : oy == 0 ? 1 : width + 1) * SpreadSide + (ox < 0 ? 0 : ox == 0 ? 1 : width + 1);
            var rows = oy == 0 ? width : 1;
            var columns = ox == 0 ? width : 1;
            for (var y = 0; y < rows; y++, row += SpreadSide, start += width)
            {
#if NET && ENABLE_CORECLR
                if (Vector256.IsHardwareAccelerated && columns == width)
                {
                    GatherRow256(page, wall, blocking, inside, start, state + row, open + row);
                    continue;
                }
#endif
                for (var x = 0; x < columns; x++)
                {
                    var pass = inside && (wall == null || wall[start + x] < blocking) ? 1 : 0;
                    open[row + x] = pass;
                    state[row + x] = page == null ? 0 : Math.Max((int)page[start + x], -SpreadLimit) * pass;
                }
            }
        }
    }

    [MethodImpl(Jit.Inline)]
    private static int FlowPart(int value, int rate, int bias = 0)
    {
        var sign = value >> 31;
        var magnitude = (value ^ sign) - sign;
        var part = (magnitude * rate + bias) >> 16;
        return (part ^ sign) - sign;
    }

    [MethodImpl(Jit.Inline)]
    private static int NeighbourSum(int* p, bool eight)
    {
        var sum = p[-SpreadSide] + p[SpreadSide] + p[-1] + p[1];
        if (eight) sum += p[-SpreadSide - 1] + p[-SpreadSide + 1] + p[SpreadSide - 1] + p[SpreadSide + 1];
        return sum;
    }

    [MethodImpl(Jit.Hot)]
    private static void StepTile(in Layer.Flow flow, int* state, int* open, int* shares, short* feed, short* output)
    {
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated)
        {
            StepTile256(flow, state, open, shares, feed, output);
            return;
        }
#endif
        for (var i = 0; i < SpreadCells; i++) shares[i] = FlowPart(state[i], flow.Share);
        var eight = flow.Neighbours == 8;
        var rateX = Math.Abs(flow.WindX);
        var rateY = Math.Abs(flow.WindY);
        var dx = Math.Sign(flow.WindX);
        var dy = Math.Sign(flow.WindY) * SpreadSide;
        for (var y = 0; y < TileBake.TileSize; y++)
        for (var x = 0; x < TileBake.TileSize; x++)
        {
            var c = (y + 1) * SpreadSide + 1 + x;
            var i = y * TileBake.TileSize + x;
            var s = state[c];
            var loss = NeighbourSum(open + c, eight) * shares[c] + open[c + dx] * FlowPart(s, rateX) +
                       open[c + dy] * FlowPart(s, rateY) + FlowPart(s, flow.Decay, FlowOne - 1);
            var gain = NeighbourSum(shares + c, eight) + FlowPart(state[c - dx], rateX) + FlowPart(state[c - dy], rateY);
            var value = Math.Clamp(s - loss + gain + feed[i], -SpreadLimit, SpreadLimit);
            output[i] = (short)(value * open[c]);
        }
    }

    [MethodImpl(Jit.Hot)]
    private static bool CommitSpread(GiRoot* root, GridCtx* g, LayerData* ld, int tile, short* next)
    {
        var set = ld->SetOf(tile);
        if (!TileBake.PageAny(next))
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
        var differ = PublishSpread(next, cells.Page, cells.Summary);
        ld->Max.Update(root, g->TilesPerSide, tile, cells.Summary->Max);
        if (differ) RefreshTileHash(root, g, ld, tile);
        return differ;
    }

    [MethodImpl(Jit.Hot)]
    private static bool PublishSpread(short* next, short* page, TileSummary* summary)
    {
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated) return PublishSpread256(next, page, summary);
#endif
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

        summary->Sum = sum;
        summary->Max = max;
        return differ;
    }
}
