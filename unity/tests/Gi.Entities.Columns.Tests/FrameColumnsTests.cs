using System;
using System.Collections.Generic;
using Gi.Entities.Tests.Support;
using Xunit;
using GiGrid = Gi.Grid;
using GiLayer = Gi.Layer;
using GiStamp = Gi.Stamp;
using GiWorld = Gi.World;

namespace Gi.Entities.Columns.Tests;

public sealed class FrameColumnsTests
{
    private static GiProfileSpec Standard() => GiScenarioProfile.Standard().ToSpec();

    private static GiBuildStatus Build(GiProfileSpec spec, out byte world, out GiTables tables) =>
        GiWorldBuilder.TryBuild(spec.Grids, spec.Layers, spec.Stamps, spec.Cells, out world, out tables);

    private static int DefinedStamps(byte world)
    {
        var count = 0;
        for (var stamp = 1; stamp < 256; stamp++)
            if (GiStamp.TryGetSpec(world, (byte)stamp, out _))
                count++;
        return count;
    }

    [Fact]
    public void ScenarioEnumsMapOneToOneOntoTheProductionEnums()
    {
        foreach (var name in Enum.GetNames<GiScenarioLayerKind>())
            Assert.Equal(name, ((GiLayerKind)(byte)Enum.Parse<GiScenarioLayerKind>(name)).ToString());
        foreach (var name in Enum.GetNames<GiScenarioShape>())
            Assert.Equal(name, ((GiStampShape)(byte)Enum.Parse<GiScenarioShape>(name)).ToString());
    }

    [Fact]
    public void KeysCompareByIndex()
    {
        Assert.Equal(new GiLayerKey(3), new GiLayerKey(3));
        Assert.NotEqual(new GiLayerKey(3), new GiLayerKey(4));
        Assert.Equal(new GiStampKey(9), new GiStampKey(9));
        Assert.NotEqual(new GiStampKey(9), new GiStampKey(10));
        Assert.Equal(7, new GiLayerKey(7).GetHashCode());
    }

    [Fact]
    public void TablesAreTotalOverTheirKeys()
    {
        var tables = default(GiTables);
        tables.AddGrid(4);
        tables.AddLayer(10);
        tables.AddLayer(11);
        tables.AddStamp(200);

        Assert.True(tables.TryGrid(0, out var grid));
        Assert.Equal(4, grid);
        Assert.False(tables.TryGrid(1, out _));
        Assert.False(tables.TryGrid(-1, out _));
        Assert.True(tables.TryLayer(new GiLayerKey(1), out var layer));
        Assert.Equal(11, layer);
        Assert.False(tables.TryLayer(new GiLayerKey(2), out _));
        Assert.True(tables.TryStamp(new GiStampKey(0), out var stamp));
        Assert.Equal(200, stamp);
        Assert.False(tables.TryStamp(new GiStampKey(255), out _));
    }

    [Fact]
    public void FaultsRaiseOnceAndRememberTheFirstTick()
    {
        var faults = default(GiFaults);
        Assert.False(faults.Has(GiFaultKind.Profile));
        Assert.Equal(-1, faults.FirstTick(GiFaultKind.Profile));

        Assert.True(faults.Raise(GiFaultKind.Profile, 12));
        Assert.False(faults.Raise(GiFaultKind.Profile, 99));
        Assert.True(faults.Raise(GiFaultKind.Reclaimed, 5));
        Assert.Equal(12, faults.FirstTick(GiFaultKind.Profile));
        Assert.Equal(5, faults.FirstTick(GiFaultKind.Reclaimed));
        Assert.True(faults.Has(GiFaultKind.Reclaimed));

        faults.Clear(GiFaultKind.Profile);
        Assert.False(faults.Has(GiFaultKind.Profile));
        Assert.True(faults.Has(GiFaultKind.Reclaimed));
        Assert.True(faults.Raise(GiFaultKind.Profile, 40));
        Assert.Equal(40, faults.FirstTick(GiFaultKind.Profile));
    }

    [Fact]
    public void ContentHashIsPinnedAndOrderSensitive()
    {
        var a = GiContentHash.Start();
        a.Add((byte)1);
        a.Add(2);
        a.Add(3ul);
        a.Add(1.5f);
        var b = GiContentHash.Start();
        b.Add(2);
        b.Add((byte)1);
        b.Add(3ul);
        b.Add(1.5f);

        Assert.Equal(a.Finish(), a.Finish());
        Assert.NotEqual(a.Finish(), b.Finish());
        Assert.Equal(0xF4FA0F1DD8A27625ul, a.Finish());
    }

    [Fact]
    public void ProfileHashChangesWithEveryFieldAndIgnoresNothing()
    {
        var baseline = Standard().Hash;
        Assert.Equal(baseline, Standard().Hash);

        var mutations = new List<Action<GiProfileSpec>>
        {
            spec => spec.Plane.Axes = GiPlaneAxes.Xy,
            spec => spec.Plane.OriginX = 1f,
            spec => spec.Grids[0].Power++,
            spec => spec.Grids[1].Size += 1f,
            spec => spec.Layers[0].PhaseBits++,
            spec => spec.Layers[3].Shift++,
            spec => spec.Layers[3].SecondWeight++,
            spec => spec.Layers[6].Kind = GiLayerKind.Persistent,
            spec => spec.Stamps[0].Value++,
            spec => spec.Stamps[2].Arc++,
            spec => spec.Stamps[3].CellCount--,
            spec => spec.Cells[5]++,
            spec => spec.Bindings = new[] { new GiBindingSpec { Kind = GiBindingKind.Area } },
        };
        var seen = new HashSet<ulong> { baseline };
        foreach (var mutate in mutations)
        {
            var spec = Standard();
            mutate(spec);
            Assert.True(seen.Add(spec.Hash));
        }
    }

    [Fact]
    public void BindingFieldsAreHashed()
    {
        var spec = Standard();
        spec.Bindings = new[] { new GiBindingSpec { Kind = GiBindingKind.Value, Layer = 1 } };
        var before = spec.Hash;
        spec.Bindings[0].Value = new GiBindingField { TypeHash = 5, Offset = 2, Size = 2 };
        Assert.NotEqual(before, spec.Hash);
        before = spec.Hash;
        spec.Bindings[0].Flags = GiBindingSpec.ExcludeSelf;
        Assert.NotEqual(before, spec.Hash);
    }

    [Fact]
    public void BuilderBakesEveryStampIntoTheWorldItBuilds()
    {
        var spec = Standard();
        Assert.Equal(GiBuildStatus.Built, Build(spec, out var world, out var tables));
        Assert.Equal(spec.Stamps.Length, DefinedStamps(world));
        for (var i = 0; i < spec.Stamps.Length; i++)
        {
            Assert.True(tables.TryStamp(new GiStampKey((byte)i), out var id));
            Assert.True(GiStamp.TryGetSpec(world, id, out _));
        }

        GiWorldBuilder.Release(world);
        Assert.Equal(0, DefinedStamps(world));
    }

    [Fact]
    public void AProfileOfTwoHundredFiftyFiveStampsFitsOneWorld()
    {
        var spec = Standard();
        spec.Stamps = new GiStampSpec[255];
        for (var i = 0; i < spec.Stamps.Length; i++)
            spec.Stamps[i] = new GiStampSpec { Shape = GiStampShape.Box, Width = 1, Height = 1, Value = (sbyte)(i - 128) };
        Assert.Equal(GiBuildStatus.Built, Build(spec, out var world, out _));
        Assert.Equal(255, DefinedStamps(world));
        GiWorldBuilder.Release(world);
    }

    [Fact]
    public void BuilderMakesTheSameFieldAsTheReferenceConstruction()
    {
        var profile = GiScenarioProfile.Standard();
        Assert.Equal(GiBuildStatus.Built, Build(profile.ToSpec(), out var world, out var tables));
        using var reference = GiScenarioWorld.Create(profile);

        Assert.Equal(profile.Grids.Length, tables.GridCount);
        Assert.Equal(profile.Layers.Length, tables.LayerCount);
        Assert.Equal(profile.Stamps.Length, tables.StampCount);
        Assert.Equal(profile.Layers.Length, GiLayer.Count(world));
        Assert.Equal(profile.Grids.Length, GiGrid.Count(world));

        for (var i = 0; i < 12; i++)
        {
            var x = 10f + i * 3.25f;
            var y = 12f + i * 2.5f;
            var stamp = i % profile.Stamps.Length;
            var layer = (i % 3) switch { 0 => 0, 1 => 1, _ => 5 };
            tables.TryLayer(new GiLayerKey((byte)layer), out var layerId);
            tables.TryStamp(new GiStampKey((byte)stamp), out var stampId);
            GiWorld.Place(world, layerId, x, y, stampId, (sbyte)(4 + i % 5));
            GiWorld.Place(reference.World, reference.Layers[layer], x, y, reference.Stamps[stamp], (sbyte)(4 + i % 5));
        }

        GiWorld.Process(world);
        GiWorld.Process(reference.World);
        for (var l = 0; l < profile.Layers.Length; l++)
        {
            tables.TryLayer(new GiLayerKey((byte)l), out var layerId);
            Assert.Equal(GiFieldHash.OfLayer(reference.World, reference.Layers[l]), GiFieldHash.OfLayer(world, layerId));
        }

        GiWorldBuilder.Release(world);
    }

    [Fact]
    public void BuildAndFreeOneThousandTimesLeavesNothingBehind()
    {
        var spec = Standard();
        var worlds = GiLiveWorlds.Count();
        for (var i = 0; i < 1000; i++)
        {
            Assert.Equal(GiBuildStatus.Built, Build(spec, out var world, out var tables));
            GiWorldBuilder.Release(world);
        }

        Assert.Equal(worlds, GiLiveWorlds.Count());
    }

    [Fact]
    public void TwoWorldsOnOneProfileGetTheSameIdsInTheirOwnCatalogs()
    {
        var spec = Standard();
        Assert.Equal(GiBuildStatus.Built, Build(spec, out var first, out var firstTables));
        Assert.Equal(GiBuildStatus.Built, Build(spec, out var second, out var secondTables));
        for (var i = 0; i < spec.Stamps.Length; i++)
        {
            firstTables.TryStamp(new GiStampKey((byte)i), out var a);
            secondTables.TryStamp(new GiStampKey((byte)i), out var b);
            Assert.Equal(a, b);
        }

        GiWorldBuilder.Release(first);
        Assert.Equal(0, DefinedStamps(first));
        Assert.Equal(spec.Stamps.Length, DefinedStamps(second));
        GiWorldBuilder.Release(second);
    }

    [Fact]
    public void InvalidProfilesAreRefusedWithoutThrowingOrLeaking()
    {
        var worlds = GiLiveWorlds.Count();

        var tooManyLayers = Standard();
        tooManyLayers.Layers = new GiLayerSpec[33];
        Assert.Equal(GiBuildStatus.TooManyLayers, Build(tooManyLayers, out _, out _));

        var forwardReference = Standard();
        forwardReference.Layers[3].First = 5;
        Assert.Equal(GiBuildStatus.InvalidLayer, Build(forwardReference, out _, out _));

        var badMask = Standard();
        badMask.Layers[3] = new GiLayerSpec { Kind = GiLayerKind.Mask, First = 0, Second = 1, MaskLow = 5, MaskHigh = -5 };
        Assert.Equal(GiBuildStatus.InvalidLayer, Build(badMask, out _, out _));

        var badPrecision = Standard();
        badPrecision.Layers[0].PhaseBits = 9;
        Assert.Equal(GiBuildStatus.InvalidLayer, Build(badPrecision, out _, out _));

        var badPower = Standard();
        badPower.Grids[0].Power = 4;
        Assert.Equal(GiBuildStatus.InvalidGrid, Build(badPower, out _, out _));

        var badSize = Standard();
        badSize.Grids[0].Size = float.NaN;
        Assert.Equal(GiBuildStatus.InvalidGrid, Build(badSize, out _, out _));

        var badRadius = Standard();
        badRadius.Stamps[2].Radius = 0;
        Assert.Equal(GiBuildStatus.InvalidStamp, Build(badRadius, out _, out _));

        var badRaster = Standard();
        badRaster.Stamps[3].CellCount = 3;
        Assert.Equal(GiBuildStatus.InvalidStamp, Build(badRaster, out _, out _));

        var noGrids = Standard();
        noGrids.Grids = Array.Empty<GiGridSpec>();
        Assert.Equal(GiBuildStatus.NoGrids, Build(noGrids, out _, out _));

        var noLayers = Standard();
        noLayers.Layers = Array.Empty<GiLayerSpec>();
        Assert.Equal(GiBuildStatus.NoLayers, Build(noLayers, out _, out _));

        var tooManyGrids = Standard();
        tooManyGrids.Grids = new GiGridSpec[33];
        Assert.Equal(GiBuildStatus.TooManyGrids, Build(tooManyGrids, out _, out _));

        var tooManyStamps = Standard();
        tooManyStamps.Stamps = new GiStampSpec[256];
        Assert.Equal(GiBuildStatus.TooManyStamps, Build(tooManyStamps, out _, out _));

        Assert.Equal(worlds, GiLiveWorlds.Count());
    }

    [Fact]
    public void TheWorldLimitIsAStatusNotAnException()
    {
        var held = new List<byte>();
        try
        {
            while (GiLiveWorlds.Count() < 255) held.Add(GiWorld.New());
            Assert.Equal(GiBuildStatus.WorldLimit, Build(Standard(), out _, out _));
        }
        finally
        {
            foreach (var world in held) GiWorld.Free(world);
        }

    }

    [Fact]
    public void ReclaimFreesEveryWorldAndTheStampsItOwns()
    {
        Assert.Equal(GiBuildStatus.Built, Build(Standard(), out var built, out _));
        var strayWorld = GiWorld.New();
        var strayStamp = GiStamp.Box(strayWorld, 2, 2, 10);
        GiWorld.Place(strayWorld, GiLayer.New(strayWorld), 1f, 1f, strayStamp, 1, out _);

        Assert.True(GiLiveWorlds.Reclaim() >= 2);
        Assert.Equal(0, GiLiveWorlds.Count());
        Assert.Equal(0, DefinedStamps(built));
        Assert.False(GiStamp.TryGetSpec(strayWorld, strayStamp, out _));
        Assert.Equal(0, GiLiveWorlds.Reclaim());
    }

    [Theory]
    [InlineData(GiPlaneAxes.Xz)]
    [InlineData(GiPlaneAxes.Xy)]
    public void ProjectionAndEmbeddingRoundTrip(GiPlaneAxes axes)
    {
        var plane = new GiPlane(axes, 10f, 20f);
        plane.Project(12f, 7f, 31f, out var px, out var py);
        Assert.Equal(2f, px);
        Assert.Equal(axes == GiPlaneAxes.Xz ? 11f : -13f, py);

        plane.EmbedPoint(px, py, out var x, out var y, out var z);
        Assert.Equal(12f, x);
        Assert.Equal(axes == GiPlaneAxes.Xz ? 0f : 7f, y);
        Assert.Equal(axes == GiPlaneAxes.Xz ? 31f : 0f, z);

        plane.EmbedVector(3f, -4f, out x, out y, out z);
        Assert.Equal(3f, x);
        Assert.Equal(axes == GiPlaneAxes.Xz ? 0f : -4f, y);
        Assert.Equal(axes == GiPlaneAxes.Xz ? -4f : 0f, z);
    }

    [Fact]
    public void NonFiniteProjectionPassesThroughUnchanged()
    {
        var plane = new GiPlane(GiPlaneAxes.Xz, 0f, 0f);
        plane.Project(float.NaN, 1f, float.PositiveInfinity, out var px, out var py);
        Assert.True(float.IsNaN(px));
        Assert.True(float.IsPositiveInfinity(py));

        Assert.Equal(GiBuildStatus.Built, Build(Standard(), out var world, out var tables));
        tables.TryLayer(new GiLayerKey(0), out var layer);
        tables.TryStamp(new GiStampKey(0), out var stamp);
        GiWorld.Place(world, layer, px, py, stamp, 4, out var status);
        Assert.Equal(GiWorld.WriteStatus.NonFinite, status);
        GiWorldBuilder.Release(world);
    }

    public static TheoryData<GiPlaneAxes, int, int> Directions() => new()
    {
        { GiPlaneAxes.Xz, 1, 0 },
        { GiPlaneAxes.Xz, -1, 0 },
        { GiPlaneAxes.Xz, 0, 1 },
        { GiPlaneAxes.Xz, 0, -1 },
        { GiPlaneAxes.Xy, 1, 0 },
        { GiPlaneAxes.Xy, -1, 0 },
        { GiPlaneAxes.Xy, 0, 1 },
        { GiPlaneAxes.Xy, 0, -1 },
    };

    [Theory]
    [MemberData(nameof(Directions))]
    public void ACone_PointsAlongTheEntitiesFacing(GiPlaneAxes axes, int dx, int dy)
    {
        var angle = MathF.Atan2(dy, dx);
        float qx = 0f, qy = 0f, qz = 0f, qw;
        if (axes == GiPlaneAxes.Xy)
        {
            qz = MathF.Sin(angle / 2f);
            qw = MathF.Cos(angle / 2f);
        }
        else
        {
            var yaw = MathF.PI / 2f - angle;
            qy = MathF.Sin(yaw / 2f);
            qw = MathF.Cos(yaw / 2f);
        }

        var plane = new GiPlane(axes, 0f, 0f);
        var heading = plane.Heading(qx, qy, qz, qw);

        var spec = Standard();
        Assert.Equal(GiBuildStatus.Built, Build(spec, out var world, out var tables));
        tables.TryLayer(new GiLayerKey(1), out var layer);
        tables.TryStamp(new GiStampKey(2), out var cone);
        tables.TryGrid(1, out var grid);
        var id = GiWorld.Place(world, layer, 32.5f, 32.5f, cone, 8, out var status);
        Assert.Equal(GiWorld.WriteStatus.Applied, status);
        Assert.Equal(GiWorld.WriteStatus.Applied, GiWorld.Turn(world, id, heading));
        GiWorld.Process(world);

        var best = GiWorld.QueryMax(world, grid, layer, out var bx, out var by);
        Assert.True(best > 0);
        var cell = (int)(32.5f * (1 << 7) / 64f);
        Assert.True((bx - cell) * dx + (by - cell) * dy > 0, $"{axes} {dx},{dy}: peak ({bx},{by}) around {cell}");
        GiWorldBuilder.Release(world);
    }
}
