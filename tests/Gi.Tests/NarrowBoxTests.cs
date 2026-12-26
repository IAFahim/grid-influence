using Xunit;

namespace Gi.Tests;

public unsafe class NarrowBoxTests
{
    private const int Side = 32;
    private const float CellSize = 4f;
    private const sbyte Value = 64;

    public static TheoryData<int, int> Footprints => new()
    {
        { 1, 1 }, { 1, 3 }, { 3, 1 }, { 2, 2 }, { 3, 3 }, { 5, 1 }
    };

    [Theory]
    [MemberData(nameof(Footprints))]
    public void PlacedAndMovedBoxesCoverExactlyTheirArea(int width, int height)
    {
        var w = World.New();
        try
        {
            var stamp = Stamp.Box(w, (ushort)width, (ushort)height, Value);
            var grid = Grid.New(w, 5, 0f, 0f, Side * CellSize);
            var layer = Layer.New(w);
            var source = World.Place(w, layer, 20f, 20f, stamp, 1);

            for (var step = 0; step < 16; step++)
            {
                var x = 20f + step % 8;
                var y = 20f + step % 5;
                World.Move(w, source, x, y);
                World.Process(w);
                for (var cy = 0; cy < Side; cy++)
                for (var cx = 0; cx < Side; cx++)
                    Assert.Equal(Area(x, width, cx) * Area(y, height, cy) * Value / (CellSize * CellSize),
                        World.Query(w, grid, layer, cx, cy));
            }
        }
        finally
        {
            World.Free(w);
        }
    }

    [Theory]
    [MemberData(nameof(Footprints))]
    public void SensingWithoutTheSourceRemovesAllOfIt(int width, int height)
    {
        var w = World.New();
        try
        {
            var stamp = Stamp.Box(w, (ushort)width, (ushort)height, Value);
            Grid.New(w, 5, 0f, 0f, Side * CellSize);
            var layer = Layer.New(w);
            var source = World.Place(w, layer, 21f, 21f, stamp, 1);
            World.Process(w);

            for (var y = 16f; y < 28f; y += CellSize)
            for (var x = 16f; x < 28f; x += CellSize)
            {
                Assert.True(World.TrySense(w, layer, x, y, source, out var value));
                Assert.Equal(0, value);
            }
        }
        finally
        {
            World.Free(w);
        }
    }

    private static float Area(float centre, int length, int cell)
    {
        var low = Math.Max(centre - length * 0.5f, cell * CellSize);
        var high = Math.Min(centre + length * 0.5f, (cell + 1) * CellSize);
        return Math.Max(high - low, 0f);
    }
}
