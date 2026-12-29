#define GI_BURST_PROCESS
using System.Threading;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using Unity.Profiling;
using GiWorld = Gi.World;

namespace Gi.Entities
{
    [WorldSystemFilter(GiWorlds.SimulationEditor)]
    [UpdateInGroup(typeof(GiSystemGroup))]
    [UpdateAfter(typeof(GiBootstrapSystem))]
    public unsafe partial struct GiProcessSystem : ISystem
    {
        private ComponentLookup<GiFrame> _frames;
        private int* _window;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GiFrame>();
            _frames = state.GetComponentLookup<GiFrame>();
            _window = (int*)UnsafeUtility.Malloc(ProcessWindow.Bytes, 64, Allocator.Persistent);
            UnsafeUtility.MemClear(_window, ProcessWindow.Bytes);
        }

        public void OnDestroy(ref SystemState state)
        {
            state.Dependency.Complete();
            if (_window == null) return;
            UnsafeUtility.Free(_window, Allocator.Persistent);
            _window = null;
        }

        public void OnUpdate(ref SystemState state)
        {
            _frames.Update(ref state);
            var frame = SystemAPI.GetSingletonEntity<GiFrame>();
            var dependency = GiRuntime.BeginWrite(state.Dependency);
            var pieces = ProcessWindow.PiecesFor(GiRuntimeConfig.ProcessPieces.Data, JobsUtility.JobWorkerCount);
            if (GiRecorderGate.Enabled || pieces < 2)
            {
                var job = new ProcessJob { Frame = frame, Frames = _frames, Root = GiRuntime.RootPtr };
                state.Dependency = GiRecorderGate.Enabled ? new ProcessJobHeardByRecorder { Job = job }.Schedule(dependency) : job.Schedule(dependency);
            }
            else
            {
                dependency = new BeginJob { Frame = frame, Frames = _frames, Root = GiRuntime.RootPtr, Window = _window, Pieces = pieces }.Schedule(dependency);
                dependency = new PieceJob { Root = GiRuntime.RootPtr, Window = _window }.Schedule(_window + ProcessWindow.Count, 1, dependency);
                state.Dependency = new FinishJob { Frame = frame, Frames = _frames, Root = GiRuntime.RootPtr, Window = _window }.Schedule(dependency);
            }

            GiRuntime.EndWrite(state.Dependency);
        }

        private struct ProcessJobHeardByRecorder : IJob
        {
            public ProcessJob Job;

            public void Execute() => Job.Execute();
        }

#if !ENABLE_CORECLR || GI_BURST_PROCESS
        [BurstCompile]
#endif
        private struct ProcessJob : IJob
        {
            public Entity Frame;
            public ComponentLookup<GiFrame> Frames;
            [NativeDisableUnsafePtrRestriction] internal GiRoot* Root;
            private static readonly ProfilerMarker Marker = new ProfilerMarker(ProfilerCategory.Scripts, GiMarkers.ProcessName);

            public void Execute()
            {
                var frame = Frames[Frame];
                if (!frame.Alive) return;

                var root = Root;
                GiGuardSlots.Begin(frame.World, GiGuard.Process, true);
                var scope = Marker.Auto();
                var status = GiWorld.Process(root, frame.Token);
                if (status == GiWorld.BatchStatus.StaleRevision)
                {
                    frame.Token = ProcessWindow.Refresh(frame.World, root);
                    status = GiWorld.Process(root, frame.Token);
                    if (status == GiWorld.BatchStatus.StaleRevision) frame.Faults.Raise(GiFaultKind.StaleToken, frame.Tick);
                }

                if (status != GiWorld.BatchStatus.Applied && status != GiWorld.BatchStatus.StaleRevision)
                    frame.Faults.Raise(GiFaultKind.Adapter, frame.Tick);

                frame.Tick = GiWorld.Tick(root, frame.World);
                ProcessWindow.RecordProcessed(frame.World);
                ProcessWindow.CountRunWithoutBurst(ref frame);
                scope.Dispose();

                GiGuardSlots.End(frame.World, true);
                Frames[Frame] = frame;
            }
        }

#if !ENABLE_CORECLR || GI_BURST_PROCESS
        [BurstCompile]
#endif
        private struct BeginJob : IJob
        {
            public Entity Frame;
            public ComponentLookup<GiFrame> Frames;
            [NativeDisableUnsafePtrRestriction] internal GiRoot* Root;
            [NativeDisableUnsafePtrRestriction] public int* Window;
            public int Pieces;
            private static readonly ProfilerMarker Marker = new ProfilerMarker(ProfilerCategory.Scripts, GiMarkers.ProcessName);

            public void Execute()
            {
                var window = Window;
                window[ProcessWindow.Count] = 0;
                window[ProcessWindow.Open] = ProcessWindow.Closed;
                window[ProcessWindow.Managed] = 0;
                var frame = Frames[Frame];
                if (!frame.Alive) return;

                var root = Root;
                GiGuardSlots.Begin(frame.World, GiGuard.Process, true);
                var scope = Marker.Auto();
                var status = GiWorld.ValidateToken(root, frame.Token, out _);
                if (status == GiWorld.BatchStatus.StaleRevision)
                {
                    frame.Token = ProcessWindow.Refresh(frame.World, root);
                    status = GiWorld.ValidateToken(root, frame.Token, out _);
                    if (status == GiWorld.BatchStatus.StaleRevision) frame.Faults.Raise(GiFaultKind.StaleToken, frame.Tick);
                }

                if (status != GiWorld.BatchStatus.Applied && status != GiWorld.BatchStatus.StaleRevision)
                    frame.Faults.Raise(GiFaultKind.Adapter, frame.Tick);

                window[ProcessWindow.World] = frame.Token.WorldId;
                if (status == GiWorld.BatchStatus.Applied)
                {
                    window[ProcessWindow.Open] = ProcessWindow.Pieces;
                    window[ProcessWindow.Count] = GiWorld.BeginProcess(root, frame.Token.WorldId, Pieces);
                }
                else
                {
                    window[ProcessWindow.Open] = ProcessWindow.Skipped;
                }

                ProcessWindow.MarkManaged(window);
                scope.Dispose();
                Frames[Frame] = frame;
            }
        }

#if !ENABLE_CORECLR || GI_BURST_PROCESS
        [BurstCompile]
#endif
        private struct PieceJob : IJobParallelForDefer
        {
            [NativeDisableUnsafePtrRestriction] internal GiRoot* Root;
            [NativeDisableUnsafePtrRestriction] public int* Window;
            private static readonly ProfilerMarker Marker = new ProfilerMarker(ProfilerCategory.Scripts, GiMarkers.ProcessName);

            public void Execute(int index)
            {
                var scope = Marker.Auto();
                GiWorld.ProcessPiece(Root, (byte)Window[ProcessWindow.World], index);
                ProcessWindow.MarkManaged(Window);
                scope.Dispose();
            }
        }

#if !ENABLE_CORECLR || GI_BURST_PROCESS
        [BurstCompile]
#endif
        private struct FinishJob : IJob
        {
            public Entity Frame;
            public ComponentLookup<GiFrame> Frames;
            [NativeDisableUnsafePtrRestriction] internal GiRoot* Root;
            [NativeDisableUnsafePtrRestriction] public int* Window;
            private static readonly ProfilerMarker Marker = new ProfilerMarker(ProfilerCategory.Scripts, GiMarkers.ProcessName);

            public void Execute()
            {
                var window = Window;
                if (window[ProcessWindow.Open] == ProcessWindow.Closed) return;

                var root = Root;
                var frame = Frames[Frame];
                var scope = Marker.Auto();
                if (window[ProcessWindow.Open] == ProcessWindow.Pieces) GiWorld.FinishProcess(root, (byte)window[ProcessWindow.World]);
                frame.Tick = GiWorld.Tick(root, frame.World);
                ProcessWindow.MarkManaged(window);
                if (window[ProcessWindow.Managed] != 0) frame.ProcessRunsWithoutBurst++;
                window[ProcessWindow.Open] = ProcessWindow.Closed;
                scope.Dispose();

                GiGuardSlots.End(frame.World, true);
                Frames[Frame] = frame;
            }
        }
    }

    internal static unsafe class ProcessWindow
    {
        public const int Count = 0;
        public const int World = 1;
        public const int Open = 2;
        public const int Managed = 3;
        public const int Bytes = 64;
        public const int Closed = 0;
        public const int Skipped = 1;
        public const int Pieces = 2;
        private const int PiecesPerThread = 4;

        public static int PiecesFor(int configured, int jobWorkers)
        {
            if (configured > 0) return configured;
            return jobWorkers > 0 ? (jobWorkers + 1) * PiecesPerThread : 1;
        }

        public static GiWorld.Token Refresh(byte world, GiRoot* root)
        {
            return new GiWorld.Token(world, GiWorld.GetContext(root, world) == null ? 0 : root->WorldRevisions[world]);
        }

        [BurstDiscard]
        public static void CountRunWithoutBurst(ref GiFrame frame)
        {
            frame.ProcessRunsWithoutBurst++;
        }

        [BurstDiscard]
        public static void MarkManaged(int* window)
        {
            Interlocked.Exchange(ref window[Managed], 1);
        }

        [BurstDiscard]
        public static void RecordProcessed(byte world)
        {
            if (GiRecorderGate.Enabled) GiRecorderGate.Processed(world);
        }
    }
}
