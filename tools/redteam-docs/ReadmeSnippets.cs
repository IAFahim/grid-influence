using Gi;

static class ReadmeOneScreen
{
    static void Explore()
    {
    }

    public static void Run(float x, float y, int lastTick)
    {
        byte world  = World.New();
        byte grid   = Grid.New(world, power: 8, x: 0f, y: 0f, size: 256f);
        byte food   = Layer.New(world);
        byte threat = Layer.New(world);
        byte safety = Layer.Sum(world, food, 1, threat, -2);
        byte cone   = Stamp.Cone(16, 90, arc: 90);

        int me = World.Place(world, threat, 128.5f, 64f, cone, gain: 8);
        World.Move(world, me, 130f, 64f);
        World.Turn(world, me, MathF.PI / 4f);
        World.Scale(world, me, 1.5f);
        World.Fade(world, me, 0, ticks: 120);
        World.Expire(world, me, ticks: 120);
        World.Process(world);

        short v    = World.Query(world, grid, threat, 64, 32);
        long  sum  = World.Query(world, grid, threat, 0, 0, 32, 32);
        short best = World.QueryMax(world, grid, safety, out int bx, out int by);
        World.TrySenseNearest(world, food, x, y, reach: 40f, threshold: 50,
                              out short near, out float nx, out float ny);
        bool moved = World.Changed(world, threat, x, y, reach: 16f, since: lastTick);
        int  tick  = World.Tick(world);
        int  rev   = World.Revision(world);
        World.Token tok = World.Capture(world);

        World.Remove(world, me);
        World.Record(world);
        Explore();
        World.Rewind(world);
        Stamp.Free(cone);
        World.Free(world);
    }
}

static class ReadmeTime
{
    public static void Run(byte world, byte scent, float x, float y)
    {
        int crumb = World.Place(world, scent, x, y, Stamp.Dome(3, 40), gain: 16);
        World.Fade(world, crumb, 0, ticks: 300);
        World.Expire(world, crumb, ticks: 300);
    }
}

static class ReadmeSense
{
    static void Flee(short danger)
    {
    }

    public static void Run(byte world, byte herd, byte threat, float x, float y)
    {
        int myAura = World.Place(world, herd, x, y, Stamp.Bell(8, 8, 80), gain: 4);
        if (World.TrySense(world, threat, x, y, exclude: myAura, out short danger))
            Flee(danger);
    }
}
