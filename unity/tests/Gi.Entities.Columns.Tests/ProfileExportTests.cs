using System.IO;
using System.Text.Json;
using Gi.Entities.Editor;
using Xunit;

namespace Gi.Entities.Columns.Tests;

public sealed class ProfileExportTests
{
    private static GiProfileDocument Read()
    {
        var json = File.ReadAllBytes(Path.Combine(System.AppContext.BaseDirectory, "Beacon.json"));
        var profile = JsonSerializer.Deserialize<GiProfileDocument>(json, new JsonSerializerOptions { IncludeFields = true });
        Assert.Equal(1, profile.Version);
        using var fixture = JsonDocument.Parse(json);
        using var encoded = JsonDocument.Parse(profile.Encode());
        Assert.True(JsonElement.DeepEquals(fixture.RootElement, encoded.RootElement));
        return profile;
    }

    [Fact]
    public void TheBeaconSensorReadsTheDepositAndThenItsRemoval()
    {
        var profile = Read();
        var actor = Assert.Single(profile.Actors);
        var emitter = Assert.Single(actor.Emitters);
        var sensor = Assert.Single(actor.Sensors);
        var binding = Assert.Single(profile.Bindings);
        Assert.True(sensor.Value);
        Assert.Equal("Gi.Entities:Gi.Entities.GiSensorValue.Value", binding.Value);
        Assert.Equal(sensor.Layer, binding.Layer);
        Assert.Equal(GiBuildStatus.Built, GiWorldBuilder.TryBuild(profile.Grids, profile.Layers, profile.Stamps,
            profile.Cells, out var world, out var tables));
        try
        {
            Assert.True(tables.TryGrid(0, out var grid));
            Assert.True(tables.TryLayer(new GiLayerKey(emitter.Layer), out var sourceLayer));
            Assert.True(tables.TryLayer(new GiLayerKey(binding.Layer), out var readLayer));
            Assert.True(tables.TryStamp(new GiStampKey(emitter.Stamp), out var stamp));
            new GiPlane(profile.Plane).Project(actor.Position[0], actor.Position[1], actor.Position[2], out var x, out var y);
            var source = World.Place(world, sourceLayer, x, y, stamp, emitter.Gain);
            World.Process(world);
            Assert.Equal(21, World.QueryAt(world, grid, readLayer, 10.5f, 20.5f));
            Assert.Equal(0, World.QueryAt(world, grid, readLayer, 30.5f, 20.5f));
            World.Remove(world, source);
            World.Process(world);
            Assert.Equal(0, World.QueryAt(world, grid, readLayer, x, y));
        }
        finally
        {
            GiWorldBuilder.Release(world);
        }
    }

    [Fact]
    public void StealthPlayerUsesTheExportedPoseSlotsAndGains()
    {
        var profile = Read();
        var json = File.ReadAllBytes(Path.Combine(System.AppContext.BaseDirectory, "Beacon.samples.json"));
        var samples = JsonSerializer.Deserialize<GiSampleDocument>(json, new JsonSerializerOptions { IncludeFields = true });
        Assert.Equal(1, samples.Version);
        var player = Assert.Single(samples.Players);
        Assert.Equal(Assert.Single(profile.Actors).Id, player.Id);
        Assert.Equal(7, player.RunEveryTicks);
        Assert.Equal(GiBuildStatus.Built, GiWorldBuilder.TryBuild(profile.Grids, profile.Layers, profile.Stamps,
            profile.Cells, out var world, out var tables));
        try
        {
            Assert.True(tables.TryGrid(0, out var grid));
            Assert.True(tables.TryLayer(new GiLayerKey(checked((byte)player.Layer)), out var layer));
            Assert.True(tables.TryStamp(new GiStampKey(checked((byte)player.Step)), out var step));
            Assert.True(tables.TryStamp(new GiStampKey(checked((byte)player.Clash)), out var clash));
            var p = player.Position;
            new GiPlane(profile.Plane).Project(p[0], p[1], p[2], out var x, out var y);
            var source = World.Place(world, layer, x, y, step, checked((sbyte)player.StepGain));
            World.Process(world);
            Assert.Equal(28, World.QueryAt(world, grid, layer, 10.5f, 20.5f));
            World.Remove(world, source);
            World.Place(world, layer, x, y, clash, checked((sbyte)player.RunGain));
            World.Process(world);
            Assert.Equal(77, World.QueryAt(world, grid, layer, 10.5f, 20.5f));
        }
        finally
        {
            GiWorldBuilder.Release(world);
        }
    }

    [Fact]
    public void InvalidGridCannotCreateAWorld()
    {
        var profile = Read();
        profile.Grids[0].Size = 0;
        Assert.Equal(GiBuildStatus.InvalidGrid, GiWorldBuilder.TryBuild(profile.Grids, profile.Layers, profile.Stamps,
            profile.Cells, out _, out _));
    }
}
