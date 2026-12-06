using Xunit;

namespace Gi.Tests;

public sealed unsafe class KernelTrackWindows : IDisposable
{
    private const int Size = 1 << 10;

    private readonly byte _world = World.New();

    public void Dispose() => World.Free(_world);

    public static TheoryData<string> Stamps()
    {
        var data = new TheoryData<string>();
        foreach (var name in new[]
                 {
                     "raster3x2", "raster8x8", "raster17x9", "rect4x4", "rect1x1", "tent5x5", "bell6x6", "tent12x7",
                     "diskr4", "diskr16", "coner7", "domer9", "arcr6", "diskr64"
                 })
            data.Add(name);
        return data;
    }

    [Theory]
    [InlineData("raster3x2", 29f, 1, 256)]
    [InlineData("raster8x8", 14f, 256, 947)]
    public void RasterGateRejectsTheEmptyTileInsideTheConservativeFootprint(string name, float x, int angle, int scale)
    {
        var stamp = MakeStamp(name);
        var variant = StampCatalog.Get(World.GetContext(_world), stamp);
        Assert.True(TileBake.Place(x, 16f, 0f, 0f, 256, Size, variant, angle, scale, out var placement));
        Assert.True(placement.X1 > TileBake.TileSize);
        Assert.True(TileBake.Touches(&placement, 0, 0));
        Assert.False(TileBake.Touches(&placement, TileBake.TileSize, 0));
    }

    [Theory]
    [MemberData(nameof(Stamps))]
    public void TouchesAdmitsEveryTileThatReceivesEmission(string name)
    {
        var stamp = MakeStamp(name);
        var variant = StampCatalog.Get(World.GetContext(_world), stamp);
        try
        {
            foreach (var scale in new[] { 1, 31, 128, 256, 947 })
            foreach (var angleSeed in new[] { 0, 1, 5, 7919, 30011, 60013 })
            {
                var angle = (angleSeed * 7919) & 0xFFFF;
                var x = (((35 << 8) + 77 - (((long)variant->OriginQ8X * scale) >> 8)) + 0.5f) / 256f;
                var y = (((41 << 8) + 201 - (((long)variant->OriginQ8Y * scale) >> 8)) + 0.5f) / 256f;
                Assert.True(TileBake.Place(x, y, 0f, 0f, 256, Size, variant, angle, scale, Layer.Precision.Exact,
                    out var p));
                if (!p.Turned) continue;
                var denseStamp = p.Plane == Plane.Dense;
                for (var ty = (p.Y0 >> TileBake.TileBits) - 1; ty <= (p.Y1 - 1 >> TileBake.TileBits) + 1; ty++)
                for (var tx = (p.X0 >> TileBake.TileBits) - 1; tx <= (p.X1 - 1 >> TileBake.TileBits) + 1; tx++)
                {
                    var tileX0 = tx << TileBake.TileBits;
                    var tileY0 = ty << TileBake.TileBits;
                    if (TileBake.Touches(&p, tileX0, tileY0)) continue;

                    for (var cy = Math.Max(tileY0, p.Y0); cy < Math.Min(tileY0 + TileBake.TileSize, p.Y1); cy++)
                    for (var cx = Math.Max(tileX0, p.X0); cx < Math.Min(tileX0 + TileBake.TileSize, p.X1); cx++)
                    {
                        var value = denseStamp ? TileBake.TurnedDenseAt(&p, cx, cy) : TileBake.TurnedSmoothAt(&p, cx, cy);
                        if (value != 0)
                            Assert.Fail($"{name} scale {scale} angle {angle}: tile ({tx},{ty}) loses ({cx},{cy}) = {value}");
                    }
                }
            }
        }
        finally
        {
            Stamp.Free(_world, stamp);
        }
    }

    [Fact]
    public void LargestRasterMipKeepsItsBilinearBorder()
    {
        var samples = new sbyte[256 * 3];
        Array.Fill(samples, (sbyte)80);
        samples[^1] = 81;
        var stamp = Stamp.New(_world, samples, 256, 3);
        var variant = StampCatalog.Get(World.GetContext(_world), stamp);
        const int tileSize = TileBake.TileSize;
        Assert.True(TileBake.Place(32.5f, 32.5f, 0f, 0f, 256, Size, variant, 8192, 1, out var placement));
        Assert.Equal(8, placement.Level);
        var expected = TileBake.TurnedDenseAt(&placement, tileSize, tileSize);
        Assert.NotEqual(0, expected);
        Assert.True(TileBake.Touches(&placement, tileSize, tileSize));
        var dense = stackalloc int[tileSize * tileSize];
        new Span<int>(dense, tileSize * tileSize).Clear();
        TileBake.EmitTurnedDense(dense, tileSize, tileSize, &placement, 1);
        Assert.Equal(expected, dense[0]);
    }

    private byte MakeStamp(string name)
    {
        switch (name)
        {
            case "raster3x2":
            {
                var samples = new sbyte[6];
                for (var i = 0; i < samples.Length; i++) samples[i] = (sbyte)(i * 41 % 231 - 115);
                fixed (sbyte* p = samples)
                {
                    return Stamp.New(_world, p, 3, 2);
                }
            }
            case "raster8x8":
            {
                var samples = new sbyte[64];
                for (var i = 0; i < samples.Length; i++) samples[i] = (sbyte)(i % 9 - 3);
                fixed (sbyte* p = samples)
                {
                    return Stamp.New(_world, p, 8, 8);
                }
            }
            case "raster17x9":
            {
                var samples = new sbyte[17 * 9];
                for (var i = 0; i < samples.Length; i++) samples[i] = (sbyte)((i * 29 % 251) - 125);
                fixed (sbyte* p = samples)
                {
                    return Stamp.New(_world, p, 17, 9);
                }
            }
            case "rect4x4":
                return Stamp.Box(_world, 4, 4, 37);
            case "rect1x1":
                return Stamp.Box(_world, 1, 1, 37);
            case "tent5x5":
                return Stamp.Tent(_world, 5, 5, 40);
            case "tent12x7":
                return Stamp.Tent(_world, 12, 7, -40);
            case "bell6x6":
                return Stamp.Bell(_world, 6, 6, 40);
            case "diskr4":
                return Stamp.Disk(_world, 4, 40);
            case "diskr16":
                return Stamp.Disk(_world, 16, 40);
            case "coner7":
                return Stamp.Cone(_world, 7, 40);
            case "domer9":
                return Stamp.Dome(_world, 9, 40);
            case "arcr6":
                return Stamp.Disk(_world, 6, 40, 90);
            case "diskr64":
                return Stamp.Disk(_world, 64, 40);
            default:
                throw new ArgumentOutOfRangeException(nameof(name));
        }
    }

    [Theory]
    [MemberData(nameof(Stamps))]
    public void TurnedEmission_CoversEveryNonzeroCellOfTheSupport(string name)
    {
        var stamp = MakeStamp(name);
        var variant = StampCatalog.Get(World.GetContext(_world), stamp);
        var dense = stackalloc int[TileBake.TileSize * TileBake.TileSize];
        var smooth = stackalloc long[TileBake.TileSize * TileBake.TileSize];
        try
        {
            foreach (var scale in new[] { 1, 31, 128, 256, 947 })
            foreach (var phase in new[] { 0, 1, 63, 128, 200, 255 })
            foreach (var angleSeed in new[] { 0, 1, 5, 7919, 30011, 60013 })
            {
                var angle = (angleSeed * 7919) & 0xFFFF;
                var x = (((35 << 8) + phase - (((long)variant->OriginQ8X * scale) >> 8)) + 0.5f) / 256f;
                var y = (((41 << 8) + phase - (((long)variant->OriginQ8Y * scale) >> 8)) + 0.5f) / 256f;
                Assert.True(TileBake.Place(x, y, 0f, 0f, 256, Size, variant, angle, scale, Layer.Precision.Exact,
                    out var p));
                if (!p.Turned) continue;
                var margin = (int)((long)Math.Max(variant->Width, variant->Height) * scale * 3 / 512) + (scale >> 6) + 6;
                if (margin > 140) continue;
                var cx0 = Math.Max(p.Px - margin, 0);
                var cy0 = Math.Max(p.Py - margin, 0);
                var cx1 = Math.Min(p.Px + margin, Size);
                var cy1 = Math.Min(p.Py + margin, Size);
                if (cx1 <= cx0 || cy1 <= cy0) continue;

                var denseStamp = p.Plane == Plane.Dense;
                for (var ty = cy0 >> TileBake.TileBits; ty <= (cy1 - 1) >> TileBake.TileBits; ty++)
                for (var tx = cx0 >> TileBake.TileBits; tx <= (cx1 - 1) >> TileBake.TileBits; tx++)
                {
                    var tileX0 = tx << TileBake.TileBits;
                    var tileY0 = ty << TileBake.TileBits;
                    if (denseStamp)
                    {
                        new Span<int>(dense, TileBake.TileSize * TileBake.TileSize).Clear();
                        TileBake.EmitTurnedDense(dense, tileX0, tileY0, &p, 3);
                    }
                    else
                    {
                        new Span<long>(smooth, TileBake.TileSize * TileBake.TileSize).Clear();
                        TileBake.EmitTurnedSmooth(smooth, tileX0, tileY0, &p, 3);
                    }

                    for (var cy = Math.Max(cy0, tileY0); cy < Math.Min(cy1, tileY0 + TileBake.TileSize); cy++)
                    for (var cx = Math.Max(cx0, tileX0); cx < Math.Min(cx1, tileX0 + TileBake.TileSize); cx++)
                    {
                        var at = (cy - tileY0) * TileBake.TileSize + (cx - tileX0);
                        var emitted = denseStamp ? dense[at] : smooth[at];
                        var oracle = denseStamp
                            ? (long)TileBake.TurnedDenseAt(&p, cx, cy) * 3
                            : TileBake.TurnedSmoothAt(&p, cx, cy) * 3;
                        if (emitted != oracle)
                            Assert.Fail(
                                $"{name} scale {scale} phase {phase} angle {angle}: cell ({cx},{cy}) emitted {emitted} oracle {oracle}");
                    }
                }
            }
        }
        finally
        {
            Stamp.Free(_world, stamp);
        }
    }

    [Theory]
    [MemberData(nameof(Stamps))]
    public void TurnedEmission_MatchesAtEveryAngleStep(string name)
    {
        var stamp = MakeStamp(name);
        var variant = StampCatalog.Get(World.GetContext(_world), stamp);
        var dense = stackalloc int[TileBake.TileSize * TileBake.TileSize];
        var smooth = stackalloc long[TileBake.TileSize * TileBake.TileSize];
        try
        {
            for (var angle = 0; angle < 65536; angle += 257)
            {
                var x = (((35 << 8) + 77 - (((long)variant->OriginQ8X * 256) >> 8)) + 0.5f) / 256f;
                var y = (((41 << 8) + 201 - (((long)variant->OriginQ8Y * 256) >> 8)) + 0.5f) / 256f;
                Assert.True(TileBake.Place(x, y, 0f, 0f, 256, Size, variant, angle, 256, Layer.Precision.Exact,
                    out var p));
                if (!p.Turned) continue;
                var cx0 = Math.Max(p.X0, 0);
                var cy0 = Math.Max(p.Y0, 0);
                var cx1 = Math.Min(p.X1, Size);
                var cy1 = Math.Min(p.Y1, Size);
                if (cx1 <= cx0 || cy1 <= cy0) continue;

                var denseStamp = p.Plane == Plane.Dense;
                for (var ty = cy0 >> TileBake.TileBits; ty <= (cy1 - 1) >> TileBake.TileBits; ty++)
                for (var tx = cx0 >> TileBake.TileBits; tx <= (cx1 - 1) >> TileBake.TileBits; tx++)
                {
                    var tileX0 = tx << TileBake.TileBits;
                    var tileY0 = ty << TileBake.TileBits;
                    if (denseStamp)
                    {
                        new Span<int>(dense, TileBake.TileSize * TileBake.TileSize).Clear();
                        TileBake.EmitTurnedDense(dense, tileX0, tileY0, &p, -2);
                    }
                    else
                    {
                        new Span<long>(smooth, TileBake.TileSize * TileBake.TileSize).Clear();
                        TileBake.EmitTurnedSmooth(smooth, tileX0, tileY0, &p, -2);
                    }

                    for (var cy = Math.Max(cy0, tileY0); cy < Math.Min(cy1, tileY0 + TileBake.TileSize); cy++)
                    for (var cx = Math.Max(cx0, tileX0); cx < Math.Min(cx1, tileX0 + TileBake.TileSize); cx++)
                    {
                        var at = (cy - tileY0) * TileBake.TileSize + (cx - tileX0);
                        var emitted = denseStamp ? dense[at] : smooth[at];
                        var oracle = denseStamp
                            ? (long)TileBake.TurnedDenseAt(&p, cx, cy) * -2
                            : TileBake.TurnedSmoothAt(&p, cx, cy) * -2;
                        if (emitted != oracle)
                            Assert.Fail($"{name} angle {angle}: cell ({cx},{cy}) emitted {emitted} oracle {oracle}");
                    }
                }
            }
        }
        finally
        {
            Stamp.Free(_world, stamp);
        }
    }
}
