using System.Diagnostics;
using Gi;

var probe = args.Length > 0 ? args[0] : "late-grid";
switch (probe)
{
    case "late-grid":
        LateGrid.Run(args.Length > 1 ? args[1] : "box");
        break;
    case "digest":
    {
        var start = int.Parse(args[1]);
        var count = int.Parse(args[2]);
        var all = 1469598103934665603ul;
        var fields = 1469598103934665603ul;
        for (var seed = start; seed < start + count; seed++)
        {
            var twin = new Twin(seed) { DigestMode = true, UseSnapshot = false };
            var error = twin.Run();
            if (error != null) Console.WriteLine($"seed {seed} error {error}");
            if (args.Length > 3) Console.WriteLine($"seed {seed} reads {twin.Digest:x16} field {twin.FieldDigest:x16}");
            all = (all ^ twin.Digest) * 1099511628211ul;
            fields = (fields ^ twin.FieldDigest) * 1099511628211ul;
        }

        Console.WriteLine($"digest reads {all:x16} fields {fields:x16} over {count} seeds");
        break;
    }
    case "late-grid-order":
        LateGridOrder.Run();
        break;
    case "parallel-digest":
    {
        var start = int.Parse(args[1]);
        var count = int.Parse(args[2]);
        var batch = 30;
        var mismatches = 0;
        for (var first = start; first < start + count; first += batch)
        {
            var n = Math.Min(batch, start + count - first);
            var serial = new ulong[n];
            var parallel = new ulong[n];
            for (var i = 0; i < n; i++)
            {
                var t = new Twin(first + i) { DigestMode = true, UseSnapshot = false };
                t.Run();
                serial[i] = t.Digest ^ (t.FieldDigest * 31);
            }

            var twins = new Twin[n];
            for (var i = 0; i < n; i++)
            {
                twins[i] = new Twin(first + i) { DigestMode = true, UseSnapshot = false };
                twins[i].Setup();
            }

            var threads = new Thread[n];
            for (var i = 0; i < n; i++)
            {
                var index = i;
                threads[i] = new Thread(() => twins[index].RunFrames());
            }

            foreach (var th in threads) th.Start();
            foreach (var th in threads) th.Join();
            for (var i = 0; i < n; i++)
            {
                parallel[i] = twins[i].Digest ^ (twins[i].FieldDigest * 31);
                twins[i].Teardown();
                if (parallel[i] == serial[i]) continue;
                mismatches++;
                Console.WriteLine($"seed {first + i}: serial {serial[i]:x16} parallel {parallel[i]:x16}");
            }
        }

        Console.WriteLine($"parallel digest: {mismatches} mismatches over {count} seeds");
        break;
    }
    case "clear-restore":
        ClearRestore.Run();
        break;
    case "long-schedules":
        LongSchedules.Run();
        break;
    case "splat-free":
        SplatFree.Run();
        break;
    case "alloc":
        Alloc.Run();
        break;
    case "rewind-reissue":
        RewindReissue.Run();
        break;
    case "twin":
    {
        var start = args.Length > 1 ? int.Parse(args[1]) : 1;
        var count = args.Length > 2 ? int.Parse(args[2]) : 100;
        var flags = args.Length > 3 ? args[3] : "";
        var failures = 0;
        for (var seed = start; seed < start + count; seed++)
        {
            var twin = new Twin(seed)
            {
                Verbose = flags.Contains('v'),
                UseBatch = !flags.Contains('B'),
                UseSnapshot = !flags.Contains('S'),
                UseRewind = !flags.Contains('R'),
                UseLateGrid = !flags.Contains('G'),
                UseFadeExpire = !flags.Contains('F'),
                UseTurnScale = !flags.Contains('T'),
                UseSync = !flags.Contains('Y'),
                IgnoreIds = flags.Contains('I'),
                RetireRewound = flags.Contains('X'),
                UseClear = flags.Contains('C')
            };
            string? error;
            try
            {
                error = twin.Run();
            }
            catch (Exception e)
            {
                error = "exception " + e;
            }

            if (error == null) continue;
            failures++;
            Console.WriteLine($"seed {seed}: {error}");
            if (flags.Contains('l')) Console.WriteLine(twin.Log);
            if (failures > 10) break;
        }

        Console.WriteLine($"twin done, {failures} failures");
        break;
    }
    default:
        Console.WriteLine("unknown probe");
        return 2;
}

return 0;

static class LateGrid
{
    public static void Run(string kind)
    {
        var world = World.New();
        var coarse = Grid.New(world, 8, 0f, 0f, 256f);
        var layer = Layer.New(world);
        var stamp = kind switch
        {
            "box" => Stamp.Box(200, 200, 100),
            "tent" => Stamp.Tent(200, 200, 100),
            "bell" => Stamp.Bell(200, 200, 100),
            "disk" => Stamp.Disk(100, 100),
            "cone" => Stamp.Cone(100, 100),
            "dome" => Stamp.Dome(100, 100),
            _ => throw new ArgumentException(kind)
        };
        var id = World.Place(world, layer, 128f, 128f, stamp, 1, out var status);
        Console.WriteLine($"place {status} id {id}");
        World.Process(world);
        Console.WriteLine($"coarse peak {World.QueryAt(world, coarse, layer, 128f, 128f)}");

        var fine = Grid.New(world, 14, 120f, 120f, 16f);
        var clock = Stopwatch.StartNew();
        World.Process(world);
        Console.WriteLine($"fine process {clock.ElapsedMilliseconds} ms");
        Console.WriteLine($"fine centre {World.QueryAt(world, fine, layer, 128f, 128f)} corner {World.Query(world, fine, layer, 0, 0)}");
        Console.WriteLine($"fine max {World.QueryMax(world, fine, layer, out var mx, out var my)} at {mx},{my}");

        World.Remove(world, id);
        clock.Restart();
        World.Process(world);
        Console.WriteLine($"remove process {clock.ElapsedMilliseconds} ms");
        Console.WriteLine($"fine after remove sum {World.Query(world, fine, layer, 0, 0, 1 << 14, 1 << 14)} coarse sum {World.Query(world, coarse, layer, 0, 0, 256, 256)}");
        World.Free(world);
        Stamp.Free(stamp);
    }
}
