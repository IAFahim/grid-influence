using Xunit;

namespace Gi.Tests;

public sealed class PointProjectionTests
{
    [Theory]
    [InlineData(6, 0f, 0f, 64f)]
    [InlineData(7, -6.375f, 3.125f, 121.75f)]
    [InlineData(5, 0.00013f, 0.0005f, 0.009125f)]
    [InlineData(14, -64f, 32f, 32700f)]
    public void PointProjectionMatchesSaturatingCellOracle(int power, float originX, float originY, float worldSize)
    {
        var world = World.New();
        try
        {
            var grid = Grid.New(world, power, originX, originY, worldSize);
            var layer = Layer.New(world);
            var stamp = Stamp.Box(world, 3, 3, 17);
            Assert.True(ValidationRules.TryGridScaleQ8(power, worldSize, out var scale));
            var size = 1 << power;
            var cells = new[] { 0, 1, 15, 31, 32, size / 2, size - 2, size - 1 };
            foreach (var x in cells)
            foreach (var y in cells)
                World.Place(world, layer, originX + (x + 0.5f) * 256f / scale,
                    originY + (y + 0.5f) * 256f / scale, stamp, (sbyte)(1 + (x + y) % 13));

            World.Process(world);
            var xs = Positions(originX, scale, size, cells);
            var ys = Positions(originY, scale, size, cells);
            foreach (var x in xs)
            foreach (var y in ys)
            {
                var cx = (int)(ValidationRules.CellQ8(x, originX, scale) >> 8);
                var cy = (int)(ValidationRules.CellQ8(y, originY, scale) >> 8);
                Assert.Equal(World.Query(world, grid, layer, cx, cy), World.QueryAt(world, grid, layer, x, y));
            }

            Assert.Equal(0, World.QueryAt(world, byte.MaxValue, layer, originX, originY));
            Assert.Equal(0, World.QueryAt(world, grid, byte.MaxValue, originX, originY));
            Assert.Equal(0, World.QueryAt(byte.MaxValue, grid, layer, originX, originY));
        }
        finally
        {
            World.Free(world);
        }
    }

    private static List<float> Positions(float origin, int scale, int size, int[] cells)
    {
        List<float> positions = [float.NaN, float.NegativeInfinity, float.PositiveInfinity, float.MinValue,
            float.MaxValue, -0f, 0f, float.Epsilon, -float.Epsilon];
        foreach (var cell in cells.Append(-1).Append(size).Append(size + 1))
        {
            var point = origin + cell * 256f / scale;
            positions.Add(MathF.BitDecrement(point));
            positions.Add(point);
            positions.Add(MathF.BitIncrement(point));
            positions.Add(origin + (cell + 0.5f) * 256f / scale);
        }

        return positions;
    }
}
