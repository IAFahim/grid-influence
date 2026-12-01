using Gi;

static class LateGridOrder
{
    public static void Run()
    {
        foreach (var kind in new[] { "box", "tent", "bell", "disk" })
        foreach (var gridFirst in new[] { true, false })
        {
            var world = World.New();
            var coarse = Grid.New(world, 8, 0f, 0f, 256f);
            var layer = Layer.New(world);
            byte fine = 0;
            if (gridFirst) fine = Grid.New(world, 14, 120f, 120f, 16f);
            var stamp = kind switch
            {
                "box" => Stamp.Box(200, 200, 100),
                "tent" => Stamp.Tent(200, 200, 100),
                "bell" => Stamp.Bell(200, 200, 100),
                _ => Stamp.Disk(100, 100)
            };
            var id = World.Place(world, layer, 128f, 128f, stamp, 1, out var status);
            if (!gridFirst) fine = Grid.New(world, 14, 120f, 120f, 16f);
            World.Process(world);
            World.TrySense(world, layer, 128f, 128f, out var sensed);
            Console.WriteLine(
                $"{kind,-5} {(gridFirst ? "grid first " : "place first")}: place {status}, coarse {World.QueryAt(world, coarse, layer, 128f, 128f)}, fine {World.QueryAt(world, fine, layer, 128f, 128f)}, TrySense {sensed}");
            World.Free(world);
            Stamp.Free(stamp);
        }
    }
}
