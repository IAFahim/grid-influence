using System.Runtime.CompilerServices;
#if !GI_HOSTED
using System.Diagnostics;
#endif

namespace Gi;

internal struct StageTicks
{
    public long Prepare;
    public long Apply;
}

internal static unsafe class ProcessStages
{
    internal static bool Measuring { get => Runtime.Root.Measuring; set => Runtime.Root.Measuring = value; }

    internal static long PrepareTicks => Total(0);

    internal static long ApplyTicks => Total(1);

    internal static long ResolveTicks => 0L;

    [MethodImpl(Jit.Hot)]
    internal static void Reset()
    {
        if (Runtime.Worlds == null) return;

        for (var i = 0; i < World.MaxWorlds; i++) Runtime.Worlds[i].Stages = default;
    }

    [MethodImpl(Jit.Hot)]
    internal static long Mark()
    {
        return Measuring ? Clock() : 0L;
    }
    [MethodImpl(Jit.Hot)]
    internal static void Measure(ref long stage, long stamp)
    {
        if (Measuring) stage += Clock() - stamp;
    }
    [MethodImpl(Jit.Hot)]
    internal static long Mark(GiRoot* root)
    {
        return root->Measuring ? Clock() : 0L;
    }
    [MethodImpl(Jit.Hot)]
    internal static void Measure(GiRoot* root, ref long stage, long stamp)
    {
        if (root->Measuring) stage += Clock() - stamp;
    }

#if GI_HOSTED
    [MethodImpl(Jit.Inline)]
    private static long Clock() => 0L;
#else
    [MethodImpl(Jit.Inline)]
    private static long Clock() => Stopwatch.GetTimestamp();
#endif

    [MethodImpl(Jit.Hot)]
    private static long Total(int stage)
    {
        if (Runtime.Worlds == null) return 0;

        var total = 0L;
        for (var i = 0; i < World.MaxWorlds; i++)
        {
            var ticks = Runtime.Worlds[i].Stages;
            total += stage == 0 ? ticks.Prepare : ticks.Apply;
        }

        return total;
    }
}
