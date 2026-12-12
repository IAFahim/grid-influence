using System.Runtime.CompilerServices;
namespace Gi;

public static unsafe partial class World
{
    private const int EpochFan = Pyramid<int, EpochMaxOp>.FanOut;

    [MethodImpl(Jit.Hot)]
    private static void StampEpoch(GridCtx* g, LayerData* ld, int tile, int epoch, int anchor)
    {
        ld->Epochs[tile] = epoch;
        if (ld->EpochTree.Levels == 0) ld->EpochTree.Ensure(g->TilesPerSide);
        StampEpochTree(&ld->EpochTree, g->TilesPerSide, tile, epoch, anchor);
    }
    [MethodImpl(Jit.Hot)]
    private static void StampEpoch(GiRoot* root, GridCtx* g, LayerData* ld, int tile, int epoch)
    {
        ld->Epochs[tile] = epoch;
        if (ld->EpochTree.Levels == 0) ld->EpochTree.Ensure(root, g->TilesPerSide);
        StampEpochTree(&ld->EpochTree, g->TilesPerSide, tile, epoch, epoch);
    }

    [MethodImpl(Jit.Hot)]
    private static bool NewerEpoch(int a, int b, int anchor)
    {
        var delta = a - b;
        if (delta != int.MinValue) return delta > 0;
        return (uint)(anchor - a) < (uint)(anchor - b);
    }

    [MethodImpl(Jit.Hot)]
    private static int NewestEpoch(int* slots, int vx, int vy, int anchor)
    {
        var best = slots[0];
        for (var y = 0; y < vy; y++)
        {
            var row = slots + y * EpochFan;
            for (var x = 0; x < vx; x++)
                if (NewerEpoch(row[x], best, anchor))
                    best = row[x];
        }

        return best;
    }

    [MethodImpl(Jit.Hot)]
    internal static void StampEpochTree(Pyramid<int, EpochMaxOp>* tree, int tilesPerSide, int tile, int leaf,
        int anchor)
    {
        var tx = tile % tilesPerSide;
        var ty = tile / tilesPerSide;
        var nodeX = tx >> 3;
        var nodeY = ty >> 3;
        var slot = (ty & 7) * EpochFan + (tx & 7);
        var childSide = tilesPerSide;
        var value = leaf;
        var old = tree->Node(0, nodeX, nodeY)[slot];
        for (var level = 0;; level++)
        {
            if (old == value) return;

            var target = tree->Node(level, nodeX, nodeY);
            target[slot] = value;
            if (level == tree->Levels - 1) return;

            var parentSlot = (nodeY & 7) * EpochFan + (nodeX & 7);
            var parent = tree->Node(level + 1, nodeX >> 3, nodeY >> 3) + parentSlot;
            var cache = *parent;
            int nodeMax;
            if (NewerEpoch(value, cache, anchor))
            {
                nodeMax = value;
            }
            else if (old == cache)
            {
                nodeMax = NewestEpoch(target,
                    Math.Min(EpochFan, childSide - (nodeX << 3)),
                    Math.Min(EpochFan, childSide - (nodeY << 3)), anchor);
                if (nodeMax == cache) return;
            }
            else
            {
                return;
            }

            *parent = nodeMax;
            old = cache;
            value = nodeMax;
            slot = parentSlot;
            childSide = tree->ChildSide(level + 1, tilesPerSide);
            nodeX >>= 3;
            nodeY >>= 3;
        }
    }

    [MethodImpl(Jit.Hot)]
    private static int CollectNewer(GridCtx* g, LayerData* ld, int since, int* destination)
    {
        var tree = ld->EpochTree;
        if (tree.Levels == 0) return 0;

        var count = 0;
        CollectNode(tree, g->TilesPerSide, tree.Levels - 1, 0, 0, since, destination, ref count);
        if (destination != null) SortSlots(destination, count);
        return count;
    }

    [MethodImpl(Jit.Hot)]
    private static void CollectNode(
        in Pyramid<int, EpochMaxOp> tree, int tilesPerSide, int level, int nodeX, int nodeY, int since,
        int* destination, ref int count)
    {
        var node = tree.Node(level, nodeX, nodeY);
        var childSide = tree.ChildSide(level, tilesPerSide);
        var vx = Math.Min(EpochFan, childSide - (nodeX << 3));
        var vy = Math.Min(EpochFan, childSide - (nodeY << 3));
        for (var cy = 0; cy < vy; cy++)
        for (var cx = 0; cx < vx; cx++)
        {
            if (node[cy * EpochFan + cx] - since <= 0) continue;

            var childX = (nodeX << 3) + cx;
            var childY = (nodeY << 3) + cy;
            if (level != 0)
            {
                CollectNode(tree, tilesPerSide, level - 1, childX, childY, since, destination, ref count);
                continue;
            }

            if (destination != null) destination[count] = childY * tilesPerSide + childX;
            count++;
        }
    }
}
