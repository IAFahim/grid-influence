using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Jobs;

namespace Unity.Burst
{
    [AttributeUsage(AttributeTargets.Struct | AttributeTargets.Class | AttributeTargets.Method)]
    public sealed class BurstCompileAttribute : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class BurstDiscardAttribute : Attribute
    {
    }

    public readonly unsafe struct SharedStatic<T> where T : unmanaged
    {
        private static class Slot<TContext>
        {
            public static readonly IntPtr Memory = Make();

            private static IntPtr Make()
            {
                var p = Marshal.AllocHGlobal(sizeof(T));
                *(T*)p = default;
                return p;
            }
        }

        private readonly T* _data;

        private SharedStatic(T* data)
        {
            _data = data;
        }

        public ref T Data => ref *_data;

        public static SharedStatic<T> GetOrCreate<TContext>()
        {
            return new SharedStatic<T>((T*)Slot<TContext>.Memory);
        }
    }
}

namespace Unity.Collections
{
    public enum Allocator
    {
        Persistent = 4
    }
}

namespace Unity.Collections.LowLevel.Unsafe
{
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class NativeDisableUnsafePtrRestrictionAttribute : Attribute
    {
    }

    public static unsafe class UnsafeUtility
    {
        public static void* Malloc(long size, int alignment, Allocator allocator)
        {
            return NativeMemory.AlignedAlloc((nuint)size, (nuint)alignment);
        }

        public static void Free(void* memory, Allocator allocator)
        {
            NativeMemory.AlignedFree(memory);
        }

        public static void MemClear(void* destination, long size)
        {
            NativeMemory.Clear(destination, (nuint)size);
        }

        public static int SizeOf<T>() where T : unmanaged
        {
            return sizeof(T);
        }
    }
}

namespace Unity.Scripting.LifecycleManagement
{
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class NoAutoStaticsCleanupAttribute : Attribute
    {
    }
}

namespace Unity.Profiling
{
    public enum ProfilerCategory
    {
        Scripts
    }

    public readonly struct ProfilerMarker
    {
        public ProfilerMarker(ProfilerCategory category, string name)
        {
        }

        public AutoScope Auto()
        {
            return default;
        }

        public readonly struct AutoScope : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }
}

namespace Unity.Jobs
{
    public struct JobHandle
    {
        public void Complete()
        {
        }

        public static JobHandle CombineDependencies(JobHandle a, JobHandle b)
        {
            return default;
        }
    }

    public interface IJob
    {
        void Execute();
    }

    public interface IJobParallelForDefer
    {
        void Execute(int index);
    }

    public static class IJobExtensions
    {
        public static JobHandle Schedule<T>(this T jobData, JobHandle dependsOn = default) where T : struct, IJob
        {
            jobData.Execute();
            return default;
        }
    }

    public static unsafe class IJobParallelForDeferExtensions
    {
        public static int Threads = 4;
        public static int Widest;

        public static JobHandle Schedule<T>(this T jobData, int* forEachCount, int innerloopBatchCount, JobHandle dependsOn = default)
            where T : struct, IJobParallelForDefer
        {
            if (*forEachCount > Widest) Widest = *forEachCount;
            Parallel.For(0, *forEachCount, new ParallelOptions { MaxDegreeOfParallelism = Threads }, jobData.Execute);
            return default;
        }
    }
}

namespace Unity.Jobs.LowLevel.Unsafe
{
    public static class JobsUtility
    {
        public static int JobWorkerCount = 3;
    }
}

namespace Unity.Entities
{
    public interface IComponentData
    {
    }

    public interface ISystem
    {
    }

    public struct Entity
    {
        public int Index;
    }

    [Flags]
    public enum WorldSystemFilterFlags
    {
        Default = 1,
        Editor = 2,
        ServerSimulation = 4,
        ClientSimulation = 8
    }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
    public sealed class WorldSystemFilterAttribute : Attribute
    {
        public WorldSystemFilterAttribute(WorldSystemFilterFlags flags)
        {
        }
    }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
    public sealed class UpdateInGroupAttribute : Attribute
    {
        public UpdateInGroupAttribute(Type group)
        {
        }

        public bool OrderFirst { get; set; }
        public bool OrderLast { get; set; }
    }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true)]
    public sealed class UpdateAfterAttribute : Attribute
    {
        public UpdateAfterAttribute(Type system)
        {
        }
    }

    public class ComponentSystemGroup
    {
    }

    public class FixedStepSimulationSystemGroup : ComponentSystemGroup
    {
    }

    public struct SystemState
    {
        public JobHandle Dependency { get; set; }

        public ComponentLookup<T> GetComponentLookup<T>(bool isReadOnly = false) where T : unmanaged, IComponentData
        {
            return default;
        }

        public void RequireForUpdate<T>()
        {
        }
    }

    public struct ComponentLookup<T> where T : unmanaged, IComponentData
    {
        public static T Value;

        public void Update(ref SystemState state)
        {
        }

        public T this[Entity entity]
        {
            get => Value;
            set => Value = value;
        }
    }

    public static class SystemAPI
    {
        public static Entity GetSingletonEntity<T>()
        {
            return default;
        }
    }
}
