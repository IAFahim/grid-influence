using Gi.Validation;
using Xunit;

namespace Gi.Tests;

public sealed class EnginePrimitiveTests
{
    [Fact]
    public void LayerCombineGivesEveryCellTheEngineDerives()
    {
        var w = World.New();
        try
        {
            var g = Grid.New(w, 6, 0f, 0f, 64f);
            var first = Layer.New(w);
            var second = Layer.New(w);
            byte[] derived =
            [
                Layer.Sum(w, first, 3, second, -2, 2),
                Layer.Sum(w, first, 5, 1),
                Layer.Sum(w, first, 30000, second, 30000),
                Layer.Min(w, first, second),
                Layer.Max(w, first, second),
                Layer.Mask(w, first, second, -20, 40),
            ];
            var random = new Random(164);
            for (var i = 0; i < 40; i++)
            {
                var stamp = Stamp.Box(w, (ushort)random.Next(2, 12), (ushort)random.Next(2, 12), (sbyte)random.Next(-128, 128));
                World.Place(w, i % 2 == 0 ? first : second, random.Next(0, 64), random.Next(0, 64), stamp, (sbyte)random.Next(-16, 17));
            }

            World.Process(w);
            var checkedCells = 0;
            foreach (var layer in derived)
            {
                Assert.True(Layer.TryGetRecipe(w, layer, out var recipe));
                for (var y = 0; y < 64; y++)
                for (var x = 0; x < 64; x++)
                {
                    var a = World.Query(w, g, first, x, y);
                    var b = World.Query(w, g, second, x, y);
                    Assert.Equal(World.Query(w, g, layer, x, y), Layer.Combine(recipe, a, b));
                    checkedCells++;
                }
            }

            Assert.Equal(6 * 64 * 64, checkedCells);
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public void LayerCombineOfABaseRecipeIsTheFirstValueClampedToACell()
    {
        var w = World.New();
        try
        {
            var layer = Layer.New(w);
            Assert.True(Layer.TryGetRecipe(w, layer, out var recipe));
            Assert.Equal(Layer.Derivation.Base, recipe.Op);
            Assert.Equal(-9, Layer.Combine(recipe, -9, 1000));
            Assert.Equal(short.MaxValue, Layer.Combine(recipe, 100000, 0));
        }
        finally
        {
            World.Free(w);
        }
    }

    [Fact]
    public void GridContainsAgreesWithTheEnginesOwnCellRuleOnEdgesAndNonFinitePoints()
    {
        var random = new Random(139);
        var compared = 0;
        for (var round = 0; round < 60; round++)
        {
            var power = random.Next(5, 15);
            var originX = (float)(random.NextDouble() * 2000 - 1000);
            var originY = (float)(random.NextDouble() * 2000 - 1000);
            var size = (float)(random.NextDouble() * 4000 + 0.5);
            Assert.True(GiValidation.TryGrid(power, originX, originY, size, out _));
            Assert.True(GiValidation.TryGridScaleQ8(power, size, out var scaleQ8));
            Assert.Equal((int)((1 << power) / size * 256f), scaleQ8);

            var xs = new float[64];
            var ys = new float[64];
            for (var i = 0; i < xs.Length; i++)
            {
                xs[i] = Edge(random, originX, size);
                ys[i] = Edge(random, originY, size);
            }

            xs[0] = float.NaN;
            ys[1] = float.PositiveInfinity;
            xs[2] = float.NegativeInfinity;
            var w = World.New();
            try
            {
                var g = Grid.New(w, power, originX, originY, size);
                var keys = new uint[xs.Length];
                Grid.SpatialKeys(w, g, xs, ys, keys);
                for (var i = 0; i < xs.Length; i++)
                {
                    Assert.Equal(keys[i] != SpatialOrder.Outside, GiValidation.GridContains(power, originX, originY, size, xs[i], ys[i]));
                    compared++;
                }
            }
            finally
            {
                World.Free(w);
            }
        }

        Assert.Equal(60 * 64, compared);
        Assert.False(GiValidation.TryGridScaleQ8(4, 10f, out _));
        Assert.False(GiValidation.GridContains(6, float.NaN, 0f, 64f, 1f, 1f));
    }

    private static float Edge(Random random, float origin, float size)
    {
        switch (random.Next(5))
        {
            case 0: return origin;
            case 1: return origin + size;
            case 2: return MathF.BitDecrement(origin + size);
            case 3: return MathF.BitDecrement(origin);
            default: return origin + (float)(random.NextDouble() * size * 1.4 - size * 0.2);
        }
    }
}
