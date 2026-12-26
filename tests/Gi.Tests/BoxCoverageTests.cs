using Xunit;

namespace Gi.Tests;

public sealed class BoxCoverageTests
{
    [Theory]
    [InlineData(2, 1, 1, 17, 17, 100)]
    [InlineData(2, 1, 1, 16.5, 16.5, 100)]
    [InlineData(2, 1, 2, 17, 17, -99)]
    [InlineData(2, 2, 1, 17, 17, 99)]
    [InlineData(4, 1, 1, 18, 18, 100)]
    [InlineData(4, 1, 9, 126, 128, -128)]
    [InlineData(4, 3, 1, 127, 126, 127)]
    [InlineData(4, 2, 2, 19, 19, 100)]
    [InlineData(4, 2, 1, -0.5, 2, -100)]
    [InlineData(4, 1, 3, 255.75, 254, 100)]
    [InlineData(2, 2, 2, 17, 17, 100)]
    [InlineData(2, 3, 3, 17, 17, 100)]
    public void BoxWeightsMatchCellIntersection(int cell, int width, int height, float x, float y, int value)
    {
        var world = World.New();
        try
        {
            var grid = Grid.New(world, 6, 0, 0, 64 * cell);
            var layer = Layer.New(world);
            var box = Stamp.Box(world, (ushort)width, (ushort)height, (sbyte)value);
            var source = World.Place(world, layer, x, y, box, 1);
            World.Process(world);
            for (var row = 0; row < 64; row++)
            for (var column = 0; column < 64; column++)
            {
                var dx = Overlap(column * cell, cell, x, width);
                var dy = Overlap(row * cell, cell, y, height);
                var expected = Math.Round(value * dx * dy / (cell * cell), MidpointRounding.AwayFromZero);
                Assert.Equal((short)expected, World.Query(world, grid, layer, column, row));
            }

            World.Remove(world, source);
            World.Process(world);
            Assert.Equal(0, World.Query(world, grid, layer, 0, 0, 64, 64));
        }
        finally
        {
            World.Free(world);
        }
    }

    private static double Overlap(int start, int cell, double center, int length) =>
        Math.Max(0, Math.Min(start + cell, center + length * 0.5) - Math.Max(start, center - length * 0.5));
}
