using System.Runtime.CompilerServices;
namespace Gi;

public static unsafe partial class World
{
    [MethodImpl(Jit.Hot)]
    public static ulong LayerHash(byte world, byte grid, byte layer)
    {
        var w = GetContext(world);
        if (w == null || grid >= w->GridCount || layer >= w->LayerCount) return 0;

        return w->Grids[grid].Layers[layer].Hash;
    }

    [MethodImpl(Jit.Hot)]
    public static ulong TileHash(byte world, byte grid, byte layer, int tile)
    {
        var w = GetContext(world);
        if (w == null || grid >= w->GridCount || layer >= w->LayerCount) return 0;

        var g = &w->Grids[grid];
        var hashes = g->Layers[layer].TileHashes;
        return hashes == null || (uint)tile >= (uint)g->TileCount ? 0 : hashes[tile];
    }
    [MethodImpl(Jit.Hot)]
    private static void RefreshTileHash(GiRoot* root, GridCtx* g, LayerData* ld, int tile)
    {
        var page = ld->PageOf(tile);
        ApplyTileHash(root, g, ld, tile, page != null && TileBake.PageAny(page) ? PageHash.Of(tile, page) : 0);
    }

    [MethodImpl(Jit.Hot)]
    private static void RefreshNonEmptyTileHash(GiRoot* root, GridCtx* g, LayerData* ld, int tile)
    {
        var page = ld->PageOf(tile);
        ApplyTileHash(root, g, ld, tile, page != null ? PageHash.Of(tile, page) : 0);
    }

    [MethodImpl(Jit.Hot)]
    private static void ApplyTileHash(GiRoot* root, GridCtx* g, LayerData* ld, int tile, ulong current)
    {
        if (ld->TileHashes == null)
            ld->TileHashes = (ulong*)NativeHeap.AllocZeroed(root, (nuint)g->TileCount * sizeof(ulong));
        var prior = ld->TileHashes[tile];
        if (prior == current) return;

        ld->Hash ^= prior ^ current;
        ld->TileHashes[tile] = current;
    }
}
