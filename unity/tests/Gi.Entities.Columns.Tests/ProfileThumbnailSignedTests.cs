using System;
using Xunit;

namespace Gi.Entities.Columns.Tests;

public sealed class ProfileThumbnailSignedTests
{
    [Theory]
    [InlineData(-100, 64, short.MinValue)]
    [InlineData(100, 64, short.MaxValue)]
    [InlineData(-5, 1, -40)]
    [InlineData(5, 1, 40)]
    public void ValidSignedDerivedProfileProducesDeterministicThumbnails(int value, int weight, int extremum)
    {
        var profile = new GiProfileSpec
        {
            Grids = new[] { new GiGridSpec { Power = 5, X = 0, Y = 0, Size = 32 } },
            Layers = new[]
            {
                new GiLayerSpec { Kind = GiLayerKind.Persistent, PhaseBits = 8, TurnBits = 16 },
                new GiLayerSpec { Kind = GiLayerKind.Sum, First = 0, Second = GiLayerSpec.NoLayer, FirstWeight = weight, Shift = 0 },
            },
            Stamps = new[] { new GiStampSpec { Shape = GiStampShape.Box, Width = 3, Height = 3, Value = (sbyte)value } },
        };
        Assert.Empty(GiProfileCheck.Check(profile));
        var liveBefore = GiLiveWorlds.Count();
        Assert.True(GiProfileThumbnails.TryRender(profile, out var thumbnails, out var error), error);
        Assert.Equal(liveBefore, GiLiveWorlds.Count());
        Assert.Equal(2, thumbnails.Length);
        Assert.Equal(32 * 32, thumbnails[0].Length);
        Assert.Equal(32 * 32, thumbnails[1].Length);
        Assert.Contains((short)extremum, thumbnails[1]);
        Assert.Contains((short)0, thumbnails[1]);
        for (var i = 0; i < thumbnails[0].Length; i++)
        {
            var expected = (short)Math.Clamp((int)thumbnails[0][i] * weight, short.MinValue, short.MaxValue);
            Assert.Equal(expected, thumbnails[1][i]);
        }

        Assert.True(GiProfileThumbnails.TryRender(profile, out var repeated, out error), error);
        Assert.Equal(liveBefore, GiLiveWorlds.Count());
        Assert.Equal(thumbnails[0], repeated[0]);
        Assert.Equal(thumbnails[1], repeated[1]);
    }
}
