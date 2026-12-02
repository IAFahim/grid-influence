using System.Collections.Generic;
using Gi.Entities.Tests.Support;
using Xunit;
using GiWorld = Gi.World;

namespace Gi.Entities.Columns.Tests;

public sealed class RestoreTests
{
    private static GiScenarioProfile Profile()
    {
        return GiScenarioProfile.Standard();
    }

    private static ulong[] Hash(GiScenarioWorld world)
    {
        var hashes = new ulong[world.Layers.Length];
        for (var l = 0; l < hashes.Length; l++) hashes[l] = GiFieldHash.OfLayer(world.World, world.Layers[l]);
        return hashes;
    }

    private static void Restore(GiScenarioWorld source, GiScenarioWorld target, IEnumerable<GiWorld.SourceId> ids,
        Dictionary<GiWorld.SourceId, GiWorld.SourceId> map)
    {
        var tables = GiColumnsExecutor.TablesOf(source, Profile());
        var states = new List<GiSourceState>();
        foreach (var id in ids)
        {
            Assert.True(GiSourceCapture.TryCapture(source.World, tables, id, out var state));
            states.Add(state);
        }

        var targetTables = GiColumnsExecutor.TablesOf(target, Profile());
        GiRestore.Sources(target.World, targetTables, states.ToArray(), map);
    }

    [Fact]
    public void AHeadingAndScaleSurviveCaptureAndRestoreExactlyOverManyValues()
    {
        var rng = new GiRandom(3);
        using var original = GiScenarioWorld.Create(Profile());
        using var copy = GiScenarioWorld.Create(Profile());
        var ids = new List<GiWorld.SourceId>();
        for (var i = 0; i < 300; i++)
        {
            var id = GiWorld.Place(original.World, original.Layers[0], 8 + rng.Next(48) + rng.Next(8) * 0.125f, 8 + rng.Next(48) + rng.Next(8) * 0.125f,
                original.Stamps[rng.Next(6)], (sbyte)(1 + rng.Next(9)));
            GiWorld.Turn(original.World, id, rng.Next(100000) * 0.0001f);
            GiWorld.Scale(original.World, id, 0.5f + rng.Next(40) * 0.1f);
            ids.Add(id);
        }

        GiWorld.Process(original.World);
        Restore(original, copy, ids, new Dictionary<GiWorld.SourceId, GiWorld.SourceId>());
        Assert.Equal(Hash(original), Hash(copy));
    }

    [Fact]
    public void AnExpiryInFlightRestoresToTheSameRemovalTick()
    {
        using var original = GiScenarioWorld.Create(Profile());
        using var copy = GiScenarioWorld.Create(Profile());
        var ids = new List<GiWorld.SourceId>();
        for (var i = 0; i < 6; i++)
        {
            var id = GiWorld.Place(original.World, original.Layers[i % 2], 12 + i * 7, 20f, original.Stamps[i % 3], 5);
            GiWorld.Expire(original.World, id, 4 + i);
            ids.Add(id);
        }

        GiWorld.Process(original.World);
        GiWorld.Process(original.World);
        Restore(original, copy, ids, new Dictionary<GiWorld.SourceId, GiWorld.SourceId>());
        Assert.Equal(Hash(original), Hash(copy));
        for (var t = 0; t < 12; t++)
        {
            GiWorld.Process(original.World);
            GiWorld.Process(copy.World);
            Assert.Equal(Hash(original), Hash(copy));
        }
    }

    [Fact]
    public void AFadeInFlightRestoresToTheSameStaircaseAtEveryElapsedTick()
    {
        for (var elapsed = 0; elapsed <= 9; elapsed++)
        {
            using var original = GiScenarioWorld.Create(Profile());
            using var copy = GiScenarioWorld.Create(Profile());
            var ids = new List<GiWorld.SourceId>();
            var plans = new[] { (From: (sbyte)10, To: (sbyte)-7, Ticks: 9), (From: (sbyte)3, To: (sbyte)12, Ticks: 7), (From: (sbyte)-4, To: (sbyte)5, Ticks: 11) };
            for (var i = 0; i < plans.Length; i++)
            {
                var id = GiWorld.Place(original.World, original.Layers[i % 2], 14 + i * 11, 30f, original.Stamps[i], plans[i].From);
                GiWorld.Process(original.World);
                GiWorld.Fade(original.World, id, plans[i].To, plans[i].Ticks);
                ids.Add(id);
            }

            for (var t = 0; t < elapsed; t++) GiWorld.Process(original.World);

            Restore(original, copy, ids, new Dictionary<GiWorld.SourceId, GiWorld.SourceId>());
            Assert.Equal(Hash(original), Hash(copy));
            for (var t = 0; t < 14; t++)
            {
                GiWorld.Process(original.World);
                GiWorld.Process(copy.World);
                Assert.Equal(Hash(original), Hash(copy));
            }
        }
    }

    [Fact]
    public void ASetGainAfterARestoredFadeStopsItInTheCopy()
    {
        using var original = GiScenarioWorld.Create(Profile());
        using var copy = GiScenarioWorld.Create(Profile());
        var id = GiWorld.Place(original.World, original.Layers[0], 20f, 20f, original.Stamps[0], 2);
        GiWorld.Process(original.World);
        GiWorld.Fade(original.World, id, 10, 8);
        GiWorld.Process(original.World);
        var map = new Dictionary<GiWorld.SourceId, GiWorld.SourceId>();
        Restore(original, copy, new[] { id }, map);

        Assert.True(GiWorld.TryGetSchedule(copy.World, map[id], out _, out var from, out var to, out var ticks, out var left, out _));
        Assert.Equal((sbyte)2, from);
        Assert.Equal((sbyte)10, to);
        Assert.Equal(8, ticks);
        Assert.Equal(7, left);
        GiWorld.SetGain(copy.World, map[id], 2);
        for (var t = 0; t < 10; t++) GiWorld.Process(copy.World);
        Assert.True(GiWorld.TryGetSourceSpec(copy.World, map[id], out var spec));
        Assert.Equal((sbyte)2, spec.Gain);
    }
}
