#if NET
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Gi;

public static unsafe partial class World
{
    [MethodImpl(Jit.Hot)]
    private static int QuantizeLanes(in ColumnField f, float* xs, float* ys, ColumnBlock* b)
    {
        var originX = Vector256.Create(f.OriginX);
        var originY = Vector256.Create(f.OriginY);
        var scale = Vector256.Create(f.ScaleF);
        var outside = Vector256.Create(~(f.Size - 1));
        var last = Vector256.Create(f.Size - 1);
        var tileMask = Vector256.Create(TileBake.TileSize - 1);
        var origin = Vector256.Create(WindowOrigin);
        var rotate = Vector256.Create(7, 0, 1, 2, 3, 4, 5, 6);
        var shift = (byte)f.TileShift;
        var firstOnly = Vector256.Create(-1, 0, 0, 0, 0, 0, 0, 0);
        var zero = Vector256<int>.Zero;
        var tiles = b->Tiles;
        var locals = b->Locals;
        var windows = b->Windows;
        var count = b->Count;
        ulong accepted = 0;
        ulong interior = 0;
        ulong moved = 0;
        var previous = zero;
        var i = 0;
        for (; i + 8 <= count; i += 8)
        {
            var cx = Vector256.ShiftRightArithmetic(
                SimdOps.TruncateToInt32OrMin(Vector256.Floor((Vector256.Load(xs + i) - originX) * scale)),
                8);
            var cy = Vector256.ShiftRightArithmetic(
                SimdOps.TruncateToInt32OrMin(Vector256.Floor((Vector256.Load(ys + i) - originY) * scale)),
                8);
            var inside = Vector256.Equals((cx | cy) & outside, zero);
            var border = Vector256.Equals(cx, zero) | Vector256.Equals(cx, last) | Vector256.Equals(cy, zero) |
                         Vector256.Equals(cy, last);
            var lx = cx & tileMask;
            var ly = cy & tileMask;
            var local = Vector256.ShiftLeft(ly, TileBake.TileBits) + lx;
            var tile = Vector256.ShiftLeft(Vector256.ShiftRightArithmetic(cy, TileBake.TileBits), shift) +
                       Vector256.ShiftRightArithmetic(cx, TileBake.TileBits);
            var rotated = Vector256.Shuffle(tile, rotate);
            var shifted = Vector256.ConditionalSelect(firstOnly, i == 0 ? tile : previous, rotated);
            previous = rotated;
            accepted |= (ulong)inside.AsSingle().ExtractMostSignificantBits() << i;
            interior |= (ulong)Vector256.AndNot(inside, border).AsSingle().ExtractMostSignificantBits() << i;
            moved |= (ulong)(~Vector256.Equals(tile, shifted).AsSingle().ExtractMostSignificantBits() & 0xFFu) << i;
            tile.Store(tiles + i);
            local.Store(locals + i);
            (local + Vector256.ShiftLeft(ly, 3) + origin).Store(windows + i);
        }

        b->Accepted = accepted;
        b->Interior = interior;
        b->Moved = moved;
        return i;
    }

    [MethodImpl(Jit.Hot)]
    private static bool GradientWindowGroup(
        in ColumnField f, ColumnBlock* b, int at, int l, short* values, float* gradientXs, float* gradientYs,
        short* window, ref int shown)
    {
        if (!Vector256.IsHardwareAccelerated) return false;
        if (((b->Accepted >> l) & 0xFFul) != 0xFFul) return false;

        var tiles = b->Tiles;
        var tile = tiles[l];
        if (Vector256.Equals(Vector256.Load(tiles + l), Vector256.Create(tile)).AsSingle()
                .ExtractMostSignificantBits() != 0xFF) return false;

        if (tile != shown)
        {
            BuildWindow(f, tile, window);
            shown = tile;
        }

        var bytes = Vector256.ShiftLeft(Vector256.Load(b->Windows + l), 1);
        var pair = Vector256.Create(2);
        var rows = Vector256.Create(WindowStride << 1);
        var pairLeft = GatherOffsets((int*)window, bytes - pair);
        var centre = Vector256.ShiftRightArithmetic(pairLeft, 16);
        var left = Vector256.ShiftRightArithmetic(Vector256.ShiftLeft(pairLeft, 16), 16);
        var right = WindowTap(window, bytes + pair);
        var below = WindowTap(window, bytes + rows);
        var above = WindowTap(window, bytes - rows);
        if (values != null) Vector256.Narrow(centre, centre).GetLower().Store(values + at + l);
        var unit = Vector256.Create(f.Unit);
        (Vector256.ConvertToSingle(right - left) * unit).Store(gradientXs + at + l);
        (Vector256.ConvertToSingle(below - above) * unit).Store(gradientYs + at + l);
        return true;
    }

    [MethodImpl(Jit.Inline)]
    private static Vector256<int> WindowTap(short* window, Vector256<int> byteOffsets)
    {
        var raw = GatherOffsets((int*)window, byteOffsets);
        return Vector256.ShiftRightArithmetic(Vector256.ShiftLeft(raw, 16), 16);
    }
    [MethodImpl(Jit.Inline)]
    private static Vector256<int> GatherOffsets(int* words, Vector256<int> byteOffsets)
    {
        if (Avx2.IsSupported) return Avx2.GatherVector256(words, byteOffsets, 1);
        var bytes = (byte*)words;
        return Vector256.Create(
            *(int*)(bytes + byteOffsets.GetElement(0)),
            *(int*)(bytes + byteOffsets.GetElement(1)),
            *(int*)(bytes + byteOffsets.GetElement(2)),
            *(int*)(bytes + byteOffsets.GetElement(3)),
            *(int*)(bytes + byteOffsets.GetElement(4)),
            *(int*)(bytes + byteOffsets.GetElement(5)),
            *(int*)(bytes + byteOffsets.GetElement(6)),
            *(int*)(bytes + byteOffsets.GetElement(7)));
    }

    [MethodImpl(Jit.Inline)]
    private static Vector256<int> GatherTable(int* table, Vector256<int> lanes)
    {
        if (Avx2.IsSupported) return Avx2.GatherVector256(table, lanes, 4);
        return Vector256.Create(
            table[lanes.GetElement(0)],
            table[lanes.GetElement(1)],
            table[lanes.GetElement(2)],
            table[lanes.GetElement(3)],
            table[lanes.GetElement(4)],
            table[lanes.GetElement(5)],
            table[lanes.GetElement(6)],
            table[lanes.GetElement(7)]);
    }

    [MethodImpl(Jit.Hot)]
    private static bool GradientGatherLanes(
        in ColumnField f, ColumnBlock* b, int at, int l, short* values, float* gradientXs, float* gradientYs)
    {
        if (!Vector256.IsHardwareAccelerated || f.Wide == 0 || f.Table == null) return false;
        if (((b->Accepted >> l) & 0xFFul) != 0xFFul) return false;

        var tiles = Vector256.Load(b->Tiles + l);
        var local = Vector256.Load(b->Locals + l);
        var tileMask = Vector256.Create(TileBake.TileSize - 1);
        var one = Vector256.Create(1);
        var minusOne = Vector256.Create(-1);
        var zero = Vector256<int>.Zero;
        var edge = tileMask;
        var row = Vector256.Create(TileBake.TileSize);
        var lx = Vector256.BitwiseAnd(local, tileMask);
        var ly = Vector256.ShiftRightArithmetic(local, TileBake.TileBits);
        var tx = Vector256.BitwiseAnd(tiles, Vector256.Create(f.TilesPerSide - 1));
        var ty = Vector256.ShiftRightArithmetic(tiles, f.TileShift);
        var cx = Vector256.ShiftLeft(tx, TileBake.TileBits) + lx;
        var cy = Vector256.ShiftLeft(ty, TileBake.TileBits) + ly;
        var last = Vector256.Create(f.Size - 1);
        var baseBytes = PageTapBases(f, tiles, out var present);
        var centre = PageTap(f, baseBytes, Vector256.ShiftLeft(local, 1), present);

        var rightCross = Vector256.Equals(lx, edge);
        var rightInvalid = Vector256.Equals(cx, last);
        var rightBase = baseBytes;
        var rightPresent = present;
        if (rightCross.AsSingle().ExtractMostSignificantBits() != 0)
        {
            rightBase = PageTapBases(f, tiles + (Vector256.AndNot(rightCross, rightInvalid) & one),
                out rightPresent);
        }

        var right = PageTap(f, rightBase,
            Vector256.ShiftLeft(local + one + (rightCross & Vector256.Create(-TileBake.TileSize)), 1),
            Vector256.AndNot(rightPresent, rightInvalid));

        var leftCross = Vector256.Equals(lx, zero);
        var leftInvalid = Vector256.Equals(cx, zero);
        var leftBase = baseBytes;
        var leftPresent = present;
        if (leftCross.AsSingle().ExtractMostSignificantBits() != 0)
        {
            leftBase = PageTapBases(f, tiles + (Vector256.AndNot(leftCross, leftInvalid) & minusOne),
                out leftPresent);
        }

        var left = PageTap(f, leftBase,
            Vector256.ShiftLeft(local - one + (leftCross & row), 1),
            Vector256.AndNot(leftPresent, leftInvalid));

        var belowCross = Vector256.Equals(ly, edge);
        var belowInvalid = Vector256.Equals(cy, last);
        var belowBase = baseBytes;
        var belowPresent = present;
        if (belowCross.AsSingle().ExtractMostSignificantBits() != 0)
        {
            belowBase = PageTapBases(f, tiles + (Vector256.AndNot(belowCross, belowInvalid) & Vector256.Create(f.TilesPerSide)),
                out belowPresent);
        }

        var below = PageTap(f, belowBase,
            Vector256.ShiftLeft(local + row + (belowCross & Vector256.Create(-Cells)), 1),
            Vector256.AndNot(belowPresent, belowInvalid));

        var aboveCross = Vector256.Equals(ly, zero);
        var aboveInvalid = Vector256.Equals(cy, zero);
        var aboveBase = baseBytes;
        var abovePresent = present;
        if (aboveCross.AsSingle().ExtractMostSignificantBits() != 0)
        {
            aboveBase = PageTapBases(f, tiles - (Vector256.AndNot(aboveCross, aboveInvalid) & Vector256.Create(f.TilesPerSide)),
                out abovePresent);
        }

        var above = PageTap(f, aboveBase,
            Vector256.ShiftLeft(local - row + (aboveCross & Vector256.Create(Cells)), 1),
            Vector256.AndNot(abovePresent, aboveInvalid));

        if (values != null) Vector256.Narrow(centre, centre).GetLower().Store(values + at + l);
        var unit = Vector256.Create(f.Unit);
        (Vector256.ConvertToSingle(right - left) * unit).Store(gradientXs + at + l);
        (Vector256.ConvertToSingle(below - above) * unit).Store(gradientYs + at + l);
        return true;
    }

    [MethodImpl(Jit.Hot)]
    private static bool SenseGatherLanes(in ColumnField f, ColumnBlock* b, int at, int l, short* values)
    {
        if (!Vector256.IsHardwareAccelerated || f.Wide == 0 || f.Table == null) return false;
        if (((b->Accepted >> l) & 0xFFul) != 0xFFul) return false;

        var tiles = Vector256.Load(b->Tiles + l);
        var offsets = Vector256.ShiftLeft(Vector256.Load(b->Locals + l), 1);
        var tile = tiles.GetElement(0);
        Vector256<int> centre;
        if (Vector256.Equals(tiles, Vector256.Create(tile)).AsSingle().ExtractMostSignificantBits() == 0xFF)
        {
            var page = f.PageAt(tile);
            if (page == null)
            {
                Vector256.Narrow(Vector256<int>.Zero, Vector256<int>.Zero).GetLower().Store(values + at + l);
                return true;
            }

            var raw = GatherOffsets((int*)page, offsets);
            centre = Vector256.ShiftRightArithmetic(Vector256.ShiftLeft(raw, 16), 16);
        }
        else
        {
            centre = PageTap(f, PageTapBases(f, tiles, out var present), offsets, present);
        }

        Vector256.Narrow(centre, centre).GetLower().Store(values + at + l);
        return true;
    }

    [MethodImpl(Jit.Inline)]
    private static Vector256<int> PageTapBases(in ColumnField f, Vector256<int> tile, out Vector256<int> present)
    {
        var index = GatherTable(f.Table, tile);
        present = Vector256.GreaterThanOrEqual(index, Vector256<int>.Zero);
        return Vector256.ShiftLeft(Vector256.ConditionalSelect(present, index, Vector256<int>.Zero), PageShift);
    }

    [MethodImpl(Jit.Inline)]
    private static Vector256<int> PageTap(in ColumnField f, Vector256<int> baseBytes, Vector256<int> byteOffsets,
        Vector256<int> present)
    {
        var raw = GatherOffsets((int*)f.Pages, baseBytes + byteOffsets);
        return Vector256.BitwiseAnd(Vector256.ShiftRightArithmetic(Vector256.ShiftLeft(raw, 16), 16), present);
    }

    [MethodImpl(Jit.Hot)]
    private static void PrefetchBlock(in ColumnField f, ColumnBlock* b, bool vertical)
    {
        if (!Sse.IsSupported || b->Changes < ScatterChanges || f.Table == null || f.Resident != 0) return;

        var tiles = b->Tiles;
        var locals = b->Locals;
        var accepted = b->Accepted;
        var count = b->Count;
        for (var l = 0; l < count; l++)
        {
            if (((accepted >> l) & 1) == 0) continue;

            var index = f.Table[tiles[l]];
            if (index < 0) continue;

            var at = f.Pages + ((nuint)index << PageShift) + (nuint)locals[l] * sizeof(short);
            Sse.Prefetch0(at);
            if (!vertical) continue;

            Sse.Prefetch0(at - TileBake.TileSize * sizeof(short));
            Sse.Prefetch0(at + TileBake.TileSize * sizeof(short));
        }
    }

    [MethodImpl(Jit.Inline)]
    private static Vector128<int> QuantizeCellIndices128(Vector128<float> scaled)
    {
        var floored = Vector128.Floor(scaled);
        var fixedPoint = Sse2.IsSupported
            ? Sse2.ConvertToVector128Int32WithTruncation(floored)
            : Vector128.ConvertToInt32(floored);
        return Vector128.ShiftRightArithmetic(fixedPoint, 8);
    }

    [MethodImpl(Jit.Hot)]
    private static int QuantizeLanes128(in ColumnField f, float* xs, float* ys, ColumnBlock* b)
    {
        var originX = Vector128.Create(f.OriginX);
        var originY = Vector128.Create(f.OriginY);
        var scale = Vector128.Create(f.ScaleF);
        var maxPos = Vector128.Create(1073741824f);
        var outside = Vector128.Create(~(f.Size - 1));
        var last = Vector128.Create(f.Size - 1);
        var tileMask = Vector128.Create(TileBake.TileSize - 1);
        var origin = Vector128.Create(WindowOrigin);
        var rotate = Vector128.Create(3, 0, 1, 2);
        var shift = (byte)f.TileShift;
        var firstOnly = Vector128.Create(-1, 0, 0, 0);
        var zero = Vector128<int>.Zero;
        var tiles = b->Tiles;
        var locals = b->Locals;
        var windows = b->Windows;
        var count = b->Count;
        ulong accepted = 0;
        ulong interior = 0;
        ulong moved = 0;
        var previous = zero;
        var i = 0;
        for (; i + 4 <= count; i += 4)
        {
            var sx = (Vector128.Load(xs + i) - originX) * scale;
            var sy = (Vector128.Load(ys + i) - originY) * scale;
            var finite = (Vector128.LessThanOrEqual(Vector128.Abs(sx), maxPos) &
                          Vector128.LessThanOrEqual(Vector128.Abs(sy), maxPos)).AsInt32();
            var cx = QuantizeCellIndices128(sx);
            var cy = QuantizeCellIndices128(sy);
            var inside = Vector128.Equals((cx | cy) & outside, zero) & finite;
            var border = Vector128.Equals(cx, zero) | Vector128.Equals(cx, last) | Vector128.Equals(cy, zero) |
                         Vector128.Equals(cy, last);
            var lx = cx & tileMask;
            var ly = cy & tileMask;
            var local = Vector128.ShiftLeft(ly, TileBake.TileBits) + lx;
            var tile = Vector128.ShiftLeft(Vector128.ShiftRightArithmetic(cy, TileBake.TileBits), shift) +
                       Vector128.ShiftRightArithmetic(cx, TileBake.TileBits);
            var rotated = Vector128.Shuffle(tile, rotate);
            var shifted = Vector128.ConditionalSelect(firstOnly, i == 0 ? tile : previous, rotated);
            previous = rotated;
            accepted |= (ulong)inside.AsSingle().ExtractMostSignificantBits() << i;
            interior |= (ulong)Vector128.AndNot(inside, border).AsSingle().ExtractMostSignificantBits() << i;
            moved |= (ulong)(Vector128.Equals(tile, shifted).AsSingle().ExtractMostSignificantBits() ^ 0xFu) << i;
            tile.Store(tiles + i);
            local.Store(locals + i);
            (local + Vector128.ShiftLeft(ly, 3) + origin).Store(windows + i);
        }

        b->Accepted = accepted;
        b->Interior = interior;
        b->Moved = moved;
        return i;
    }

    [MethodImpl(Jit.Hot)]
    private static bool GradientWindowGroup128(
        in ColumnField f, ColumnBlock* b, int at, int l, short* values, float* gradientXs, float* gradientYs,
        short* window, ref int shown)
    {
        if (!Vector128.IsHardwareAccelerated) return false;
        if (((b->Accepted >> l) & 0xFul) != 0xFul) return false;

        var tiles = b->Tiles;
        var tile = tiles[l];
        if (Vector128.Equals(Vector128.Load(tiles + l), Vector128.Create(tile)).AsSingle()
                .ExtractMostSignificantBits() != 0xF) return false;

        if (tile != shown)
        {
            BuildWindow(f, tile, window);
            shown = tile;
        }

        var bytes = Vector128.ShiftLeft(Vector128.Load(b->Windows + l), 1);
        var pair = Vector128.Create(2);
        var rows = Vector128.Create(WindowStride << 1);
        var centre = WindowTap128(window, bytes);
        var right = WindowTap128(window, bytes + pair);
        var left = WindowTap128(window, bytes - pair);
        var below = WindowTap128(window, bytes + rows);
        var above = WindowTap128(window, bytes - rows);
        if (values != null) *(ulong*)(values + at + l) = Vector128.Narrow(centre, centre).AsUInt64().ToScalar();
        var unit = Vector128.Create(f.Unit);
        (Vector128.ConvertToSingle(right - left) * unit).Store(gradientXs + at + l);
        (Vector128.ConvertToSingle(below - above) * unit).Store(gradientYs + at + l);
        return true;
    }

    [MethodImpl(Jit.Inline)]
    private static Vector128<int> WindowTap128(short* window, Vector128<int> byteOffsets)
    {
        var raw = GatherOffsets128((int*)window, byteOffsets);
        return Vector128.ShiftRightArithmetic(Vector128.ShiftLeft(raw, 16), 16);
    }

    [MethodImpl(Jit.Inline)]
    private static Vector128<int> GatherOffsets128(int* words, Vector128<int> byteOffsets)
    {
        var bytes = (byte*)words;
        return Vector128.Create(
            *(int*)(bytes + byteOffsets.GetElement(0)),
            *(int*)(bytes + byteOffsets.GetElement(1)),
            *(int*)(bytes + byteOffsets.GetElement(2)),
            *(int*)(bytes + byteOffsets.GetElement(3)));
    }

    [MethodImpl(Jit.Inline)]
    private static Vector128<int> GatherTable128(int* table, Vector128<int> lanes)
    {
        return Vector128.Create(
            table[lanes.GetElement(0)],
            table[lanes.GetElement(1)],
            table[lanes.GetElement(2)],
            table[lanes.GetElement(3)]);
    }

    [MethodImpl(Jit.Hot)]
    private static bool GradientGatherLanes128(
        in ColumnField f, ColumnBlock* b, int at, int l, short* values, float* gradientXs, float* gradientYs)
    {
        if (!Vector128.IsHardwareAccelerated || f.Wide == 0 || f.Table == null) return false;
        if (((b->Accepted >> l) & 0xFul) != 0xFul) return false;

        var tiles = Vector128.Load(b->Tiles + l);
        var local = Vector128.Load(b->Locals + l);
        var tileMask = Vector128.Create(TileBake.TileSize - 1);
        var one = Vector128.Create(1);
        var minusOne = Vector128.Create(-1);
        var zero = Vector128<int>.Zero;
        var edge = tileMask;
        var row = Vector128.Create(TileBake.TileSize);
        var lx = Vector128.BitwiseAnd(local, tileMask);
        var ly = Vector128.ShiftRightArithmetic(local, TileBake.TileBits);
        var tx = Vector128.BitwiseAnd(tiles, Vector128.Create(f.TilesPerSide - 1));
        var ty = Vector128.ShiftRightArithmetic(tiles, f.TileShift);
        var cx = Vector128.ShiftLeft(tx, TileBake.TileBits) + lx;
        var cy = Vector128.ShiftLeft(ty, TileBake.TileBits) + ly;
        var last = Vector128.Create(f.Size - 1);
        var baseBytes = PageTapBases128(f, tiles, out var present);
        var centre = PageTap128(f, baseBytes, Vector128.ShiftLeft(local, 1), present);

        var rightCross = Vector128.Equals(lx, edge);
        var rightInvalid = Vector128.Equals(cx, last);
        var rightBase = baseBytes;
        var rightPresent = present;
        if (rightCross.AsSingle().ExtractMostSignificantBits() != 0)
        {
            rightBase = PageTapBases128(f, tiles + (Vector128.AndNot(rightCross, rightInvalid) & one),
                out rightPresent);
        }

        var right = PageTap128(f, rightBase,
            Vector128.ShiftLeft(local + one + (rightCross & Vector128.Create(-TileBake.TileSize)), 1),
            Vector128.AndNot(rightPresent, rightInvalid));

        var leftCross = Vector128.Equals(lx, zero);
        var leftInvalid = Vector128.Equals(cx, zero);
        var leftBase = baseBytes;
        var leftPresent = present;
        if (leftCross.AsSingle().ExtractMostSignificantBits() != 0)
        {
            leftBase = PageTapBases128(f, tiles + (Vector128.AndNot(leftCross, leftInvalid) & minusOne),
                out leftPresent);
        }

        var left = PageTap128(f, leftBase,
            Vector128.ShiftLeft(local - one + (leftCross & row), 1),
            Vector128.AndNot(leftPresent, leftInvalid));

        var belowCross = Vector128.Equals(ly, edge);
        var belowInvalid = Vector128.Equals(cy, last);
        var belowBase = baseBytes;
        var belowPresent = present;
        if (belowCross.AsSingle().ExtractMostSignificantBits() != 0)
        {
            belowBase = PageTapBases128(f, tiles + (Vector128.AndNot(belowCross, belowInvalid) & Vector128.Create(f.TilesPerSide)),
                out belowPresent);
        }

        var below = PageTap128(f, belowBase,
            Vector128.ShiftLeft(local + row + (belowCross & Vector128.Create(-Cells)), 1),
            Vector128.AndNot(belowPresent, belowInvalid));

        var aboveCross = Vector128.Equals(ly, zero);
        var aboveInvalid = Vector128.Equals(cy, zero);
        var aboveBase = baseBytes;
        var abovePresent = present;
        if (aboveCross.AsSingle().ExtractMostSignificantBits() != 0)
        {
            aboveBase = PageTapBases128(f, tiles - (Vector128.AndNot(aboveCross, aboveInvalid) & Vector128.Create(f.TilesPerSide)),
                out abovePresent);
        }

        var above = PageTap128(f, aboveBase,
            Vector128.ShiftLeft(local - row + (aboveCross & Vector128.Create(Cells)), 1),
            Vector128.AndNot(abovePresent, aboveInvalid));

        if (values != null) *(ulong*)(values + at + l) = Vector128.Narrow(centre, centre).AsUInt64().ToScalar();
        var unit = Vector128.Create(f.Unit);
        (Vector128.ConvertToSingle(right - left) * unit).Store(gradientXs + at + l);
        (Vector128.ConvertToSingle(below - above) * unit).Store(gradientYs + at + l);
        return true;
    }

    [MethodImpl(Jit.Hot)]
    private static bool SenseGatherLanes128(in ColumnField f, ColumnBlock* b, int at, int l, short* values)
    {
        if (!Vector128.IsHardwareAccelerated || f.Wide == 0 || f.Table == null) return false;
        if (((b->Accepted >> l) & 0xFul) != 0xFul) return false;

        var tiles = Vector128.Load(b->Tiles + l);
        var offsets = Vector128.ShiftLeft(Vector128.Load(b->Locals + l), 1);
        var tile = tiles.GetElement(0);
        Vector128<int> centre;
        if (Vector128.Equals(tiles, Vector128.Create(tile)).AsSingle().ExtractMostSignificantBits() == 0xF)
        {
            var page = f.PageAt(tile);
            if (page == null)
            {
                *(ulong*)(values + at + l) = 0;
                return true;
            }

            var raw = GatherOffsets128((int*)page, offsets);
            centre = Vector128.ShiftRightArithmetic(Vector128.ShiftLeft(raw, 16), 16);
        }
        else
        {
            centre = PageTap128(f, PageTapBases128(f, tiles, out var present), offsets, present);
        }

        *(ulong*)(values + at + l) = Vector128.Narrow(centre, centre).AsUInt64().ToScalar();
        return true;
    }

    [MethodImpl(Jit.Inline)]
    private static Vector128<int> PageTapBases128(in ColumnField f, Vector128<int> tile, out Vector128<int> present)
    {
        var index = GatherTable128(f.Table, tile);
        present = Vector128.GreaterThanOrEqual(index, Vector128<int>.Zero);
        return Vector128.ShiftLeft(Vector128.ConditionalSelect(present, index, Vector128<int>.Zero), PageShift);
    }

    [MethodImpl(Jit.Inline)]
    private static Vector128<int> PageTap128(in ColumnField f, Vector128<int> baseBytes, Vector128<int> byteOffsets,
        Vector128<int> present)
    {
        var raw = GatherOffsets128((int*)f.Pages, baseBytes + byteOffsets);
        return Vector128.BitwiseAnd(Vector128.ShiftRightArithmetic(Vector128.ShiftLeft(raw, 16), 16), present);
    }
}
#endif
