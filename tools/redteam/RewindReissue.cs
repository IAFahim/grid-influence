using Gi;

static class RewindReissue
{
    public static void Run()
    {
        var world = World.New();
        var grid = Grid.New(world, 5, 0f, 0f, 32f);
        var layer = Layer.New(world);
        var stamp = Stamp.Box(2, 2, 10);
        var survivor = World.Place(world, layer, 8f, 8f, stamp, 1);
        World.Process(world);
        World.Record(world);
        World.Remove(world, survivor);
        var rolledBack = World.Place(world, layer, 20f, 20f, stamp, 1);
        World.Process(world);
        World.Rewind(world);
        World.Process(world);
        Console.WriteLine($"survivor {survivor}, rolled-back place {rolledBack}");
        Console.WriteLine($"after rewind: Move(rolled-back id) -> {World.Move(world, rolledBack, 1f, 1f)}");
        World.Remove(world, survivor);
        var fresh = World.Place(world, layer, 24f, 24f, stamp, 1);
        World.Process(world);
        Console.WriteLine($"fresh place {fresh}, equals rolled-back id: {fresh == rolledBack}");
        var status = World.Remove(world, rolledBack);
        World.Process(world);
        Console.WriteLine(
            $"Remove(rolled-back id) -> {status}; fresh source alive: {World.TryGetSourceSpec(world, fresh, out _)}; cell at (24,24) = {World.QueryAt(world, grid, layer, 24f, 24f)}");
        World.Free(world);
        Stamp.Free(stamp);
    }
}
