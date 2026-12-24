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
    public NativeBuffer<SpreadCheckpoint> Replay;
    public bool Rewinding;

    [MethodImpl(Jit.Hot)]
    public void Record(WorldCtx* w)
    {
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
    public void Rewind(bool recording)
    {
        Rewinding = recording;
        if (!recording) return;

        var replay = Replay;
        Replay = Saved;
        Saved = replay;
    }

    [MethodImpl(Jit.Hot)]
    public void Discard()
    {
        Free(ref Saved);
    }

    [MethodImpl(Jit.Hot)]
    public void Release()
    {
        Free(ref Saved);
        Free(ref Replay);
        Rewinding = false;
    }

    [MethodImpl(Jit.Hot)]
    private static void Free(ref NativeBuffer<SpreadCheckpoint> set)
    {
        for (var i = 0; i < set.Length; i++)
        {
            set.Pointer[i].Index.Free();
            set.Pointer[i].Pages.Free();
        }

        set.Free();
    }
}
