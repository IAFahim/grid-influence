using System;
using System.Collections.Generic;
using System.Diagnostics;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Scripting.LifecycleManagement;

namespace Gi.Entities
{
    [NoAutoStaticsCleanup]
    public static unsafe class GiGuard
    {
        public const int Process = 1;
        public const int Reconcile = 2;
        public const int Sync = 3;
        public const int Splat = 4;
        public const int Sense = 5;
        public const int FirstCustom = 16;

        private const string Checks = "ENABLE_UNITY_COLLECTIONS_CHECKS";

        private static readonly string[] Known = { "unknown", "GiProcessSystem", "GiReconcileSystem", "GiSyncSystem", "GiSplatSystem", "GiSenseSystem" };
        private static readonly List<string> Custom = new List<string>();

        internal static void Create()
        {
            if (GiGuardSlots.Table != null) return;
            var table = (GiGuardTable*)UnsafeUtility.Malloc(UnsafeUtility.SizeOf<GiGuardTable>(), 64, Allocator.Persistent);
            table->Reset();
            GiGuardSlots.Table = table;
        }

        internal static void Destroy()
        {
            var table = GiGuardSlots.Table;
            if (table == null) return;
            GiGuardSlots.Table = null;
            UnsafeUtility.Free(table, Allocator.Persistent);
            Custom.Clear();
        }

        public static int Register(string name)
        {
            Create();
            var index = Custom.IndexOf(name);
            if (index < 0)
            {
                Custom.Add(name);
                index = Custom.Count - 1;
            }

            return FirstCustom + index;
        }

        public static string Name(int tag)
        {
            if (tag > 0 && tag < Known.Length) return Known[tag];
            var index = tag - FirstCustom;
            return index >= 0 && index < Custom.Count ? Custom[index] : Known[0];
        }

        [Conditional(Checks)]
        public static void Begin(byte world, int tag, bool write)
        {
            GiGuardSlots.Begin(world, tag, write);
        }

        [Conditional(Checks)]
        public static void End(byte world, bool write)
        {
            GiGuardSlots.End(world, write);
        }

        public static int Violations => GiGuardSlots.Table != null ? GiGuardSlots.Table->Total() : 0;

        public static bool TryTake(out GiGuardReport report)
        {
            var table = GiGuardSlots.Table;
            if (table != null) return table->Take(out report);
            report = default;
            return false;
        }

        public static string Describe(in GiGuardReport report)
        {
            return "Gi guard: " + Name(report.Intruder) + (report.IntruderWrites ? " wrote" : " read") + " Gi world " + report.World +
                   " while " + Name(report.Holder) + " held it (" + report.Count + " overlaps)";
        }
    }

    [NoAutoStaticsCleanup]
    internal static unsafe class GiGuardSlots
    {
        private const string Checks = "ENABLE_UNITY_COLLECTIONS_CHECKS";

        private struct TableKey
        {
        }

        private static readonly SharedStatic<IntPtr> Shared = SharedStatic<IntPtr>.GetOrCreate<TableKey>();

        internal static GiGuardTable* Table
        {
            get => (GiGuardTable*)Shared.Data;
            set => Shared.Data = (IntPtr)value;
        }

        [Conditional(Checks)]
        internal static void Begin(byte world, int tag, bool write)
        {
            var table = (GiGuardTable*)Shared.Data;
            if (table != null && GiDebugConfig.Guard.Data) table->Begin(world, tag, write);
        }

        [Conditional(Checks)]
        internal static void End(byte world, bool write)
        {
            var table = (GiGuardTable*)Shared.Data;
            if (table != null && GiDebugConfig.Guard.Data) table->End(world, write);
        }
    }
}
