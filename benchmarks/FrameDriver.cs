using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;

internal readonly record struct FrameStateReceipt(bool Valid, int LiveSources, int NativeHeapCalls);

internal sealed class FrameResult
{
    public required string Name { get; init; }
    public required string Variant { get; init; }
    public required string Layout { get; init; }
    public required int Entities { get; init; }
    public required int Movers { get; init; }
    public required int GridCells { get; init; }
    public required int Warmup { get; init; }
    public required int Measure { get; init; }
    public required double P50Ns { get; init; }
    public required double P99Ns { get; init; }
    public required double MinNs { get; init; }
    public required double MaxNs { get; init; }
    public required double MeanNs { get; init; }
    public required double? TargetMs { get; init; }
    public required string[] StageNames { get; init; }
    public required double[] StageP50Ns { get; init; }
    public required double[] StageMeanNs { get; init; }
    public required int ResortInterval { get; init; }
    public required long[] ResortTicks { get; init; }
    public required long AllocatedBytes { get; init; }
    public required int Collections { get; init; }
    public required double CrossingCell { get; init; }
    public required double CrossingQ8 { get; init; }
    public required int CpuStart { get; init; }
    public required int CpuEnd { get; init; }
    public required double SetupSeconds { get; init; }
    public required double RssSetupMb { get; init; }
    public required double RssPeakMb { get; init; }
    public required ulong Checksum { get; init; }
    public required ulong FinalState { get; init; }
    public required bool ReadsComplete { get; init; }

    public FrameStateReceipt? StateReceipt { get; init; }

    public FrameTail? Tail { get; init; }

    public bool Ok => ReadsComplete && AllocatedBytes == 0 && Checksum != 0 && StateReceipt?.Valid != false;

    public string ToJson(string precision)
    {
        var entities = (double)Entities;
        var resortNs = ResortInterval > 0 && ResortTicks.Length > 0 ? MedianTicks() * 1e9 / Stopwatch.Frequency : 0.0;
        var amortizedNs = ResortInterval > 0 ? resortNs / ResortInterval : 0.0;
        var json = new FrameJson().BeginObject()
            .Text("frame", Name)
            .Text("variant", Variant)
            .Text("precision", precision)
            .Text("layout", Layout)
            .Integer("entities", Entities)
            .Integer("movers", Movers)
            .Integer("grid_cells", GridCells)
            .Integer("warmup_frames", Warmup)
            .Integer("measure_frames", Measure)
            .Number("p50_ms", P50Ns / 1e6, 6)
            .Number("p99_ms", P99Ns / 1e6, 6)
            .Number("min_ms", MinNs / 1e6, 6)
            .Number("max_ms", MaxNs / 1e6, 6)
            .Number("mean_ms", MeanNs / 1e6, 6)
            .Number("p50_ns", P50Ns, 1)
            .Number("p99_ns", P99Ns, 1)
            .Number("mean_ns", MeanNs, 1)
            .Number("p50_ns_per_entity", P50Ns / entities, 3)
            .Number("p99_ns_per_entity", P99Ns / entities, 3)
            .Number("mean_ns_per_entity", MeanNs / entities, 3);
        if (TargetMs.HasValue) json.Number("target_ms", TargetMs.Value, 4);
        else json.Null("target_ms");
        json.BeginArray("stages");
        for (var s = 0; s < StageNames.Length; s++)
            json.BeginObject()
                .Text("name", StageNames[s])
                .Number("p50_ns", StageP50Ns[s], 1)
                .Number("mean_ns", StageMeanNs[s], 1)
                .Number("p50_ns_per_entity", StageP50Ns[s] / entities, 3)
                .Number("mean_ns_per_entity", StageMeanNs[s] / entities, 3)
                .Number("mean_share", MeanNs > 0 ? StageMeanNs[s] / MeanNs : 0, 4)
                .EndObject();
        json.EndArray();
        if (ResortInterval > 0)
            json.BeginObject("resort")
                .Integer("interval_frames", ResortInterval)
                .Integer("events", ResortTicks.Length)
                .Number("median_ms", resortNs / 1e6, 6)
                .Number("amortized_ns_per_entity", amortizedNs / entities, 3)
                .Number("p50_ms_with_resort", (P50Ns + amortizedNs) / 1e6, 6)
                .Number("p99_ms_with_resort", (P99Ns + amortizedNs) / 1e6, 6)
                .Number("p50_ns_per_entity_with_resort", (P50Ns + amortizedNs) / entities, 3)
                .EndObject();
        else json.Null("resort");
        if (Tail is { } tail)
        {
            var sorts = tail.Sorts();
            json.BeginObject("step_run").Integer("sort_events", sorts.Frames);
            tail.All().Write(json, "all_frames");
            sorts.Write(json, "sort_frames");
            json.EndObject();
        }
        if (StateReceipt is { } state)
            json.BeginObject("state_receipt")
                .Flag("verified", state.Valid)
                .Integer("live_sources", state.LiveSources)
                .Integer("native_heap_calls", state.NativeHeapCalls)
                .EndObject();
        return json.Integer("allocated_bytes_total", AllocatedBytes)
            .Integer("bytes_per_frame", AllocatedBytes / Math.Max(Measure, 1))
            .Integer("gc_collections", Collections)
            .Number("crossing_cell", CrossingCell, 4)
            .Number("crossing_q8", CrossingQ8, 4)
            .Integer("cpu_start", CpuStart)
            .Integer("cpu_end", CpuEnd)
            .Number("setup_seconds", SetupSeconds, 2)
            .Number("rss_after_setup_mb", RssSetupMb, 1)
            .Number("rss_peak_mb", RssPeakMb, 1)
            .Flag("reads_complete", ReadsComplete)
            .Text("checksum", Checksum.ToString("x16", CultureInfo.InvariantCulture))
            .Text("final_state", FinalState.ToString("x16", CultureInfo.InvariantCulture))
            .Flag("ok", Ok)
            .EndObject()
            .ToString();
    }

    private double MedianTicks()
    {
        var sorted = (long[])ResortTicks.Clone();
        Array.Sort(sorted);
        return sorted[sorted.Length / 2];
    }
}

internal static unsafe class FrameDriver
{
    public static FrameResult Measure(FrameScenario scenario, FrameOptions options)
    {
        var width = scenario.Stages.Length + 1;
        var started = Stopwatch.GetTimestamp();
        scenario.Setup();
        var setupSeconds = Stopwatch.GetElapsedTime(started).TotalSeconds;
        var rssSetup = FrameHost.ResidentMegabytes("VmRSS");

        var marks = stackalloc long[width];
        var samples = new long[options.Measure * width];
        var tail = options.MeasureTail && scenario is FrameCrowd ? new FrameTail(options.Measure) : null;
        for (var frame = 0; frame < options.Warmup; frame++) Execute(scenario, frame, marks, out _);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        scenario.ResetCounters();
        var collections = GC.CollectionCount(0);
        var cpuStart = Thread.GetCurrentProcessorId();
        var nativeBefore = options.CheckState ? Gi.NativeHeap.Calls : 0;
        var allocated = 0L;
        var complete = true;
        var checksum = FrameHash.Seed;
        for (var k = 0; k < options.Measure; k++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var frame = options.Warmup + k;
            ulong frameHash;
            complete &= tail is null
                ? Execute(scenario, frame, marks, out frameHash)
                : ExecuteWithTail((FrameCrowd)scenario, frame, marks, tail, out frameHash);
            checksum = FrameHash.Mix(checksum, frameHash);
            allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            for (var m = 0; m < width; m++) samples[k * width + m] = marks[m];
        }

        var cpuEnd = Thread.GetCurrentProcessorId();
        var collected = GC.CollectionCount(0) - collections;
        FrameStateReceipt? state = options.CheckState ? CheckState(scenario, Gi.NativeHeap.Calls - nativeBefore) : null;
        var finalState = scenario.FinalState();
        return Summarize(scenario, options, samples, width, allocated, collected, complete, checksum, finalState,
            cpuStart, cpuEnd, setupSeconds, rssSetup, state, tail);
    }

    private static FrameStateReceipt CheckState(FrameScenario scenario, int nativeCalls)
    {
        var live = scenario.LiveSources();
        return new FrameStateReceipt(live >= 0 && scenario.VerifyState(), live, nativeCalls);
    }

    public static void WarmCode(Func<FrameScenario> create, int milliseconds)
    {
        using var scenario = create();
        scenario.Setup();
        var marks = stackalloc long[scenario.Stages.Length + 1];
        var started = Stopwatch.GetTimestamp();
        for (var frame = 0;; frame++)
        {
            Execute(scenario, frame, marks, out _);
            if (frame >= 16 && Stopwatch.GetElapsedTime(started).TotalMilliseconds >= milliseconds) break;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static bool Execute(FrameScenario scenario, int frame, long* marks, out ulong frameHash)
    {
        scenario.Step(frame);
        var complete = scenario.Run(frame, marks);
        frameHash = scenario.Consume();
        return complete;
    }

    private static bool ExecuteWithTail(FrameCrowd scenario, int frame, long* marks, FrameTail tail,
        out ulong frameHash)
    {
        var started = Stopwatch.GetTimestamp();
        scenario.Step(frame);
        var complete = scenario.Run(frame, marks);
        var elapsed = Stopwatch.GetTimestamp() - started;
        tail.Add(elapsed, scenario.LastResortFrame == frame);
        frameHash = scenario.Consume();
        return complete;
    }

    private static FrameResult Summarize(FrameScenario scenario, FrameOptions options, long[] samples, int width,
        long allocated, int collections, bool complete, ulong checksum, ulong finalState, int cpuStart, int cpuEnd,
        double setupSeconds, double rssSetup, FrameStateReceipt? state, FrameTail? tail)
    {
        var stages = width - 1;
        var frames = options.Measure;
        var toNs = 1e9 / Stopwatch.Frequency;
        var total = new long[frames];
        var perStage = new long[stages][];
        for (var s = 0; s < stages; s++) perStage[s] = new long[frames];
        for (var k = 0; k < frames; k++)
        {
            total[k] = samples[k * width + stages] - samples[k * width];
            for (var s = 0; s < stages; s++) perStage[s][k] = samples[k * width + s + 1] - samples[k * width + s];
        }

        var stageP50 = new double[stages];
        var stageMean = new double[stages];
        for (var s = 0; s < stages; s++)
        {
            var sorted = (long[])perStage[s].Clone();
            Array.Sort(sorted);
            stageP50[s] = FrameStats.Rank(sorted, 50) * toNs;
            stageMean[s] = perStage[s].Average() * toNs;
        }

        var ordered = (long[])total.Clone();
        Array.Sort(ordered);
        return new FrameResult
        {
            Name = scenario.Name,
            Variant = scenario.Variant,
            Layout = scenario.Layout,
            Entities = scenario.Entities,
            Movers = scenario.Movers,
            GridCells = scenario.Size,
            Warmup = options.Warmup,
            Measure = frames,
            P50Ns = FrameStats.Rank(ordered, 50) * toNs,
            P99Ns = FrameStats.Rank(ordered, 99) * toNs,
            MinNs = ordered[0] * toNs,
            MaxNs = ordered[^1] * toNs,
            MeanNs = total.Average() * toNs,
            TargetMs = scenario.TargetMs,
            StageNames = scenario.Stages,
            StageP50Ns = stageP50,
            StageMeanNs = stageMean,
            ResortInterval = scenario.ResortInterval,
            ResortTicks = scenario.ResortTicks,
            AllocatedBytes = allocated,
            Collections = collections,
            CrossingCell = scenario.CrossingCell,
            CrossingQ8 = scenario.CrossingQ8,
            CpuStart = cpuStart,
            CpuEnd = cpuEnd,
            SetupSeconds = setupSeconds,
            RssSetupMb = rssSetup,
            RssPeakMb = FrameHost.ResidentMegabytes("VmHWM"),
            Checksum = checksum,
            FinalState = finalState,
            ReadsComplete = complete,
            StateReceipt = state,
            Tail = tail
        };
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
