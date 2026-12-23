using System.Runtime.CompilerServices;

namespace Gi;

internal unsafe struct SpreadCheckpoint
{
    public NativeBuffer<int> Index;
    public NativeBuffer<short> Pages;

    [MethodImpl(Jit.Hot)]
    public void Capture(GridCtx* g, LayerData* ld)
    {
        Index.ResizeUninitialized(ld->LivePages == 0 ? 0 : g->TileCount);
        Pages.ResizeUninitialized(ld->LivePages * World.Cells);
        var count = 0;
        for (var tile = 0; tile < Index.Length; tile++)
        {
            var page = ld->PageOf(tile);
            Index.Pointer[tile] = page == null ? -1 : count;
            if (page == null) continue;
            Buffer.MemoryCopy(page, Pages.Pointer + count * World.Cells, World.PageBytes, World.PageBytes);
            count++;
        }
    }
}

internal unsafe struct SpreadState
{
    public fixed int WindX[World.MaxLayers];
    public fixed int WindY[World.MaxLayers];
    public NativeBuffer<short> Next;
    public NativeBuffer<SpreadCheckpoint> Saved;
    public bool Rewinding;

    [MethodImpl(Jit.Hot)]
    public void Record(WorldCtx* w)
    {
        if (Rewinding) return;
        Saved.Resize(w->LayerCount * World.MaxGrids);
        for (var l = 0; l < w->LayerCount; l++)
        {
            if (w->Recipes[l].Op != LayerOp.Spread) continue;
            for (var gi = 0; gi < w->GridCount; gi++)
            {
                var g = w->Grids + gi;
                Saved.Pointer[l * World.MaxGrids + gi].Capture(g, g->Layers + l);
            }
        }
    }

    [MethodImpl(Jit.Hot)]
    public void Discard()
    {
        for (var i = 0; i < Saved.Length; i++)
        {
            Saved.Pointer[i].Index.Free();
            Saved.Pointer[i].Pages.Free();
        }

        Saved.Free();
        Rewinding = false;
    }
}
