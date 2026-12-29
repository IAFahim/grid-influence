using System.Runtime.CompilerServices;
#if NET && ENABLE_CORECLR
using System.Runtime.Intrinsics;
#endif

namespace Gi;

public static unsafe partial class World
{
    private const int FlatSlack = 64;
    internal const long FlatLimit = 4L << 20;

    [MethodImpl(Jit.Hot)]
    internal static bool MirrorReads(byte world, byte layer, bool enabled)
    {
        fixed (GiRoot* root = &Runtime.Root) return MirrorReads(root, world, layer, enabled);
    }

    [MethodImpl(Jit.Hot)]
    internal static bool MirrorReads(GiRoot* root, byte world, byte layer, bool enabled)
    {
        var w = GetContext(root, world);
        if (w == null || layer >= w->LayerCount) return false;

        var bit = 1u << layer;
        if (!enabled)
        {
            w->FlatLayers &= ~bit;
            for (var gi = 0; gi < w->GridCount; gi++)
            {
                var ld = w->Grids[gi].Layers + layer;
                if (ld->Flat == null) continue;
                NativeHeap.Free(root, ld->Flat);
                ld->Flat = null;
            }

            return true;
        }

        w->FlatLayers |= bit;
        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            var ld = g->Layers + layer;
            if (ld->Flat == null && FlatBytes(g) <= FlatLimit) BuildFlat(root, g, ld);
        }

        return true;
    }

    [MethodImpl(Jit.Hot)]
    internal static bool HasFlat(byte world, byte layer, int grid)
    {
        fixed (GiRoot* root = &Runtime.Root)
        {
            var w = GetContext(root, world);
            return w != null && layer < w->LayerCount && grid < w->GridCount && w->Grids[grid].Layers[layer].Flat != null;
        }
    }

    [MethodImpl(Jit.Inline)]
    private static long FlatBytes(GridCtx* g)
    {
        var stride = (long)g->Size + 2;
        return stride * stride * sizeof(short);
    }

    [MethodImpl(Jit.Hot)]
    private static void BuildFlat(GiRoot* root, GridCtx* g, LayerData* ld)
    {
        ld->Flat = (short*)NativeHeap.AllocZeroed(root, (nuint)(FlatBytes(g) + FlatSlack));
        for (var tile = 0; tile < g->TileCount; tile++)
            if (ld->PageOf(tile) != null)
                MirrorTile(g, ld, tile);
    }

    [MethodImpl(Jit.Hot)]
    private static void MirrorTiles(GiRoot* root, GridCtx* g, LayerData* ld, int* tiles, int count)
    {
        if (ld->Flat == null)
        {
            if (FlatBytes(g) <= FlatLimit) BuildFlat(root, g, ld);
            return;
        }

        for (var i = 0; i < count; i++) MirrorTile(g, ld, tiles[i]);
    }

    [MethodImpl(Jit.Hot)]
    private static void MirrorTile(GridCtx* g, LayerData* ld, int tile)
    {
        var stride = g->Size + 2;
        var tx = tile % g->TilesPerSide;
        var ty = tile / g->TilesPerSide;
        var target = ld->Flat + ((long)(ty << TileBake.TileBits) + 1) * stride + (tx << TileBake.TileBits) + 1;
        var page = ld->PageOf(tile);
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated)
        {
            for (var y = 0; y < TileBake.TileSize; y++)
            {
                var row = target + (long)y * stride;
                var low = page == null ? Vector256<short>.Zero : Vector256.Load(page + y * TileBake.TileSize);
                var high = page == null ? Vector256<short>.Zero : Vector256.Load(page + y * TileBake.TileSize + 16);
                low.Store(row);
                high.Store(row + 16);
            }

            return;
        }
#endif
        const int rowBytes = TileBake.TileSize * sizeof(short);
        for (var y = 0; y < TileBake.TileSize; y++)
        {
            var row = target + (long)y * stride;
            if (page == null) new Span<byte>(row, rowBytes).Clear();
            else Buffer.MemoryCopy(page + y * TileBake.TileSize, row, rowBytes, rowBytes);
        }
    }
}
