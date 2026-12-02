using System;
using Unity.Scripting.LifecycleManagement;
using UnityEngine.Scripting;

namespace Gi.Entities.Tests
{
    [NoAutoStaticsCleanup]
    public static class GiAllocation
    {
        private static readonly Func<bool, long> Counter = Bind();
        private static readonly bool Exact = Counter != null && Probe(24) >= 24;

        public static bool Available => Counter != null;

        public static bool Counts => Exact;

        public static long Total()
        {
            return Counter(true);
        }

        public static long Probe(int bytes)
        {
            var before = Total();
            var block = new byte[bytes];
            var after = Total();
            GC.KeepAlive(block);
            return after - before;
        }

        public static bool SteadyZero(Action window, int windows, int consecutive)
        {
            if (!Exact)
            {
                for (var i = 0; i < windows / 2; i++) window();
                return HeapGrowth(window, windows) == 0L;
            }

            var run = 0;
            for (var i = 0; i < windows; i++)
            {
                var before = Total();
                window();
                run = Total() - before == 0L ? run + 1 : 0;
                if (run >= consecutive) return true;
            }

            return false;
        }

        public static long HeapGrowth(Action window, int windows)
        {
            var mode = GarbageCollector.GCMode;
            GarbageCollector.GCMode = GarbageCollector.Mode.Disabled;
            try
            {
                var before = GC.GetTotalMemory(false);
                for (var i = 0; i < windows; i++) window();
                return GC.GetTotalMemory(false) - before;
            }
            finally
            {
                GarbageCollector.GCMode = mode;
            }
        }

        private static Func<bool, long> Bind()
        {
            var method = typeof(GC).GetMethod("GetTotalAllocatedBytes", new[] { typeof(bool) });
            return method == null ? null : (Func<bool, long>)Delegate.CreateDelegate(typeof(Func<bool, long>), method);
        }
    }
}
