using Xunit;

namespace Gi.Tests;

public sealed class PlaneLimitTests
{
    private const float X = 128.5f;
    private const float Y = 64.5f;
    private const int CellX = 128;
    private const int CellY = 64;

    [Fact]
    public void BoxPlane_IsExactBelow2To20MaxAmplitudeSources_OnOneCell()
    {
        var world = World.New();
        var grid = Grid.New(world, 8, 0f, 0f, 256f);
        var layer = Layer.New(world);
        var stamp = Stamp.Box(world, 1, 1, -128);
        for (var i = 0; i < (1 << 20) - 1; i++)
            World.Place(world, layer, X, Y, stamp, -16);
        World.Process(world);
        Assert.Equal((short)32767, World.Query(world, grid, layer, CellX, CellY));
        World.Free(world);
    }

    [Fact]
    public void BoxPlane_SaturatesAt2To20MaxAmplitudeSources_OnOneCell()
    {
        var world = World.New();
        var grid = Grid.New(world, 8, 0f, 0f, 256f);
        var layer = Layer.New(world);
        var stamp = Stamp.Box(world, 1, 1, -128);
        for (var i = 0; i < 1 << 20; i++)
            World.Place(world, layer, X, Y, stamp, -16);
        World.Process(world);
        Assert.Equal((short)32767, World.Query(world, grid, layer, CellX, CellY));
        World.Free(world);
    }

    [Fact]
    public void TentPlane_IsExactBelow4096MaxAmplitudeSources_AtOnePeak()
    {
        var world = World.New();
        var grid = Grid.New(world, 8, 0f, 0f, 256f);
        var layer = Layer.New(world);
        var stamp = Stamp.Tent(world, 1, 1, -128);
        for (var i = 0; i < 4095; i++)
            World.Place(world, layer, X, Y, stamp, -16);
        World.Process(world);
        Assert.Equal((short)32767, World.Query(world, grid, layer, CellX, CellY));
        World.Free(world);
    }

    [Fact]
    public void TentPlane_SaturatesAt4096MaxAmplitudeSources_AtOnePeak()
    {
        var world = World.New();
        var grid = Grid.New(world, 8, 0f, 0f, 256f);
        var layer = Layer.New(world);
        var stamp = Stamp.Tent(world, 1, 1, -128);
        for (var i = 0; i < 4096; i++)
            World.Place(world, layer, X, Y, stamp, -16);
        World.Process(world);
        Assert.Equal((short)32767, World.Query(world, grid, layer, CellX, CellY));
        World.Free(world);
    }

    [Fact]
    public void BellPlane_IsExactBelow4096MaxAmplitudeSources_AtOnePeak()
    {
        var world = World.New();
        var grid = Grid.New(world, 8, 0f, 0f, 256f);
        var layer = Layer.New(world);
        var stamp = Stamp.Bell(world, 1, 1, -128);
        for (var i = 0; i < 4095; i++)
            World.Place(world, layer, X, Y, stamp, -16);
        World.Process(world);
        Assert.Equal((short)32767, World.Query(world, grid, layer, CellX, CellY));
        World.Free(world);
    }

    [Fact]
    public void BellPlane_SaturatesAt4096MaxAmplitudeSources_AtOnePeak()
    {
        var world = World.New();
        var grid = Grid.New(world, 8, 0f, 0f, 256f);
        var layer = Layer.New(world);
        var stamp = Stamp.Bell(world, 1, 1, -128);
        for (var i = 0; i < 4096; i++)
            World.Place(world, layer, X, Y, stamp, -16);
        World.Process(world);
        Assert.Equal((short)32767, World.Query(world, grid, layer, CellX, CellY));
        World.Free(world);
    }

    [Fact]
    public void ExcludedSaturatedCell_MatchesTheFieldWithoutTheSource_WhenBoxesAndDenseSumPastInt32()
    {
        const int each = 550_000;
        const float px = 128f;
        const float py = 64f;
        var world = World.New();
        var twin = World.New();
        var grids = new byte[2];
        var layers = new byte[2];
        var index = 0;
        foreach (var candidate in new[] { world, twin })
        {
            grids[index] = Grid.New(candidate, 8, 0f, 0f, 256f);
            layers[index] = Layer.New(candidate);
            index++;
        }

        var box = SharedStamp.In(w => Stamp.Box(w, 2, 2, 127), world, twin);
        var raster = SharedStamp.In(w => Stamp.New(w, new sbyte[] { 127, 127, 127, 126 }, 2, 2), world, twin);
        var excluded = default(World.SourceId);
        for (var i = 0; i < each; i++)
        {
            var id = World.Place(world, layers[0], px, py, box, 16);
            if (i == 0) excluded = id;
            World.Place(world, layers[0], px, py, raster, 16);
            if (i > 0) World.Place(twin, layers[1], px, py, box, 16);
            World.Place(twin, layers[1], px, py, raster, 16);
        }

        World.Process(world);
        World.Process(twin);
        Assert.Equal((short)32767, World.Query(world, grids[0], layers[0], CellX, CellY));
        Assert.Equal((short)32767, World.Query(twin, grids[1], layers[1], CellX, CellY));

        Assert.True(World.TrySense(world, layers[0], px, py, excluded, out var excludedValue));
        Assert.True(World.TrySense(twin, layers[1], px, py, out var removedValue));
        Assert.Equal((short)32767, removedValue);
        Assert.Equal(removedValue, excludedValue);

        Assert.True(World.TrySenseArea(world, layers[0], px, py, 4f, excluded, out var excludedArea));
        Assert.True(World.TrySenseArea(twin, layers[1], px, py, 4f, out var removedArea));
        Assert.NotEqual(0L, removedArea);
        Assert.Equal(removedArea, excludedArea);

        World.Free(world);
        World.Free(twin);
    }
}
