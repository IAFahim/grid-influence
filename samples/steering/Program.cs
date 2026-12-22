using System.Diagnostics;

const int agents = 40_000;
const int frames = 240;
const int warmup = 8;
const int sampleEvery = 20;

var many = Math.Max(2, Environment.ProcessorCount);
Console.WriteLine($"field-tier steering: {agents:N0} agents in a walled 896² arena, 9 candidates, {frames} frames");
Console.WriteLine("ns per agent per frame: splat (sort, preferred velocity, ahead + now splats), process, score (window reads), move (raycast guard)");
Console.WriteLine(
    $"{"mode",-17}{"threads",8}{"ns/agent",10}{"splat",7}{"process",9}{"score",7}{"move",7}{"deep/frame",12}{"escapes",9}{"guard stops",13}{"warm alloc",12}  hash");

Run("straight + guard", 1, false);
var one = Run("field tier", 1, true);
var all = Run("field tier", many, true);
Console.WriteLine(one == all
    ? $"hash at 1 and {many} threads: identical"
    : $"hash at 1 and {many} threads: DIFFERENT");
return one == all ? 0 : 1;

ulong Run(string mode, int threads, bool steer)
{
    using var crowd = new Crowd(agents, threads, steer);
    if (steer && !crowd.OwnSplatMatchesTrySense())
        throw new InvalidOperationException("own-splat table disagrees with World.TrySense");

    for (var f = 0; f < warmup; f++) crowd.Frame();
    crowd.ResetCounters();
    var allocated = GC.GetAllocatedBytesForCurrentThread();
    long deep = 0;
    var samples = 0;
    for (var f = warmup; f < frames; f++)
    {
        crowd.Frame();
        if (f % sampleEvery != 0) continue;
        deep += crowd.DeepOverlaps();
        samples++;
    }

    allocated = GC.GetAllocatedBytesForCurrentThread() - allocated + crowd.WorkerAllocated;
    var perAgent = 1e9 / Stopwatch.Frequency / ((frames - warmup) * (double)agents);
    var stages = crowd.Ticks;
    var hash = crowd.Hash();
    Console.WriteLine(
        $"{mode,-17}{threads,8}{stages.Sum() * perAgent,10:F1}{stages[0] * perAgent,7:F0}{stages[1] * perAgent,9:F0}" +
        $"{stages[2] * perAgent,7:F0}{stages[3] * perAgent,7:F0}{deep / (double)samples,12:F0}{crowd.Escapes(),9}" +
        $"{crowd.GuardStops,13}{allocated + " B",12}  {hash:x16}");
    return hash;
}
