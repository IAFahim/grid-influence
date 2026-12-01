using Gi;

static class ClearRestore
{
    public static void Run()
    {
        var a = World.New();
        var b = World.New();
        var stamp = Stamp.Box(2, 2, 10);
        var grid = Grid.New(a, 5, 0f, 0f, 32f);
        var layer = Layer.New(a);
        var beforeClear = World.Place(a, layer, 8f, 8f, stamp, 1);
        World.Process(a);
        World.Clear(a);
        World.Process(a);
        Console.WriteLine($"pre-clear id {beforeClear}; Move in source world after Clear -> {World.Move(a, beforeClear, 9f, 9f)}");

        var buffer = new byte[World.SnapshotSize(a)];
        Console.WriteLine($"snapshot {World.TrySnapshot(a, buffer, out var written)} ({written} B), restore {World.TryRestore(b, buffer)}");
        Console.WriteLine($"restored world: Move(pre-clear id) -> {World.Move(b, beforeClear, 9f, 9f)}");

        var inSource = World.Place(a, layer, 20f, 20f, stamp, 1);
        var inRestored = World.Place(b, layer, 20f, 20f, stamp, 1);
        Console.WriteLine($"next Place: source world {inSource}, restored world {inRestored}, restored equals pre-clear id: {inRestored == beforeClear}");
        var removed = World.Remove(b, beforeClear);
        World.Process(b);
        Console.WriteLine($"restored world: Remove(pre-clear id) -> {removed}; cell (20,20) = {World.QueryAt(b, grid, layer, 20f, 20f)}");
        World.Free(a);
        World.Free(b);
        Stamp.Free(stamp);
    }
}
