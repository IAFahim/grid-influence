internal sealed class Workers : IDisposable
{
    private readonly int _count;
    private readonly Barrier _start;
    private readonly Barrier _done;
    private readonly Thread[] _threads;
    private readonly long[] _allocated;
    private Action<int, int>? _job;
    private volatile bool _stop;

    public Workers(int count)
    {
        _count = count;
        _start = new Barrier(count);
        _done = new Barrier(count);
        _allocated = new long[count];
        _threads = new Thread[count - 1];
        for (var t = 1; t < count; t++)
        {
            var id = t;
            _threads[t - 1] = new Thread(() => Loop(id)) { IsBackground = true };
            _threads[t - 1].Start();
        }
    }

    public long Allocated
    {
        get
        {
            long sum = 0;
            for (var t = 1; t < _count; t++) sum += Volatile.Read(ref _allocated[t]);
            return sum;
        }
    }

    public void Run(Action<int, int> job)
    {
        _job = job;
        _start.SignalAndWait();
        job(0, _count);
        _done.SignalAndWait();
    }

    public void ResetAllocated()
    {
        Array.Clear(_allocated);
    }

    private void Loop(int id)
    {
        while (true)
        {
            _start.SignalAndWait();
            if (_stop) return;
            var before = GC.GetAllocatedBytesForCurrentThread();
            _job!(id, _count);
            _allocated[id] += GC.GetAllocatedBytesForCurrentThread() - before;
            _done.SignalAndWait();
        }
    }

    public void Dispose()
    {
        _stop = true;
        _start.SignalAndWait();
        foreach (var thread in _threads) thread.Join();
        _start.Dispose();
        _done.Dispose();
    }
}
