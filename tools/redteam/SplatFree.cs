using Gi;

static class SplatFree
{
    public static void Run()
    {
        foreach (var precision in new[] { Layer.Precision.Cell, Layer.Precision.Exact })
        {
            var world = World.New();
            var grid = Grid.New(world, 6, 0f, 0f, 64f);
            var layer = Layer.New(world, Layer.Residency.Transient, precision);
            var small = Stamp.Box(2, 2, 10);
            var applied = World.Splat(world, layer, new[] { 20f }, new[] { 20f }, small, 1);
            var freed = Stamp.Free(small);
            var big = Stamp.Box(20, 20, 50);
            World.Process(world);
            Console.WriteLine(
                $"{(precision.PhaseBits == 0 ? "Cell " : "Exact")}: splat {applied}, Stamp.Free while splat pending -> {freed}, new stamp id {big} (old {small}); after Process cell(20,20) {World.QueryAt(world, grid, layer, 20f, 20f)} cell(28,28) {World.QueryAt(world, grid, layer, 28f, 28f)} sum {World.Query(world, grid, layer, 0, 0, 64, 64)}");
            World.Free(world);
            Stamp.Free(big);
            if (!freed) Stamp.Free(small);
        }

        foreach (var kind in new[] { "raster", "tent", "disk" })
        {
            var world = World.New();
            var grid = Grid.New(world, 6, 0f, 0f, 64f);
            var layer = Layer.New(world, Layer.Residency.Transient, Layer.Precision.Cell);
            var data = new sbyte[16 * 16];
            for (var i = 0; i < data.Length; i++) data[i] = (sbyte)(i % 100);
            var stamp = kind switch
            {
                "raster" => Stamp.New(data, 16, 16),
                "tent" => Stamp.Tent(6, 6, 40),
                _ => Stamp.Disk(4, 40)
            };
            var applied = World.Splat(world, layer, new[] { 20f, 40f }, new[] { 20f, 40f }, stamp, 2);
            var freed = Stamp.Free(stamp);
            Console.WriteLine($"{kind}: splat {applied}, Stamp.Free with splat pending -> {freed}; processing with no stamp re-baked...");
            World.Process(world);
            Console.WriteLine($"{kind}: after Process sum {World.Query(world, grid, layer, 0, 0, 64, 64)} cell(20,20) {World.QueryAt(world, grid, layer, 20f, 20f)}");
            World.Free(world);
            if (!freed) Stamp.Free(stamp);
        }
    }
}
