internal static class FramePieces
{
    private const int PiecesPerThread = 8;

    private static int _threads;
    private static int _generation;
    private static int _world;
    private static int _count;
    private static int _next;
    private static int _busy;

    public static int Threads => _threads;

    public static void Start(int threads)
    {
        _threads = threads;
        for (var t = 1; t < threads; t++)
            new Thread(Work) { IsBackground = true, Name = "gi-piece-" + t }.Start();
    }

    public static void Process(byte world)
    {
        if (_threads == 0)
        {
            Gi.World.Process(world);
            return;
        }

        _world = world;
        _count = Gi.World.BeginProcess(world, _threads * PiecesPerThread);
        _next = -1;
        Volatile.Write(ref _busy, _threads - 1);
        Interlocked.Increment(ref _generation);
        Drain();
        var spin = new SpinWait();
        while (Volatile.Read(ref _busy) != 0) Spin(ref spin);
        Gi.World.FinishProcess(world);
    }

    private static void Drain()
    {
        int piece;
        while ((piece = Interlocked.Increment(ref _next)) < _count) Gi.World.ProcessPiece((byte)_world, piece);
    }

    private static void Work()
    {
        var seen = Volatile.Read(ref _generation);
        while (Volatile.Read(ref _threads) > 1)
        {
            var spin = new SpinWait();
            while (Volatile.Read(ref _generation) == seen) Spin(ref spin);
            seen = Volatile.Read(ref _generation);
            Drain();
            Interlocked.Decrement(ref _busy);
        }
    }

    private static void Spin(ref SpinWait spin)
    {
#if NET
        spin.SpinOnce(-1);
#else
        spin.SpinOnce();
#endif
    }
}
