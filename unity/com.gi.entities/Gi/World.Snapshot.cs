using System.Runtime.CompilerServices;
using System.Buffers.Binary;

namespace Gi;

internal unsafe ref struct SnapshotWriter
{
    private readonly Span<byte> _buffer;

    [MethodImpl(Jit.Hot)]
    public SnapshotWriter(Span<byte> buffer)
    {
        _buffer = buffer;
        Written = 0;
    }

    private int Written { get; set; }

    [MethodImpl(Jit.Hot)]
    public void U32(uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(_buffer.Slice(Written, 4), value);
        Written += 4;
    }

    [MethodImpl(Jit.Hot)]
    public void U64(ulong value)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(_buffer.Slice(Written, 8), value);
        Written += 8;
    }

    [MethodImpl(Jit.Hot)]
    public void U16(ushort value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(_buffer.Slice(Written, 2), value);
        Written += 2;
    }

    [MethodImpl(Jit.Hot)]
    public void I16(short value)
    {
        BinaryPrimitives.WriteInt16LittleEndian(_buffer.Slice(Written, 2), value);
        Written += 2;
    }

    [MethodImpl(Jit.Hot)]
    public void I32(int value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(_buffer.Slice(Written, 4), value);
        Written += 4;
    }

    [MethodImpl(Jit.Hot)]
    public void I64(long value)
    {
        BinaryPrimitives.WriteInt64LittleEndian(_buffer.Slice(Written, 8), value);
        Written += 8;
    }

    [MethodImpl(Jit.Hot)]
    public void F32(float value)
    {
        var bits = *(int*)&value;
        I32(bits);
    }

    [MethodImpl(Jit.Hot)]
    public void Byte(byte value)
    {
        _buffer[Written] = value;
        Written++;
    }

    [MethodImpl(Jit.Hot)]
    public void I8(sbyte value)
    {
        _buffer[Written] = *(byte*)&value;
        Written++;
    }

    [MethodImpl(Jit.Hot)]
    public void Copy(byte* source, int bytes)
    {
        new Span<byte>(source, bytes).CopyTo(_buffer.Slice(Written, bytes));
        Written += bytes;
    }
}

internal unsafe ref struct SnapshotReader
{
    private readonly ReadOnlySpan<byte> _buffer;
    private int _cursor;

    [MethodImpl(Jit.Hot)]
    public SnapshotReader(ReadOnlySpan<byte> buffer)
    {
        _buffer = buffer;
        _cursor = 0;
    }

    public readonly bool AtEnd => _cursor == _buffer.Length;

    public readonly int Position => _cursor;

    [MethodImpl(Jit.Hot)]
    public SnapshotReader From(int position)
    {
        var clone = this;
        clone._cursor = position;
        return clone;
    }

    private readonly int Remaining => _buffer.Length - _cursor;

    [MethodImpl(Jit.Hot)]
    public bool U32(out uint value)
    {
        value = 0;
        if (Remaining < 4) return false;
        value = BinaryPrimitives.ReadUInt32LittleEndian(_buffer.Slice(_cursor, 4));
        _cursor += 4;
        return true;
    }

    [MethodImpl(Jit.Hot)]
    public bool U64(out ulong value)
    {
        value = 0;
        if (Remaining < 8) return false;
        value = BinaryPrimitives.ReadUInt64LittleEndian(_buffer.Slice(_cursor, 8));
        _cursor += 8;
        return true;
    }

    [MethodImpl(Jit.Hot)]
    public bool U16(out ushort value)
    {
        value = 0;
        if (Remaining < 2) return false;
        value = BinaryPrimitives.ReadUInt16LittleEndian(_buffer.Slice(_cursor, 2));
        _cursor += 2;
        return true;
    }

    [MethodImpl(Jit.Hot)]
    public bool I16(out short value)
    {
        value = 0;
        if (Remaining < 2) return false;
        value = BinaryPrimitives.ReadInt16LittleEndian(_buffer.Slice(_cursor, 2));
        _cursor += 2;
        return true;
    }

    [MethodImpl(Jit.Hot)]
    public bool I32(out int value)
    {
        value = 0;
        if (Remaining < 4) return false;
        value = BinaryPrimitives.ReadInt32LittleEndian(_buffer.Slice(_cursor, 4));
        _cursor += 4;
        return true;
    }

    [MethodImpl(Jit.Hot)]
    public bool I64(out long value)
    {
        value = 0;
        if (Remaining < 8) return false;
        value = BinaryPrimitives.ReadInt64LittleEndian(_buffer.Slice(_cursor, 8));
        _cursor += 8;
        return true;
    }

    [MethodImpl(Jit.Hot)]
    public bool F32(out float value)
    {
        value = 0f;
        if (!I32(out var bits)) return false;
        value = *(float*)&bits;
        return true;
    }

    [MethodImpl(Jit.Hot)]
    public bool Byte(out byte value)
    {
        value = 0;
        if (Remaining < 1) return false;
        value = _buffer[_cursor];
        _cursor++;
        return true;
    }

    [MethodImpl(Jit.Hot)]
    public bool I8(out sbyte value)
    {
        value = 0;
        if (!Byte(out var raw)) return false;
        value = *(sbyte*)&raw;
        return true;
    }

    [MethodImpl(Jit.Hot)]
    public bool Skip(int bytes)
    {
        if (Remaining < bytes) return false;
        _cursor += bytes;
        return true;
    }

    [MethodImpl(Jit.Hot)]
    public bool Slice(int bytes, out ReadOnlySpan<byte> slice)
    {
        slice = default;
        if (Remaining < bytes) return false;
        slice = _buffer.Slice(_cursor, bytes);
        _cursor += bytes;
        return true;
    }

    [MethodImpl(Jit.Hot)]
    public bool Copy(byte* destination, int bytes)
    {
        if (Remaining < bytes) return false;
        _buffer.Slice(_cursor, bytes).CopyTo(new Span<byte>(destination, bytes));
        _cursor += bytes;
        return true;
    }
}

public static unsafe partial class World
{
    private const uint SnapshotMagic = 0x4E534947u;
    private const ushort SnapshotLegacyVersion = 4;
    private const ushort SnapshotEpochVersion = 5;
    private const ushort SnapshotBoxVersion = 6;
    private const ushort SnapshotBoxEpochVersion = 7;
    private const int SnapshotHeaderBytes = 32;
    private const int SnapshotRecipeBytes = 32;
    private const int SnapshotFlowBytes = 8;
    private const int SnapshotGridBytes = 13;
    private const int SnapshotStampBytes = 19;
    private const int SnapshotSlotBytes = 35;
    private const int SnapshotRecordBytes = 16;
    private const int SnapshotTileBytes = 30;

    private const byte SnapshotHasI = 1 << 0;
    private const byte SnapshotHasT = 1 << 1;
    private const byte SnapshotHasB = 1 << 2;
    private const byte SnapshotHasCarryI = 1 << 3;
    private const byte SnapshotHasHighT = 1 << 4;
    private const byte SnapshotHasLowT = 1 << 5;
    private const byte SnapshotHasHighB = 1 << 6;
    private const byte SnapshotHasLowB = 1 << 7;

    private const byte SnapshotEpochsAllocated = 1;
    private const byte SnapshotEpochZeroUsed = 1;

    [MethodImpl(Jit.Hot)]
    public static int SnapshotSize(byte world)
    {
        var w = GetContext(world);
        if (!SnapshotQuiescent(w)) return 0;

        var epochBaseline = EpochFillAt(w->Tick, w->EpochZeroUsed);
        var size = (long)SnapshotHeaderBytes + (epochBaseline != 0 ? 1 : 0);
        size += (long)SnapshotRecipeBytes * w->LayerCount;
        for (var l = 0; l < w->LayerCount; l++)
            if (w->Recipes[l].Op == LayerOp.Spread)
                size += SnapshotFlowBytes;
        size += (long)SnapshotGridBytes * w->GridCount;
        size += 1 + SnapshotCatalogBytes(w);
        var s = &w->Sources;
        size += 4 + (long)SnapshotSlotBytes * s->Count;
        size += 4 + 4L * s->Issued + 4 + 4L * s->Free.Waiting;
        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            size += 4 + (long)SnapshotRecordBytes * s->Count;
            for (var l = 0; l < w->LayerCount; l++) size += SnapshotLayerBytes(g, l, epochBaseline);
        }

        return size > int.MaxValue ? 0 : (int)size;
    }

    [MethodImpl(Jit.Hot)]
    public static bool TrySnapshot(byte world, Span<byte> destination, out int written)
    {
        written = 0;
        var size = SnapshotSize(world);
        if (size == 0 || destination.Length < size) return false;

        WriteSnapshot(GetContext(world), destination);
        written = size;
        return true;
    }

    [MethodImpl(Jit.Hot)]
    public static bool TryRestore(byte world, ReadOnlySpan<byte> data)
    {
        var w = GetContext(world);
        if (w == null) return false;
        if (w->GridCount != 0 || w->LayerCount != 0 || w->Sources.Chunks != 0 || w->Recording != 0) return false;
        if (!SnapshotValidates(w, data)) return false;

        RestoreApply(world, w, data);
        Runtime.WorldRevisions[world]++;
        return true;
    }

    [MethodImpl(Jit.Hot)]
    private static bool SnapshotQuiescent(WorldCtx* w)
    {
        if (w == null || w->Pending.Length != 0 || w->Changed.Length != 0 || w->Recording != 0) return false;
        if (w->Spread != null && w->Spread->Rewinding) return false;
        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            for (var l = 0; l < w->LayerCount; l++)
            {
                var ld = g->Layers + l;
                if (ld->Dirty.Length != 0) return false;
                var hist = ld->Hist;
                if (hist != null && (hist->Total != 0 || hist->Active.Length != 0)) return false;
            }
        }

        return true;
    }

    [MethodImpl(Jit.Hot)]
    private static long SnapshotCatalogBytes(WorldCtx* w)
    {
        var bytes = 0L;
        for (var id = 1; id < w->StampCount; id++)
        {
            var v = w->Stamps + id;
            if (v->Live == 0) continue;
            bytes += SnapshotStampBytes;
            if (v->Kind == StampKind.Raster) bytes += (long)v->Width * v->Height;
        }

        return bytes;
    }

    [MethodImpl(Jit.Hot)]
    private static void WriteSnapshotCatalog(WorldCtx* w, ref SnapshotWriter writer)
    {
        var count = 0;
        for (var id = 1; id < w->StampCount; id++)
            if (w->Stamps[id].Live != 0)
                count++;

        writer.Byte((byte)count);
        for (var id = 1; id < w->StampCount; id++)
        {
            var v = w->Stamps + id;
            if (v->Live == 0) continue;
            writer.Byte((byte)id);
            writer.Byte((byte)v->Kind);
            writer.U16((ushort)v->Width);
            writer.U16((ushort)v->Height);
            writer.I8(v->Constant);
            writer.I32(v->Arc);
            writer.U64(StampCatalog.Fingerprint(w, (byte)id));
            if (v->Kind != StampKind.Raster) continue;
            for (var y = 0; y < v->Height; y++) writer.Copy((byte*)(v->Data + (long)y * v->Pitch), v->Width);
        }
    }

    [MethodImpl(Jit.Hot)]
    private static bool SnapshotCatalogValidates(WorldCtx* w, ref SnapshotReader reader, byte* usage, (ushort Width, ushort Height)* boxes)
    {
        new Span<byte>(usage, StampCatalog.MaxStamps).Clear();
        if (!reader.Byte(out var count)) return false;
        for (var i = 0; i < count; i++)
        {
            if (!reader.Byte(out var id) || id == 0 || usage[id] != 0) return false;
            if (!reader.Byte(out var kind) || kind > (byte)StampKind.Dome) return false;
            if (!reader.U16(out var width) || !reader.U16(out var height)) return false;
            if (!reader.I8(out var value) || !reader.I32(out var arc) || !reader.U64(out var fingerprint)) return false;
            if (!SnapshotStampValidates(ref reader, (StampKind)kind, width, height, value, arc, fingerprint)) return false;
            if (StampCatalog.Valid(w, id) && StampCatalog.Fingerprint(w, id) != fingerprint) return false;
            boxes[id] = (StampKind)kind == StampKind.ConstantRectangle && value != 0 ? (width, height) : default;
            usage[id] = 1;
        }

        return true;
    }

    [MethodImpl(Jit.Hot)]
    private static bool SnapshotStampValidates(ref SnapshotReader reader, StampKind kind, int width, int height, sbyte value, int arc,
        ulong fingerprint)
    {
        if (kind != StampKind.Raster)
            return StampCatalog.Producible(kind, width, height, value, arc, null) &&
                   StampCatalog.Fingerprint(kind, width, height, value, arc, null) == fingerprint;

        if (!ValidationRules.IsAxis(width) || !ValidationRules.IsAxis(height)) return false;
        if (!reader.Slice(width * height, out var samples)) return false;
        fixed (byte* p = samples)
        {
            return StampCatalog.Producible(kind, width, height, value, arc, (sbyte*)p) &&
                   StampCatalog.Fingerprint(kind, width, height, value, arc, (sbyte*)p) == fingerprint;
        }
    }

    [MethodImpl(Jit.Hot)]
    private static void RestoreCatalog(WorldCtx* w, ref SnapshotReader reader)
    {
        reader.Byte(out var count);
        for (var i = 0; i < count; i++)
        {
            reader.Byte(out var id);
            reader.Byte(out var kind);
            reader.U16(out var width);
            reader.U16(out var height);
            reader.I8(out var value);
            reader.I32(out var arc);
            reader.U64(out _);
            ReadOnlySpan<byte> samples = default;
            if ((StampKind)kind == StampKind.Raster) reader.Slice(width * height, out samples);
            if (StampCatalog.Valid(w, id)) continue;
            fixed (byte* p = samples)
            {
                StampCatalog.Rebuild(w, id, (StampKind)kind, width, height, value, arc, (sbyte*)p);
            }
        }
    }

    [MethodImpl(Jit.Hot)]
    private static long SnapshotLayerBytes(GridCtx* g, int layer, int epochBaseline)
    {
        var ld = g->Layers + layer;
        var size = 5L + (long)ld->LivePages * (SnapshotTileBytes + TileSummary.Bytes + PlaneStore.PageUnit)
                      + (long)ld->Store.Int32Planes.LiveCount * PlaneStore.Int32Unit
                      + (long)ld->Store.Int64Planes.LiveCount * PlaneStore.Int64Unit;

        size += 4 + 4L * ld->Changed.Length;
        size += 4 + 4L * ld->Stale.Length;
        size += 4;
        for (var tile = 0; (tile = NextPageFreeEpoch(g, ld, tile, epochBaseline)) < g->TileCount; tile++)
            size += 8;

        return size;
    }

    [MethodImpl(Jit.Inline)]
    private static int NextPageFreeEpoch(GridCtx* g, LayerData* ld, int start, int epochBaseline)
    {
        if (ld->Epochs == null || ld->LivePages == g->TileCount) return g->TileCount;

        var tile = NextSnapshotEntry(ld->Epochs, g->TileCount, start, epochBaseline);
        while (tile < g->TileCount && ld->Directory != null && ld->Directory[tile] >= 0)
            tile = NextSnapshotEntry(ld->Epochs, g->TileCount, tile + 1, epochBaseline);
        return tile;
    }

    [MethodImpl(Jit.Inline)]
    private static int NextSnapshotEntry(int* values, int length, int start, int empty)
    {
        if (start >= length || values[start] != empty) return start;
#if NET && ENABLE_CORECLR
        var offset = new ReadOnlySpan<int>(values + start, length - start).IndexOfAnyExcept(empty);
        return offset < 0 ? length : start + offset;
#else
        do start++; while (start < length && values[start] == empty);
        return start;
#endif
    }

    [MethodImpl(Jit.Hot)]
    private static int SnapshotWideCount(TileSummary* summary)
    {
        var count = 0;
        if (summary->CarryI != 0) count++;
        if (summary->HighT != 0) count++;
        if (summary->LowT != 0) count++;
        if (summary->HighB != 0) count++;
        if (summary->LowB != 0) count++;
        return count;
    }

    [MethodImpl(Jit.Hot)]
    private static bool NeedsBoxVersion(WorldCtx* w, GridCtx* grid, in DepositRecord record)
    {
        if (record.Alive == 0 || record.Gain == 0 || record.Angle != 0) return false;
        var stamp = StampCatalog.Get(w, record.Stamp);
        return stamp->Kind == StampKind.ConstantRectangle && stamp->Constant != 0 &&
               NeedsBoxVersion(grid->Size, grid->ScaleQ8, stamp->Width, stamp->Height, record.Scale, record.Ax, record.Ay);
    }

    [MethodImpl(Jit.Hot)]
    private static bool NeedsBoxVersion(int size, int scaleQ8, int width, int height, int scale, int ax, int ay)
    {
        var sampling = (int)Math.Min(((long)scaleQ8 * scale) >> 8, int.MaxValue);
        if (sampling == 0 || sampling >= 256) return false;
        TileBake.SpanAnchored(ax, -128 * width, width, sampling, size, true, TileBake.MaxExtent,
            out var x, out var fx, out var ex, out _, out var endX);
        TileBake.SpanAnchored(ay, -128 * height, height, sampling, size, true, TileBake.MaxExtent,
            out var y, out var fy, out var ey, out _, out var endY);
        if (x >= size || y >= size || endX <= 0 || endY <= 0) return false;
        return (fx != 0 && fx + ex < 256) || (fy != 0 && fy + ey < 256);
    }

    [MethodImpl(Jit.Hot)]
    private static void WriteSnapshot(WorldCtx* w, Span<byte> destination)
    {
        var writer = new SnapshotWriter(destination);
        var s = &w->Sources;
        var epochBaseline = EpochFillAt(w->Tick, w->EpochZeroUsed);

        writer.U32(SnapshotMagic);
        var versionHeader = writer;
        var needsBoxVersion = false;
        writer.U16(epochBaseline != 0 ? SnapshotEpochVersion : SnapshotLegacyVersion);
        writer.Byte((byte)w->LayerCount);
        writer.Byte((byte)w->GridCount);
        writer.I32(w->Tick);
        writer.I32(w->MarkEpoch);
        writer.I64(w->FoldLimitI);
        writer.I64(w->FoldLimitQ40);
        if (epochBaseline != 0) writer.Byte(w->EpochZeroUsed ? SnapshotEpochZeroUsed : (byte)0);

        for (var l = 0; l < w->LayerCount; l++)
        {
            var r = w->Recipes + l;
            writer.Byte((byte)r->Op);
            writer.Byte(r->A);
            writer.Byte(r->B);
            writer.Byte(r->Shift);
            writer.Byte(r->PhaseBits);
            writer.Byte(r->TurnBits);
            writer.Byte(r->Transient);
            writer.Byte(0);
            writer.U16(r->TurnMask);
            writer.I16(r->Low);
            writer.I16(r->High);
            writer.U16(0);
            writer.I32(r->AnchorMask);
            writer.I32(r->WeightA);
            writer.I32(r->WeightB);
            writer.U32(r->Reads);
            if (r->Op != LayerOp.Spread) continue;
            writer.I32(w->Spread->WindX[l]);
            writer.I32(w->Spread->WindY[l]);
        }

        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            var power = 0;
            var size = g->Size;
            while (size >> 1 != 0)
            {
                power++;
                size >>= 1;
            }

            writer.Byte((byte)power);
            writer.F32(g->OriginX);
            writer.F32(g->OriginY);
            writer.F32(g->WorldSize);
        }

        WriteSnapshotCatalog(w, ref writer);

        writer.I32(s->Count);
        for (var i = 0; i < s->Count; i++)
        {
            writer.F32(s->X[i]);
            writer.F32(s->Y[i]);
            writer.Byte(s->Stamp[i]);
            writer.Byte(s->Layer[i]);
            writer.Byte(s->Gain[i]);
            writer.Byte(s->Alive[i]);
            writer.U16(s->Angle[i]);
            writer.U16(s->Scale[i]);
            writer.U32(s->Gen[i]);
            writer.Byte(s->Timed.Pointer[i]);
            writer.I8(s->FadeFrom.Pointer[i]);
            writer.I8(s->FadeTo.Pointer[i]);
            writer.I32(s->FadeStart.Pointer[i]);
            writer.I32(s->FadeTicks.Pointer[i]);
            writer.I32(s->ExpireAt.Pointer[i]);
        }

        writer.I32(s->Issued);
        for (var i = 0; i < s->Issued; i++) writer.U32(s->GenFloor.Pointer[i]);
        writer.I32(s->Free.Waiting);
        for (var k = 0; k < s->Free.Waiting; k++) writer.I32(s->Free.At(k));

        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            var records = g->Records.Pointer;
            writer.I32(s->Count);
            for (var i = 0; i < s->Count; i++)
            {
                needsBoxVersion = needsBoxVersion || NeedsBoxVersion(w, g, in records[i]);
                writer.Byte(records[i].Layer);
                writer.Byte(records[i].Stamp);
                writer.I8(records[i].Gain);
                writer.Byte(records[i].Alive);
                writer.U16(records[i].Angle);
                writer.U16(records[i].Scale);
                writer.I32(records[i].Ax);
                writer.I32(records[i].Ay);
            }
        }

        if (needsBoxVersion) versionHeader.U16(epochBaseline != 0 ? SnapshotBoxEpochVersion : SnapshotBoxVersion);

        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            for (var l = 0; l < w->LayerCount; l++) WriteLayerSnapshot(g, l, epochBaseline, ref writer);
        }
    }

    [MethodImpl(Jit.Hot)]
    private static void WriteLayerSnapshot(GridCtx* g, int layer, int epochBaseline, ref SnapshotWriter writer)
    {
        var ld = g->Layers + layer;
        var derived = ld->Derived != 0;
        writer.Byte((byte)(ld->Epochs != null ? SnapshotEpochsAllocated : 0));
        writer.I32(ld->LivePages);
        if (ld->LivePages != 0)
            for (var tile = 0; (tile = NextSnapshotEntry(ld->Directory, g->TileCount, tile, -1)) < g->TileCount; tile++)
            {
                var index = ld->Directory[tile];
                var set = (TilePlanes*)ld->Sets.Unit(index);
                var summary = (TileSummary*)ld->Store.Summaries.Unit(set->Summary);
                byte flags;
                if (derived) flags = 0;
                else flags = SnapshotHasI;
                if (set->T >= 0) flags |= SnapshotHasT;
                if (set->B >= 0) flags |= SnapshotHasB;
                if (summary->CarryI != 0) flags |= SnapshotHasCarryI;
                if (summary->HighT != 0) flags |= SnapshotHasHighT;
                if (summary->LowT != 0) flags |= SnapshotHasLowT;
                if (summary->HighB != 0) flags |= SnapshotHasHighB;
                if (summary->LowB != 0) flags |= SnapshotHasLowB;

                writer.U32((uint)tile);
                writer.Byte(flags);
                writer.Byte(set->Stale);
                writer.I32(set->BoundI);
                writer.I64(set->BoundT);
                writer.I64(set->BoundB);
                writer.I32(ld->Epochs != null ? ld->Epochs[tile] : 0);
                writer.Copy((byte*)summary, TileSummary.Bytes);
                writer.Copy(ld->Store.Pages.Unit(set->Page), PlaneStore.PageUnit);
                if (!derived) writer.Copy(ld->Store.Int32Planes.Unit(set->I), PlaneStore.Int32Unit);
                if (set->T >= 0) writer.Copy(ld->Store.Int64Planes.Unit(set->T), PlaneStore.Int64Unit);
                if (set->B >= 0) writer.Copy(ld->Store.Int64Planes.Unit(set->B), PlaneStore.Int64Unit);
                if (summary->CarryI != 0) writer.Copy((byte*)ld->Store.Wide(summary->CarryI), PlaneStore.Int64Unit);
                if (summary->HighT != 0) writer.Copy((byte*)ld->Store.Wide(summary->HighT), PlaneStore.Int64Unit);
                if (summary->LowT != 0) writer.Copy((byte*)ld->Store.Wide(summary->LowT), PlaneStore.Int64Unit);
                if (summary->HighB != 0) writer.Copy((byte*)ld->Store.Wide(summary->HighB), PlaneStore.Int64Unit);
                if (summary->LowB != 0) writer.Copy((byte*)ld->Store.Wide(summary->LowB), PlaneStore.Int64Unit);
            }

        writer.I32(ld->Changed.Length);
        for (var i = 0; i < ld->Changed.Length; i++) writer.U32((uint)ld->Changed.Pointer[i]);

        writer.I32(ld->Stale.Length);
        for (var i = 0; i < ld->Stale.Length; i++) writer.U32((uint)ld->Stale.Pointer[i]);

        var pairHeader = writer;
        writer.I32(0);
        var pairs = 0;
        for (var tile = 0; (tile = NextPageFreeEpoch(g, ld, tile, epochBaseline)) < g->TileCount; tile++)
        {
            writer.U32((uint)tile);
            writer.I32(ld->Epochs[tile]);
            pairs++;
        }

        if (pairs != 0) pairHeader.I32(pairs);
    }

    private const byte DeadSlot = 1;
    private const byte WaitingSlot = 2;
    private const byte RetiredSlot = 3;

    [MethodImpl(Jit.Hot)]
    private static bool SnapshotSlotsValidate(ref SnapshotReader reader, int slots, byte layerCount, byte* transient, byte* derivedLayers, byte* usage,
        byte* slotStates)
    {
        for (var i = 0; i < slots; i++)
        {
                if (!reader.F32(out var x) || !float.IsFinite(x)) return false;
                if (!reader.F32(out var y) || !float.IsFinite(y)) return false;
                if (!reader.Byte(out var stamp) || !reader.Byte(out var layer) || layer >= layerCount) return false;
                if (!reader.Byte(out var gain) || !ValidationRules.IsGain((sbyte)gain)) return false;
                if (!reader.Byte(out var alive)) return false;
                if (alive > 1) return false;
                if (!reader.U16(out _) || !reader.U16(out _)) return false;
                if (!reader.U32(out _)) return false;
                if (!reader.Byte(out var timed) || timed > 3) return false;
                if (!reader.I8(out var fadeFrom) || !reader.I8(out var fadeTo)) return false;
                if (!reader.I32(out _) || !reader.I32(out var fadeTicks) || !reader.I32(out _)) return false;
                if (alive == 0)
                {
                    slotStates[i] = DeadSlot;
                    continue;
                }

                if (transient[layer] != 0 || derivedLayers[layer] != 0) return false;
                if (usage[stamp] == 0) return false;
                if ((timed & 1) != 0 &&
                    (!ValidationRules.IsGain(fadeFrom) || !ValidationRules.IsGain(fadeTo) || fadeTicks <= 0)) return false;
            }
        return true;
    }

    [MethodImpl(Jit.Hot)]
    private static bool SnapshotSlotHistoryValidates(ref SnapshotReader reader, int slots, byte* slotStates)
    {
        if (!reader.I32(out var issued) || issued < slots || issued > MaxSourceSlots) return false;
        var reusable = 0;
        for (var i = 0; i < issued; i++)
        {
            if (!reader.U32(out var floor)) return false;
            if (i >= slots || slotStates[i] != DeadSlot) continue;
            if (floor == uint.MaxValue) slotStates[i] = RetiredSlot;
            else reusable++;
        }

        if (!reader.I32(out var waiting) || waiting != reusable) return false;
        for (var k = 0; k < waiting; k++)
        {
            if (!reader.I32(out var slot) || (uint)slot >= (uint)slots || slotStates[slot] != DeadSlot) return false;
            slotStates[slot] = WaitingSlot;
        }

        return true;
    }

    [MethodImpl(Jit.Hot)]
    private static bool SnapshotValidates(WorldCtx* w, ReadOnlySpan<byte> data)
    {
        var reader = new SnapshotReader(data);
        if (!reader.U32(out var magic) || magic != SnapshotMagic) return false;
        if (!reader.U16(out var version) || version < SnapshotLegacyVersion || version > SnapshotBoxEpochVersion) return false;
        if (!reader.Byte(out var layerCount) || layerCount > WorldCtx.MaxLayers) return false;
        if (!reader.Byte(out var gridCount) || gridCount > MaxGrids) return false;
        if (!reader.I32(out _) || !reader.I32(out var markEpoch) || markEpoch == 0) return false;
        if (!reader.I64(out var foldI) || !reader.I64(out var foldQ40)) return false;
        if (foldI < 0 || foldI > int.MaxValue || foldQ40 < 0 || foldQ40 > 1L << 62) return false;
        if (HasSnapshotEpochFlags(version) && (!reader.Byte(out var worldFlags) || worldFlags > SnapshotEpochZeroUsed))
            return false;

        var transient = stackalloc byte[WorldCtx.MaxLayers];
        var derivedLayers = stackalloc byte[WorldCtx.MaxLayers];
        var reads = stackalloc uint[WorldCtx.MaxLayers];
        for (var l = 0; l < layerCount; l++)
        {
            if (!reader.Byte(out var op) || op > (byte)LayerOp.Spread) return false;
            if (!reader.Byte(out var a)) return false;
            if (!reader.Byte(out var b)) return false;
            if (!reader.Byte(out var shift) || !ValidationRules.IsShift(shift)) return false;
            if (!reader.Byte(out var phaseBits) || !ValidationRules.IsPhaseBits(phaseBits)) return false;
            if (!reader.Byte(out var turnBits) || !ValidationRules.IsTurnBits(turnBits)) return false;
            if (!reader.Byte(out var residency)) return false;
            if (residency > 1) return false;
            if (!reader.Byte(out _) || !reader.U16(out _) || !reader.I16(out var low) ||
                !reader.I16(out var high)) return false;
            if (!reader.U16(out _)) return false;
            if (!reader.I32(out _) || !reader.I32(out var weightA) || !reader.I32(out var weightB)) return false;
            if (!reader.U32(out var readMask)) return false;
            if (op == (byte)LayerOp.Spread)
            {
                if (!reader.I32(out var windX) || !reader.I32(out var windY)) return false;
                if (!ValidationRules.IsFlow(shift, weightA, weightB, windX, windY)) return false;
                if (a >= l || b >= l || residency != 0 || low < 0 || readMask != 1u << l) return false;
                transient[l] = 0;
                derivedLayers[l] = 1;
                reads[l] = readMask;
                continue;
            }

            if (!ValidationRules.IsWeight(weightA) || !ValidationRules.IsWeight(weightB)) return false;

            transient[l] = residency;
            derivedLayers[l] = (byte)(op == (byte)LayerOp.Base ? 0 : 1);
            if (op == (byte)LayerOp.Base)
            {
                if (readMask != 1u << l) return false;
                reads[l] = readMask;
                continue;
            }

            if (a >= l || b >= l || residency != 0) return false;
            if (readMask != (reads[a] | reads[b])) return false;
            if (op == (byte)LayerOp.Mask && low > high) return false;
            reads[l] = readMask;
        }

        var sizes = stackalloc int[MaxGrids];
        var scales = stackalloc int[MaxGrids];
        for (var gi = 0; gi < gridCount; gi++)
        {
            if (!reader.Byte(out var power) || !ValidationRules.IsPower(power)) return false;
            if (!reader.F32(out var x) || !float.IsFinite(x)) return false;
            if (!reader.F32(out var y) || !float.IsFinite(y)) return false;
            if (!reader.F32(out var size) || !ValidationRules.IsGridSize(size)) return false;
            if (!ValidationRules.TryGridScaleQ8(power, size, out scales[gi])) return false;
            sizes[gi] = 1 << power;
        }

        var usage = stackalloc byte[StampCatalog.MaxStamps];
        var boxes = stackalloc (ushort Width, ushort Height)[StampCatalog.MaxStamps];
        if (!SnapshotCatalogValidates(w, ref reader, usage, boxes)) return false;

        if (!reader.I32(out var slots) || slots < 0 || slots > MaxSourceSlots) return false;
        var slotStates = (byte*)NativeHeap.AllocZeroed((nuint)Math.Max(slots, 1));
        var slotsValid = SnapshotSlotsValidate(ref reader, slots, layerCount, transient, derivedLayers, usage, slotStates) &&
                         SnapshotSlotHistoryValidates(ref reader, slots, slotStates);
        NativeHeap.Free(slotStates);
        if (!slotsValid) return false;

        for (var gi = 0; gi < gridCount; gi++)
        {
            if (!reader.I32(out var records) || records != slots) return false;
            for (var i = 0; i < records; i++)
            {
                if (!reader.Byte(out var layer) || !reader.Byte(out var stamp) || !reader.I8(out var recordGain) ||
                    !reader.Byte(out var alive)) return false;
                if (!reader.U16(out var angle) || !reader.U16(out var scale)) return false;
                if (!reader.I32(out var ax) || !reader.I32(out var ay)) return false;
                if (layer >= layerCount || alive > 1) return false;
                if (alive == 0)
                {
                    if ((layer | stamp | (byte)recordGain | alive | angle | scale | ax | ay) != 0) return false;
                    continue;
                }

                if (!ValidationRules.IsGain(recordGain) || usage[stamp] == 0) return false;
                if (transient[layer] != 0 || derivedLayers[layer] != 0) return false;
                if (version < SnapshotBoxVersion && recordGain != 0 && angle == 0 && boxes[stamp].Width != 0 &&
                    NeedsBoxVersion(sizes[gi], scales[gi], boxes[stamp].Width, boxes[stamp].Height, scale, ax, ay)) return false;
            }
        }

        var summary = stackalloc byte[TileSummary.Bytes];
        var page = stackalloc byte[PlaneStore.PageUnit];
        for (var gi = 0; gi < gridCount; gi++)
        {
            var side = sizes[gi] >> TileBake.TileBits;
            var tileCount = side * side;
            for (var l = 0; l < layerCount; l++)
            {
                if (!reader.Byte(out var layerFlags) || layerFlags > SnapshotEpochsAllocated) return false;
                var liveStart = reader.Position;
                if (!reader.I32(out var live) || live < 0 || live > tileCount) return false;
                var derived = derivedLayers[l] != 0;
                var previous = -1;
                for (var i = 0; i < live; i++)
                {
                    if (!reader.U32(out var tile) || (int)tile >= tileCount || (int)tile <= previous) return false;
                    previous = (int)tile;
                    if (!reader.Byte(out var flags) || !reader.Byte(out var stale)) return false;
                    if (stale != 0 && transient[l] == 0) return false;
                    if (!reader.I32(out _) || !reader.I64(out _) || !reader.I64(out _) || !reader.I32(out _))
                        return false;
                    if (!reader.Copy(summary, TileSummary.Bytes)) return false;
                    var handles = (TileSummary*)summary;
                    if (WideMismatch(flags, handles)) return false;
                    if ((flags & SnapshotHasI) != 0 == derived) return false;
                    var planes = PlaneStore.PageUnit;
                    if ((flags & SnapshotHasI) != 0) planes += PlaneStore.Int32Unit;
                    if ((flags & SnapshotHasT) != 0) planes += PlaneStore.Int64Unit;
                    if ((flags & SnapshotHasB) != 0) planes += PlaneStore.Int64Unit;
                    planes += SnapshotWideCount(handles) * PlaneStore.Int64Unit;
                    if (derived)
                    {
                        if (!reader.Copy(page, PlaneStore.PageUnit)) return false;
                        var cells = (short*)page;
                        var max = short.MinValue;
                        for (var c = 0; c < TileBake.TileSize * TileBake.TileSize; c++)
                            if (cells[c] > max) max = cells[c];
                        if (max != handles->Max) return false;
                        planes -= PlaneStore.PageUnit;
                    }

                    if (!reader.Skip(planes)) return false;
                }

                previous = -1;
                if (!reader.I32(out var changed) || changed < 0 || changed > tileCount) return false;
                for (var i = 0; i < changed; i++)
                {
                    if (!reader.U32(out var tile) || (int)tile >= tileCount || (int)tile <= previous) return false;
                    previous = (int)tile;
                }

                if (!reader.I32(out var staleCount) || staleCount < 0 || staleCount > tileCount) return false;
                for (var i = 0; i < staleCount; i++)
                    if (!reader.U32(out var tile) || tile >= (uint)tileCount)
                        return false;

                previous = -1;
                if (!reader.I32(out var pairs) || pairs < 0 || pairs > tileCount) return false;
                var liveScan = reader.From(liveStart);
                liveScan.I32(out _);
                var scanned = 0;
                var liveTile = -1;
                var hasLive = scanned < live && NextLiveTile(ref liveScan, summary, out liveTile);
                for (var i = 0; i < pairs; i++)
                {
                    if (!reader.U32(out var tile) || (int)tile >= tileCount || (int)tile <= previous) return false;
                    previous = (int)tile;
                    if (!reader.I32(out _)) return false;
                    while (hasLive && liveTile < (int)tile)
                    {
                        scanned++;
                        hasLive = scanned < live && NextLiveTile(ref liveScan, summary, out liveTile);
                    }

                    if (hasLive && liveTile == (int)tile) return false;
                }
            }
        }

        return reader.AtEnd;
    }

    [MethodImpl(Jit.Hot)]
    private static bool NextLiveTile(ref SnapshotReader reader, byte* summary, out int tile)
    {
        tile = -1;
        if (!reader.U32(out var raw)) return false;
        if (!reader.Byte(out var flags) || !reader.Byte(out _)) return false;
        if (!reader.Skip(SnapshotTileBytes - 6)) return false;
        if (!reader.Copy(summary, TileSummary.Bytes)) return false;
        var planes = PlaneStore.PageUnit;
        if ((flags & SnapshotHasI) != 0) planes += PlaneStore.Int32Unit;
        if ((flags & SnapshotHasT) != 0) planes += PlaneStore.Int64Unit;
        if ((flags & SnapshotHasB) != 0) planes += PlaneStore.Int64Unit;
        planes += SnapshotWideCount((TileSummary*)summary) * PlaneStore.Int64Unit;
        if (!reader.Skip(planes)) return false;
        tile = (int)raw;
        return true;
    }

    [MethodImpl(Jit.Hot)]
    private static bool WideMismatch(byte flags, TileSummary* summary)
    {
        if ((flags & SnapshotHasCarryI) != 0 != (summary->CarryI != 0)) return true;
        if ((flags & SnapshotHasHighT) != 0 != (summary->HighT != 0)) return true;
        if ((flags & SnapshotHasLowT) != 0 != (summary->LowT != 0)) return true;
        if ((flags & SnapshotHasHighB) != 0 != (summary->HighB != 0)) return true;
        return (flags & SnapshotHasLowB) != 0 != (summary->LowB != 0);
    }

    [MethodImpl(Jit.Hot)]
    private static bool HasSnapshotEpochFlags(ushort version)
    {
        return version is SnapshotEpochVersion or SnapshotBoxEpochVersion;
    }

    [MethodImpl(Jit.Hot)]
    private static void RestoreApply(byte world, WorldCtx* w, ReadOnlySpan<byte> data)
    {
        var reader = new SnapshotReader(data);
        reader.U32(out _);
        reader.U16(out var version);
        reader.Byte(out var layerCount);
        reader.Byte(out var gridCount);
        reader.I32(out var tick);
        reader.I32(out var markEpoch);
        reader.I64(out var foldI);
        reader.I64(out var foldQ40);

        var recipes = stackalloc LayerRecipe[WorldCtx.MaxLayers];
        var epochZeroUsed = false;
        var hasEpochFlags = HasSnapshotEpochFlags(version);
        if (hasEpochFlags)
        {
            reader.Byte(out var worldFlags);
            epochZeroUsed = (worldFlags & SnapshotEpochZeroUsed) != 0;
        }

        for (var l = 0; l < layerCount; l++)
        {
            reader.Byte(out var op);
            reader.Byte(out var a);
            reader.Byte(out var b);
            reader.Byte(out var shift);
            reader.Byte(out var phaseBits);
            reader.Byte(out var turnBits);
            reader.Byte(out var residency);
            reader.Byte(out var recipeFlags);
            if (!hasEpochFlags && l == 0) epochZeroUsed = (recipeFlags & SnapshotEpochZeroUsed) != 0;
            reader.U16(out var turnMask);
            reader.I16(out var low);
            reader.I16(out var high);
            reader.U16(out _);
            reader.I32(out var anchorMask);
            reader.I32(out var weightA);
            reader.I32(out var weightB);
            reader.U32(out var reads);
            if (op == (byte)LayerOp.Spread)
            {
                reader.I32(out var windX);
                reader.I32(out var windY);
                SetWind(w, l, windX, windY);
            }

            recipes[l] = new LayerRecipe
            {
                Op = (LayerOp)op,
                A = a,
                B = b,
                Shift = shift,
                PhaseBits = phaseBits,
                TurnBits = turnBits,
                TurnMask = turnMask,
                AnchorMask = anchorMask,
                WeightA = weightA,
                WeightB = weightB,
                Low = low,
                High = high,
                Reads = reads,
                Transient = residency
            };
        }

        w->Tick = tick;
        w->MarkEpoch = markEpoch;
        w->EpochZeroUsed = epochZeroUsed;
        ConfigureFoldLimits(world, foldI, foldQ40);

        for (var gi = 0; gi < gridCount; gi++)
        {
            reader.Byte(out var power);
            reader.F32(out var x);
            reader.F32(out var y);
            reader.F32(out var size);
            AddGrid(world, power, x, y, size);
        }

        for (var l = 0; l < layerCount; l++)
        {
            AddLayer(world, new Layer.Precision(recipes[l].PhaseBits, recipes[l].TurnBits), recipes[l].Transient != 0);
            w->Recipes[l] = recipes[l];
        }

        for (var l = 0; l < layerCount; l++)
        {
            if (recipes[l].Op == LayerOp.Base) continue;
            w->DerivedCount++;
            for (var gi = 0; gi < gridCount; gi++) w->Grids[gi].Layers[l].Derived = 1;
        }

        RestoreCatalog(w, ref reader);

        var s = &w->Sources;
        reader.I32(out var count);
        if (count > 0) EnsureSourceCapacity(s, w, count);
        s->Count = count;
        for (var i = 0; i < count; i++)
        {
            reader.F32(out var x);
            reader.F32(out var y);
            reader.Byte(out var stamp);
            reader.Byte(out var layer);
            reader.Byte(out var gain);
            reader.Byte(out var alive);
            reader.U16(out var angle);
            reader.U16(out var scale);
            reader.U32(out var generation);
            reader.Byte(out var timed);
            reader.I8(out var fadeFrom);
            reader.I8(out var fadeTo);
            reader.I32(out var fadeStart);
            reader.I32(out var fadeTicks);
            reader.I32(out var expireAt);

            s->X[i] = x;
            s->Y[i] = y;
            s->Stamp[i] = stamp;
            s->Layer[i] = layer;
            s->Gain[i] = gain;
            s->Alive[i] = alive;
            s->Angle[i] = angle;
            s->Scale[i] = scale;
            s->Gen[i] = generation;
            s->Timed.Pointer[i] = timed;
            s->FadeFrom.Pointer[i] = fadeFrom;
            s->FadeTo.Pointer[i] = fadeTo;
            s->FadeStart.Pointer[i] = fadeStart;
            s->FadeTicks.Pointer[i] = fadeTicks;
            s->ExpireAt.Pointer[i] = expireAt;
        }

        reader.I32(out var issued);
        if (issued > 0) EnsureSourceCapacity(s, w, issued);
        s->Issued = issued;
        for (var i = 0; i < issued; i++)
        {
            reader.U32(out var floor);
            s->GenFloor.Pointer[i] = floor;
            if (i >= count) s->Gen[i] = floor;
        }

        reader.I32(out var waiting);
        for (var k = 0; k < waiting; k++)
        {
            reader.I32(out var slot);
            s->Free.Push(slot);
        }

        for (var gi = 0; gi < gridCount; gi++)
        {
            var g = w->Grids + gi;
            var records = g->Records.Pointer;
            reader.I32(out var recordCount);
            for (var i = 0; i < recordCount; i++)
            {
                reader.Byte(out var layer);
                reader.Byte(out var stamp);
                reader.I8(out var recordGain);
                reader.Byte(out var recordAlive);
                reader.U16(out var angle);
                reader.U16(out var scale);
                reader.I32(out var ax);
                reader.I32(out var ay);
                records[i] = new DepositRecord
                {
                    Layer = layer,
                    Stamp = stamp,
                    Gain = recordGain,
                    Alive = recordAlive,
                    Angle = angle,
                    Scale = scale,
                    Ax = ax,
                    Ay = ay
                };
            }
        }

        var summary = stackalloc byte[TileSummary.Bytes];
        for (var gi = 0; gi < gridCount; gi++)
        {
            var g = w->Grids + gi;
            if (!hasEpochFlags) g->EpochFill = 0;
            for (var l = 0; l < layerCount; l++) RestoreLayer(g, l, summary, ref reader);
        }

        SlideEpochWindow(w, w->Tick + 1, true);
        RebuildTimed(w);
    }

    [MethodImpl(Jit.Hot)]
    private static void RestoreLayer(GridCtx* g, int layer, byte* summaryBytes, ref SnapshotReader reader)
    {
        var ld = g->Layers + layer;
        var derived = ld->Derived != 0;
        reader.Byte(out var sectionFlags);
        if (sectionFlags != 0) EnsureEpochs(g, ld);
        reader.I32(out var live);
        if (live > 0)
        {
            EnsureDirectory(g, ld);
            EnsureEpochs(g, ld);
            ld->TileHashes = (ulong*)NativeHeap.AllocZeroed((nuint)g->TileCount * sizeof(ulong));
        }

        for (var i = 0; i < live; i++)
        {
            reader.U32(out var tileU);
            reader.Byte(out var flags);
            reader.Byte(out var stale);
            reader.I32(out var boundI);
            reader.I64(out var boundT);
            reader.I64(out var boundB);
            reader.I32(out var epoch);
            reader.Copy(summaryBytes, TileSummary.Bytes);
            var summary = (TileSummary*)summaryBytes;

            var tile = (int)tileU;
            var set = EnsureSet(g, ld, tile);
            set->BoundI = boundI;
            set->BoundT = boundT;
            set->BoundB = boundB;
            set->Stale = stale;
            reader.Copy(ld->Store.Pages.Unit(set->Page), PlaneStore.PageUnit);
            if ((flags & SnapshotHasI) != 0) reader.Copy(ld->Store.Int32Planes.Unit(set->I), PlaneStore.Int32Unit);
            if ((flags & SnapshotHasT) != 0) reader.Copy((byte*)ld->Store.EnsureT(ref *set), PlaneStore.Int64Unit);
            if ((flags & SnapshotHasB) != 0) reader.Copy((byte*)ld->Store.EnsureB(ref *set), PlaneStore.Int64Unit);
            if (summary->CarryI != 0)
            {
                summary->CarryI = ld->Store.TakeWide();
                reader.Copy((byte*)ld->Store.Wide(summary->CarryI), PlaneStore.Int64Unit);
            }

            if (summary->HighT != 0)
            {
                summary->HighT = ld->Store.TakeWide();
                reader.Copy((byte*)ld->Store.Wide(summary->HighT), PlaneStore.Int64Unit);
            }

            if (summary->LowT != 0)
            {
                summary->LowT = ld->Store.TakeWide();
                reader.Copy((byte*)ld->Store.Wide(summary->LowT), PlaneStore.Int64Unit);
            }

            if (summary->HighB != 0)
            {
                summary->HighB = ld->Store.TakeWide();
                reader.Copy((byte*)ld->Store.Wide(summary->HighB), PlaneStore.Int64Unit);
            }

            if (summary->LowB != 0)
            {
                summary->LowB = ld->Store.TakeWide();
                reader.Copy((byte*)ld->Store.Wide(summary->LowB), PlaneStore.Int64Unit);
            }

            var target = (TileSummary*)ld->Store.Summaries.Unit(set->Summary);
            *target = *summary;
            if (!derived) TileBake.UpdateSummaries(ld->Store.Cells(*set), 0, 0, TileBake.TileSize, TileBake.TileSize);
            ld->Epochs[tile] = epoch;
            var page = (short*)ld->Store.Pages.Unit(set->Page);
            var current = TileBake.PageAny(page) ? PageHash.Of(tile, page) : 0;
            ld->TileHashes[tile] = current;
            ld->Hash ^= current;
            ld->Max.Update(g->TilesPerSide, tile, target->Max);
        }

        reader.I32(out var changed);
        ld->Changed.Resize(changed);
        for (var i = 0; i < changed; i++)
        {
            reader.U32(out var tile);
            ld->Changed.Pointer[i] = (int)tile;
        }

        reader.I32(out var staleCount);
        if (staleCount > 0 && ld->InDirty == null)
            ld->InDirty = (int*)NativeHeap.AllocZeroed((nuint)g->TileCount * sizeof(int));
        ld->Stale.Resize(staleCount);
        for (var i = 0; i < staleCount; i++)
        {
            reader.U32(out var tile);
            ld->Stale.Pointer[i] = (int)tile;
        }

        reader.I32(out var pairs);
        if (pairs > 0) EnsureEpochs(g, ld);
        for (var i = 0; i < pairs; i++)
        {
            reader.U32(out var tile);
            reader.I32(out var epoch);
            ld->Epochs[tile] = epoch;
        }
    }
}
