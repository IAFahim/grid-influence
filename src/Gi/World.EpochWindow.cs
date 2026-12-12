using System.Runtime.CompilerServices;
namespace Gi;

public static unsafe partial class World
{
    internal const int EpochSweepPeriod = 1 << 16;
    internal const int EpochHistory = int.MaxValue - EpochSweepPeriod;

    [MethodImpl(Jit.Hot)]
    internal static int EpochClampAt(int tick)
    {
        return (tick & ~(EpochSweepPeriod - 1)) - EpochHistory;
    }

    [MethodImpl(Jit.Hot)]
    internal static int EpochFillAt(int tick, bool zeroUsed)
    {
        var start = tick & ~(EpochSweepPeriod - 1);
        return !zeroUsed && (uint)start <= EpochHistory ? 0 : start - EpochHistory;
    }

    [MethodImpl(Jit.Hot)]
    private static bool HasNegativeEpoch(WorldCtx* w)
    {
        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            if (g->Layers == null) continue;
            for (var l = 0; l < WorldCtx.MaxLayers; l++)
            {
                var epochs = g->Layers[l].Epochs;
                if (epochs == null) continue;
                for (var tile = 0; tile < g->TileCount; tile++)
                    if (epochs[tile] < 0) return true;
            }
        }

        return false;
    }

    [MethodImpl(Jit.Hot)]
    private static void SlideEpochWindow(WorldCtx* w, int anchor, bool rebuild)
    {
        var clamp = EpochClampAt(w->Tick);
        var fill = EpochFillAt(w->Tick, w->EpochZeroUsed);
        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            g->EpochFill = fill;
            if (g->Layers == null) continue;
            for (var l = 0; l < WorldCtx.MaxLayers; l++) ClampEpochs(g, g->Layers + l, clamp, anchor, rebuild);
        }
    }

    [MethodImpl(Jit.Hot)]
    private static void ClampEpochs(GridCtx* g, LayerData* ld, int clamp, int anchor, bool rebuild)
    {
        var epochs = ld->Epochs;
        if (epochs == null) return;

        var limit = (uint)(anchor - clamp);
        var clamped = rebuild;
        for (var tile = 0; tile < g->TileCount; tile++)
        {
            if ((uint)(anchor - epochs[tile]) <= limit) continue;

            epochs[tile] = clamp;
            clamped = true;
        }

        if (clamped) RebuildEpochTree(g, ld);
    }

    [MethodImpl(Jit.Hot)]
    private static void FillEpochs(GridCtx* g, LayerData* ld)
    {
        var fill = g->EpochFill;
        if (fill == 0) return;

        for (var tile = 0; tile < g->TileCount; tile++) ld->Epochs[tile] = fill;
        RebuildEpochTree(g, ld);
    }

    [MethodImpl(Jit.Hot)]
    internal static void RebuildEpochTree(GridCtx* g, LayerData* ld)
    {
        var tree = &ld->EpochTree;
        if (tree->Levels == 0) return;

        var tilesPerSide = g->TilesPerSide;
        for (var tile = 0; tile < g->TileCount; tile++)
        {
            var tx = tile % tilesPerSide;
            var ty = tile / tilesPerSide;
            tree->Node(0, tx >> 3, ty >> 3)[(ty & 7) * EpochFan + (tx & 7)] = ld->Epochs[tile];
        }

        var op = default(EpochMaxOp);
        for (var level = 0; level < tree->Levels - 1; level++)
        {
            var childSide = tree->ChildSide(level, tilesPerSide);
            var side = tree->ChildSide(level + 1, tilesPerSide);
            for (var nodeY = 0; nodeY < side; nodeY++)
            for (var nodeX = 0; nodeX < side; nodeX++)
            {
                var node = tree->Node(level, nodeX, nodeY);
                var max = op.Reduce(node,
                    Math.Min(EpochFan, childSide - (nodeX << 3)),
                    Math.Min(EpochFan, childSide - (nodeY << 3)));
                tree->Node(level + 1, nodeX >> 3, nodeY >> 3)[(nodeY & 7) * EpochFan + (nodeX & 7)] = max;
            }
        }
    }
}
