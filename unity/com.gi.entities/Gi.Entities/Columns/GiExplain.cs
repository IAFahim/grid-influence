using System;
using GiGrid = Gi.Grid;
using GiStamp = Gi.Stamp;
using GiWorld = Gi.World;

namespace Gi.Entities
{
    public struct GiContribution
    {
        public GiWorld.SourceId Source;
        public int Value;
        public float X;
        public float Y;
        public byte Layer;
        public byte Stamp;
        public sbyte Gain;
    }

    public struct GiExplanation
    {
        public bool Ok;
        public short Total;
        public long Sum;
        public int Count;
        public int Contributors;
        public bool Saturated;

        public long Rest => Total - Sum;
    }

    public static class GiExplain
    {
        public const int Clamp = short.MaxValue;
        private const float Margin = 4f;

        public static GiExplanation Cell(byte world, byte layer, float x, float y, ReadOnlySpan<GiWorld.SourceId> sources,
            Span<GiContribution> output)
        {
            var result = new GiExplanation { Ok = GiWorld.TrySense(world, layer, x, y, out var total), Total = total };
            if (!result.Ok) return result;

            result.Saturated = Math.Abs((int)total) >= Clamp;
            var cell = LargestCell(world);
            Span<float> halves = stackalloc float[256];
            halves.Fill(-1f);
            for (var i = 0; i < sources.Length; i++)
            {
                var id = sources[i];
                if (!GiWorld.TryGetSourceSpec(world, id, out var spec)) continue;
                if (!Reaches(world, spec, x, y, cell, halves)) continue;

                GiWorld.TrySense(world, layer, x, y, id, out var excluded);
                var value = total - excluded;
                if (value == 0) continue;

                result.Contributors++;
                result.Sum += value;
                Insert(output, ref result.Count, new GiContribution
                {
                    Source = id,
                    Value = value,
                    X = spec.X,
                    Y = spec.Y,
                    Layer = spec.Layer,
                    Stamp = spec.Stamp,
                    Gain = spec.Gain,
                });
            }

            return result;
        }

        private static bool Reaches(byte world, in GiWorld.SourceSpec spec, float x, float y, float cell, Span<float> halves)
        {
            var half = halves[spec.Stamp];
            if (half < 0f)
            {
                if (!GiStamp.TryGetSpec(world, spec.Stamp, out var stamp)) return true;

                var width = stamp.Width + 2.0;
                var height = stamp.Height + 2.0;
                half = 0.5f * (float)Math.Sqrt(width * width + height * height);
                halves[spec.Stamp] = half;
            }

            var reach = half * spec.Scale + Margin * cell;
            return Math.Abs(x - spec.X) <= reach && Math.Abs(y - spec.Y) <= reach;
        }

        private static float LargestCell(byte world)
        {
            Span<byte> grids = stackalloc byte[256];
            var count = GiGrid.CopyIds(world, grids);
            var largest = 0f;
            for (var i = 0; i < count; i++)
                if (GiGrid.TryGetSpec(world, grids[i], out var power, out _, out _, out var size))
                    largest = Math.Max(largest, size / (1 << power));
            return largest;
        }

        public static bool Precedes(in GiContribution left, in GiContribution right)
        {
            var a = Math.Abs(left.Value);
            var b = Math.Abs(right.Value);
            if (a != b) return a > b;

            if (left.Source.Slot != right.Source.Slot) return left.Source.Slot < right.Source.Slot;
            return left.Source.Generation < right.Source.Generation;
        }

        private static void Insert(Span<GiContribution> output, ref int count, in GiContribution candidate)
        {
            if (output.Length == 0) return;

            var at = count;
            while (at > 0 && Precedes(candidate, output[at - 1])) at--;
            if (count == output.Length)
            {
                if (at == count) return;

                count--;
            }

            for (var i = count; i > at; i--) output[i] = output[i - 1];
            output[at] = candidate;
            count++;
        }
    }
}
