using System;
using Gi;

namespace GiDemo
{

internal static partial class GiDemoStamps
{
    internal static byte FoodCrumb;
    internal static byte WolfAura;
    internal static byte FearBrush;
    internal static byte HerdPing;

    internal static void Create(byte world)
    {
        FoodCrumb = Stamp.Box(world, 3, 3, 40);
        WolfAura = Stamp.Cone(world, 20, 110, arc: 100);
        FearBrush = Gaussian(world, 15, 140);
        HerdPing = Stamp.Tent(world, 9, 9, 60);
    }

    private static unsafe byte Gaussian(byte world, int size, int peak)
    {
        var samples = new sbyte[size * size];
        double c = (size - 1) / 2.0, sigma = size / 5.0;
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            double dx = x - c, dy = y - c;
            var v = peak * Math.Exp(-(dx * dx + dy * dy) / (2 * sigma * sigma));
            samples[y * size + x] = (sbyte)Math.Clamp((int)Math.Round(v), -128, 127);
        }
        fixed (sbyte* p = samples) return Stamp.New(world, p, (ushort)size, (ushort)size);
    }
}
}
