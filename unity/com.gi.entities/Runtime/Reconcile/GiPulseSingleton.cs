using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;

namespace Gi.Entities
{
    public unsafe struct GiPulseSingleton : IComponentData
    {
        public NativeQueue<GiPulse> Queue;
        [NativeDisableUnsafePtrRestriction] internal int* Pending;
        [NativeDisableUnsafePtrRestriction] internal JobHandle* Drain;

        public NativeQueue<GiPulse>.ParallelWriter CreateWriter()
        {
            if (Drain != null) Drain->Complete();
            if (Pending != null) *Pending = 1;
            return Queue.AsParallelWriter();
        }
    }
}
