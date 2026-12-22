using Unity.Burst;
using Unity.Scripting.LifecycleManagement;

namespace Gi.Entities
{
    [GiConfigurable]
    [NoAutoStaticsCleanup]
    public static class GiRuntimeConfig
    {
        private struct KeepOrphansKey
        {
        }

        private struct ProcessPiecesKey
        {
        }

        [GiConfigVar("gi.runtime.keep-orphans", false, "Do not free Gi worlds that no adapter instance owns when code loads.")]
        public static readonly SharedStatic<bool> KeepOrphans = SharedStatic<bool>.GetOrCreate<KeepOrphansKey>();

        [GiConfigVar("gi.process.pieces", 0, "Pieces one Gi Process is split into across job threads: 0 picks four per job thread, 1 runs Process as one job. The field is byte-identical either way.")]
        public static readonly SharedStatic<int> ProcessPieces = SharedStatic<int>.GetOrCreate<ProcessPiecesKey>();
    }
}
