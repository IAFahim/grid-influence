using System;
using System.Collections.Generic;
using Xunit;

namespace Gi.Entities.Columns.Tests;

public sealed class StampPreviewScaleTests
{
    [Theory]
    [InlineData(GiStampShape.Box, 256, 2f, true, 2f)]
    [InlineData(GiStampShape.Box, 256, 2.001f, true, 2f)]
    [InlineData(GiStampShape.Box, 256, 2.004f, false, 1f)]
    [InlineData(GiStampShape.Box, 200, 2.5605f, true, 655f / 256f)]
    [InlineData(GiStampShape.Box, 200, 2.5625f, false, 1f)]
    [InlineData(GiStampShape.Disk, 256, 2.001f, true, 2f)]
    [InlineData(GiStampShape.Disk, 256, 2.004f, false, 1f)]
    [InlineData(GiStampShape.Box, 12, 1.3755f, true, 1.375f)]
    public void AuthoredScalePreviewAndRuntimeAgreeAtQuantizedFootprintBoundary(GiStampShape shape, int width,
        float scale, bool expected, float appliedScale)
    {
        var spec = new GiStampSpec { Shape = shape, Width = (ushort)width, Height = 3,
            Radius = (ushort)(width / 2), Arc = 360, Value = 10 };
        var issues = new List<GiProfileIssue>();
        GiProfileCheck.CheckStamp(spec, 0, 0, issues);
        Assert.Empty(issues);
        var live = GiLiveWorlds.Count();
        var world = World.New();
        try
        {
            Grid.New(world, GiStampPreview.Power, 0f, 0f, GiStampPreview.Cells);
            var layer = Layer.New(world, Layer.Precision.Exact);
            var stamp = GiWorldBuilder.Bake(world, spec, Array.Empty<sbyte>());
            var source = World.Place(world, layer, GiStampPreview.Center, GiStampPreview.Center, stamp, GiStampPreview.Gain);
            Assert.Equal(expected ? World.WriteStatus.Applied : World.WriteStatus.CapacityReached,
                World.Scale(world, source, scale));
            Assert.True(World.TryGetSourceSpec(world, source, out var sourceSpec));
            Assert.Equal(appliedScale, sourceSpec.Scale);
        }
        finally
        {
            World.Free(world);
        }
        Assert.Equal(live, GiLiveWorlds.Count());
        var valid = GiStampPreview.TryFootprint(spec, scale, out var error);
        Assert.Equal(expected, valid);
        if (expected) Assert.Null(error);
        else Assert.Contains("512", error);
    }
}
