using System.Globalization;
using System.Runtime.CompilerServices;
#if NET && ENABLE_CORECLR
using System.Runtime.Intrinsics;
#endif

namespace Gi;

internal unsafe struct SourceColumn<T> where T : unmanaged
{
    public T** Chunks;

    public ref T this[int slot]
    {
        [MethodImpl(Jit.Inline)]
        get => ref Chunks[slot >> SourceColumns.ChunkBits][slot & SourceColumns.ChunkMask];
    }
}

internal unsafe struct SourceColumns
{
    public const int ChunkSlots = 16384;
    public const int ChunkBits = 14;
    public const int ChunkMask = ChunkSlots - 1;
    public const int MaxChunks = World.MaxSourceSlots >> ChunkBits;

    public SourceColumn<float> X;
    public SourceColumn<float> Y;
    public SourceColumn<byte> Stamp;
    public SourceColumn<byte> Layer;
    public SourceColumn<byte> Gain;
    public SourceColumn<ushort> Angle;
    public SourceColumn<ushort> Scale;
    public SourceColumn<byte> Alive;
    public SourceColumn<uint> Gen;
    public SourceColumn<long> Mark;
    public NativeBuffer<int> HotStamp;
    public NativeBuffer<int> SchedStamp;
    public NativeBuffer<byte> Timed;
    public NativeBuffer<sbyte> FadeFrom;
    public NativeBuffer<sbyte> FadeTo;
    public NativeBuffer<int> FadeStart;
    public NativeBuffer<int> FadeTicks;
    public NativeBuffer<int> ExpireAt;
    public NativeBuffer<int> TimedAt;
    public NativeBuffer<uint> GenFloor;
    public FreeRing Free;
    public int Count;
    public int Issued;
    public int Chunks;

    private const int InitialSlots = 64;
    private const int ColumnCount = 10;
    private const int BytesPerSlot = sizeof(long) + 2 * sizeof(float) + sizeof(uint) + 2 * sizeof(ushort) + 4;

    private readonly int PointerSlots => X.Chunks == null ? 0 : (int)(Y.Chunks - X.Chunks);
    public readonly long HotBytes => (long)Slots * BytesPerSlot + (long)PointerSlots * ColumnCount * sizeof(void*);
    public int Slots { readonly get; private set; }

    [MethodImpl(Jit.Hot)]
    public void Reserve(GiRoot* root, int required)
    {
        if (required <= Slots) return;

        if (Slots < ChunkSlots)
        {
            var firstSlots = Math.Min(ChunkSlots, Math.Max(required, Math.Max(InitialSlots, Slots * 2)));
            if (Chunks == 0) ReservePointers(root, 1);
            WriteChunk(root, 0, firstSlots, Slots);
            Chunks = 1;
            Slots = firstSlots;
        }

        if (required <= Slots) return;

        var chunks = (required + ChunkMask) >> ChunkBits;
        ReservePointers(root, chunks);
        while (Chunks < chunks)
        {
            WriteChunk(root, Chunks, ChunkSlots, 0);
            Chunks++;
        }

        Slots = Chunks << ChunkBits;
    }

    [MethodImpl(Jit.Hot)]
    private void ReservePointers(GiRoot* root, int chunks)
    {
        var previousSlots = PointerSlots;
        if (chunks <= previousSlots) return;

        var capacity = Math.Min(MaxChunks, Math.Max(chunks, previousSlots * 2));
        var columns = (void**)NativeHeap.AlignedAlloc(root, (nuint)(capacity * ColumnCount * sizeof(void*)));
        var previous = (void**)X.Chunks;
        for (var column = 0; column < ColumnCount && Chunks > 0; column++)
            new Span<nint>(previous + column * previousSlots, Chunks)
                .CopyTo(new Span<nint>(columns + column * capacity, Chunks));

        X.Chunks = (float**)columns;
        Y.Chunks = (float**)(columns + capacity);
        Stamp.Chunks = (byte**)(columns + 2 * capacity);
        Layer.Chunks = (byte**)(columns + 3 * capacity);
        Gain.Chunks = (byte**)(columns + 4 * capacity);
        Angle.Chunks = (ushort**)(columns + 5 * capacity);
        Scale.Chunks = (ushort**)(columns + 6 * capacity);
        Alive.Chunks = (byte**)(columns + 7 * capacity);
        Gen.Chunks = (uint**)(columns + 8 * capacity);
        Mark.Chunks = (long**)(columns + 9 * capacity);
        if (previous != null) NativeHeap.AlignedFree(root, previous);
    }

    [MethodImpl(Jit.Hot)]
    private void WriteChunk(GiRoot* root, int chunk, int slots, int previousSlots)
    {
        var bytes = slots * BytesPerSlot;
        var block = (byte*)NativeHeap.AlignedAlloc(root, (nuint)bytes);
        new Span<byte>(block, bytes).Clear();
        var previous = previousSlots == 0 ? null : X.Chunks[chunk];

        var x = (float*)block;
        var y = x + slots;
        var mark = (long*)(y + slots);
        var generation = (uint*)(mark + slots);
        var angle = (ushort*)(generation + slots);
        var scale = angle + slots;
        var stamp = (byte*)(scale + slots);
        var layer = stamp + slots;
        var gain = layer + slots;
        var alive = gain + slots;

        ReplaceChunk(ref X, chunk, x, previousSlots);
        ReplaceChunk(ref Y, chunk, y, previousSlots);
        ReplaceChunk(ref Mark, chunk, mark, previousSlots);
        ReplaceChunk(ref Gen, chunk, generation, previousSlots);
        ReplaceChunk(ref Angle, chunk, angle, previousSlots);
        ReplaceChunk(ref Scale, chunk, scale, previousSlots);
        ReplaceChunk(ref Stamp, chunk, stamp, previousSlots);
        ReplaceChunk(ref Layer, chunk, layer, previousSlots);
        ReplaceChunk(ref Gain, chunk, gain, previousSlots);
        ReplaceChunk(ref Alive, chunk, alive, previousSlots);
        if (previous != null) NativeHeap.AlignedFree(root, previous);
    }

    [MethodImpl(Jit.Inline)]
    private static void ReplaceChunk<T>(ref SourceColumn<T> column, int chunk, T* next, int oldSlots)
        where T : unmanaged
    {
        if (oldSlots > 0) new Span<T>(column.Chunks[chunk], oldSlots).CopyTo(new Span<T>(next, oldSlots));
        column.Chunks[chunk] = next;
    }

    [MethodImpl(Jit.Hot)]
    public void Release()
    {
        fixed (GiRoot* root = &Runtime.Root)
        {
            if (X.Chunks != null)
            {
                for (var i = 0; i < Chunks; i++) NativeHeap.AlignedFree(root, X.Chunks[i]);
                NativeHeap.AlignedFree(root, X.Chunks);
            }

            HotStamp.Free(root);
            SchedStamp.Free(root);
            Timed.Free(root);
            FadeFrom.Free(root);
            FadeTo.Free(root);
            FadeStart.Free(root);
            FadeTicks.Free(root);
            ExpireAt.Free(root);
            TimedAt.Free(root);
            GenFloor.Free(root);
            Free.Release(root);
            this = default;
        }
    }
}

internal unsafe struct LayerData
{
    public int* Directory;
    public FixedSlab Sets;
    public PlaneStore Store;
    public int LivePages;
    public byte Derived;
    public int* InDirty;
    public int* Epochs;
    public ulong* TileHashes;
    public ulong Hash;
    public NativeBuffer<int> Dirty;
    public NativeBuffer<int> Changed;
    public NativeBuffer<int> Stale;
    public HistState* Hist;
    public NativeBuffer<TileRect> Rects;
    public Pyramid<short, ShortMaxOp> Max;
    public Pyramid<int, EpochMaxOp> EpochTree;
    public int* PageIndex;
    public short* Flat;

    [MethodImpl(Jit.Inline)]
    public readonly TilePlanes* SetOf(int tile)
    {
        var directory = Directory;
        if (directory == null) return null;

        var index = directory[tile];
        return index < 0 ? null : (TilePlanes*)Sets.Unit(index);
    }

    [MethodImpl(Jit.Inline)]
    public readonly short* PageOf(int tile)
    {
        var table = PageIndex;
        if (table == null) return null;

        var index = table[tile];
        return index < 0 ? null : (short*)(Store.Pages.Region + ((nuint)index << World.PageShift));
    }

    [MethodImpl(Jit.Inline)]
    public readonly PlaneCells CellsOf(int tile)
    {
        var set = SetOf(tile);
        return set == null ? default : Store.Cells(*set);
    }

    [MethodImpl(Jit.Hot)]
    public readonly TileSummary* SummaryOf(int tile)
    {
        var set = SetOf(tile);
        return set == null ? null : (TileSummary*)Store.Summaries.Unit(set->Summary);
    }
}

internal unsafe struct GridCtx
{
    public int Size;
    public float OriginX;
    public float OriginY;
    public float WorldSize;
    public int ScaleQ8;
    public int TilesPerSide;
    public int TileCount;
    public LayerData* Layers;
    public NativeBuffer<DepositRecord> Records;
    public int EpochFill;
}

internal struct TileRect
{
    public int X0;
    public int Y0;
    public int X1;
    public int Y1;
}

internal struct DepositRecord
{
    public byte Layer;
    public byte Stamp;
    public sbyte Gain;
    public byte Alive;
    public ushort Angle;
    public ushort Scale;
    public int Ax;
    public int Ay;
}

internal struct JournalEntry
{
    public int Slot;
    public float X;
    public float Y;
    public byte Stamp;
    public byte Layer;
    public byte Gain;
    public byte Alive;
    public ushort Angle;
    public ushort Scale;
    public uint Gen;
}

internal unsafe struct WorldCtx
{
    public const int MaxLayers = 32;

    public GridCtx* Grids;
    public int GridCount;
    public int LayerCount;
    public long FoldLimitI;
    public long FoldLimitQ40;
    public LayerRecipe* Recipes;
    public int DerivedCount;
    public bool EpochZeroUsed;
    public byte Recording;
    public SourceColumns Sources;
    public NativeBuffer<int> Changed;
    public NativeBuffer<JournalEntry> Pending;
    public NativeBuffer<JournalEntry> Journal;
    public NativeBuffer<ScheduleRecord> ScheduleJournal;
    public NativeBuffer<TimedEntry> TimedList;
    public NativeBuffer<int> TimedDue;
    public NativeBuffer<SweepMove> Moves;
    public NativeBuffer<int> MoveEnds;
    public int BulkFloor;
    public int Tick;
    public int MarkEpoch;
    public int RecordEpoch;
    public int RecordTick;
    public KernelCache Kernels;
    public StageTicks Stages;
    public StampVariant* Stamps;
    public int StampCount;
    public uint FlatLayers;
    public int Pieces;
    public SpreadState* Spread;
}

public static unsafe partial class World
{
    public const int MaxLayers = ValidationRules.MaxLayers;
    internal const int MaxWorlds = ValidationRules.MaxWorlds;
    internal const int MaxGrids = ValidationRules.MaxGrids;
    private const int MaxGain = ValidationRules.MaxGain;
    private const ushort UnitScale = 256;
    internal const int MaxSourceSlots = 1 << 24;
    internal const int Cells = TileBake.TileSize * TileBake.TileSize;
    internal const int PageBytes = Cells * sizeof(short);
    internal const int PageShift = 11;

    [MethodImpl(Jit.Inline)]
    internal static WorldCtx* GetContext(byte world)
    {
        fixed (GiRoot* root = &Runtime.Root) return GetContext(root, world);
    }
    [MethodImpl(Jit.Inline)]
    internal static WorldCtx* GetContext(GiRoot* root, byte world)
    {
        if (world >= root->WorldCount) return null;
        var w = root->Worlds + world;
        return w->Grids == null ? null : w;
    }

    [MethodImpl(Jit.Hot)]
    private static byte ReserveSlot()
    {
        for (var i = 0; i < Runtime.Root.WorldCount; i++)
            if (Runtime.Worlds[i].Grids == null)
                return (byte)i;

        if (Runtime.Root.WorldCount >= MaxWorlds) throw new InvalidOperationException("World limit reached.");

        return (byte)Runtime.Root.WorldCount++;
    }

    [MethodImpl(Jit.Hot)]
    public static byte New()
    {
        Runtime.Ensure();

        var id = ReserveSlot();
        Runtime.WorldRevisions[id]++;
        var w = Runtime.Worlds + id;
        w->Grids = (GridCtx*)NativeHeap.AllocZeroed((nuint)(MaxGrids * sizeof(GridCtx)));
        w->Recipes = (LayerRecipe*)NativeHeap.AllocZeroed((nuint)(MaxLayers * sizeof(LayerRecipe)));
        w->MarkEpoch = 1;
        return id;
    }

    [MethodImpl(Jit.Hot)]
    public static bool Free(byte world)
    {
        var w = GetContext(world);
        if (w == null) return false;

        for (var gi = 0; gi < w->GridCount; gi++) FreeGrid(w->Grids + gi, w->LayerCount);
        NativeHeap.Free(w->Grids);
        NativeHeap.Free(w->Recipes);
        if (w->Spread != null)
        {
            w->Spread->Release();
            w->Spread->Next.Free();
            NativeHeap.Free(w->Spread);
        }
        w->Sources.Release();
        w->Changed.Free();
        w->Pending.Free();
        w->Journal.Free();
        w->ScheduleJournal.Free();
        w->TimedList.Free();
        w->TimedDue.Free();
        w->Moves.Free();
        w->MoveEnds.Free();
        w->Kernels.Release();
        StampCatalog.Release(w);
        *w = default;
        Runtime.WorldRevisions[world]++;
        return true;
    }

    [MethodImpl(Jit.Hot)]
    public static int Revision(byte world)
    {
        return world < Runtime.Root.WorldCount ? Runtime.WorldRevisions[world] : 0;
    }

    [MethodImpl(Jit.Hot)]
    public static bool Teardown()
    {
        if (Runtime.Worlds == null) return true;

        for (var i = 0; i < Runtime.Root.WorldCount; i++)
            if (Runtime.Worlds[i].Grids != null)
                return false;

        Runtime.Release();
        Runtime.Root.WorldCount = 0;
        return true;
    }

    [MethodImpl(Jit.Hot)]
    public static bool TryGetSourceSpec(byte world, SourceId source, out SourceSpec spec)
    {
        spec = default;
        if (!TrySource(world, source, out _, out var s, out var i)) return false;

        spec = new SourceSpec(
            s->X[i],
            s->Y[i],
            s->Angle[i] * ((float)Math.PI * 2 / 65536),
            s->Scale[i] / 256f,
            (sbyte)s->Gain[i],
            s->Layer[i],
            s->Stamp[i]);
        return true;
    }

    [MethodImpl(Jit.Hot)]
    public static int CopyWorldIds(Span<byte> destination)
    {
        var count = 0;
        for (var i = 0; i < Runtime.Root.WorldCount; i++)
        {
            if ((Runtime.Worlds + i)->Grids == null) continue;
            if (count < destination.Length) destination[count] = (byte)i;
            count++;
        }

        return count;
    }

    [MethodImpl(Jit.Hot)]
    public static void ProcessAll()
    {
        for (var i = 0; i < Runtime.Root.WorldCount; i++)
            if ((Runtime.Worlds + i)->Grids != null)
                Process((byte)i);
    }

    [MethodImpl(Jit.Hot)]
    internal static int GridCount(byte world)
    {
        var w = GetContext(world);
        return w == null ? 0 : w->GridCount;
    }

    [MethodImpl(Jit.Hot)]
    internal static int CopyGridIds(byte world, Span<byte> destination)
    {
        var w = GetContext(world);
        if (w == null) return 0;

        var count = w->GridCount;
        for (var i = 0; i < count && i < destination.Length; i++) destination[i] = (byte)i;
        return count;
    }

    [MethodImpl(Jit.Hot)]
    internal static bool TryGetGridSpec(byte world, byte grid, out int power, out float x, out float y, out float size)
    {
        power = 0;
        x = 0f;
        y = 0f;
        size = 0f;
        var w = GetContext(world);
        if (w == null || grid >= w->GridCount) return false;

        var g = w->Grids + grid;
        for (var s = g->Size; s > 1; s >>= 1) power++;
        x = g->OriginX;
        y = g->OriginY;
        size = g->WorldSize;
        return true;
    }

    [MethodImpl(Jit.Hot)]
    internal static int LayerCount(byte world)
    {
        var w = GetContext(world);
        return w == null ? 0 : w->LayerCount;
    }

    [MethodImpl(Jit.Hot)]
    internal static int CopyLayerIds(byte world, Span<byte> destination)
    {
        var w = GetContext(world);
        if (w == null) return 0;

        var count = w->LayerCount;
        for (var i = 0; i < count && i < destination.Length; i++) destination[i] = (byte)i;
        return count;
    }

    [MethodImpl(Jit.Hot)]
    private static void FreeGrid(GridCtx* g, int layerCount)
    {
        for (var l = 0; l < layerCount; l++) FreeLayer(g->Layers + l);
        NativeHeap.Free(g->Layers);
        g->Records.Free();
    }

    [MethodImpl(Jit.Hot)]
    private static void FreeLayer(LayerData* ld)
    {
        ld->Sets.Reset();
        ld->Store.Reset();
        if (ld->Directory != null) NativeHeap.Free(ld->Directory);
        ld->Directory = null;
        ld->PageIndex = null;
        ld->LivePages = 0;
        NativeHeap.Free(ld->InDirty);
        NativeHeap.Free(ld->Epochs);
        NativeHeap.Free(ld->TileHashes);
        ld->TileHashes = null;
        ld->Hash = 0;
        if (ld->Hist != null)
        {
            ld->Hist->Release();
            NativeHeap.Free(ld->Hist);
            ld->Hist = null;
        }

        ld->Dirty.Free();
        ld->Changed.Free();
        ld->Stale.Free();
        ld->Rects.Free();
        ld->Max.Reset();
        ld->EpochTree.Reset();
        if (ld->Flat != null) NativeHeap.Free(ld->Flat);
        ld->Flat = null;
    }

    [MethodImpl(Jit.Hot)]
    private static bool SourcesFitOn(WorldCtx* w, int scaleQ8)
    {
        var s = &w->Sources;
        for (var i = 0; i < s->Count; i++)
            if (s->Alive[i] != 0 && !SourceFitsOn(w, s->Stamp[i], s->Scale[i], scaleQ8))
                return false;

        return SnapshotsFitOn(w, w->Pending, scaleQ8) && SnapshotsFitOn(w, w->Journal, scaleQ8);
    }

    [MethodImpl(Jit.Hot)]
    private static bool SnapshotsFitOn(WorldCtx* w, NativeBuffer<JournalEntry> entries, int scaleQ8)
    {
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries.Pointer + i;
            if (entry->Alive != 0 && !SourceFitsOn(w, entry->Stamp, entry->Scale, scaleQ8))
                return false;
        }

        return true;
    }

    [MethodImpl(Jit.Inline)]
    private static bool SourceFitsOn(WorldCtx* w, byte stamp, ushort scale, int scaleQ8)
    {
        var v = StampCatalog.Get(w, stamp);
        var sampling = ((long)scaleQ8 * scale) >> 8;
        return ValidationRules.IsFootprint((v->Width * sampling + 255) >> 8) &&
               ValidationRules.IsFootprint((v->Height * sampling + 255) >> 8);
    }

    [MethodImpl(Jit.Hot)]
    internal static byte AddGrid(byte world, int power, float x, float y, float size)
    {
        if (!ValidationRules.IsPower(power)) throw new ArgumentOutOfRangeException(nameof(power));
        if (!ValidationRules.IsGridSize(size)) throw new ArgumentOutOfRangeException(nameof(size));
        if (!ValidationRules.IsGridOrigin(x)) throw new ArgumentOutOfRangeException(nameof(x));
        if (!ValidationRules.IsGridOrigin(y)) throw new ArgumentOutOfRangeException(nameof(y));
        if (!ValidationRules.TryGridScaleQ8(power, size, out var scaleQ8))
            throw new ArgumentOutOfRangeException(nameof(size));

        var w = GetContext(world);
        if (w == null) throw new ArgumentOutOfRangeException(nameof(world));
        if (w->GridCount >= MaxGrids) throw new InvalidOperationException("Grid limit reached.");
        if (!SourcesFitOn(w, scaleQ8))
            throw new InvalidOperationException("A live or rewindable source's stamp would cover more cells on this grid than Place allows; use a coarser grid or remove the source, commit the removal and discard its checkpoint.");

        var id = (byte)w->GridCount++;
        var g = w->Grids + id;
        g->Size = 1 << power;
        g->OriginX = x;
        g->OriginY = y;
        g->WorldSize = size;
        g->ScaleQ8 = scaleQ8;
        g->TilesPerSide = g->Size >> TileBake.TileBits;
        g->TileCount = g->TilesPerSide * g->TilesPerSide;
        g->EpochFill = EpochFillAt(w->Tick, w->EpochZeroUsed);
        g->Layers = (LayerData*)NativeHeap.AllocZeroed((nuint)(MaxLayers * sizeof(LayerData)));
        for (var l = 0; l < WorldCtx.MaxLayers; l++)
        {
            g->Layers[l].Store.LimitI = w->FoldLimitI;
            g->Layers[l].Store.LimitQ40 = w->FoldLimitQ40;
        }

        for (var l = 0; l < w->LayerCount; l++)
            if (IsDerived(w, l))
                g->Layers[l].Derived = 1;
        g->Records.Resize(w->Sources.Slots);
        var s = &w->Sources;
        for (var i = 0; i < s->Count; i++)
        {
            if (s->Alive[i] == 0) continue;
            BeforeWrite(w, s, i);
            MarkChanged(w, s, i);
        }

        return id;
    }

    [MethodImpl(Jit.Hot)]
    internal static void ConfigureConvolveCost(byte world, byte layer, long cost)
    {
        var w = GetContext(world);
        if (w == null || layer >= w->LayerCount) return;

        for (var gi = 0; gi < w->GridCount; gi++) EnsureHist(w->Grids[gi].Layers + layer)->ConvolveCost = cost;
    }

    [MethodImpl(Jit.Hot)]
    internal static void DisableKernelInserts(byte world)
    {
        var w = GetContext(world);
        if (w != null) w->Kernels.InsertsDisabled = true;
    }

    [MethodImpl(Jit.Hot)]
    internal static void ConfigureBulkFloor(byte world, int moves)
    {
        var w = GetContext(world);
        if (w != null) w->BulkFloor = moves;
    }

    [MethodImpl(Jit.Hot)]
    internal static void ConfigureFoldLimits(byte world, long limitI, long limitQ40)
    {
        var w = GetContext(world);
        if (w == null) return;

        w->FoldLimitI = limitI;
        w->FoldLimitQ40 = limitQ40;
    }

    [MethodImpl(Jit.Hot)]
    internal static byte AddLayer(byte world, Layer.Precision precision, bool transient = false)
    {
        if (!ValidationRules.IsPhaseBits(precision.PhaseBits) || !ValidationRules.IsTurnBits(precision.TurnBits))
            throw new ArgumentOutOfRangeException(nameof(precision));
        var w = GetContext(world);
        if (w == null) throw new ArgumentOutOfRangeException(nameof(world));
        if (w->LayerCount >= MaxLayers) throw new InvalidOperationException("Layer limit reached.");
        var id = w->LayerCount++;
        w->Recipes[id] = new LayerRecipe
        {
            PhaseBits = precision.PhaseBits,
            TurnBits = precision.TurnBits,
            TurnMask = precision.TurnMask,
            AnchorMask = precision.AnchorMask,
            Reads = 1u << id,
            Transient = (byte)(transient ? 1 : 0)
        };
        return (byte)id;
    }

    [MethodImpl(Jit.Inline)]
    private static Layer.Precision LayerPrecision(WorldCtx* w, byte layer)
    {
        var r = w->Recipes + layer;
        return new Layer.Precision(r->PhaseBits, r->TurnBits);
    }

    [MethodImpl(Jit.Inline)]
    internal static bool PositionChanged(WorldCtx* w, byte layer, float oldX, float oldY, float newX, float newY)
    {
        var mask = w->Recipes[layer].AnchorMask;
        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            if (g->ScaleQ8 == 0) continue;
            var dx = TileBake.AnchorQ8(oldX, g->OriginX, g->ScaleQ8, mask) ^
                     TileBake.AnchorQ8(newX, g->OriginX, g->ScaleQ8, mask);
            var dy = TileBake.AnchorQ8(oldY, g->OriginY, g->ScaleQ8, mask) ^
                     TileBake.AnchorQ8(newY, g->OriginY, g->ScaleQ8, mask);
            if ((dx | dy) != 0) return true;
        }

        return false;
    }

    [MethodImpl(Jit.Inline)]
    private static bool AngleChanged(WorldCtx* w, byte layer, ushort oldAngle, ushort newAngle)
    {
        return w->GridCount > 0 && ((oldAngle ^ newAngle) & w->Recipes[layer].TurnMask) != 0;
    }

    [MethodImpl(Jit.Hot)]
    public static SourceId Place(byte world, byte layer, float x, float y, byte stamp, sbyte gain)
    {
        return Place(world, layer, x, y, stamp, gain, out _);
    }

    [MethodImpl(Jit.Hot)]
    public static SourceId Place(byte world, byte layer, float x, float y, byte stamp, sbyte gain,
        out WriteStatus status)
    {
        var id = default(SourceId);
        var w = GetContext(world);
        if (w == null || layer >= w->LayerCount || IsDerived(w, layer)) status = WriteStatus.InvalidLayer;
        else if (IsTransient(w, layer)) status = WriteStatus.WrongResidency;
        else if (!StampCatalog.Valid(w, stamp) || !FootprintFits(w, stamp, UnitScale)) status = WriteStatus.InvalidStamp;
        else if (!float.IsFinite(x) || !float.IsFinite(y)) status = WriteStatus.NonFinite;
        else
            status = PlaceSlot(w, layer, x, y, stamp, gain, UnitScale, out id) == SourceResultStatus.Applied
                ? WriteStatus.Applied
                : WriteStatus.CapacityReached;
        return id;
    }

    [MethodImpl(Jit.Hot)]
    public static WriteStatus Move(byte world, SourceId source, float x, float y)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y)) return WriteStatus.NonFinite;
        if (!TrySource(world, source, out var w, out var s, out var i)) return WriteStatus.StaleSource;

        WriteMove(w, s, i, x, y);
        return WriteStatus.Applied;
    }

    [MethodImpl(Jit.Hot)]
    public static WriteStatus SetGain(byte world, SourceId source, sbyte gain)
    {
        if (!TrySource(world, source, out var w, out var s, out var i)) return WriteStatus.StaleSource;

        WriteGain(w, s, i, gain);
        return WriteStatus.Applied;
    }

    [MethodImpl(Jit.Hot)]
    public static WriteStatus Turn(byte world, SourceId source, float angle)
    {
        if (!float.IsFinite(angle)) return WriteStatus.NonFinite;
        if (!TrySource(world, source, out var w, out var s, out var i)) return WriteStatus.StaleSource;

        WriteTurn(w, s, i, QuantizeAngle(angle));
        return WriteStatus.Applied;
    }

    [MethodImpl(Jit.Hot)]
    public static WriteStatus Scale(byte world, SourceId source, float scale)
    {
        if (!float.IsFinite(scale)) return WriteStatus.NonFinite;
        if (!TrySource(world, source, out var w, out var s, out var i)) return WriteStatus.StaleSource;

        var next = QuantizeScale(scale);
        if (!FootprintFits(w, s->Stamp[i], next)) return WriteStatus.CapacityReached;

        WriteScale(w, s, i, next);
        return WriteStatus.Applied;
    }

    [MethodImpl(Jit.Hot)]
    public static WriteStatus Remove(byte world, SourceId source)
    {
        if (!TrySource(world, source, out var w, out var s, out var i)) return WriteStatus.StaleSource;

        WriteRemove(w, s, i);
        return WriteStatus.Applied;
    }

    [MethodImpl(Jit.Hot)]
    public static void Clear(byte world)
    {
        var w = GetContext(world);
        if (w == null) return;
        Runtime.WorldRevisions[world]++;
        var s = &w->Sources;
        for (var i = 0; i < s->Count; i++)
        {
            s->Alive[i] = 0;
            s->TimedAt.Pointer[i] = 0;
        }

        s->Count = 0;
        s->Free.Clear();
        w->Changed.Resize(0);
        w->Pending.Resize(0);
        w->Journal.Resize(0);
        w->ScheduleJournal.Resize(0);
        w->TimedList.Resize(0);
        w->Recording = 0;
        w->Pieces = 0;
        if (w->Spread != null) w->Spread->Release();
        AdvanceMarkEpoch(w);

        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            g->Records.Span.Clear();
            for (var l = 0; l < w->LayerCount; l++)
            {
                var ld = g->Layers + l;
                var span = ld->Dirty.Span;
                foreach (var tile in span) ld->InDirty[tile] = 0;
                ld->Dirty.Resize(0);
                ld->Changed.Resize(0);
                ld->Stale.Resize(0);
                ResetHistogram(ld);
                ld->Rects.Resize(0);

                if (ld->Directory != null)
                    for (var tile = 0; tile < g->TileCount; tile++)
                    {
                        if (ld->Directory[tile] < 0) continue;

                        var published = TileBake.PageAny(ld->PageOf(tile));
                        DropPage(ld, tile);
                        if (published && ld->Epochs != null) StampEpoch(g, ld, tile, w->Tick + 1);
                    }

                ld->Max.Reset();
                ld->Hash = 0;
                if (ld->TileHashes != null) new Span<ulong>(ld->TileHashes, g->TileCount).Clear();
                if (ld->Flat != null) new Span<byte>(ld->Flat, (int)FlatBytes(g)).Clear();
            }
        }
    }

    [MethodImpl(Jit.Hot)]
    public static void Record(byte world)
    {
        var w = GetContext(world);
        if (w == null) return;
        w->RecordEpoch++;
        w->Journal.Resize(0);
        w->ScheduleJournal.Resize(0);
        w->RecordTick = w->Tick;
        w->Recording = 1;
        if (w->Spread != null) w->Spread->Record(w);
        var s = &w->Sources;
        var pending = w->Pending.Pointer;
        for (var i = 0; i < w->Pending.Length; i++)
        {
            s->HotStamp.Pointer[pending[i].Slot] = w->RecordEpoch;
            var n = w->Journal.Length;
            w->Journal.Resize(n + 1);
            w->Journal.Pointer[n] = pending[i];
        }
    }

    [MethodImpl(Jit.Hot)]
    public static void StopRecording(byte world)
    {
        var w = GetContext(world);
        if (w == null) return;
        w->Journal.Resize(0);
        w->ScheduleJournal.Resize(0);
        w->Recording = 0;
        if (w->Spread != null) w->Spread->Discard();
    }

    [MethodImpl(Jit.Hot)]
    public static void Rewind(byte world)
    {
        var w = GetContext(world);
        if (w == null) return;
        Runtime.WorldRevisions[world]++;
        var s = &w->Sources;
        var recording = w->Recording != 0;
        if (w->Spread != null) w->Spread->Rewind(recording);
        w->Recording = 0;

        var pending = w->Pending.Pointer;
        for (var i = w->Pending.Length - 1; i >= 0; i--) RestoreColumns(s, pending + i);

        var journal = w->Journal.Pointer;
        for (var j = w->Journal.Length - 1; j >= 0; j--)
        {
            var entry = journal + j;
            var slot = entry->Slot;
            if ((int)s->Mark[slot] != w->MarkEpoch)
            {
                SnapshotPending(w, s, slot);
                MarkChanged(w, s, slot);
            }

            RestoreColumns(s, entry);
        }

        w->Journal.Resize(0);
        PruneCancelledSlots(w, s);
        RestoreSchedules(w, s);
        if (recording) ShiftSchedules(s, w->Tick - w->RecordTick);
        RebuildTimed(w);

        s->Free.Clear();
        for (var i = 0; i < s->Count; i++)
            if (s->Alive[i] == 0 && s->GenFloor.Pointer[i] != uint.MaxValue)
                s->Free.Push(i);
    }

    [MethodImpl(Jit.Hot)]
    private static void PruneCancelledSlots(WorldCtx* w, SourceColumns* s)
    {
        var pending = w->Pending.Pointer;
        var changed = w->Changed.Pointer;
        var kept = 0;
        for (var i = 0; i < w->Pending.Length; i++)
        {
            var slot = pending[i].Slot;
            if (CanPrunePending(w, s, pending + i))
            {
                s->Mark[slot] = 0;
                continue;
            }

            if (kept != i)
            {
                pending[kept] = pending[i];
                changed[kept] = slot;
                s->Mark[slot] = ((long)kept << 32) | (uint)w->MarkEpoch;
            }

            kept++;
        }

        w->Pending.Resize(kept);
        w->Changed.Resize(kept);
    }

    [MethodImpl(Jit.Hot)]
    private static bool CanPrunePending(WorldCtx* w, SourceColumns* s, JournalEntry* pending)
    {
        var slot = pending->Slot;
        if (pending->Alive != s->Alive[slot]) return false;
        if (pending->Alive == 0) return true;

        var x = s->X[slot];
        var y = s->Y[slot];
        if (*(int*)&x != *(int*)&pending->X || *(int*)&y != *(int*)&pending->Y ||
            pending->Gen != s->Gen[slot] || pending->Stamp != s->Stamp[slot] ||
            pending->Layer != s->Layer[slot] || pending->Gain != s->Gain[slot] ||
            pending->Angle != s->Angle[slot] || pending->Scale != s->Scale[slot])
            return false;

        var entry = EntryOf(s, slot);
        var target = TargetOf(w, &entry);
        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            if (g->ScaleQ8 == 0) continue;
            var key = KeyOf(w, g, &entry, in target);
            if (!Same(RecordOf(g, slot), in key)) return false;
        }

        return true;
    }

    [MethodImpl(Jit.Hot)]
    private static void RestoreColumns(SourceColumns* s, JournalEntry* entry)
    {
        var slot = entry->Slot;
        s->X[slot] = entry->X;
        s->Y[slot] = entry->Y;
        s->Stamp[slot] = entry->Stamp;
        s->Layer[slot] = entry->Layer;
        s->Gain[slot] = entry->Gain;
        s->Angle[slot] = entry->Angle;
        s->Scale[slot] = entry->Scale;
        s->Alive[slot] = entry->Alive;
        if (entry->Alive != 0) s->Gen[slot] = entry->Gen;
    }

    [MethodImpl(Jit.Hot)]
    internal static bool UsesStamp(WorldCtx* w, byte stamp)
    {
        var s = &w->Sources;
        for (var i = 0; i < s->Count; i++)
            if (s->Alive[i] != 0 && s->Stamp[i] == stamp)
                return true;
        return References(w->Pending, stamp) || References(w->Journal, stamp) || HasPendingSplats(w, stamp);
    }

    [MethodImpl(Jit.Hot)]
    private static bool HasPendingSplats(WorldCtx* w, byte stamp)
    {
        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var layers = w->Grids[gi].Layers;
            for (var layer = 0; layer < w->LayerCount; layer++)
            {
                var hist = layers[layer].Hist;
                if (hist != null && hist->Classes != null && hist->Classes[stamp].Tiles.Length > 0) return true;
            }
        }

        return false;
    }

    [MethodImpl(Jit.Hot)]
    private static bool References(NativeBuffer<JournalEntry> entries, byte stamp)
    {
        for (var i = 0; i < entries.Length; i++)
            if (entries.Pointer[i].Stamp == stamp)
                return true;
        return false;
    }

    [MethodImpl(Jit.Hot)]
    private static bool TrySource(byte world, SourceId source, out WorldCtx* w, out SourceColumns* s, out int index)
    {
        w = GetContext(world);
        s = w == null ? null : &w->Sources;
        index = (int)source.Slot;
        return s != null && (uint)index < (uint)s->Count && s->Alive[index] != 0 && source.Generation == s->Gen[index];
    }

    [MethodImpl(Jit.Hot)]
    private static LayerData* EnsureDirty(GridCtx* g, byte layer)
    {
        var ld = g->Layers + layer;
        if (ld->InDirty == null)
            ld->InDirty = (int*)NativeHeap.AllocZeroed((nuint)g->TileCount * sizeof(int));
        return ld;
    }
    [MethodImpl(Jit.Hot)]
    private static LayerData* EnsureDirty(GiRoot* root, GridCtx* g, byte layer)
    {
        var ld = g->Layers + layer;
        if (ld->InDirty == null)
            ld->InDirty = (int*)NativeHeap.AllocZeroed(root, (nuint)g->TileCount * sizeof(int));
        return ld;
    }

    [MethodImpl(Jit.Hot)]
    private static void EnsureEpochs(GiRoot* root, GridCtx* g, LayerData* ld)
    {
        if (ld->Epochs != null) return;

        ld->Epochs = (int*)NativeHeap.AllocZeroed(root, (nuint)g->TileCount * sizeof(int));
        ld->EpochTree.Ensure(root, g->TilesPerSide);
        FillEpochs(g, ld);
    }

    [MethodImpl(Jit.Hot)]
    private static void EnsureDirectory(GiRoot* root, GridCtx* g, LayerData* ld)
    {
        if (ld->Directory != null) return;

        ld->Directory = (int*)NativeHeap.AllocZeroed(root, (nuint)g->TileCount * 2 * sizeof(int));
        new Span<int>(ld->Directory, g->TileCount * 2).Fill(-1);
        ld->PageIndex = ld->Directory + g->TileCount;
    }

    [MethodImpl(Jit.Hot)]
    private static TilePlanes* EnsureSet(GiRoot* root, GridCtx* g, LayerData* ld, int tile)
    {
        var set = ld->SetOf(tile);
        if (set != null) return set;

        EnsureDirectory(root, g, ld);
        var index = ld->Sets.Take(root, sizeof(TilePlanes));
        set = (TilePlanes*)ld->Sets.Unit(index);
        *set = ld->Derived != 0 ? ld->Store.TakeDerived(root) : ld->Store.Take(root);
        ld->Directory[tile] = index;
        ld->PageIndex[tile] = set->Page;
        ld->LivePages++;
        return set;
    }

    [MethodImpl(Jit.Hot)]
    private static void DropPage(GiRoot* root, LayerData* ld, int tile)
    {
        var index = ld->Directory[tile];
        if (index < 0) return;

        var set = (TilePlanes*)ld->Sets.Unit(index);
        ld->Store.Give(root, *set);
        ld->Sets.Give(root, index);
        ld->Directory[tile] = -1;
        ld->PageIndex[tile] = -1;
        ld->LivePages--;
    }

    [MethodImpl(Jit.Hot)]
    private static int DirtyIndex(GiRoot* root, GridCtx* g, LayerData* ld, int tile)
    {
        EnsureEpochs(root, g, ld);
        var index = ld->InDirty[tile];
        if (index != 0) return index - 1;

        var n = ld->Dirty.Length;
        ld->Dirty.Resize(root, n + 1);
        ld->Rects.Resize(root, n + 1);
        ld->Dirty.Pointer[n] = tile;
        ld->Rects.Pointer[n] = new TileRect
        {
            X0 = TileBake.TileSize,
            Y0 = TileBake.TileSize,
            X1 = 0,
            Y1 = 0
        };
        ld->InDirty[tile] = n + 1;
        return n;
    }

    [MethodImpl(Jit.Hot)]
    private static void MarkDirty(GiRoot* root, GridCtx* g, LayerData* ld, int tile)
    {
        DirtyIndex(root, g, ld, tile);
    }

    [MethodImpl(Jit.Hot)]
    private static void EnsureEpochs(GridCtx* g, LayerData* ld)
    {
        if (ld->Epochs != null) return;

        ld->Epochs = (int*)NativeHeap.AllocZeroed((nuint)g->TileCount * sizeof(int));
        ld->EpochTree.Ensure(g->TilesPerSide);
        FillEpochs(g, ld);
    }

    [MethodImpl(Jit.Hot)]
    private static void EnsureDirectory(GridCtx* g, LayerData* ld)
    {
        if (ld->Directory != null) return;

        ld->Directory = (int*)NativeHeap.AllocZeroed((nuint)g->TileCount * 2 * sizeof(int));
        new Span<int>(ld->Directory, g->TileCount * 2).Fill(-1);
        ld->PageIndex = ld->Directory + g->TileCount;
    }

    [MethodImpl(Jit.Hot)]
    private static TilePlanes* EnsureSet(GridCtx* g, LayerData* ld, int tile)
    {
        var set = ld->SetOf(tile);
        if (set != null) return set;

        EnsureDirectory(g, ld);
        var index = ld->Sets.Take(sizeof(TilePlanes));
        set = (TilePlanes*)ld->Sets.Unit(index);
        *set = ld->Derived != 0 ? ld->Store.TakeDerived() : ld->Store.Take();
        ld->Directory[tile] = index;
        ld->PageIndex[tile] = set->Page;
        ld->LivePages++;
        return set;
    }

    [MethodImpl(Jit.Hot)]
    private static void DropPage(LayerData* ld, int tile)
    {
        var index = ld->Directory[tile];
        if (index < 0) return;

        var set = (TilePlanes*)ld->Sets.Unit(index);
        ld->Store.Give(*set);
        ld->Sets.Give(index);
        ld->Directory[tile] = -1;
        ld->PageIndex[tile] = -1;
        ld->LivePages--;
    }

    [MethodImpl(Jit.Hot)]
    private static void MarkDirty(GridCtx* g, LayerData* ld, int tile)
    {
        EnsureEpochs(g, ld);
        var index = ld->InDirty[tile];
        if (index != 0) return;

        var n = ld->Dirty.Length;
        ld->Dirty.Resize(n + 1);
        ld->Rects.Resize(n + 1);
        ld->Dirty.Pointer[n] = tile;
        ld->Rects.Pointer[n] = new TileRect
        {
            X0 = TileBake.TileSize,
            Y0 = TileBake.TileSize,
            X1 = 0,
            Y1 = 0
        };
        ld->InDirty[tile] = n + 1;
    }

    [MethodImpl(Jit.Hot)]
    public static void Process(byte world)
    {
        fixed (GiRoot* root = &Runtime.Root) Process(root, world);
    }
    [MethodImpl(Jit.Hot)]
    internal static void Process(GiRoot* root, byte world)
    {
        var w = GetContext(root, world);
        if (w == null) return;
        OpenProcess(root, w);
        var stamp = ProcessStages.Mark(root);
        PublishDirty(root, w);
        ProcessStages.Measure(root, ref w->Stages.Apply, stamp);
        CloseProcess(root, w);
    }

    [MethodImpl(Jit.Inline)]
    private static void OpenProcess(GiRoot* root, WorldCtx* w)
    {
        w->Tick++;
        if ((w->Tick & (EpochSweepPeriod - 1)) == 0)
        {
            if (w->Tick == 0) w->EpochZeroUsed = true;
            SlideEpochWindow(w, w->Tick, false);
        }
        w->Kernels.BeginFrame();
        if (w->TimedList.Length != 0) SweepTimed(root, w);
        var stamp = ProcessStages.Mark(root);
        SweepChanged(root, w);
        AdvanceMarkEpoch(w);
        w->Pending.Resize(root, 0);
        ProcessStages.Measure(root, ref w->Stages.Prepare, stamp);
    }

    [MethodImpl(Jit.Inline)]
    private static void CloseProcess(GiRoot* root, WorldCtx* w)
    {
        if (w->DerivedCount != 0) Derive(root, w);
        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            for (var l = 0; l < w->LayerCount; l++)
            {
                var ld = g->Layers + l;
                var dirty = ld->Dirty.Pointer;
                SortSlots(dirty, ld->Dirty.Length);
                for (var i = 0; i < ld->Dirty.Length; i++) StampEpoch(root, g, ld, dirty[i], w->Tick);
                if ((w->FlatLayers & (1u << l)) != 0) MirrorTiles(root, g, ld, dirty, ld->Dirty.Length);
                var changed = ld->Dirty;
                ld->Dirty = ld->Changed;
                ld->Dirty.Resize(root, 0);
                ld->Changed = changed;
            }
        }
    }

    [MethodImpl(Jit.Hot)]
    private static void EnsureSourceCapacity(SourceColumns* s, WorldCtx* w, int required)
    {
        fixed (GiRoot* root = &Runtime.Root) EnsureSourceCapacity(root, s, w, required);
    }

    [MethodImpl(Jit.Hot)]
    private static void EnsureSourceCapacity(GiRoot* root, SourceColumns* s, WorldCtx* w, int required)
    {
        if (required <= s->Slots) return;
        s->Reserve(root, required);
        var capacity = s->Slots;
        s->HotStamp.Resize(root, capacity);
        s->SchedStamp.Resize(root, capacity);
        s->Timed.Resize(root, capacity);
        s->FadeFrom.Resize(root, capacity);
        s->FadeTo.Resize(root, capacity);
        s->FadeStart.Resize(root, capacity);
        s->FadeTicks.Resize(root, capacity);
        s->ExpireAt.Resize(root, capacity);
        s->TimedAt.Resize(root, capacity);
        s->GenFloor.Resize(root, capacity);
        s->Free.Reserve(root, capacity);
        for (var gi = 0; gi < w->GridCount; gi++)
            if (w->Grids[gi].Records.Length < capacity)
                w->Grids[gi].Records.Resize(root, capacity);
    }

    [MethodImpl(Jit.Inline)]
    public static short Query(byte world, byte grid, byte layer, int x, int y)
    {
        fixed (GiRoot* root = &Runtime.Root) return Query(root, world, grid, layer, x, y);
    }
    [MethodImpl(Jit.Inline)]
    internal static short Query(GiRoot* root, byte world, byte grid, byte layer, int x, int y)
    {
        var w = GetContext(root, world);
        if (w == null || grid >= w->GridCount || layer >= w->LayerCount) return 0;
        var g = w->Grids + grid;
        if ((uint)x >= (uint)g->Size || (uint)y >= (uint)g->Size) return 0;
        return ReadCell(g, layer, x, y);
    }

    [MethodImpl(Jit.Inline)]
    private static short ReadCell(GridCtx* g, byte layer, int x, int y)
    {
        var page = g->Layers[layer].PageOf((y >> TileBake.TileBits) * g->TilesPerSide + (x >> TileBake.TileBits));
        if (page == null) return 0;
        return page[(y & (TileBake.TileSize - 1)) * TileBake.TileSize + (x & (TileBake.TileSize - 1))];
    }

    [MethodImpl(Jit.Hot)]
    public static long Query(byte world, byte grid, byte layer, int x, int y, int width, int height)
    {
        var w = GetContext(world);
        if (w == null || grid >= w->GridCount || layer >= w->LayerCount || width <= 0 || height <= 0) return 0;

        var g = w->Grids + grid;
        var x1 = (int)Math.Min((long)x + width, g->Size);
        var y1 = (int)Math.Min((long)y + height, g->Size);
        var x0 = Math.Max(x, 0);
        var y0 = Math.Max(y, 0);
        if (x1 <= x0 || y1 <= y0) return 0;

        var ld = g->Layers + layer;
        if (ld->LivePages == 0) return 0;
        var tps = g->TilesPerSide;
        var sum = 0L;
        if (x0 == 0 && y0 == 0 && x1 == g->Size && y1 == g->Size)
        {
            var directory = ld->Directory;
            for (var tile = 0; tile < g->TileCount; tile++)
            {
                var index = directory[tile];
                if (index < 0) continue;
                sum += ld->SummaryOf(tile)->Sum;
            }

            return sum;
        }

        for (var ty = y0 >> TileBake.TileBits; ty <= (y1 - 1) >> TileBake.TileBits; ty++)
        for (var tx = x0 >> TileBake.TileBits; tx <= (x1 - 1) >> TileBake.TileBits; tx++)
        {
            var page = ld->PageOf(ty * tps + tx);
            if (page == null) continue;

            var lx0 = Math.Max(x0 - tx * TileBake.TileSize, 0);
            var ly0 = Math.Max(y0 - ty * TileBake.TileSize, 0);
            var lx1 = Math.Min(x1 - tx * TileBake.TileSize, TileBake.TileSize);
            var ly1 = Math.Min(y1 - ty * TileBake.TileSize, TileBake.TileSize);
            if (lx0 == 0 && ly0 == 0 && lx1 == TileBake.TileSize && ly1 == TileBake.TileSize)
            {
                sum += ld->SummaryOf(ty * tps + tx)->Sum;
            }
            else if (lx0 == 0 && lx1 == TileBake.TileSize && ld->Derived == 0)
            {
                var rowSums = ld->SummaryOf(ty * tps + tx)->RowSums;
                for (var ly = ly0; ly < ly1; ly++) sum += rowSums[ly];
            }
            else
            {
                sum += PartialSum(page, lx0, ly0, lx1, ly1);
            }
        }

        return sum;
    }

    [MethodImpl(Jit.Hot)]
    private static long PartialSum(short* page, int lx0, int ly0, int lx1, int ly1)
    {
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated)
        {
            var acc = Vector256<int>.Zero;
            var acc128 = Vector128<int>.Zero;
            var tail = 0;
            for (var ly = ly0; ly < ly1; ly++)
            {
                var row = page + ly * TileBake.TileSize + lx0;
                var count = lx1 - lx0;
                var i = 0;
                for (; i + 16 <= count; i += 16)
                {
                    var widened = Vector256.Widen(Vector256.Load(row + i));
                    acc += widened.Item1 + widened.Item2;
                }

                for (; i + 8 <= count; i += 8)
                {
                    var widened = Vector128.Widen(Vector128.Load(row + i));
                    acc128 += widened.Item1 + widened.Item2;
                }

                for (; i < count; i++) tail += row[i];
            }

            var lanes = acc.GetLower() + acc.GetUpper() + acc128;
            return (long)lanes[0] + lanes[1] + lanes[2] + lanes[3] + tail;
        }

        if (Vector128.IsHardwareAccelerated)
        {
            var acc = Vector128<int>.Zero;
            var tail = 0;
            for (var ly = ly0; ly < ly1; ly++)
            {
                var row = page + ly * TileBake.TileSize + lx0;
                var count = lx1 - lx0;
                var i = 0;
                for (; i + 8 <= count; i += 8)
                {
                    var widened = Vector128.Widen(LoadShorts(row + i));
                    acc += widened.Item1 + widened.Item2;
                }

                for (; i < count; i++) tail += row[i];
            }

            return (long)(acc[0] + acc[1] + acc[2] + acc[3]) + tail;
        }
#endif
        var sum = 0;
        for (var ly = ly0; ly < ly1; ly++)
        {
            var row = page + ly * TileBake.TileSize + lx0;
            for (var lx = 0; lx < lx1 - lx0; lx++) sum += row[lx];
        }

        return sum;
    }

    [MethodImpl(Jit.Hot)]
    public static void QueryRegion(
        byte world, byte grid, byte layer, int x, int y, int width, int height, short* destination)
    {
        if (width <= 0 || height <= 0 || destination == null) return;
        var w = GetContext(world);
        if (w == null || grid >= w->GridCount || layer >= w->LayerCount)
        {
            for (var r = 0; r < height; r++) FillRun(destination + (long)r * width, width);
            return;
        }

        var g = w->Grids + grid;
        var ld = g->Layers + layer;
        var tps = g->TilesPerSide;
        const int mask = TileBake.TileSize - 1;

        var row = 0;
        while (row < height)
        {
            var cy = y + row;
            if ((uint)cy >= (uint)g->Size)
            {
                var outside = cy < 0 ? (int)Math.Min(-(long)cy, height - row) : height - row;
                for (var r = 0; r < outside; r++) FillRun(destination + (long)(row + r) * width, width);
                row += outside;
                continue;
            }

            var ty = cy >> TileBake.TileBits;
            var band = Math.Min(((ty + 1) << TileBake.TileBits) - cy, height - row);
            var cx = x;
            var col = 0;
            while (col < width)
            {
                int run;
                short* page = null;
                if (cx < 0)
                {
                    run = (int)Math.Min(-(long)cx, width - col);
                }
                else if (cx >= g->Size)
                {
                    run = width - col;
                }
                else
                {
                    run = Math.Min((((cx >> TileBake.TileBits) + 1) << TileBake.TileBits) - cx, width - col);
                    page = ld->PageOf(ty * tps + (cx >> TileBake.TileBits));
                }

                for (var r = 0; r < band; r++)
                {
                    var dst = destination + (long)(row + r) * width + col;
                    if (page != null) CopyRun(dst, page + ((cy + r) & mask) * TileBake.TileSize + (cx & mask), run);
                    else FillRun(dst, run);
                }

                cx += run;
                col += run;
            }

            row += band;
        }
    }

    [MethodImpl(Jit.Inline)]
    private static void CopyRun(short* destination, short* source, int count)
    {
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated)
        {
            var i = 0;
            for (; i + 16 <= count; i += 16) Vector256.Load(source + i).Store(destination + i);
            for (; i < count; i++) destination[i] = source[i];
            return;
        }

        if (Vector128.IsHardwareAccelerated)
        {
            var i = 0;
            for (; i + 8 <= count; i += 8) StoreShorts(destination + i, LoadShorts(source + i));
            for (; i < count; i++) destination[i] = source[i];
            return;
        }
#endif
        for (var i = 0; i < count; i++) destination[i] = source[i];
    }

    [MethodImpl(Jit.Inline)]
    private static void FillRun(short* destination, int count)
    {
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated)
        {
            var i = 0;
            for (; i <= count - 16; i += 16) Vector256<short>.Zero.Store(destination + i);
            for (; i < count; i++) destination[i] = 0;
            return;
        }

        if (Vector128.IsHardwareAccelerated)
        {
            var i = 0;
            for (; i <= count - 8; i += 8) StoreShorts(destination + i, Vector128<short>.Zero);
            for (; i < count; i++) destination[i] = 0;
            return;
        }
#endif
        for (var i = 0; i < count; i++) destination[i] = 0;
    }

    [MethodImpl(Jit.Hot)]
    public static short QueryAt(byte world, byte grid, byte layer, float x, float y)
    {
        var w = GetContext(world);
        if (w == null || grid >= w->GridCount || layer >= w->LayerCount) return 0;

        var g = w->Grids + grid;
        var qx = (x - g->OriginX) * g->ScaleQ8;
        var qy = (y - g->OriginY) * g->ScaleQ8;
        var limit = (float)(g->Size << 8);
        if (!(qx >= 0f && qx < limit && qy >= 0f && qy < limit)) return 0;
#if NET && ENABLE_CORECLR && !GI_HOSTED
        return ReadCell(g, layer, float.ConvertToIntegerNative<int>(qx) >> 8, float.ConvertToIntegerNative<int>(qy) >> 8);
#else
        return ReadCell(g, layer, (int)qx >> 8, (int)qy >> 8);
#endif
    }

    [MethodImpl(Jit.Hot)]
    public static short QueryMax(byte world, byte grid, byte layer, out int x, out int y)
    {
        x = 0;
        y = 0;
        var w = GetContext(world);
        if (w == null || grid >= w->GridCount || layer >= w->LayerCount) return 0;

        var g = w->Grids + grid;
        var ld = g->Layers + layer;
        return MaxQueries.Best(ld->Max, g->TilesPerSide, ld, out x, out y);
    }

    [MethodImpl(Jit.Hot)]
    public static short QueryMax(byte world, byte grid, byte layer,
        int x, int y, int width, int height, out int bestX, out int bestY)
    {
        bestX = 0;
        bestY = 0;
        var w = GetContext(world);
        if (w == null || grid >= w->GridCount || layer >= w->LayerCount) return 0;

        var g = w->Grids + grid;
        var x0 = Math.Max(x, 0);
        var y0 = Math.Max(y, 0);
        var x1 = Math.Min((long)x + width, g->Size);
        var y1 = Math.Min((long)y + height, g->Size);
        if (x1 <= x0 || y1 <= y0) return 0;

        var ld = g->Layers + layer;
        return MaxQueries.Best(ld->Max, g->TilesPerSide, ld, x0, y0, (int)x1, (int)y1, out bestX, out bestY);
    }

    [MethodImpl(Jit.Hot)]
    public static void QueryGradient(byte world, byte grid, byte layer, float x, float y, out int gx, out int gy)
    {
        gx = 0;
        gy = 0;
        var w = GetContext(world);
        if (w == null || grid >= w->GridCount || layer >= w->LayerCount) return;

        var g = w->Grids + grid;
        var cx = (int)(CellQ8(x, g->OriginX, g->ScaleQ8) >> 8);
        var cy = (int)(CellQ8(y, g->OriginY, g->ScaleQ8) >> 8);
        gx = Query(world, grid, layer, cx + 1, cy) - Query(world, grid, layer, cx - 1, cy);
        gy = Query(world, grid, layer, cx, cy + 1) - Query(world, grid, layer, cx, cy - 1);
    }

    [MethodImpl(Jit.Hot)]
    public static int ChangedTiles(byte world, byte grid, byte layer, int since, int* destination)
    {
        var w = GetContext(world);
        if (w == null || grid >= w->GridCount || layer >= w->LayerCount) return 0;

        var g = w->Grids + grid;
        var epochs = g->Layers[layer].Epochs;
        if (epochs == null) return 0;

        return CollectNewer(g, g->Layers + layer, since, destination);
    }

    [MethodImpl(Jit.Hot)]
    public static int ChangedTiles(byte world, byte grid, byte layer, int* destination)
    {
        var w = GetContext(world);
        if (w == null || grid >= w->GridCount || layer >= w->LayerCount) return 0;

        var changed = w->Grids[grid].Layers[layer].Changed;
        var count = changed.Length;
        if (destination != null && count > 0)
            Buffer.MemoryCopy(changed.Pointer, destination, (long)count * sizeof(int), (long)count * sizeof(int));
        return count;
    }

    public readonly struct SourceId : IEquatable<SourceId>
    {
        public readonly uint Slot;
        public readonly uint Generation;

        [MethodImpl(Jit.Hot)]
        public SourceId(uint slot, uint generation)
        {
            Slot = slot;
            Generation = generation;
        }

        [MethodImpl(Jit.Hot)]
        public bool Equals(SourceId other)
        {
            return Slot == other.Slot && Generation == other.Generation;
        }

        [MethodImpl(Jit.Hot)]
        public override bool Equals(object? obj)
        {
            return obj is SourceId other && Equals(other);
        }

        [MethodImpl(Jit.Hot)]
        public override int GetHashCode()
        {
            return (int)((Slot * 31u) ^ Generation);
        }

        [MethodImpl(Jit.Hot)]
        public override string ToString()
        {
            return "slot " + Slot.ToString(CultureInfo.InvariantCulture) +
                   " generation " + Generation.ToString(CultureInfo.InvariantCulture);
        }

        [MethodImpl(Jit.Hot)]
        public static bool operator ==(SourceId left, SourceId right)
        {
            return left.Equals(right);
        }

        [MethodImpl(Jit.Hot)]
        public static bool operator !=(SourceId left, SourceId right)
        {
            return !left.Equals(right);
        }
    }

    public readonly struct SourceSpec
    {
        public readonly float X;
        public readonly float Y;
        public readonly float HeadingRadians;
        public readonly float Scale;
        public readonly sbyte Gain;
        public readonly byte Layer;
        public readonly byte Stamp;

        [MethodImpl(Jit.Hot)]
        internal SourceSpec(float x, float y, float headingRadians, float scale, sbyte gain, byte layer, byte stamp)
        {
            X = x;
            Y = y;
            HeadingRadians = headingRadians;
            Scale = scale;
            Gain = gain;
            Layer = layer;
            Stamp = stamp;
        }
    }

#if NET && ENABLE_CORECLR
    [MethodImpl(Jit.Inline)]
    private static Vector128<short> LoadShorts(short* p)
    {
        return Vector128.Load(p);
    }

    [MethodImpl(Jit.Inline)]
    private static void StoreShorts(short* p, Vector128<short> v)
    {
        v.Store(p);
    }
#endif
}
