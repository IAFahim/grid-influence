using System.Runtime.CompilerServices;
#if NET && ENABLE_CORECLR
using System.Numerics;
using System.Runtime.Intrinsics;
#endif

namespace Gi;

public static unsafe partial class World
{
    [MethodImpl(Jit.Hot)]
    public static int Splat(byte world, byte layer, ReadOnlySpan<float> xs, ReadOnlySpan<float> ys, byte stamp,
        sbyte gain)
    {
        fixed (GiRoot* root = &Runtime.Root) return Splat(root, world, layer, xs, ys, stamp, gain);
    }
    [MethodImpl(Jit.Hot)]
    internal static int Splat(GiRoot* root, byte world, byte layer, ReadOnlySpan<float> xs, ReadOnlySpan<float> ys, byte stamp,
        sbyte gain)
    {
        var w = GetContext(root, world);
        if (w == null || !CanSplat(w, layer, stamp)) return 0;
        var count = Math.Min(xs.Length, ys.Length);
        if (w->Recipes[layer].PhaseBits == 0)
            fixed (float* px = xs)
            fixed (float* py = ys)
            {
                return SplatCells(root, w, layer, px, py, count, stamp, gain);
            }
        var applied = 0;
        for (var i = 0; i < count; i++)
            if (EmitSplat(root, w, layer, xs[i], ys[i], stamp, gain))
                applied++;
        return applied;
    }

    [MethodImpl(Jit.Hot)]
    private static int SplatCells(GiRoot* root, WorldCtx* w, byte layer, float* xs, float* ys, int count, byte stamp, sbyte gain)
    {
        if (count == 0) return 0;
        var clamped = (sbyte)Math.Clamp((int)gain, -MaxGain, MaxGain);
        if (clamped == 0) return CountFinite(xs, ys, count);

        var applied = -1;
        var mask = w->Recipes[layer].AnchorMask;
        var key = new DepositRecord { Layer = layer, Stamp = stamp, Gain = clamped, Alive = 1, Scale = UnitScale };
        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            if (g->ScaleQ8 == 0) continue;

            var ld = g->Layers + layer;
            var hist = EnsureHist(root, ld);
            var charge = (long)count * Math.Abs((int)clamped);
            var finite = 0;
            if (hist->Total + charge > PlaneFold.LimitI(&ld->Store))
            {
                for (var i = 0; i < count; i++)
                    if (SplatDirect(root, w, gi, g, ref key, mask, xs[i], ys[i]))
                        finite++;
                if (applied < 0) applied = finite;
                continue;
            }

            hist->Total += charge;
            var cls = hist->Classes + stamp;
            if (cls->Directory == null)
                cls->Directory = (int*)NativeHeap.AllocZeroed(root, (nuint)g->TileCount * sizeof(int));

            var done = 0;
#if NET && ENABLE_CORECLR
            if (Vector256.IsHardwareAccelerated)
                done = SplatBlocks(root, w, gi, g, ld, hist, cls, ref key, mask, xs, ys, count, ref finite);
#endif
            SplatRest(root, w, gi, g, ld, hist, cls, ref key, mask, xs, ys, done, count, ref finite);
            if (applied < 0) applied = finite;
        }

        return applied < 0 ? CountFinite(xs, ys, count) : applied;
    }

    [MethodImpl(Jit.Hot)]
    private static void SplatRest(GiRoot* root,
        WorldCtx* w, int gi, GridCtx* g, LayerData* ld, HistState* hist, HistClass* cls,
        ref DepositRecord key, int mask, float* xs, float* ys, int from, int count, ref int finite)
    {
        var originX = g->OriginX;
        var originY = g->OriginY;
        var scale = (float)g->ScaleQ8;
        var size = (uint)g->Size;
        var tilesPerSide = g->TilesPerSide;
        var directory = cls->Directory;
        var gain = (int)key.Gain;
        for (var i = from; i < count; i++)
        {
            var px = (xs[i] - originX) * scale;
            var py = (ys[i] - originY) * scale;
            if (px >= 0f && py >= 0f && px < Q8Limit && py < Q8Limit)
            {
                var cx = (int)px >> 8;
                var cy = (int)py >> 8;
                if ((uint)cx < size && (uint)cy < size)
                {
                    var slot = directory[(cy >> TileBake.TileBits) * tilesPerSide + (cx >> TileBake.TileBits)];
                    if (slot != 0)
                    {
                        ((int*)hist->Pages.Unit(slot - 1))[
                            ((cy & (TileBake.TileSize - 1)) << TileBake.TileBits) + (cx & (TileBake.TileSize - 1))] += gain;
                        finite++;
                        continue;
                    }
                }
            }

            if (SplatOne(root, w, gi, g, ld, hist, cls, ref key, mask, xs[i], ys[i])) finite++;
        }
    }

    private const float Q8Limit = 1073741824f;

    [MethodImpl(Jit.Hot)]
    private static bool SplatDirect(GiRoot* root, WorldCtx* w, int gi, GridCtx* g, ref DepositRecord key, int mask, float x, float y)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y)) return false;

        key.Ax = (TileBake.AnchorQ8(x, g->OriginX, g->ScaleQ8, mask) >> 8) << 8;
        key.Ay = (TileBake.AnchorQ8(y, g->OriginY, g->ScaleQ8, mask) >> 8) << 8;
        EmitDelta(root, w, gi, in key, 1);
        return true;
    }

    [MethodImpl(Jit.Hot)]
    private static bool SplatOne(GiRoot* root,
        WorldCtx* w, int gi, GridCtx* g, LayerData* ld, HistState* hist, HistClass* cls,
        ref DepositRecord key, int mask, float x, float y)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y)) return false;

        var cx = TileBake.AnchorQ8(x, g->OriginX, g->ScaleQ8, mask) >> 8;
        var cy = TileBake.AnchorQ8(y, g->OriginY, g->ScaleQ8, mask) >> 8;
        if ((uint)cx >= (uint)g->Size || (uint)cy >= (uint)g->Size)
        {
            key.Ax = cx << 8;
            key.Ay = cy << 8;
            EmitDelta(root, w, gi, in key, 1);
            return true;
        }

        var tile = (cy >> TileBake.TileBits) * g->TilesPerSide + (cx >> TileBake.TileBits);
        HistPage(root, g, ld, hist, cls, tile)[
            (cy & (TileBake.TileSize - 1)) * TileBake.TileSize + (cx & (TileBake.TileSize - 1))] += key.Gain;
        return true;
    }

    [MethodImpl(Jit.Hot)]
    private static int CountFinite(float* xs, float* ys, int count)
    {
        var finite = 0;
        var i = 0;
#if NET && ENABLE_CORECLR
        if (Vector256.IsHardwareAccelerated)
        {
            var limit = Vector256.Create(float.PositiveInfinity);
            for (; i + 8 <= count; i += 8)
            {
                var both = Vector256.LessThan(Vector256.Abs(Vector256.Load(xs + i)), limit)
                           & Vector256.LessThan(Vector256.Abs(Vector256.Load(ys + i)), limit);
                finite += BitOperations.PopCount(both.ExtractMostSignificantBits());
            }
        }
#endif
        for (; i < count; i++)
            if (float.IsFinite(xs[i]) && float.IsFinite(ys[i]))
                finite++;
        return finite;
    }

    [MethodImpl(Jit.Hot)]
    public static int Splat(
        byte world, byte layer, ReadOnlySpan<float> xs, ReadOnlySpan<float> ys,
        ReadOnlySpan<byte> stamps, ReadOnlySpan<sbyte> gains)
    {
        fixed (GiRoot* root = &Runtime.Root) return Splat(root, world, layer, xs, ys, stamps, gains);
    }
    [MethodImpl(Jit.Hot)]
    internal static int Splat(GiRoot* root,
        byte world, byte layer, ReadOnlySpan<float> xs, ReadOnlySpan<float> ys,
        ReadOnlySpan<byte> stamps, ReadOnlySpan<sbyte> gains)
    {
        var w = GetContext(root, world);
        if (w == null || layer >= w->LayerCount || !IsTransient(w, layer)) return 0;
        var count = Math.Min(Math.Min(xs.Length, ys.Length), Math.Min(stamps.Length, gains.Length));
        var applied = 0;
        for (var i = 0; i < count; i++)
            if (StampCatalog.Valid(w, stamps[i]) && EmitSplat(root, w, layer, xs[i], ys[i], stamps[i], gains[i]))
                applied++;
        return applied;
    }

    [MethodImpl(Jit.Hot)]
    public static SplatWriter BeginSplat(byte world, byte layer)
    {
        fixed (GiRoot* root = &Runtime.Root)
        {
            var w = GetContext(root, world);
            return w == null || layer >= w->LayerCount || !IsTransient(w, layer) ? default : new SplatWriter(root, w, layer);
        }
    }
    [MethodImpl(Jit.Hot)]
    private static bool CanSplat(WorldCtx* w, byte layer, byte stamp)
    {
        return layer < w->LayerCount && IsTransient(w, layer) && StampCatalog.Valid(w, stamp);
    }

    [MethodImpl(Jit.Hot)]
    private static bool EmitSplat(GiRoot* root, WorldCtx* w, byte layer, float x, float y, byte stamp, sbyte gain)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y)) return false;
        var mask = w->Recipes[layer].AnchorMask;
        var cellPrecision = w->Recipes[layer].PhaseBits == 0;
        var key = new DepositRecord
        {
            Layer = layer,
            Stamp = stamp,
            Gain = (sbyte)Math.Clamp((int)gain, -MaxGain, MaxGain),
            Alive = 1,
            Scale = UnitScale
        };
        for (var gi = 0; gi < w->GridCount; gi++)
        {
            var g = w->Grids + gi;
            if (g->ScaleQ8 == 0) continue;
            key.Ax = TileBake.AnchorQ8(x, g->OriginX, g->ScaleQ8, mask);
            key.Ay = TileBake.AnchorQ8(y, g->OriginY, g->ScaleQ8, mask);
            if (cellPrecision)
            {
                var cx = key.Ax >> 8;
                var cy = key.Ay >> 8;
                if ((uint)cx < (uint)g->Size && (uint)cy < (uint)g->Size)
                    if (key.Gain == 0 || HistAdd(root, g, g->Layers + layer, stamp, cx, cy, key.Gain))
                        continue;
            }
            EmitDelta(root, w, gi, in key, 1);
        }
        return true;
    }
    public ref struct SplatWriter
    {
        private readonly GiRoot* _root;
        private readonly WorldCtx* _world;
        private readonly byte _layer;

        [MethodImpl(Jit.Hot)]
        internal SplatWriter(GiRoot* root, WorldCtx* world, byte layer)
        {
            _root = root;
            _world = world;
            _layer = layer;
            Count = 0;
        }

        public int Count { get; private set; }

        [MethodImpl(Jit.Hot)]
        public bool Add(float x, float y, byte stamp, sbyte gain)
        {
            if (_world == null || !StampCatalog.Valid(_world, stamp) || !EmitSplat(_root, _world, _layer, x, y, stamp, gain))
                return false;

            Count++;
            return true;
        }
    }
}
