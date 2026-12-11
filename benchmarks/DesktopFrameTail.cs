using System.Diagnostics;

internal sealed partial class FrameOptions
{
    public bool MeasureTail;
}

internal sealed partial class FrameResult
{
    public FrameTail? Tail { get; init; }
    partial void WriteTail(FrameJson json)
    {
        if (Tail is { } tail)
        {
            var sorts = tail.Sorts();
            json.BeginObject("step_run").Integer("sort_events", sorts.Frames);
            tail.All().Write(json, "all_frames");
            sorts.Write(json, "sort_frames");
            json.EndObject();
        }
    }
}

internal sealed unsafe partial class FrameCrowd
{
    public FrameTail? Tail;
    public int LastResortFrame { get; private set; } = -1;
    partial void Sorted(int frame) => LastResortFrame = frame;
}

internal static unsafe partial class FrameDriver
{
    static partial void PrepareTail(FrameScenario scenario, FrameOptions options)
    {
        if (options.MeasureTail && scenario is FrameCrowd crowd) crowd.Tail = new FrameTail(options.Measure);
    }
}

internal static unsafe class DesktopFrameDriver
{
    internal static bool Execute(FrameScenario scenario, int frame, long* marks,
        out ulong frameHash)
    {
        if (scenario is not FrameCrowd { Tail: { } tail } crowd) return FrameDriver.Execute(scenario, frame, marks, out frameHash);
        var started = Stopwatch.GetTimestamp();
        scenario.Step(frame);
        var complete = scenario.Run(frame, marks);
        var elapsed = Stopwatch.GetTimestamp() - started;
        tail.Add(elapsed, crowd.LastResortFrame == frame);
        frameHash = scenario.Consume();
        return complete;
    }

}

internal static unsafe partial class FrameReceipts
{
    static partial void CheckTail(Action<string, bool> check) =>
        check("frames-measured-tail-keeps-sort-and-frame-ticks-separate", MeasuredTail());

    private static bool MeasuredTail()
    {
        var tail = new FrameTail(100);
        tail.Add(0, true);
        for (var i = 1; i < 97; i++) tail.Add(5, false);
        tail.Add(6, true);
        tail.Add(8, true);
        tail.Add(25, false);
        var empty = new FrameTail(1);
        empty.Add(3, false);
        var many = new FrameTail(65);
        for (var i = 0; i < 65; i++) many.Add(i, true);
        var json = new FrameJson().BeginObject();
        empty.Sorts().Write(json, "sort_frames");
        return tail.All() == new TailStats(100, 5, 8, 25) &&
               tail.Sorts() == new TailStats(3, 6, 8, 8) &&
               many.Sorts() == new TailStats(65, 32, 64, 64) &&
               json.EndObject().ToString() == "{\"sort_frames\":null}";
    }

}

internal readonly record struct TailStats(int Frames, long P50, long P99, long Max)
{
    internal void Write(FrameJson json, string name)
    {
        if (Frames == 0)
        {
            json.Null(name);
            return;
        }

        var toMs = 1e3 / Stopwatch.Frequency;
        json.BeginObject(name)
            .Integer("frames", Frames)
            .Number("p50_ms", P50 * toMs, 6)
            .Number("p99_ms", P99 * toMs, 6)
            .Number("max_ms", Max * toMs, 6)
            .EndObject();
    }
}

internal sealed class FrameTail(int capacity)
{
    private readonly long[] _all = new long[capacity];
    private readonly long[] _sortedFrames = new long[capacity];
    private int _count;
    private int _sorts;

    internal void Add(long ticks, bool resorted)
    {
        _all[_count++] = ticks;
        if (resorted) _sortedFrames[_sorts++] = ticks;
    }

    internal TailStats All() => Summarize(_all, _count);

    internal TailStats Sorts() => Summarize(_sortedFrames, _sorts);

    private static TailStats Summarize(long[] ticks, int count)
    {
        if (count == 0) return default;
        Array.Sort(ticks, 0, count);
        return new TailStats(count, ticks[(int)((count * 50L + 99) / 100 - 1)],
            ticks[(int)((count * 99L + 99) / 100 - 1)], ticks[count - 1]);
    }
}
