using System.Runtime.CompilerServices;
#if NET
using System.Runtime.Intrinsics.X86;
#endif

namespace Gi;

internal static class CacheProbe
{
#if NET
    private const int Level = 2;
#endif

    [MethodImpl(MethodImplOptions.NoInlining | Jit.Hot)]
    internal static long SecondLevelBytes()
    {
#if NET
        if (!X86Base.IsSupported) return 0;

        var highest = X86Base.CpuId(0, 0).Eax;
        if (highest >= 4)
        {
            var found = Deterministic(4);
            if (found != 0) return found;
        }

        var extended = (uint)X86Base.CpuId(unchecked((int)0x80000000), 0).Eax;
        if (extended >= 0x8000001D)
        {
            var found = Deterministic(unchecked((int)0x8000001D));
            if (found != 0) return found;
        }

        if (extended >= 0x80000006) return (long)((uint)X86Base.CpuId(unchecked((int)0x80000006), 0).Ecx >> 16) << 10;
#endif
        return 0;
    }

#if NET
    [MethodImpl(Jit.Hot)]
    private static long Deterministic(int leaf)
    {
        for (var sub = 0; sub < 16; sub++)
        {
            var (eax, ebx, ecx, _) = X86Base.CpuId(leaf, sub);
            var type = eax & 0x1F;
            if (type == 0) return 0;
            if (((eax >> 5) & 0x7) != Level || type == 2) continue;

            var ways = (long)((uint)ebx >> 22) + 1;
            var partitions = (long)(((uint)ebx >> 12) & 0x3FF) + 1;
            var line = (long)((uint)ebx & 0xFFF) + 1;
            var sets = (long)(uint)ecx + 1;
            return ways * partitions * line * sets;
        }

        return 0;
    }
#endif
}
