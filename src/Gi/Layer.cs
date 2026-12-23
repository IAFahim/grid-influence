using System.Runtime.CompilerServices;
namespace Gi;

public static class Layer
{
    public enum Derivation : byte
    {
        Base,
        Sum,
        Min,
        Max,
        Mask,
        Spread
    }

    public enum Residency : byte
    {
        Persistent,
        Transient
    }

    [MethodImpl(Jit.Hot)]
    public static byte New(byte world)
    {
        return World.AddLayer(world, Precision.Exact);
    }

    [MethodImpl(Jit.Hot)]
    public static byte New(byte world, Precision precision)
    {
        return World.AddLayer(world, precision);
    }

    [MethodImpl(Jit.Hot)]
    public static byte New(byte world, Residency residency, Precision precision)
    {
        return World.AddLayer(world, precision, residency == Residency.Transient);
    }

    [MethodImpl(Jit.Hot)]
    public static bool MirrorReads(byte world, byte layer, bool enabled)
    {
        return World.MirrorReads(world, layer, enabled);
    }

    [MethodImpl(Jit.Hot)]
    public static int Count(byte world)
    {
        return World.LayerCount(world);
    }

    [MethodImpl(Jit.Hot)]
    public static int CopyIds(byte world, Span<byte> destination)
    {
        return World.CopyLayerIds(world, destination);
    }

    [MethodImpl(Jit.Hot)]
    public static unsafe bool TryGetPrecision(byte world, byte layer, out Precision precision)
    {
        precision = default;
        var w = World.GetContext(world);
        if (w == null || layer >= w->LayerCount || World.IsDerived(w, layer)) return false;

        var r = w->Recipes + layer;
        precision = new Precision(r->PhaseBits, r->TurnBits);
        return true;
    }

    [MethodImpl(Jit.Hot)]
    public static unsafe bool TryGetRecipe(byte world, byte layer, out Recipe recipe)
    {
        recipe = default;
        var w = World.GetContext(world);
        if (w == null || layer >= w->LayerCount) return false;

        var r = w->Recipes + layer;
        recipe = new Recipe(
            (Derivation)r->Op, r->A, r->B, r->WeightA, r->WeightB, r->Shift, r->Low, r->High);
        return true;
    }

    [MethodImpl(Jit.Inline)]
    public static short Combine(in Recipe recipe, int first, int second)
    {
        if (recipe.Op is Derivation.Base or Derivation.Spread) return (short)Math.Clamp(first, short.MinValue, short.MaxValue);
        return World.CombineValue((LayerOp)recipe.Op, recipe.FirstWeight, recipe.SecondWeight, recipe.Shift, recipe.MaskLow,
            recipe.MaskHigh, first, second);
    }

    [MethodImpl(Jit.Hot)]
    public static byte Sum(byte world, byte a, int weightA, byte b, int weightB, int shift = 0)
    {
        return World.AddDerived(world, LayerOp.Sum, a, b, weightA, weightB, shift, 0, 0);
    }

    [MethodImpl(Jit.Hot)]
    public static byte Sum(byte world, byte a, int weight, int shift = 0)
    {
        if (!ValidationRules.IsWeight(weight)) throw new ArgumentOutOfRangeException(nameof(weight));
        return World.AddDerived(world, LayerOp.Sum, a, a, weight, 0, shift, 0, 0);
    }

    [MethodImpl(Jit.Hot)]
    public static byte Min(byte world, byte a, byte b)
    {
        return World.AddDerived(world, LayerOp.Min, a, b, 0, 0, 0, 0, 0);
    }

    [MethodImpl(Jit.Hot)]
    public static byte Max(byte world, byte a, byte b)
    {
        return World.AddDerived(world, LayerOp.Max, a, b, 0, 0, 0, 0, 0);
    }

    [MethodImpl(Jit.Hot)]
    public static byte Mask(byte world, byte a, byte b, short min, short max)
    {
        if (min > max) throw new ArgumentOutOfRangeException(nameof(min));
        return World.AddDerived(world, LayerOp.Mask, a, b, 0, 0, 0, min, max);
    }

    [MethodImpl(Jit.Hot)]
    public static byte Spread(byte world, byte source, in Flow flow)
    {
        return World.AddSpread(world, source, source, 0, flow);
    }

    [MethodImpl(Jit.Hot)]
    public static byte Spread(byte world, byte source, in Flow flow, byte mask, short blocking)
    {
        if (blocking < 1) throw new ArgumentOutOfRangeException(nameof(blocking));
        return World.AddSpread(world, source, mask, blocking, flow);
    }

    [MethodImpl(Jit.Hot)]
    public static bool TryGetFlow(byte world, byte layer, out Flow flow)
    {
        return World.TryGetFlow(world, layer, out flow, out _, out _, out _);
    }

    public readonly struct Flow
    {
        public const int One = 1 << 16;

        public readonly byte Neighbours;
        public readonly int Share;
        public readonly int Decay;
        public readonly int WindX;
        public readonly int WindY;

        [MethodImpl(Jit.Hot)]
        internal Flow(byte neighbours, int share, int decay, int windX, int windY)
        {
            Neighbours = neighbours;
            Share = share;
            Decay = decay;
            WindX = windX;
            WindY = windY;
        }

        [MethodImpl(Jit.Hot)]
        public static bool TryCreate(int neighbours, int share, int decay, int windX, int windY, out Flow flow)
        {
            if (!ValidationRules.IsFlow(neighbours, share, decay, windX, windY))
            {
                flow = default;
                return false;
            }

            flow = new Flow((byte)neighbours, share, decay, windX, windY);
            return true;
        }
    }

    public readonly struct Precision
    {
        public readonly byte PhaseBits;
        public readonly byte TurnBits;

        [MethodImpl(Jit.Hot)]
        internal Precision(byte phaseBits, byte turnBits)
        {
            PhaseBits = phaseBits;
            TurnBits = turnBits;
        }

        public static readonly Precision Exact = new(8, 16);
        public static readonly Precision Half = new(1, 16);
        public static readonly Precision Quarter = new(2, 16);
        public static readonly Precision Cell = new(0, 16);

        internal int AnchorMask => ~((1 << (8 - PhaseBits)) - 1);

        internal ushort TurnMask => (ushort)(0xFFFF & ~((1 << (16 - TurnBits)) - 1));

        [MethodImpl(Jit.Hot)]
        public static bool TryCreate(int phaseBits, int turnBits, out Precision precision)
        {
            if (!ValidationRules.IsPhaseBits(phaseBits) || !ValidationRules.IsTurnBits(turnBits))
            {
                precision = Exact;
                return false;
            }

            precision = new Precision((byte)phaseBits, (byte)turnBits);
            return true;
        }
    }

    public readonly struct Recipe
    {
        public readonly Derivation Op;
        public readonly byte FirstLayer;
        public readonly byte SecondLayer;
        public readonly int FirstWeight;
        public readonly int SecondWeight;
        public readonly int Shift;
        public readonly short MaskLow;
        public readonly short MaskHigh;

        [MethodImpl(Jit.Hot)]
        public Recipe(Derivation op, byte firstLayer, byte secondLayer, int firstWeight, int secondWeight, int shift,
            short maskLow, short maskHigh)
        {
            Op = op;
            FirstLayer = firstLayer;
            SecondLayer = secondLayer;
            FirstWeight = firstWeight;
            SecondWeight = secondWeight;
            Shift = shift;
            MaskLow = maskLow;
            MaskHigh = maskHigh;
        }
    }
}
