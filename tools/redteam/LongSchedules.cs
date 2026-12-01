using Gi;

static class LongSchedules
{
    public static void Run()
    {
        foreach (var ticks in new[] { 1_000_000, int.MaxValue / 2, int.MaxValue - 10, int.MaxValue })
        {
            var world = World.New();
            var stamp = Stamp.Box(2, 2, 10);
            var grid = Grid.New(world, 5, 0f, 0f, 32f);
            var layer = Layer.New(world);
            for (var i = 0; i < 5; i++) World.Process(world);
            var expiring = World.Place(world, layer, 8f, 8f, stamp, 16);
            var fading = World.Place(world, layer, 20f, 20f, stamp, 16);
            World.Expire(world, expiring, ticks);
            World.Fade(world, fading, 0, ticks);
            for (var i = 0; i < 3; i++) World.Process(world);
            World.TryGetSourceSpec(world, fading, out var fadeSpec);
            Console.WriteLine(
                $"ticks {ticks,10} at tick {World.Tick(world)}: expiring alive {World.TryGetSourceSpec(world, expiring, out _)}, cell {World.QueryAt(world, grid, layer, 8f, 8f)}; fading gain {fadeSpec.Gain}, cell {World.QueryAt(world, grid, layer, 20f, 20f)}");
            World.Free(world);
            Stamp.Free(stamp);
        }
    }
}
