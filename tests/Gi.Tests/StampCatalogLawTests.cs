using Xunit;

namespace Gi.Tests;

public sealed class StampCatalogLawTests
{
    [Fact]
    public void OneIdNamesDifferentStampsInTwoWorlds()
    {
        var a = World.New();
        var b = World.New();
        try
        {
            var box = Stamp.Box(a, 3, 3, 10);
            var tent = Stamp.Tent(b, 7, 7, 40);
            Assert.Equal(box, tent);
            Assert.True(Stamp.TryGetSpec(a, box, out var boxSpec));
            Assert.True(Stamp.TryGetSpec(b, tent, out var tentSpec));
            Assert.Equal(Stamp.Shape.Box, boxSpec.StampShape);
            Assert.Equal(Stamp.Shape.Tent, tentSpec.StampShape);

            foreach (var world in new[] { a, b })
            {
                Grid.New(world, 6, 0f, 0f, 64f);
                World.Place(world, Layer.New(world), 32.5f, 32.5f, box, 1);
                World.Process(world);
            }

            Assert.Equal(90, World.Query(a, 0, 0, 0, 0, 64, 64));
            Assert.NotEqual(World.Query(a, 0, 0, 0, 0, 64, 64), World.Query(b, 0, 0, 0, 0, 64, 64));
        }
        finally
        {
            World.Free(b);
            World.Free(a);
        }
    }

    [Fact]
    public void AnIdIsRefusedInAWorldThatNeverMadeIt()
    {
        var a = World.New();
        var b = World.New();
        try
        {
            var stamp = Stamp.Box(a, 3, 3, 10);
            Grid.New(b, 6, 0f, 0f, 64f);
            var layer = Layer.New(b);
            var transient = Layer.New(b, Layer.Residency.Transient, Layer.Precision.Cell);
            Assert.False(Stamp.TryGetSpec(b, stamp, out _));
            Assert.False(Stamp.Free(b, stamp));
            Assert.Equal(default, World.Place(b, layer, 10f, 10f, stamp, 1));
            Assert.Equal(0, World.Splat(b, transient, new[] { 10f }, new[] { 10f }, stamp, 1));
            World.Process(b);
            Assert.Equal(0, World.Query(b, 0, layer, 0, 0, 64, 64));
            Assert.True(Stamp.TryGetSpec(a, stamp, out _));
        }
        finally
        {
            World.Free(b);
            World.Free(a);
        }
    }

    [Fact]
    public void FreeingAStampInOneWorldLeavesTheOtherWorldsStampServing()
    {
        var a = World.New();
        var b = World.New();
        try
        {
            var stamp = SharedStamp.In(w => Stamp.Box(w, 3, 3, 10), a, b);
            Grid.New(b, 6, 0f, 0f, 64f);
            var layer = Layer.New(b);
            World.Place(b, layer, 10.5f, 10.5f, stamp, 1);
            World.Process(b);

            Assert.True(Stamp.Free(a, stamp));
            Assert.False(Stamp.TryGetSpec(a, stamp, out _));
            Assert.True(Stamp.TryGetSpec(b, stamp, out _));
            World.Place(b, layer, 40.5f, 40.5f, stamp, 1);
            World.Process(b);
            Assert.Equal(180, World.Query(b, 0, layer, 0, 0, 64, 64));
        }
        finally
        {
            World.Free(b);
            World.Free(a);
        }
    }

    [Fact]
    public void TheSameBuildOrderGivesTheSameIdsAndAFreedIdIsReusedFirst()
    {
        var a = World.New();
        var b = World.New();
        try
        {
            var first = SharedStamp.In(w => Stamp.Box(w, 2, 2, 5), a, b);
            var second = SharedStamp.In(w => Stamp.Disk(w, 4, 20), a, b);
            var third = SharedStamp.In(w => Stamp.Bell(w, 5, 5, 30), a, b);
            Assert.Equal([1, 2, 3], new[] { first, second, third });

            Assert.True(Stamp.Free(a, second));
            Assert.Equal(second, Stamp.Tent(a, 3, 3, 9));
            Assert.Equal(4, Stamp.Tent(b, 3, 3, 9));
        }
        finally
        {
            World.Free(b);
            World.Free(a);
        }
    }

    [Fact]
    public void WorldFreeReleasesTheCatalogAndAFreedWorldMakesNoStamps()
    {
        var a = World.New();
        Stamp.Box(a, 2, 2, 5);
        var raster = Stamp.New(a, new sbyte[] { 1, 2, 3, 4 }, 2, 2);
        Assert.True(World.Free(a));
        Assert.False(Stamp.TryGetSpec(a, raster, out _));
        Assert.False(Stamp.Free(a, raster));
        Assert.Equal("world", Assert.Throws<ArgumentOutOfRangeException>(() => Stamp.Box(a, 2, 2, 5)).ParamName);
    }
}
