using System.Runtime.CompilerServices;
#if NET && ENABLE_CORECLR
using System.Runtime.Intrinsics;
#endif

namespace Gi;

public static unsafe partial class World
{
    private const int FallbackCharge = 128;

    [MethodImpl(Jit.Inline)]
    private static void AdvanceMarkEpoch(WorldCtx* w)
    {
        if (++w->MarkEpoch != 0) return;

        var s = &w->Sources;
        for (var slot = 0; slot < s->Issued; slot++) s->Mark[slot] = 0;
        w->MarkEpoch = 1;
    }

    [MethodImpl(Jit.Inline)]
    private static DepositRecord* RecordOf(GridCtx* g, int slot)
    {
        return g->Records.Pointer + slot;
    }

    [MethodImpl(Jit.Inline)]
    private static void SnapshotPending(WorldCtx* w, SourceColumns* s, int slot)
    {
        var n = w->Pending.Length;
        w->Pending.Resize(n + 1);
        w->Pending.Pointer[n] = new JournalEntry
        {
            Slot = slot,
            X = s->X[slot],
            Y = s->Y[slot],
            Stamp = s->Stamp[slot],
            Layer = s->Layer[slot],
            Gain = s->Gain[slot],
            Alive = s->Alive[slot],
            Angle = s->Angle[slot],
            Scale = s->Scale[slot],
            Gen = s->Gen[slot]
        };
        var mark = s->Mark[slot];
        if ((int)mark != w->MarkEpoch) s->Mark[slot] = (mark & 0xFFFFFFFFL) | ((long)n << 32);
        if (w->Recording == 0 || s->HotStamp.Pointer[slot] == w->RecordEpoch) return;

        s->HotStamp.Pointer[slot] = w->RecordEpoch;
        var journaled = w->Journal.Length;
        w->Journal.Resize(journaled + 1);
        w->Journal.Pointer[journaled] = w->Pending.Pointer[n];
    }

    [MethodImpl(Jit.Inline)]
    private static void BeforeWrite(WorldCtx* w, SourceColumns* s, int slot)
    {
        if ((int)s->Mark[slot] != w->MarkEpoch) SnapshotPending(w, s, slot);
    }
    [MethodImpl(Jit.Inline)]
    private static void SnapshotPending(GiRoot* root, WorldCtx* w, SourceColumns* s, int slot)
    {
        var n = w->Pending.Length;
        w->Pending.Resize(root, n + 1);
        w->Pending.Pointer[n] = new JournalEntry
        {
            Slot = slot,
            X = s->X[slot],
            Y = s->Y[slot],
            Stamp = s->Stamp[slot],
            Layer = s->Layer[slot],
            Gain = s->Gain[slot],
            Alive = s->Alive[slot],
            Angle = s->Angle[slot],
            Scale = s->Scale[slot],
            Gen = s->Gen[slot]
        };
        var mark = s->Mark[slot];
        if ((int)mark != w->MarkEpoch) s->Mark[slot] = (mark & 0xFFFFFFFFL) | ((long)n << 32);
        if (w->Recording == 0 || s->HotStamp.Pointer[slot] == w->RecordEpoch) return;

        s->HotStamp.Pointer[slot] = w->RecordEpoch;
        var journaled = w->Journal.Length;
        w->Journal.Resize(root, journaled + 1);
        w->Journal.Pointer[journaled] = w->Pending.Pointer[n];
    }

    [MethodImpl(Jit.Inline)]
    private static void BeforeWrite(GiRoot* root, WorldCtx* w, SourceColumns* s, int slot)
    {
        if ((int)s->Mark[slot] != w->MarkEpoch) SnapshotPending(root, w, s, slot);
    }

    [MethodImpl(Jit.Inline)]
    private static void MarkChanged(GiRoot* root, WorldCtx* w, SourceColumns* s, int slot)
    {
        if ((int)s->Mark[slot] == w->MarkEpoch) return;

        s->Mark[slot] = (s->Mark[slot] & ~0xFFFFFFFFL) | (uint)w->MarkEpoch;
        var n = w->Changed.Length;
        w->Changed.Resize(root, n + 1);
        w->Changed.Pointer[n] = slot;
    }

    [MethodImpl(Jit.Inline)]
    private static void MarkChanged(WorldCtx* w, SourceColumns* s, int slot)
    {
        if ((int)s->Mark[slot] == w->MarkEpoch) return;

        s->Mark[slot] = (s->Mark[slot] & ~0xFFFFFFFFL) | (uint)w->MarkEpoch;
        var n = w->Changed.Length;
        w->Changed.Resize(n + 1);
        w->Changed.Pointer[n] = slot;
    }

    [MethodImpl(Jit.Hot)]
    private static void SweepChanged(GiRoot* root, WorldCtx* w)
    {
        var s = &w->Sources;
        var slots = w->Changed.Pointer;
        var count = w->Changed.Length;
#if NET && ENABLE_CORECLR
        if (count >= (w->BulkFloor == 0 ? BulkFloor : w->BulkFloor)) count = SweepBulk(root, w, slots, count);
#endif
        for (var i = 0; i < count; i++)
        {
#if NET && ENABLE_CORECLR
            if (i + PrefetchAhead < count) PrefetchRecordTarget(w, slots[i + PrefetchAhead]);
#endif
            var entry = EntryOf(s, slots[i]);
            SweepEntryAt(root, w, &entry);
        }
        w->Changed.Resize(root, 0);
    }

    [MethodImpl(Jit.Inline)]
    private static DepositRecord TargetOf(WorldCtx* w, SweepEntry* entry)
    {
        var layer = (byte)entry->Meta;
        var alive = (byte)(entry->Meta >> 24);
        DepositRecord target = default;
        if (alive != 0)
        {
            target.Layer = layer;
            target.Stamp = (byte)(entry->Meta >> 8);
            target.Gain = (sbyte)(entry->Meta >> 16);
            target.Alive = alive;
            target.Angle = (ushort)(entry->Shape & w->Recipes[layer].TurnMask);
            target.Scale = (ushort)(entry->Shape >> 16);
        }

        return target;
    }

    [MethodImpl(Jit.Inline)]
    private static DepositRecord KeyOf(WorldCtx* w, GridCtx* g, SweepEntry* entry, in DepositRecord target)
    {
        var key = target;
        if (key.Alive != 0)
        {
            var mask = w->Recipes[key.Layer].AnchorMask;
            key.Ax = TileBake.AnchorQ8(entry->X, g->OriginX, g->ScaleQ8, mask);
            key.Ay = TileBake.AnchorQ8(entry->Y, g->OriginY, g->ScaleQ8, mask);
        }

        return key;
    }

    [MethodImpl(Jit.Inline)]
    private static bool Same(DepositRecord* rec, in DepositRecord key)
    {
        fixed (DepositRecord* k = &key)
        {
            return *(ulong*)rec == *(ulong*)k && ((ulong*)rec)[1] == ((ulong*)k)[1];
        }
    }

    [MethodImpl(Jit.Hot)]
    private static void SweepEntryAt(GiRoot* root, WorldCtx* w, SweepEntry* entry)
    {
        var target = TargetOf(w, entry);
        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            if (g->ScaleQ8 == 0) continue;
            var rec = RecordOf(g, entry->Slot);
            var key = KeyOf(w, g, entry, in target);
            if (Same(rec, in key)) continue;
            if (!TryEmitBoxMove(root, w, g, rec, in key))
            {
                EmitDelta(root, w, gi, in *rec, -1);
                EmitDelta(root, w, gi, in key, 1);
            }
            *rec = key;
        }
    }

    [MethodImpl(Jit.Hot)]
    private static bool TryEmitBoxMove(GiRoot* root, WorldCtx* w, GridCtx* g, DepositRecord* rec, in DepositRecord key)
    {
        if (rec->Alive == 0 || key.Alive == 0 ||
            rec->Layer != key.Layer || rec->Stamp != key.Stamp || rec->Gain != key.Gain ||
            rec->Angle != key.Angle || rec->Scale != key.Scale)
            return false;
        if (key.Angle != 0 || key.Gain == 0 || !TileBake.LanesSupported) return false;

        var v = StampCatalog.Get(w, key.Stamp);
        if (v->Kind != StampKind.ConstantRectangle) return false;

        var sampling = (int)Math.Min(((long)g->ScaleQ8 * key.Scale) >> 8, int.MaxValue);
        if (sampling == 0) return true;

        TileBake.SpanAnchored(rec->Ax, v->OriginQ8X, v->Width, sampling, g->Size, true, TileBake.MaxExtent,
            out var pox, out var fox, out var eox, out var ox0, out var ox1);
        TileBake.SpanAnchored(rec->Ay, v->OriginQ8Y, v->Height, sampling, g->Size, true, TileBake.MaxExtent,
            out var poy, out var foy, out var eoy, out var oy0, out var oy1);
        TileBake.SpanAnchored(key.Ax, v->OriginQ8X, v->Width, sampling, g->Size, true, TileBake.MaxExtent,
            out var pnx, out var fnx, out var enx, out var nx0, out var nx1);
        TileBake.SpanAnchored(key.Ay, v->OriginQ8Y, v->Height, sampling, g->Size, true, TileBake.MaxExtent,
            out var pny, out var fny, out var eny, out var ny0, out var ny1);
        if (ox0 < 0 || oy0 < 0 || ox1 > g->Size || oy1 > g->Size) return false;
        if (nx0 < 0 || ny0 < 0 || nx1 > g->Size || ny1 > g->Size) return false;
        if (!WidePlaceOf(g, pox, poy, fox, foy, eox, eoy, TileBake.FuseLaneCount, out var oldPlace)) return false;
        if (!WidePlaceOf(g, pnx, pny, fnx, fny, enx, eny, TileBake.FuseLaneCount, out var newPlace)) return false;

        if (oldPlace.Tile != newPlace.Tile) return false;

#if NET && ENABLE_CORECLR
        if (Vector128.IsHardwareAccelerated)
        {
            var unionX0 = Math.Min(oldPlace.LocalX, newPlace.LocalX);
            var unionX1 = Math.Max(oldPlace.LocalX + oldPlace.CellsX, newPlace.LocalX + newPlace.CellsX);
            if (unionX1 - unionX0 <= TileBake.FuseLaneCount)
            {
                var layer = g->Layers + key.Layer;
                var existing = layer->SetOf(oldPlace.Tile);
                var single = Math.Abs((long)v->Constant * key.Gain);
                if ((existing == null || existing->Stale != 0 ? 0L : existing->BoundI) + single * 2L <=
                    PlaneFold.LimitI(&layer->Store))
                {
                    var ld = EnsureDirty(root, g, key.Layer);
                    if (ld->Epochs == null) EnsureEpochs(root, g, ld);
                    EmitFusedBoxMove12(root, g, ld, in oldPlace, in newPlace, v->Constant, key.Gain, unionX0, unionX1);
                    return true;
                }
            }
        }
#endif
        if (oldPlace.CellsX > TileBake.LaneCount || newPlace.CellsX > TileBake.LaneCount) return false;

        var layerData = EnsureDirty(root, g, key.Layer);
        if (layerData->Epochs == null) EnsureEpochs(root, g, layerData);
        var weights = stackalloc int[TileBake.LaneCount];
        var lanes = stackalloc int[TileBake.LaneCount];
        var target = default(NarrowTarget);
        var gain = key.Gain;
        EmitNarrowBands(root, g, layerData, in oldPlace, v->Constant, -gain, weights, lanes, ref target);
        EmitNarrowBands(root, g, layerData, in newPlace, v->Constant, gain, weights, lanes, ref target);
        return true;
    }

    [MethodImpl(Jit.Hot)]
    private static void EmitDelta(GiRoot* root, WorldCtx* w, int gi, in DepositRecord record, int sign)
    {
        var gain = record.Gain * sign;
        if (gain == 0) return;
        var g = w->Grids + gi;
        var v = StampCatalog.Get(w, record.Stamp);
        if (v->Kind == StampKind.ConstantRectangle && record.Angle == 0)
        {
            EmitBoxFast(root, g, in record, v, gain);
            return;
        }
        var precision = LayerPrecision(w, record.Layer);
        if (!TileBake.PlaceAnchored(record.Ax, record.Ay, g->ScaleQ8, g->Size, v, record.Angle, record.Scale, precision, out var p))
            return;
        var cx0 = Math.Max(p.X0, 0);
        var cy0 = Math.Max(p.Y0, 0);
        var cx1 = Math.Min(p.X1, g->Size);
        var cy1 = Math.Min(p.Y1, g->Size);
        if (cx1 <= cx0 || cy1 <= cy0) return;
        var ld = EnsureDirty(root, g, record.Layer);
        if (ld->Epochs == null)
        {
            var placed = p;
            for (var ty = cy0 >> TileBake.TileBits; ty <= (cy1 - 1) >> TileBake.TileBits && ld->Epochs == null; ty++)
            for (var tx = cx0 >> TileBake.TileBits; tx <= (cx1 - 1) >> TileBake.TileBits; tx++)
                if (TileBake.Touches(&placed, tx << TileBake.TileBits, ty << TileBake.TileBits))
                {
                    EnsureEpochs(root, g, ld);
                    break;
                }
        }
        if (KernelFactory.TryFindTaps(w, gi, record.Stamp, record.Angle, precision, &p, out var taps) ||
            (w->Kernels.CanInsert &&
             KernelFactory.TryGetTaps(root, w, gi, record.Stamp, record.Angle, precision, &p, out taps)))
        {
            EmitKernelTaps(root, g, ld, in taps, p.Px, p.Py, gain);
            return;
        }
        EmitFallback(root, g, ld, &p, gain);
    }

    [MethodImpl(Jit.Hot)]
    private static void EmitBoxFast(GiRoot* root, GridCtx* g, in DepositRecord record, StampVariant* v, int gain)
    {
        var sampling = (int)Math.Min(((long)g->ScaleQ8 * record.Scale) >> 8, int.MaxValue);
        if (sampling == 0) return;

        TileBake.SpanAnchored(record.Ax, v->OriginQ8X, v->Width, sampling, g->Size, true, TileBake.MaxExtent,
            out var px, out var fx, out var extentX, out var x0, out var x1);
        TileBake.SpanAnchored(record.Ay, v->OriginQ8Y, v->Height, sampling, g->Size, true, TileBake.MaxExtent,
            out var py, out var fy, out var extentY, out var y0, out var y1);
        var cx0 = Math.Max(x0, 0);
        var cy0 = Math.Max(y0, 0);
        var cx1 = Math.Min(x1, g->Size);
        var cy1 = Math.Min(y1, g->Size);
        if (cx1 <= cx0 || cy1 <= cy0) return;

        var ld = EnsureDirty(root, g, record.Layer);
        if (ld->Epochs == null) EnsureEpochs(root, g, ld);
        if (cx0 == x0 && cy0 == y0 && cx1 == x1 && cy1 == y1 && TileBake.LanesSupported &&
            EmitBoxNarrow(root, g, ld, px, py, fx, fy, extentX, extentY, v->Constant, gain))
            return;

        EmitBoxDelta(root, g, ld, px, py, fx, fy, extentX, extentY, cx0, cy0, cx1, cy1, v->Constant, gain);
    }

    [MethodImpl(Jit.Inline)]
    private static int* IntPlane(GiRoot* root, GridCtx* g, LayerData* ld, int tile, int amount)
    {
        var set = EnsureSet(root, g, ld, tile);
        PrepareTransientSet(root, ld, set);
        PlaneFold.ChargeI(root, &ld->Store, set, amount);
        return ld->Store.Cells(*set).I;
    }

    [MethodImpl(Jit.Hot)]
    private static long* QPlane(GiRoot* root, LayerData* ld, TilePlanes* set, bool tent, long amount)
    {
        PrepareTransientSet(root, ld, set);
        if (tent) ld->Store.EnsureT(root, ref *set);
        else ld->Store.EnsureB(root, ref *set);
        PlaneFold.ChargeQ40(root, &ld->Store, set, tent, amount);
        var cells = ld->Store.Cells(*set);
        return tent ? cells.T : cells.B;
    }

    private struct NarrowPlace
    {
        public int Fx;
        public int Fy;
        public int LocalX;
        public int LocalY;
        public int CellsX;
        public int CellsY;
        public int Column;
        public int Tile;
        public int FullX;
        public int FullY;
        public int TailX;
        public int TailY;
    }

    private struct NarrowTarget
    {
        public int* Plane;
        public TilePlanes* Set;
        public int Dirty;
    }

    [MethodImpl(Jit.Hot)]
    private static bool WidePlaceOf(
        GridCtx* g, int px, int py, int fx, int fy, int extentX, int extentY, int maxLanes, out NarrowPlace place)
    {
        place = default;
        var endX = fx + extentX;
        var endY = fy + extentY;
        var fullX = endX >> 8;
        var fullY = endY >> 8;
        var tailX = endX & 255;
        var tailY = endY & 255;
        var cellsX = fullX + (tailX != 0 ? 1 : 0);
        var cellsY = fullY + (tailY != 0 ? 1 : 0);
        if ((fx != 0 && fullX == 0) || (fy != 0 && fullY == 0) || cellsX > maxLanes) return false;

        var localX = px & (TileBake.TileSize - 1);
        var localY = py & (TileBake.TileSize - 1);
        if (localX + cellsX > TileBake.TileSize || localY + cellsY > TileBake.TileSize) return false;

        place = new NarrowPlace
        {
            Fx = fx,
            Fy = fy,
            LocalX = localX,
            LocalY = localY,
            CellsX = cellsX,
            CellsY = cellsY,
            Column = Math.Min(localX, TileBake.TileSize - TileBake.LaneCount),
            Tile = (py >> TileBake.TileBits) * g->TilesPerSide + (px >> TileBake.TileBits),
            FullX = fullX,
            FullY = fullY,
            TailX = tailX,
            TailY = tailY
        };
        return true;
    }

#if NET && ENABLE_CORECLR
    [MethodImpl(Jit.Hot)]
    private static void EmitFusedBoxMove12(
        GiRoot* root, GridCtx* g, LayerData* ld, in NarrowPlace oldPlace, in NarrowPlace newPlace,
        int constant, int gain, int unionX0, int unionX1)
    {
        var column = Math.Min(unionX0, TileBake.TileSize - TileBake.FuseLaneCount);
        var leadXo = oldPlace.Fx != 0 ? 1 : 0;
        var leadXn = newPlace.Fx != 0 ? 1 : 0;
        TileBake.LaneWeights3Wide(
            column,
            oldPlace.LocalX, oldPlace.LocalX + leadXo, 256 - oldPlace.Fx,
            oldPlace.LocalX + leadXo, oldPlace.LocalX + oldPlace.FullX, 256,
            oldPlace.LocalX + oldPlace.FullX, oldPlace.LocalX + oldPlace.CellsX, oldPlace.TailX,
            out var ow0, out var ow1, out var ow2);
        TileBake.LaneWeights3Wide(
            column,
            newPlace.LocalX, newPlace.LocalX + leadXn, 256 - newPlace.Fx,
            newPlace.LocalX + leadXn, newPlace.LocalX + newPlace.FullX, 256,
            newPlace.LocalX + newPlace.FullX, newPlace.LocalX + newPlace.CellsX, newPlace.TailX,
            out var nw0, out var nw1, out var nw2);

        var o0 = oldPlace.LocalY;
        var o1 = o0 + (oldPlace.Fy != 0 ? 1 : 0);
        var o2 = o0 + oldPlace.FullY;
        var o3 = o0 + oldPlace.CellsY;
        var n0 = newPlace.LocalY;
        var n1 = n0 + (newPlace.Fy != 0 ? 1 : 0);
        var n2 = n0 + newPlace.FullY;
        var n3 = n0 + newPlace.CellsY;
        var ys = stackalloc int[8];
        ys[0] = o0;
        ys[1] = o1;
        ys[2] = o2;
        ys[3] = o3;
        ys[4] = n0;
        ys[5] = n1;
        ys[6] = n2;
        ys[7] = n3;
        for (var i = 1; i < 8; i++)
        {
            var v = ys[i];
            var j = i - 1;
            while (j >= 0 && ys[j] > v)
            {
                ys[j + 1] = ys[j];
                j--;
            }

            ys[j + 1] = v;
        }

        var target = default(NarrowTarget);
        var wrote = false;
        var minY = TileBake.TileSize;
        var maxY = 0;
        for (var k = 0; k < 7; k++)
        {
            var ya = ys[k];
            var yb = ys[k + 1];
            if (yb <= ya) continue;

            var wyO = ya < o0 || ya >= o3 ? 0 : ya < o1 ? 256 - oldPlace.Fy : ya < o2 ? 256 : oldPlace.TailY;
            var wyN = ya < n0 || ya >= n3 ? 0 : ya < n1 ? 256 - newPlace.Fy : ya < n2 ? 256 : newPlace.TailY;
            var d0 = Vector128<int>.Zero;
            var d1 = Vector128<int>.Zero;
            var d2 = Vector128<int>.Zero;
            if (wyN != 0) TileBake.BandLanesWide(nw0, nw1, nw2, constant * wyN, gain, out d0, out d1, out d2);
            if (wyO != 0)
            {
                TileBake.BandLanesWide(ow0, ow1, ow2, constant * wyO, -gain, out var od0, out var od1, out var od2);
                d0 += od0;
                d1 += od1;
                d2 += od2;
            }

            if (Vector128.EqualsAll((d0 | d1) | d2, Vector128<int>.Zero)) continue;

            if (!wrote)
            {
                target.Set = EnsureSet(root, g, ld, oldPlace.Tile);
                PrepareTransientSet(root, ld, target.Set);
                target.Plane = (int*)ld->Store.Int32Planes.Unit(target.Set->I);
                target.Dirty = DirtyIndex(root, g, ld, oldPlace.Tile);
                PlaneFold.ChargeI(root, &ld->Store, target.Set, Math.Abs((long)constant * gain) * 2L);
                wrote = true;
            }

            if (ya < minY) minY = ya;
            if (yb > maxY) maxY = yb;
            TileBake.AddRowsWide(target.Plane, ya, yb, column, d0, d1, d2);
        }

        if (wrote) IncludeRect(ld->Rects.Pointer + target.Dirty, unionX0, minY, unionX1, maxY);
    }

    [MethodImpl(Jit.Hot)]
    private static void EmitNarrowBands12(
        GiRoot* root, GridCtx* g, LayerData* ld, in NarrowPlace place, int constant, int gain)
    {
        var localX = place.LocalX;
        var column = Math.Min(localX, TileBake.TileSize - TileBake.FuseLaneCount);
        var leadX = place.Fx != 0 ? 1 : 0;
        TileBake.LaneWeights3Wide(
            column,
            localX, localX + leadX, 256 - place.Fx,
            localX + leadX, localX + place.FullX, 256,
            localX + place.FullX, localX + place.CellsX, place.TailX,
            out var w0, out var w1, out var w2);
        var leadY = place.Fy != 0 ? 1 : 0;
        int* plane = null;
        var dirty = 0;
        for (var band = 0; band < 3; band++)
        {
            int rowLo;
            int rowHi;
            int weightY;
            if (band == 0)
            {
                rowLo = place.LocalY;
                rowHi = place.LocalY + leadY;
                weightY = 256 - place.Fy;
            }
            else if (band == 1)
            {
                rowLo = place.LocalY + leadY;
                rowHi = place.LocalY + place.FullY;
                weightY = 256;
            }
            else
            {
                rowLo = place.LocalY + place.FullY;
                rowHi = rowLo + (place.TailY != 0 ? 1 : 0);
                weightY = place.TailY;
            }

            if (rowHi <= rowLo) continue;

            TileBake.BandLanesWide(w0, w1, w2, constant * weightY, gain, out var d0, out var d1, out var d2);
            if (Vector128.EqualsAll((d0 | d1) | d2, Vector128<int>.Zero)) continue;

            if (plane == null)
            {
                var set = EnsureSet(root, g, ld, place.Tile);
                PrepareTransientSet(root, ld, set);
                plane = (int*)ld->Store.Int32Planes.Unit(set->I);
                dirty = DirtyIndex(root, g, ld, place.Tile);
                PlaneFold.ChargeI(root, &ld->Store, set, Math.Abs(constant * gain));
            }

            TileBake.AddRowsWide(plane, rowLo, rowHi, column, d0, d1, d2);
        }

        if (plane != null)
            IncludeRect(ld->Rects.Pointer + dirty,
                localX, place.LocalY, localX + place.CellsX, place.LocalY + place.CellsY);
    }
#endif

    [MethodImpl(Jit.Hot)]
    private static void EmitNarrowBands(
        GiRoot* root, GridCtx* g, LayerData* ld, in NarrowPlace place, int constant, int gain, int* weights, int* lanes,
        ref NarrowTarget target)
    {
        var localX = place.LocalX;
        var leadX = place.Fx != 0 ? 1 : 0;
        TileBake.LaneWeights3(
            place.Column,
            localX, localX + leadX, 256 - place.Fx,
            localX + leadX, localX + place.FullX, 256,
            localX + place.FullX, localX + place.FullX + (place.TailX != 0 ? 1 : 0), place.TailX,
            weights);
        var leadY = place.Fy != 0 ? 1 : 0;
        var wrote = false;
        for (var band = 0; band < 3; band++)
        {
            int rowLo;
            int rowHi;
            int weightY;
            if (band == 0)
            {
                rowLo = place.LocalY;
                rowHi = place.LocalY + leadY;
                weightY = 256 - place.Fy;
            }
            else if (band == 1)
            {
                rowLo = place.LocalY + leadY;
                rowHi = place.LocalY + place.FullY;
                weightY = 256;
            }
            else
            {
                rowLo = place.LocalY + place.FullY;
                rowHi = rowLo + (place.TailY != 0 ? 1 : 0);
                weightY = place.TailY;
            }

            if (rowHi <= rowLo || !TileBake.BandLanes(weights, constant * weightY, gain, lanes)) continue;

            if (!wrote)
            {
                if (target.Plane == null)
                {
                    target.Set = EnsureSet(root, g, ld, place.Tile);
                    PrepareTransientSet(root, ld, target.Set);
                    target.Plane = (int*)ld->Store.Int32Planes.Unit(target.Set->I);
                    target.Dirty = DirtyIndex(root, g, ld, place.Tile);
                }

                PlaneFold.ChargeI(root, &ld->Store, target.Set, Math.Abs(constant * gain));
            }

            TileBake.AddRows(target.Plane, rowLo, rowHi, place.Column, lanes);
            wrote = true;
        }

        if (wrote)
            IncludeRect(ld->Rects.Pointer + target.Dirty,
                localX, place.LocalY, localX + place.CellsX, place.LocalY + place.CellsY);
    }

    [MethodImpl(Jit.Hot)]
    private static bool EmitBoxNarrow(
        GiRoot* root, GridCtx* g, LayerData* ld, int px, int py, int fx, int fy, int extentX, int extentY, int constant, int gain)
    {
        if (!WidePlaceOf(g, px, py, fx, fy, extentX, extentY, TileBake.FuseLaneCount, out var place)) return false;

#if NET && ENABLE_CORECLR
        if (place.CellsX > TileBake.LaneCount)
        {
            if (!Vector128.IsHardwareAccelerated) return false;
            EmitNarrowBands12(root, g, ld, in place, constant, gain);
            return true;
        }
#endif
        var weights = stackalloc int[TileBake.LaneCount];
        var lanes = stackalloc int[TileBake.LaneCount];
        var target = default(NarrowTarget);
        EmitNarrowBands(root, g, ld, in place, constant, gain, weights, lanes, ref target);
        return true;
    }

    [MethodImpl(Jit.Hot)]
    private static void EmitBoxDelta(GiRoot* root,
        GridCtx* g, LayerData* ld, int px, int py, int fx, int fy, int extentX, int extentY,
        int cx0, int cy0, int cx1, int cy1, int constant, int gain)
    {
        var xLo = stackalloc int[3];
        var xHi = stackalloc int[3];
        var xWeight = stackalloc int[3];
        var yLo = stackalloc int[3];
        var yHi = stackalloc int[3];
        var yWeight = stackalloc int[3];
        var tps = g->TilesPerSide;
        var lanes = stackalloc int[TileBake.LaneCount];
        var laneWeights = stackalloc int[TileBake.LaneCount];
        for (var ty = cy0 >> TileBake.TileBits; ty <= (cy1 - 1) >> TileBake.TileBits; ty++)
        for (var tx = cx0 >> TileBake.TileBits; tx <= (cx1 - 1) >> TileBake.TileBits; tx++)
        {
            var tileX0 = tx << TileBake.TileBits;
            var tileY0 = ty << TileBake.TileBits;
            var liveX = TileBake.ClipBands(px, fx, extentX, tileX0, tileX0 + TileBake.TileSize, xLo, xHi, xWeight);
            var liveY = TileBake.ClipBands(py, fy, extentY, tileY0, tileY0 + TileBake.TileSize, yLo, yHi, yWeight);
            if (liveX == 0 || liveY == 0) continue;

            var tile = ty * tps + tx;
            var narrow = TileBake.LanesSupported && xHi[liveX - 1] - xLo[0] <= TileBake.LaneCount;
            var column = Math.Min(xLo[0], TileBake.TileSize - TileBake.LaneCount);
            var lead = xLo[0] - column;
            var disjoint = narrow;
            if (narrow)
            {
                for (var x = 1; x < liveX; x++)
                    if (xLo[x] < xHi[x - 1])
                        disjoint = false;
                if (disjoint) TileBake.LaneWeights(xLo, xHi, xWeight, liveX, column, laneWeights);
            }

            int* plane = null;
            for (var y = 0; y < liveY; y++)
            {
                var weightY = yWeight[y];
                if (disjoint)
                {
                    if (!TileBake.BandLanes(laneWeights, constant * weightY, gain, lanes)) continue;

                    if (plane == null)
                    {
                        plane = IntPlane(root, g, ld, tile, Math.Abs(constant * gain));
                        DirtyIndex(root, g, ld, tile);
                    }

                    TileBake.AddRows(plane, yLo[y], yHi[y], column, lanes);
                    continue;
                }

                if (narrow)
                {
                    new Span<int>(lanes, TileBake.LaneCount).Clear();
                    var any = 0;
                    for (var x = 0; x < liveX; x++)
                    {
                        var value = TileBake.RoundQ16(constant * xWeight[x] * weightY) * gain;
                        any |= value;
                        for (var lane = xLo[x] - xLo[0] + lead; lane < xHi[x] - xLo[0] + lead; lane++)
                            lanes[lane] += value;
                    }

                    if (any == 0) continue;

                    if (plane == null)
                    {
                        plane = IntPlane(root, g, ld, tile, Math.Abs(constant * gain));
                        DirtyIndex(root, g, ld, tile);
                    }

                    TileBake.AddRows(plane, yLo[y], yHi[y], column, lanes);
                    continue;
                }

                for (var x = 0; x < liveX; x++)
                {
                    var value = TileBake.RoundQ16(constant * xWeight[x] * weightY) * gain;
                    if (value == 0) continue;

                    if (plane == null)
                    {
                        plane = IntPlane(root, g, ld, tile, Math.Abs(constant * gain));
                    DirtyIndex(root, g, ld, tile);
                    }

                    var row0 = yLo[y];
                    var row1 = yHi[y];
                    var col0 = xLo[x];
                    var col1 = xHi[x];
                    for (var row = row0; row < row1; row++)
                        TileBake.AddConstant(plane + row * TileBake.TileSize, col0, col1, value);
                }
            }

            if (plane != null)
            {
                var rect = &ld->Rects.Pointer[ld->InDirty[tile] - 1];
                if (xLo[0] < rect->X0) rect->X0 = xLo[0];
                if (yLo[0] < rect->Y0) rect->Y0 = yLo[0];
                if (xHi[liveX - 1] > rect->X1) rect->X1 = xHi[liveX - 1];
                if (yHi[liveY - 1] > rect->Y1) rect->Y1 = yHi[liveY - 1];
            }
        }
    }

    [MethodImpl(Jit.Hot)]
    private static void EmitKernelTaps(GiRoot* root, GridCtx* g, LayerData* ld, in KernelTaps taps, int px, int py, int gain)
    {
        var kx0 = px + taps.OriginX;
        var ky0 = py + taps.OriginY;
        var kx1 = kx0 + taps.Width;
        var ky1 = ky0 + taps.Height;
        if (kx1 <= 0 || ky1 <= 0 || kx0 >= g->Size || ky0 >= g->Size) return;

        var tx0 = Math.Max(kx0, 0) >> TileBake.TileBits;
        var ty0 = Math.Max(ky0, 0) >> TileBake.TileBits;
        var tx1 = Math.Min(kx1 - 1, g->Size - 1) >> TileBake.TileBits;
        var ty1 = Math.Min(ky1 - 1, g->Size - 1) >> TileBake.TileBits;
        var tps = g->TilesPerSide;
        const int size = TileBake.TileSize;
        var extents = taps.RowExtents;
        var ints = taps.Cells;
        var q40 = taps.Q40;
        var longPlane = taps.Plane == Plane.Tent || taps.Plane == Plane.Bell;

        for (var ty = ty0; ty <= ty1; ty++)
        {
            var ry0 = Math.Max((ty << TileBake.TileBits) - ky0, 0);
            var ry1 = Math.Min((ty << TileBake.TileBits) + size - ky0, taps.Height);
            for (var tx = tx0; tx <= tx1; tx++)
            {
                var tileX0 = tx << TileBake.TileBits;
                var tileY0 = ty << TileBake.TileBits;
                var tile = ty * tps + tx;
                var dirty = -1;
                long* plane = null;
                int* ints32 = null;
                var minX = size;
                var maxX = 0;
                var minY = size;
                var maxY = 0;

                for (var ry = ry0; ry < ry1; ry++)
                {
                    var kxA = Math.Max(extents[2 * ry], tileX0 - kx0);
                    var kxB = Math.Min(extents[2 * ry + 1], tileX0 + size - kx0);
                    if (kxB <= kxA) continue;

                    var ly = ky0 + ry - tileY0;
                    var shift = kx0 - tileX0;
                    if (longPlane)
                    {
                        if (plane == null && !TileBake.AnyNonZero(q40 + ry * taps.Width + kxA, kxB - kxA)) continue;

                        if (plane == null)
                        {
                            var set = EnsureSet(root, g, ld, tile);
                            dirty = DirtyIndex(root, g, ld, tile);
                            plane = QPlane(root, ld, set, taps.Plane == Plane.Tent, Math.Abs(gain) * taps.MaxTapQ40);
                        }

                        var row = q40 + ry * taps.Width;
                        var target = plane + ly * size + shift;
                        for (var kx = kxA; kx < kxB; kx++) target[kx] += row[kx] * gain;
                    }
                    else
                    {
                        if (ints32 == null && !TileBake.AnyNonZero(ints + ry * taps.Width + kxA, kxB - kxA)) continue;

                        if (ints32 == null)
                        {
                            ints32 = IntPlane(root, g, ld, tile, Math.Abs(gain) * taps.MaxTap);
                            dirty = DirtyIndex(root, g, ld, tile);
                        }

                        TileBake.AddScaledRow(ints32 + ly * size + shift + kxA, ints + ry * taps.Width + kxA, kxB - kxA,
                            gain);
                    }

                    if (shift + kxA < minX) minX = shift + kxA;
                    if (shift + kxB > maxX) maxX = shift + kxB;
                    if (ly < minY) minY = ly;
                    if (ly + 1 > maxY) maxY = ly + 1;
                }

                if (dirty < 0) continue;

                var rect = &ld->Rects.Pointer[dirty];
                if (minX < rect->X0) rect->X0 = minX;
                if (minY < rect->Y0) rect->Y0 = minY;
                if (maxX > rect->X1) rect->X1 = maxX;
                if (maxY > rect->Y1) rect->Y1 = maxY;
            }
        }
    }

    [MethodImpl(Jit.Hot)]
    private static void EmitFallback(GiRoot* root, GridCtx* g, LayerData* ld, Placement* p, int gain)
    {
        var cx0 = Math.Max(p->X0, 0);
        var cy0 = Math.Max(p->Y0, 0);
        var cx1 = Math.Min(p->X1, g->Size);
        var cy1 = Math.Min(p->Y1, g->Size);
        var tps = g->TilesPerSide;
        for (var ty = cy0 >> TileBake.TileBits; ty <= (cy1 - 1) >> TileBake.TileBits; ty++)
        for (var tx = cx0 >> TileBake.TileBits; tx <= (cx1 - 1) >> TileBake.TileBits; tx++)
        {
            var tileX0 = tx << TileBake.TileBits;
            var tileY0 = ty << TileBake.TileBits;
            if (!TileBake.Touches(p, tileX0, tileY0)) continue;

            var tile = ty * tps + tx;
            var set = EnsureSet(root, g, ld, tile);
            switch (p->Plane)
            {
                case Plane.Dense when p->Turned:
                    TileBake.EmitTurnedDense(IntPlane(root, g, ld, tile, FallbackCharge * Math.Abs(gain)), tileX0, tileY0, p,
                        gain);
                    break;
                case Plane.Dense:
                    TileBake.EmitRaster(IntPlane(root, g, ld, tile, FallbackCharge * Math.Abs(gain)), tileX0, tileY0, p->Px,
                        p->Py, p->Fx, p->Fy,
                        p->X1, p->Y1, p->Sampling, p->V, gain);
                    break;
                case Plane.Tent when p->Turned:
                    TileBake.EmitTurnedSmooth(QPlane(root, ld, set, true, ((long)FallbackCharge * Math.Abs(gain)) << 40),
                        tileX0, tileY0, p, gain);
                    break;
                case Plane.Tent:
                    TileBake.EmitTent(QPlane(root, ld, set, true, ((long)FallbackCharge * Math.Abs(gain)) << 40), tileX0,
                        tileY0, p->Px, p->Py, p->Fx, p->Fy,
                        p->ExtentX, p->ExtentY, p->V, gain);
                    break;
                case Plane.Bell when p->Turned:
                    TileBake.EmitTurnedSmooth(QPlane(root, ld, set, false, ((long)FallbackCharge * Math.Abs(gain)) << 40),
                        tileX0, tileY0, p, gain);
                    break;
                default:
                    TileBake.EmitBell(QPlane(root, ld, set, false, ((long)FallbackCharge * Math.Abs(gain)) << 40), tileX0,
                        tileY0, p->Px, p->Py, p->Fx, p->Fy,
                        p->ExtentX, p->ExtentY, p->V, gain);
                    break;
            }

            var dirty = DirtyIndex(root, g, ld, tile);
            IncludeRect(ld->Rects.Pointer + dirty, Math.Max(cx0 - tileX0, 0), Math.Max(cy0 - tileY0, 0),
                Math.Min(cx1 - tileX0, TileBake.TileSize), Math.Min(cy1 - tileY0, TileBake.TileSize));
        }
    }

    [MethodImpl(Jit.Inline)]
    private static void IncludeRect(TileRect* rect, int x0, int y0, int x1, int y1)
    {
        rect->X0 = Math.Min(rect->X0, x0);
        rect->Y0 = Math.Min(rect->Y0, y0);
        rect->X1 = Math.Max(rect->X1, x1);
        rect->Y1 = Math.Max(rect->Y1, y1);
    }

    [MethodImpl(Jit.Hot)]
    private static void PublishDirty(GiRoot* root, WorldCtx* w)
    {
        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            for (var l = 0; l < w->LayerCount; l++)
            {
                if (IsDerived(w, l)) continue;

                var ld = g->Layers + l;
                var transient = IsTransient(w, l);
                if (transient) PlanTransient(root, w, gi, g, ld, (byte)l);
                if (ld->InDirty != null) PublishTiles(root, w, g, ld, transient);
                if (transient) CommitTransient(root, g, ld);
            }
        }
    }

    [MethodImpl(Jit.Hot)]
    private static void PublishTiles(GiRoot* root, WorldCtx* w, GridCtx* g, LayerData* ld, bool transient)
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

            var rect = rects + i;
            if (transient) PrepareTransientSet(root, ld, set);
            var outcome = TileBake.Publish(&ld->Store, set, rect->X0, rect->Y0, rect->X1, rect->Y1, w->Tick);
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
            else if ((outcome & ResolveOutcome.Changed) != 0) RefreshNonEmptyTileHash(root, g, ld, tile);
            if ((outcome & ResolveOutcome.Changed) != 0) dirty[kept++] = tile;
        }

        ld->Dirty.Resize(root, kept);
        ld->Rects.Resize(root, 0);
    }

    [MethodImpl(Jit.Hot)]
    private static void PrepareTransientSet(GiRoot* root, LayerData* ld, TilePlanes* set)
    {
        if (set->Stale == 0) return;

        ld->Store.ClearWide(root, set);
        var cells = ld->Store.Cells(*set);
        new Span<int>(cells.I, TileBake.TileSize * TileBake.TileSize).Clear();
        if (cells.T != null) new Span<long>(cells.T, TileBake.TileSize * TileBake.TileSize).Clear();
        if (cells.B != null) new Span<long>(cells.B, TileBake.TileSize * TileBake.TileSize).Clear();
        set->Stale = 0;
    }

    [MethodImpl(Jit.Hot)]
    private static void RetireTransientTile(GiRoot* root, LayerData* ld, TilePlanes* set, int tile)
    {
        set->Stale = 1;
        var n = ld->Stale.Length;
        ld->Stale.Resize(root, n + 1);
        ld->Stale.Pointer[n] = tile;
    }
}
