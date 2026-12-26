using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Gi;
using Gi.Entities;
using Gi.Entities.Editor;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: dotnet run --project samples/profile -c Release -- <export-folder>");
    return 1;
}

try
{
    var profile = Read<GiProfileDocument>(Path.Combine(args[0], "gi.json"));
    if (profile.Version != 1) throw new InvalidDataException($"Unsupported gi.json version {profile.Version}.");
    var sidecar = Path.Combine(args[0], "samples.json");
    var samples = File.Exists(sidecar) ? Read<GiSampleDocument>(sidecar) : null;
    if (samples is { Version: not 1 }) throw new InvalidDataException($"Unsupported samples.json version {samples.Version}.");
    Inspect(profile);
    if (samples != null) ShowSettings(samples, profile);
    return 0;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or
                               JsonException or ArgumentException or OverflowException)
{
    Console.Error.WriteLine("Gi export: " + error.Message);
    return 1;
}

static T Read<T>(string path)
{
    using var file = File.OpenRead(path);
    if (file.Length > 16 * 1024 * 1024) throw new InvalidDataException($"{path} exceeds the sample's 16 MiB limit.");
    var fields = new DefaultJsonTypeInfoResolver();
    fields.Modifiers.Add(type =>
    {
        foreach (var field in type.Properties) field.IsRequired = true;
    });
    var options = new JsonSerializerOptions(JsonSerializerDefaults.Strict) { IncludeFields = true, TypeInfoResolver = fields };
    return JsonSerializer.Deserialize<T>(file, options) ?? throw new InvalidDataException($"Empty document in {path}.");
}

static void Inspect(GiProfileDocument profile)
{
    if (string.IsNullOrWhiteSpace(profile.Name) || !Enum.IsDefined(profile.Plane.Axes) ||
        !float.IsFinite(profile.Plane.OriginX) || !float.IsFinite(profile.Plane.OriginY) ||
        profile.Grids == null || profile.Layers == null || profile.Stamps == null || profile.Cells == null ||
        profile.LayerNames?.Length != profile.Layers.Length || profile.StampNames?.Length != profile.Stamps.Length ||
        profile.Actors == null || profile.Bindings == null || profile.LayerNames.Any(string.IsNullOrWhiteSpace))
        throw new InvalidDataException("Check the plane, grid, layer, stamp and actor lists in gi.json.");

    var field = new GiProfileSpec { Grids = profile.Grids, Layers = profile.Layers, Stamps = profile.Stamps, Cells = profile.Cells };
    if (GiProfileEstimate.Worst(field) > 1L << 30)
        throw new InvalidDataException("This sample limits worst-case field storage to 1 GiB.");
    var status = GiWorldBuilder.TryBuild(field.Grids, field.Layers, field.Stamps, field.Cells, out var world, out var tables);
    if (status != GiBuildStatus.Built) throw new InvalidDataException($"Cannot build {profile.Name}: {status}.");
    try
    {
        var plane = new GiPlane(profile.Plane);
        foreach (var actor in profile.Actors)
        {
            if (actor?.Position is not [var x, var y, var z] || actor.Rotation is not [var qx, var qy, var qz, var qw] ||
                actor.Scale is not [var scale, _, _] || actor.Emitters == null || string.IsNullOrWhiteSpace(actor.Id) ||
                !actor.Position.All(float.IsFinite) || !actor.Rotation.All(float.IsFinite) || !actor.Scale.All(float.IsFinite))
                throw new InvalidDataException("Each actor needs a transform and an Emitters list.");
            plane.Project(x, y, z, out var u, out var v);
            foreach (var source in actor.Emitters)
            {
                if (source == null || !tables.TryLayer(new GiLayerKey(source.Layer), out var layer) ||
                    !tables.TryStamp(new GiStampKey(source.Stamp), out var stamp))
                    throw new InvalidDataException($"Check the layer and stamp on {actor.Id}.");
                var id = World.Place(world, layer, u, v, stamp, source.Gain, out var result);
                Applied(result, actor.Id);
                if (source.Oriented) Applied(World.Turn(world, id, plane.Heading(qx, qy, qz, qw)), actor.Id);
                if (source.Scaled) Applied(World.Scale(world, id, MathF.Abs(scale)), actor.Id);
            }
        }

        World.Process(world);
        Console.WriteLine($"{profile.Name}: {profile.Actors.Length} actors, {profile.Stamps.Length} stamps");
        for (int i = 0; i < profile.Grids.Length; i++)
        {
            if (!tables.TryGrid(i, out var grid)) throw new InvalidDataException($"Unknown grid {i}.");
            for (byte j = 0; j < profile.Layers.Length; j++)
            {
                if (!tables.TryLayer(new GiLayerKey(j), out var layer)) throw new InvalidDataException($"Unknown layer {j}.");
                var peak = World.QueryMax(world, grid, layer, out var x, out var y);
                Console.WriteLine($"Grid {i}, {profile.LayerNames[j]}: max {peak} at cell ({x}, {y})");
            }
        }
    }
    finally
    {
        GiWorldBuilder.Release(world);
    }
}

static void Applied(World.WriteStatus status, string actor)
{
    if (status != World.WriteStatus.Applied) throw new InvalidDataException($"{actor}: {status}.");
}

static void ShowSettings(GiSampleDocument samples, GiProfileDocument profile)
{
    if (samples.Territory == null || samples.Crowd == null || samples.Read == null || samples.Guards == null || samples.Players == null)
        throw new InvalidDataException("Check the authoring lists in samples.json.");
    static string Slot(string[] names, int i) => (uint)i < (uint)names.Length
        ? names[i] : throw new InvalidDataException($"Unknown profile slot {i} in samples.json.");

    IEnumerable<GiSampleDocument.Placement> rows = samples.Territory;
    foreach (var row in rows.Concat(samples.Read).Concat(samples.Crowd).Concat(samples.Guards).Concat(samples.Players))
    {
        if (string.IsNullOrWhiteSpace(row?.Id)) throw new InvalidDataException("Missing sample Id in samples.json.");
        var settings = row switch
        {
            GiSampleDocument.Spawner s when s.Count >= 0 && float.IsFinite(s.Radius) && s.Radius >= 0 =>
                $"count {s.Count}, seed {s.Seed}, radius {s.Radius}",
            GiSampleDocument.Guard g => $"hearing {g.Hearing}, sweep {g.SweepRate} deg/s",
            GiSampleDocument.Player p => $"speed {p.Speed}, run gain {p.RunGain} every {Math.Max(1, p.RunEveryTicks)} ticks",
            _ => throw new InvalidDataException($"Invalid sample settings for {row.Id}.")
        };
        if (row is GiSampleDocument.MovingSpawner m) settings += $", speed {m.Speed}";
        if (row is GiSampleDocument.CrowdSpawner c)
            settings += $", {Slot(profile.LayerNames, c.Layer)} / {Slot(profile.StampNames, c.Stamp)} gain {c.Gain}";
        if (row is GiSampleDocument.Player player)
            settings += $", {Slot(profile.LayerNames, player.Layer)} / {Slot(profile.StampNames, player.Step)} / {Slot(profile.StampNames, player.Clash)}";
        Console.WriteLine($"{row.Id}: {settings}");
    }
}
