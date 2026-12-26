internal static partial class FramePieces
{
    private const int PiecesPerThread = 8;

    [Unity.Scripting.LifecycleManagement.AutoStaticsCleanup]
    private static Thread?[]? _workers;
    [Unity.Scripting.LifecycleManagement.AutoStaticsCleanup]
    private static int _threads;
    [Unity.Scripting.LifecycleManagement.AutoStaticsCleanup]
    private static int _generation;
    [Unity.Scripting.LifecycleManagement.AutoStaticsCleanup]
    private static int _world;
    [Unity.Scripting.LifecycleManagement.AutoStaticsCleanup]
    private static int _count;
    [Unity.Scripting.LifecycleManagement.AutoStaticsCleanup]
    private static int _next;
    [Unity.Scripting.LifecycleManagement.AutoStaticsCleanup]
    private static int _busy;

    public static int Threads => _threads;

    public static void Start(int threads)
    {
        Stop();
        _threads = threads;
        _workers = new Thread?[threads - 1];
        for (var t = 1; t < threads; t++)
        {
            var worker = new Thread(Work) { IsBackground = true, Name = "gi-piece-" + t };
            worker.Start();
            _workers[t - 1] = worker;
        }
    }

    internal static void Stop()
    {
        Volatile.Write(ref _threads, 0);
        if (_workers != null)
        {
            foreach (var worker in _workers) worker?.Join();
            _workers = null;
        }
        _generation = 0;
        _world = 0;
        _count = 0;
        _next = 0;
        _busy = 0;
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
        var seen = 0;
        while (Volatile.Read(ref _threads) > 1)
        {
            var spin = new SpinWait();
            while (Volatile.Read(ref _generation) == seen)
            {
                if (Volatile.Read(ref _threads) == 0) return;
                Spin(ref spin);
            }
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
