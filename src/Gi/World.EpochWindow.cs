using System.Runtime.CompilerServices;
namespace Gi;

public static unsafe partial class World
{
    internal const int EpochWindow = 1 << 30;

    [MethodImpl(Jit.Hot)]
    internal static int EpochFloorAt(int tick)
    {
        var start = tick & ~(EpochWindow - 1);
        return start == 0 ? 0 : start - (EpochWindow - 1);
    }

    [MethodImpl(Jit.Hot)]
    private static void SlideEpochWindow(WorldCtx* w, int anchor)
    {
        var floor = EpochFloorAt(w->Tick);
        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            g->EpochFloor = floor;
            if (g->Layers == null) continue;
            for (var l = 0; l < WorldCtx.MaxLayers; l++) ClampEpochs(g, g->Layers + l, floor, anchor);
        }
    }

    [MethodImpl(Jit.Hot)]
    private static void ClampEpochs(GridCtx* g, LayerData* ld, int floor, int anchor)
    {
        var epochs = ld->Epochs;
        if (epochs == null) return;

        var limit = (uint)(anchor - floor);
        var clamped = false;
        for (var tile = 0; tile < g->TileCount; tile++)
        {
            if ((uint)(anchor - epochs[tile]) <= limit) continue;

            epochs[tile] = floor;
            clamped = true;
        }

        if (clamped) RebuildEpochTree(g, ld);
    }

    [MethodImpl(Jit.Hot)]
    private static void FillEpochFloor(GridCtx* g, LayerData* ld)
    {
        var floor = g->EpochFloor;
        if (floor == 0) return;

        for (var tile = 0; tile < g->TileCount; tile++) ld->Epochs[tile] = floor;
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
