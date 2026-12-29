using AOT;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Scripting.LifecycleManagement;

namespace Gi.Entities
{
    [BurstCompile]
    [NoAutoStaticsCleanup]
    public static unsafe partial class GiHostMemory
    {
        private const nuint SmallestUnityAlignment = 16;

        private delegate void* AllocateFromUnityHeap(nuint bytes, nuint alignment);

        private delegate void FreeToUnityHeap(void* pointer);

        private static AllocateFromUnityHeap _allocateKeptAlive;
        private static FreeToUnityHeap _freeKeptAlive;
        private static FunctionPointer<AllocateFromUnityHeap> _allocate;
        private static FunctionPointer<FreeToUnityHeap> _free;

        public static bool GiTakesItsMemoryFromUnity => Gi.Runtime.Root.HookAllocate != null;

        public static void InstallBeforeGiIsTouched()
        {
            if (GiTakesItsMemoryFromUnity) return;
            if (!_allocate.IsCreated)
            {
                _allocateKeptAlive = AllocateOnUnityPersistentHeap;
                _freeKeptAlive = FreeOnUnityPersistentHeap;
                _allocate = BurstCompiler.CompileFunctionPointer(_allocateKeptAlive);
                _free = BurstCompiler.CompileFunctionPointer(_freeKeptAlive);
            }

            Gi.World.SetAllocator(
                (delegate* unmanaged[Cdecl]<nuint, nuint, void*>)_allocate.Value,
                (delegate* unmanaged[Cdecl]<void*, void>)_free.Value);
        }

        [BurstCompile]
        [MonoPInvokeCallback(typeof(AllocateFromUnityHeap))]
        internal static void* AllocateOnUnityPersistentHeap(nuint bytes, nuint alignment)
        {
            var size = bytes == 0 ? 1L : (long)bytes;
            var align = alignment < SmallestUnityAlignment ? (int)SmallestUnityAlignment : (int)alignment;
            return UnsafeUtility.Malloc(size, align, Allocator.Persistent);
        }

        [BurstCompile]
        [MonoPInvokeCallback(typeof(FreeToUnityHeap))]
        internal static void FreeOnUnityPersistentHeap(void* pointer)
        {
            UnsafeUtility.Free(pointer, Allocator.Persistent);
        }
    }
}
