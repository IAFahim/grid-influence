using System.Runtime.CompilerServices;
namespace Gi;

internal enum StampKind : byte
{
    ConstantRectangle,
    Raster,
    Tent,
    Bell,
    Disk,
    Cone,
    Dome
}

internal unsafe struct StampVariant
{
    public byte Live;
    public StampKind Kind;
    public int Width;
    public int Height;
    public int Pitch;
    public int OriginQ8X;
    public int OriginQ8Y;
    public sbyte Constant;
    public sbyte* Data;
    public sbyte* Mips;
    public int MipCount;
    public int Arc;
    public int ArcCos;
    public int ArcSin;
}

internal static unsafe class StampCatalog
{
    internal const int MaxStamps = ValidationRules.MaxStamps;
    private const int FullArc = ValidationRules.FullArc;

    [MethodImpl(Jit.Hot)]
    internal static StampVariant* Get(WorldCtx* w, byte id)
    {
        return w->Stamps + id;
    }

    [MethodImpl(Jit.Hot)]
    internal static bool Valid(WorldCtx* w, byte id)
    {
        return id != 0 && id < w->StampCount && w->Stamps[id].Live != 0;
    }

    [MethodImpl(Jit.Hot)]
    internal static ulong Fingerprint(WorldCtx* w, byte id)
    {
        var v = w->Stamps + id;
        var hash = Header(v->Kind, v->Width, v->Height, v->Pitch, v->OriginQ8X, v->OriginQ8Y, v->Constant, v->Arc);
        if (v->Data == null) return hash;

        var bordered = v->Data - v->Pitch - 1;
        var end = bordered + (long)v->Pitch * (v->Height + 2);
        for (var p = bordered; p < end; p++) hash = (hash ^ (ulong)*p) * PageHash.Prime;
        return hash;
    }

    [MethodImpl(Jit.Hot)]
    internal static ulong Fingerprint(StampKind kind, int width, int height, sbyte value, int arc, sbyte* samples)
    {
        var raster = kind == StampKind.Raster || kind == StampKind.Bell;
        var hash = Header(kind, width, height, raster ? width + 2 : 0, -(width * 128), -(height * 128), value, arc);
        if (!raster) return hash;
        var row = stackalloc sbyte[width];
        var pitch = width + 2;
        for (var i = 0; i < pitch; i++) hash *= PageHash.Prime;
        for (var y = 0; y < height; y++)
        {
            if (kind == StampKind.Raster) new ReadOnlySpan<sbyte>(samples + (long)y * width, width).CopyTo(new Span<sbyte>(row, width));
            else
                for (var x = 0; x < width; x++) row[x] = TileBake.BellSample(x, y, width, height, value);
            hash *= PageHash.Prime;
            for (var x = 0; x < width; x++) hash = (hash ^ (ulong)row[x]) * PageHash.Prime;
            hash *= PageHash.Prime;
        }

        for (var i = 0; i < pitch; i++) hash *= PageHash.Prime;
        return hash;
    }

    [MethodImpl(Jit.Hot)]
    internal static bool Producible(StampKind kind, int width, int height, sbyte value, int arc, sbyte* samples)
    {
        switch (kind)
        {
            case StampKind.ConstantRectangle:
            case StampKind.Tent:
            case StampKind.Bell:
                return ValidationRules.IsAxis(width) && ValidationRules.IsAxis(height) && arc == 0;
            case StampKind.Raster:
                if (!ValidationRules.IsAxis(width) || !ValidationRules.IsAxis(height) || arc != 0 || value != 0) return false;
                for (var i = 1; i < width * height; i++)
                    if (samples[i] != samples[0])
                        return true;
                return false;
            case StampKind.Disk:
            case StampKind.Cone:
            case StampKind.Dome:
                if (width != height || (width & 1) != 0 || !ValidationRules.IsRadius(width >> 1)) return false;
                if (arc == 0) return true;
                var degrees = (int)(((long)arc * FullArc + 32767) / 32768);
                return degrees > 0 && degrees < FullArc && degrees * 32768 / FullArc == arc;
            default:
                return false;
        }
    }

    [MethodImpl(Jit.Hot)]
    private static ulong Header(StampKind kind, int width, int height, int pitch, int originX, int originY, sbyte value, int arc)
    {
        var hash = PageHash.Offset;
        hash = Mix(hash, (byte)kind);
        hash = Mix(hash, width);
        hash = Mix(hash, height);
        hash = Mix(hash, pitch);
        hash = Mix(hash, originX);
        hash = Mix(hash, originY);
        hash = Mix(hash, value);
        return Mix(hash, arc);
    }

    [MethodImpl(Jit.Hot)]
    private static ulong Mix(ulong hash, int value)
    {
        hash = (hash ^ (ulong)(value & 0xFF)) * PageHash.Prime;
        hash = (hash ^ (ulong)((value >> 8) & 0xFF)) * PageHash.Prime;
        hash = (hash ^ (ulong)((value >> 16) & 0xFF)) * PageHash.Prime;
        hash = (hash ^ (ulong)((value >> 24) & 0xFF)) * PageHash.Prime;
        return hash;
    }

    [MethodImpl(Jit.Hot)]
    internal static bool Free(WorldCtx* w, byte id)
    {
        if (!Valid(w, id) || World.UsesStamp(w, id)) return false;

        var v = w->Stamps + id;
        if (v->Data != null) NativeHeap.Free(v->Data - v->Pitch - 1);
        if (v->Mips != null) NativeHeap.Free(v->Mips);
        *v = default;
        w->Kernels.RequestFlush();
        return true;
    }

    [MethodImpl(Jit.Hot)]
    internal static void Release(WorldCtx* w)
    {
        if (w->Stamps == null) return;
        for (var id = 1; id < w->StampCount; id++)
        {
            var v = w->Stamps + id;
            if (v->Data != null) NativeHeap.Free(v->Data - v->Pitch - 1);
            if (v->Mips != null) NativeHeap.Free(v->Mips);
        }

        NativeHeap.Free(w->Stamps);
        w->Stamps = null;
        w->StampCount = 0;
    }

    [MethodImpl(Jit.Hot)]
    internal static byte Bake(WorldCtx* w, sbyte* data, int width, int height)
    {
        Validate(width, height);

        var uniform = true;
        var first = data[0];
        for (var i = 1; i < width * height; i++)
            if (data[i] != first)
            {
                uniform = false;
                break;
            }

        if (uniform) return Box(w, width, height, first);

        var id = Reserve(w);
        var v = w->Stamps + id;
        v->Kind = StampKind.Raster;
        StoreRaster(v, data, width, height);
        return (byte)id;
    }

    [MethodImpl(Jit.Hot)]
    private static void StoreRaster(StampVariant* v, sbyte* data, int width, int height)
    {
        var pitch = width + 2;
        var basePtr = (sbyte*)NativeHeap.AllocZeroed((nuint)(pitch * (height + 2)));
        for (var y = 0; y < height; y++)
            Buffer.MemoryCopy(
                data + (long)y * width,
                basePtr + (long)(y + 1) * pitch + 1,
                pitch * (height + 2) - ((long)(y + 1) * pitch + 1),
                width);

        v->Width = width;
        v->Height = height;
        v->Pitch = pitch;
        v->OriginQ8X = -(width * 128);
        v->OriginQ8Y = -(height * 128);
        v->Data = basePtr + pitch + 1;
        BakeMips(v, basePtr);
    }

    [MethodImpl(Jit.Hot)]
    private static void BakeMips(StampVariant* v, sbyte* basePtr)
    {
        var levels = stackalloc int[8];
        var count = 0;
        var w = v->Width;
        var h = v->Height;
        while (w > 1 || h > 1)
        {
            w = (w + 1) >> 1;
            h = (h + 1) >> 1;
            levels[count++] = (w + 2) * (h + 2);
        }

        v->MipCount = count;
        if (count == 0) return;

        var total = 0L;
        for (var i = 0; i < count; i++) total += levels[i];
        var mips = (sbyte*)NativeHeap.AllocZeroed((nuint)total);
        var cursor = mips;
        var source = basePtr;
        var sourceWidth = v->Width;
        var sourceHeight = v->Height;
        var sourcePitch = v->Pitch;
        for (var i = 0; i < count; i++)
        {
            var downWidth = (sourceWidth + 1) >> 1;
            var downHeight = (sourceHeight + 1) >> 1;
            var downPitch = downWidth + 2;
            for (var y = 0; y < downHeight; y++)
            for (var x = 0; x < downWidth; x++)
            {
                var sum = 0;
                for (var dy = 0; dy < 2; dy++)
                for (var dx = 0; dx < 2; dx++)
                {
                    var sx = x * 2 + dx;
                    var sy = y * 2 + dy;
                    if (sx < sourceWidth && sy < sourceHeight)
                        sum += source[(sy + 1) * sourcePitch + sx + 1];
                }

                cursor[(y + 1) * downPitch + x + 1] = Average(sum, 4);
            }

            source = cursor;
            sourceWidth = downWidth;
            sourceHeight = downHeight;
            sourcePitch = downPitch;
            cursor += downPitch * (downHeight + 2);
        }

        v->Mips = mips;
    }

    [MethodImpl(Jit.Hot)]
    private static sbyte Average(int sum, int n)
    {
        return (sbyte)(sum < 0 ? -((-sum + (n >> 1)) / n) : (sum + (n >> 1)) / n);
    }

    [MethodImpl(Jit.Hot)]
    internal static byte Box(WorldCtx* w, int width, int height, sbyte value)
    {
        Validate(width, height);

        var id = Reserve(w);
        var v = w->Stamps + id;
        v->Kind = StampKind.ConstantRectangle;
        v->Width = width;
        v->Height = height;
        v->OriginQ8X = -(width * 128);
        v->OriginQ8Y = -(height * 128);
        v->Constant = value;
        return (byte)id;
    }

    [MethodImpl(Jit.Hot)]
    internal static byte Tent(WorldCtx* w, int width, int height, sbyte value)
    {
        Validate(width, height);

        var id = Reserve(w);
        var v = w->Stamps + id;
        v->Kind = StampKind.Tent;
        v->Width = width;
        v->Height = height;
        v->OriginQ8X = -(width * 128);
        v->OriginQ8Y = -(height * 128);
        v->Constant = value;
        return (byte)id;
    }

    [MethodImpl(Jit.Hot)]
    internal static byte Bell(WorldCtx* w, int width, int height, sbyte value)
    {
        Validate(width, height);

        var id = Reserve(w);
        var v = w->Stamps + id;
        v->Kind = StampKind.Bell;
        v->Constant = value;
        var samples = (sbyte*)NativeHeap.AlignedAlloc((nuint)(width * height));
        TileBake.BellSamples(samples, width, height, value);
        StoreRaster(v, samples, width, height);
        NativeHeap.AlignedFree(samples);
        return (byte)id;
    }

    [MethodImpl(Jit.Hot)]
    internal static byte Round(WorldCtx* w, StampKind kind, int radius, sbyte value, int arc)
    {
        if (!ValidationRules.IsRadius(radius)) throw new ArgumentOutOfRangeException(nameof(radius));
        if (!ValidationRules.IsArc(arc)) throw new ArgumentOutOfRangeException(nameof(arc));

        var id = Reserve(w);
        var v = w->Stamps + id;
        v->Kind = kind;
        v->Width = 2 * radius;
        v->Height = 2 * radius;
        v->OriginQ8X = -(radius * 256);
        v->OriginQ8Y = -(radius * 256);
        v->Constant = value;
        if (arc < FullArc)
        {
            v->Arc = arc * 32768 / FullArc;
            v->ArcCos = TileBake.Cos(v->Arc);
            v->ArcSin = TileBake.Sin(v->Arc);
        }

        return (byte)id;
    }

    [MethodImpl(Jit.Hot)]
    private static void Validate(int width, int height)
    {
        if (!ValidationRules.IsAxis(width)) throw new ArgumentOutOfRangeException(nameof(width));
        if (!ValidationRules.IsAxis(height)) throw new ArgumentOutOfRangeException(nameof(height));
    }

    [MethodImpl(Jit.Hot)]
    internal static bool Rebuild(WorldCtx* w, byte id, StampKind kind, int width, int height, sbyte value, int arc, sbyte* samples)
    {
        if (id == 0 || (w->Stamps != null && id < w->StampCount && w->Stamps[id].Live != 0)) return false;

        Catalog(w);
        if (id >= w->StampCount) w->StampCount = id + 1;
        var v = w->Stamps + id;
        *v = new StampVariant { Live = 1, Kind = kind, Constant = value };
        if (kind == StampKind.Raster)
        {
            StoreRaster(v, samples, width, height);
            return true;
        }

        if (kind == StampKind.Bell)
        {
            var bell = (sbyte*)NativeHeap.AlignedAlloc((nuint)(width * height));
            TileBake.BellSamples(bell, width, height, value);
            StoreRaster(v, bell, width, height);
            NativeHeap.AlignedFree(bell);
            return true;
        }

        v->Width = width;
        v->Height = height;
        v->OriginQ8X = -(width * 128);
        v->OriginQ8Y = -(height * 128);
        if (arc == 0) return true;

        v->Arc = arc;
        v->ArcCos = TileBake.Cos(arc);
        v->ArcSin = TileBake.Sin(arc);
        return true;
    }

    [MethodImpl(Jit.Hot)]
    internal static void Samples(StampVariant* v, sbyte* target)
    {
        for (var y = 0; y < v->Height; y++)
            Buffer.MemoryCopy(v->Data + (long)y * v->Pitch, target + (long)y * v->Width, v->Width, v->Width);
    }

    [MethodImpl(Jit.Hot)]
    private static void Catalog(WorldCtx* w)
    {
        if (w->Stamps != null) return;

        w->Stamps = (StampVariant*)NativeHeap.AllocZeroed((nuint)(MaxStamps * sizeof(StampVariant)));
        w->StampCount = 1;
    }

    [MethodImpl(Jit.Hot)]
    private static int Reserve(WorldCtx* w)
    {
        Catalog(w);
        var id = 1;
        while (id < w->StampCount && w->Stamps[id].Live != 0) id++;
        if (id == w->StampCount)
        {
            if (w->StampCount >= MaxStamps) throw new InvalidOperationException("Stamp catalog is full.");
            w->StampCount++;
        }

        w->Stamps[id] = new StampVariant { Live = 1 };
        return id;
    }
}

public static unsafe class Stamp
{
    public enum Shape : byte
    {
        Box,
        Raster,
        Tent,
        Bell,
        Disk,
        Cone,
        Dome
    }

    [MethodImpl(Jit.Hot)]
    public static bool TryGetSpec(byte world, byte stamp, out Spec spec)
    {
        spec = default;
        var w = World.GetContext(world);
        if (w == null || !StampCatalog.Valid(w, stamp)) return false;

        var v = StampCatalog.Get(w, stamp);
        spec = new Spec(
            ShapeOf(v->Kind),
            v->Width,
            v->Height,
            v->Constant,
            v->Arc == 0
                ? ValidationRules.FullArc
                : (v->Arc * ValidationRules.FullArc + ValidationRules.FullArc - 1) / 32768);
        return true;
    }

    [MethodImpl(Jit.Hot)]
    private static Shape ShapeOf(StampKind kind)
    {
        return kind switch
        {
            StampKind.ConstantRectangle => Shape.Box,
            StampKind.Raster => Shape.Raster,
            StampKind.Tent => Shape.Tent,
            StampKind.Bell => Shape.Bell,
            StampKind.Disk => Shape.Disk,
            StampKind.Cone => Shape.Cone,
            _ => Shape.Dome
        };
    }

    [MethodImpl(Jit.Hot)]
    public static byte New(byte world, sbyte* data, ushort width, ushort height)
    {
        return StampCatalog.Bake(Owner(world), data, width, height);
    }

    [MethodImpl(Jit.Hot)]
    public static byte New(byte world, ReadOnlySpan<sbyte> data, ushort width, ushort height)
    {
        if (data.Length < width * height)
            throw new ArgumentException("Sample span is smaller than width*height.", nameof(data));
        var w = Owner(world);
        fixed (sbyte* p = data)
        {
            return StampCatalog.Bake(w, p, width, height);
        }
    }

    [MethodImpl(Jit.Hot)]
    public static byte Wall(byte world, ushort length, ushort thickness, ushort fringe, sbyte value, bool oneSided = false)
    {
        var width = length + 2 * fringe;
        var height = thickness + 2 * fringe;
        if (length == 0 || !ValidationRules.IsAxis(width)) throw new ArgumentOutOfRangeException(nameof(length));
        if (thickness == 0 || !ValidationRules.IsAxis(height)) throw new ArgumentOutOfRangeException(nameof(thickness));
        var owner = Owner(world);
        var samples = (sbyte*)NativeHeap.AlignedAlloc((nuint)(width * height));
        new Span<sbyte>(samples, width * height).Clear();
        try
        {
            for (var y = 0; y < height; y++)
            {
                var dy = y < fringe ? fringe - y : y >= fringe + thickness ? y - fringe - thickness + 1 : 0;
                if (oneSided && y < fringe) continue;
                for (var x = 0; x < width; x++)
                {
                    var dx = x < fringe ? fringe - x : x >= fringe + length ? x - fringe - length + 1 : 0;
                    var d = Math.Max(dx, dy);
                    samples[y * width + x] = (sbyte)(value * (fringe + 1 - d) / (fringe + 1));
                }
            }

            return StampCatalog.Bake(owner, samples, (ushort)width, (ushort)height);
        }
        finally
        {
            NativeHeap.AlignedFree(samples);
        }
    }

    [MethodImpl(Jit.Hot)]
    public static byte Box(byte world, ushort width, ushort height, sbyte value)
    {
        return StampCatalog.Box(Owner(world), width, height, value);
    }

    [MethodImpl(Jit.Hot)]
    public static byte Tent(byte world, ushort width, ushort height, sbyte value)
    {
        return StampCatalog.Tent(Owner(world), width, height, value);
    }

    [MethodImpl(Jit.Hot)]
    public static byte Bell(byte world, ushort width, ushort height, sbyte value)
    {
        return StampCatalog.Bell(Owner(world), width, height, value);
    }

    [MethodImpl(Jit.Hot)]
    public static byte Disk(byte world, ushort radius, sbyte value, ushort arc = 360)
    {
        return StampCatalog.Round(Owner(world), StampKind.Disk, radius, value, arc);
    }

    [MethodImpl(Jit.Hot)]
    public static byte Cone(byte world, ushort radius, sbyte value, ushort arc = 360)
    {
        return StampCatalog.Round(Owner(world), StampKind.Cone, radius, value, arc);
    }

    [MethodImpl(Jit.Hot)]
    public static byte Dome(byte world, ushort radius, sbyte value, ushort arc = 360)
    {
        return StampCatalog.Round(Owner(world), StampKind.Dome, radius, value, arc);
    }

    [MethodImpl(Jit.Hot)]
    private static WorldCtx* Owner(byte world)
    {
        var w = World.GetContext(world);
        if (w == null) throw new ArgumentOutOfRangeException(nameof(world));
        return w;
    }

    [MethodImpl(Jit.Hot)]
    public static bool Free(byte world, byte stamp)
    {
        var w = World.GetContext(world);
        return w != null && StampCatalog.Free(w, stamp);
    }

    public readonly struct Spec
    {
        public readonly Shape StampShape;
        public readonly int Width;
        public readonly int Height;
        public readonly sbyte Value;
        public readonly int ArcDegrees;

        [MethodImpl(Jit.Hot)]
        internal Spec(Shape stampShape, int width, int height, sbyte value, int arcDegrees)
        {
            StampShape = stampShape;
            Width = width;
            Height = height;
            Value = value;
            ArcDegrees = arcDegrees;
        }
    }
}
