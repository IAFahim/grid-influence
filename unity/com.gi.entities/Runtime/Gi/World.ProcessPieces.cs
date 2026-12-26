using System.Runtime.CompilerServices;

namespace Gi;

internal struct PieceTile
{
    public const int Done = 1 << 16;

    public ulong Hash;
    public int State;
}

public static unsafe partial class World
{
    private const byte FusedPending = 2;

    [MethodImpl(Jit.Hot)]
    public static int BeginProcess(byte world, int pieces)
    {
        fixed (GiRoot* root = &Runtime.Root) return BeginProcess(root, world, pieces);
    }

    [MethodImpl(Jit.Hot)]
    internal static int BeginProcess(GiRoot* root, byte world, int pieces)
    {
        var w = GetContext(root, world);
        if (w == null || w->Pieces != 0) return 0;

        OpenProcess(root, w);
        var stamp = ProcessStages.Mark(root);
        var items = 0;
        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            for (var l = 0; l < w->LayerCount; l++)
            {
                if (IsDerived(w, l)) continue;

                var ld = g->Layers + l;
                if (IsTransient(w, l) && PlanTransientHead(root, w, gi, g, ld, (byte)l))
                {
                    var hist = ld->Hist;
                    if (hist->FusedTiles.Length == 0) PlanTransientTail(root, g, ld, hist);
                    else
                        for (var t = 0; t < hist->FusedTiles.Length; t++)
                            hist->FusedTiles.Pointer[t].Fallback = FusedPending;
                }

                items += PieceItems(ld);
            }
        }

        ProcessStages.Measure(root, ref w->Stages.Apply, stamp);
        var count = items == 0 ? 0 : Math.Min(Math.Max(pieces, 1), items);
        w->Pieces = count + 1;
        return count;
    }

    [MethodImpl(Jit.Hot)]
    public static void ProcessPiece(byte world, int piece)
    {
        fixed (GiRoot* root = &Runtime.Root) ProcessPiece(root, world, piece);
    }

    [MethodImpl(Jit.Hot)]
    internal static void ProcessPiece(GiRoot* root, byte world, int piece)
    {
        var w = GetContext(root, world);
        if (w == null) return;

        var count = w->Pieces - 1;
        if (count <= 0 || (uint)piece >= (uint)count) return;

        var items = 0L;
        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            for (var l = 0; l < w->LayerCount; l++)
                if (!IsDerived(w, l))
                    items += PieceItems(g->Layers + l);
        }

        var lo = (int)(items * piece / count);
        var hi = (int)(items * (piece + 1) / count);
        var offset = 0;
        for (var gi = 0; gi < w->GridCount && offset < hi; gi++)
        {
            var g = w->Grids + gi;
            for (var l = 0; l < w->LayerCount && offset < hi; l++)
            {
                if (IsDerived(w, l)) continue;

                var ld = g->Layers + l;
                var n = PieceItems(ld);
                var start = Math.Max(lo - offset, 0);
                var end = Math.Min(hi - offset, n);
                offset += n;
                if (start >= end) continue;

                var hist = ld->Hist;
                if (hist != null && hist->Active.Length != 0) RunFused(w, g, hist, start, end);
                else PublishPiece(root, w, ld, IsTransient(w, l), start, end);
            }
        }
    }

    [MethodImpl(Jit.Hot)]
    public static void FinishProcess(byte world)
    {
        fixed (GiRoot* root = &Runtime.Root) FinishProcess(root, world);
    }

    [MethodImpl(Jit.Hot)]
    internal static void FinishProcess(GiRoot* root, byte world)
    {
        var w = GetContext(root, world);
        if (w == null || w->Pieces == 0) return;

        var stamp = ProcessStages.Mark(root);
        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            for (var l = 0; l < w->LayerCount; l++)
            {
                if (IsDerived(w, l)) continue;

                var ld = g->Layers + l;
                var transient = IsTransient(w, l);
                var hist = ld->Hist;
                var deferred = hist != null && hist->Active.Length != 0;
                if (deferred)
                {
                    RunFused(w, g, hist, 0, hist->FusedTiles.Length);
                    PlanTransientTail(root, g, ld, hist);
                    if (ld->InDirty != null) PublishTiles(root, w, g, ld, true);
                }
                else if (ld->InDirty != null)
                {
                    SettleTiles(root, w, g, ld, transient);
                }

                if (transient) CommitTransient(root, g, ld);
            }
        }

        w->Pieces = 0;
        ProcessStages.Measure(root, ref w->Stages.Apply, stamp);
        CloseProcess(root, w);
    }

    [MethodImpl(Jit.Inline)]
    private static int PieceItems(LayerData* ld)
    {
        var hist = ld->Hist;
        if (hist != null && hist->Active.Length != 0) return hist->FusedTiles.Length;

        return ld->InDirty == null ? 0 : ld->Dirty.Length;
    }

    [MethodImpl(Jit.Hot)]
    private static void RunFused(WorldCtx* w, GridCtx* g, HistState* hist, int start, int end)
    {
        var plan = FusedPlanOf(w, g, hist);
        var tasks = hist->FusedTiles.Pointer;
        var t = start;
        while (t < end)
        {
            if (tasks[t].Fallback != FusedPending)
            {
                t++;
                continue;
            }

            var first = t;
            while (t < end && tasks[t].Fallback == FusedPending) tasks[t++].Fallback = 0;
            FusedBox.RunAll(&plan, tasks + first, t - first);
        }
    }

    [MethodImpl(Jit.Hot)]
    private static void PublishPiece(GiRoot* root, WorldCtx* w, LayerData* ld, bool transient, int start, int end)
    {
        var dirty = ld->Dirty.Pointer;
        var rects = ld->Rects.Pointer;
        for (var i = start; i < end; i++)
        {
            var tile = dirty[i];
            var set = ld->SetOf(tile);
            if (set == null) continue;

            var slot = (PieceTile*)(rects + i);
            if ((slot->State & PieceTile.Done) != 0) continue;

            if (transient && set->Stale != 0)
            {
                if (HasWide(ld, set)) continue;

                PrepareTransientSet(root, ld, set);
            }

            var rect = rects[i];
            var outcome = TileBake.Publish(&ld->Store, set, rect.X0, rect.Y0, rect.X1, rect.Y1, w->Tick);
            slot->Hash = (outcome & (ResolveOutcome.Empty | ResolveOutcome.Changed)) == ResolveOutcome.Changed
                ? PageHash.Of(tile, ld->PageOf(tile))
                : 0;
            slot->State = PieceTile.Done | (int)outcome;
        }
    }

    [MethodImpl(Jit.Hot)]
    private static void SettleTiles(GiRoot* root, WorldCtx* w, GridCtx* g, LayerData* ld, bool transient)
    {
        var tps = g->TilesPerSide;
        var dirty = ld->Dirty.Pointer;
        var rects = ld->Rects.Pointer;
        var kept = 0;
        for (var i = 0; i < ld->Dirty.Length; i++)
        {
            var tile = dirty[i];
            ld->InDirty[tile] = 0;
            var set = ld->SetOf(tile);
            if (set == null) continue;

            var slot = (PieceTile*)(rects + i);
            var done = (slot->State & PieceTile.Done) != 0;
            ResolveOutcome outcome;
            if (done)
            {
                outcome = (ResolveOutcome)(byte)slot->State;
            }
            else
            {
                var rect = rects + i;
                if (transient) PrepareTransientSet(root, ld, set);
                outcome = TileBake.Publish(&ld->Store, set, rect->X0, rect->Y0, rect->X1, rect->Y1, w->Tick);
            }

            bool dropped;
            if ((outcome & ResolveOutcome.Empty) != 0 && (transient || ld->Store.PlanesZero(*set)))
            {
                DropPage(root, ld, tile);
                ld->Max.Update(root, tps, tile, 0);
                dropped = true;
            }
            else
            {
                ld->Max.Update(root, tps, tile, ld->Store.Cells(*set).Summary->Max);
                if (transient) RetireTransientTile(root, ld, set, tile);
                dropped = false;
            }

            if (dropped || (outcome & ResolveOutcome.Empty) != 0) ApplyTileHash(root, g, ld, tile, 0);
            else if ((outcome & ResolveOutcome.Changed) != 0)
            {
                if (done) ApplyTileHash(root, g, ld, tile, slot->Hash);
                else RefreshNonEmptyTileHash(root, g, ld, tile);
            }

            if ((outcome & ResolveOutcome.Changed) != 0) dirty[kept++] = tile;
        }

        ld->Dirty.Resize(root, kept);
        ld->Rects.Resize(root, 0);
    }
}
