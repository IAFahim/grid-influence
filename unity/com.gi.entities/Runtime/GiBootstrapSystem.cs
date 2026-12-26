using System;
using Gi.Validation;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Entities;
using GiWorld = Gi.World;

namespace Gi.Entities
{
    [WorldSystemFilter(GiWorlds.SimulationEditor)]
    [UpdateInGroup(typeof(GiSystemGroup), OrderFirst = true)]
    public unsafe partial struct GiBootstrapSystem : ISystem
    {
        private Entity _frame;
        private EntityQuery _profiles;
        private EntityQuery _sources;
        private EntityQuery _suppress;
        private bool _suppressed;
        private ComponentTypeHandle<GiSource> _sourceHandle;
        private ulong _builtHash;
        private ulong _failedHash;
        private bool _waitingForWorld;
        private uint _generation;
        private ulong _builtStates;
        private ulong _builtBindings;

        public void OnCreate(ref SystemState state)
        {
            GiHostMemory.InstallBeforeGiIsTouched();
            using (var stale = state.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<GiFrame>()))
            {
                if (!stale.IsEmptyIgnoreFilter)
                {
                    using var entities = stale.ToEntityArray(Unity.Collections.Allocator.Temp);
                    for (var i = 0; i < entities.Length; i++)
                    {
                        if (state.EntityManager.HasComponent<GiPulseMirror>(entities[i]))
                        {
                            var mirror = state.EntityManager.GetComponentData<GiPulseMirror>(entities[i]);
                            if (mirror.Entries != null)
                                Unity.Collections.LowLevel.Unsafe.UnsafeList<GiPulseEntry>.Destroy(mirror.Entries);
                        }
                        state.EntityManager.DestroyEntity(entities[i]);
                    }
                }
            }
            _frame = state.EntityManager.CreateEntity(typeof(GiFrame), typeof(GiStats), typeof(GiPulseMirror));
            state.EntityManager.SetComponentData(_frame, new GiPulseMirror { Entries = Unity.Collections.LowLevel.Unsafe.UnsafeList<GiPulseEntry>.Create(16, Unity.Collections.Allocator.Persistent) });
            _profiles = state.GetEntityQuery(ComponentType.ReadOnly<GiProfileReference>());
            _sources = new EntityQueryBuilder(Unity.Collections.Allocator.Temp).WithAllRW<GiSource>()
                .WithOptions(EntityQueryOptions.IncludeDisabledEntities | EntityQueryOptions.IncludePrefab).Build(ref state);
            _suppress = state.GetEntityQuery(ComponentType.ReadOnly<GiSuppress>());
            _sourceHandle = state.GetComponentTypeHandle<GiSource>();
        }

        public void OnDestroy(ref SystemState state)
        {
            GiRuntime.CompleteAll();
            state.EntityManager.CompleteAllTrackedJobs();
            if (!state.EntityManager.Exists(_frame)) return;
            Release(ref state);
            var mirror = state.EntityManager.GetComponentData<GiPulseMirror>(_frame);
            if (mirror.Entries != null)
                Unity.Collections.LowLevel.Unsafe.UnsafeList<GiPulseEntry>.Destroy(mirror.Entries);
            state.EntityManager.DestroyEntity(_frame);
        }

        public void OnUpdate(ref SystemState state)
        {
            DrainGuard(ref state);
            if (!_suppress.IsEmptyIgnoreFilter)
            {
                Suppress(ref state);
                return;
            }

            _suppressed = false;
            if (_profiles.IsEmptyIgnoreFilter)
            {
                if (_builtHash != 0ul || _failedHash != 0ul) Release(ref state);
                return;
            }

            var reference = _profiles.GetSingleton<GiProfileReference>();
            if (!reference.Value.IsCreated) return;

            ref var blob = ref reference.Value.Value;
            if (blob.Hash == _builtHash) return;
            if (blob.Hash == _failedHash && (!_waitingForWorld || !GiValidation.TryWorldIndex(GiLiveWorlds.Count(), out _))) return;

            var grids = new ReadOnlySpan<GiGridSpec>(blob.Grids.GetUnsafePtr(), blob.Grids.Length);
            var layers = new ReadOnlySpan<GiLayerSpec>(blob.Layers.GetUnsafePtr(), blob.Layers.Length);
            var stamps = new ReadOnlySpan<GiStampSpec>(blob.Stamps.GetUnsafePtr(), blob.Stamps.Length);
            var cells = new ReadOnlySpan<sbyte>(blob.Cells.GetUnsafePtr(), blob.Cells.Length);
            var bindings = new ReadOnlySpan<GiBindingSpec>(blob.Bindings.GetUnsafePtr(), blob.Bindings.Length);
            var statesHash = GiProfileHash.StateHash(blob.Plane, grids, layers, stamps, cells);
            var bindingsHash = GiProfileHash.BindingsHash(bindings);
            var intact = GiProfileHash.Compute(blob.Plane, grids, layers, stamps, cells, bindings) == blob.Hash;
            var bindingsOnly = intact && _builtHash != 0ul &&
                GiProfileEdit.Classify(_builtStates, _builtBindings, statesHash, bindingsHash) == GiProfileEditKind.BindingsOnly;
            if (bindingsOnly)
                Adopt(ref state, ref blob, statesHash, bindingsHash);
            else
                Rebuild(ref state, ref blob);
        }

        private void Suppress(ref SystemState state)
        {
            if (_suppressed) return;

            _suppressed = true;
            GiRuntime.CompleteAll();
            state.EntityManager.CompleteAllTrackedJobs();
            Release(ref state);
            var frame = state.EntityManager.GetComponentData<GiFrame>(_frame);
            RaiseProfileFault(ref frame, "suppressed");
            state.EntityManager.SetComponentData(_frame, frame);
        }

        private void DrainGuard(ref SystemState state)
        {
            if (!GiGuard.TryTake(out var report)) return;

            var frame = state.EntityManager.GetComponentData<GiFrame>(_frame);
            frame.Faults.Raise(GiFaultKind.Overlap, frame.Tick);
            state.EntityManager.SetComponentData(_frame, frame);
            GiLog.Error(GiGuard.Describe(report));
        }

        private void Rebuild(ref SystemState state, ref GiProfileBlob blob)
        {
            GiRuntime.CompleteAll();
            state.EntityManager.CompleteAllTrackedJobs();
            var frame = state.EntityManager.GetComponentData<GiFrame>(_frame);
            if (frame.Alive) GiWorldBuilder.Release(frame.World);
            _generation = Math.Max(_generation, frame.Generation);
            frame.Generation = 0u;
            _builtHash = 0ul;
            state.EntityManager.GetComponentData<GiPulseMirror>(_frame).Entries->Clear();

            var grids = new ReadOnlySpan<GiGridSpec>(blob.Grids.GetUnsafePtr(), blob.Grids.Length);
            var layers = new ReadOnlySpan<GiLayerSpec>(blob.Layers.GetUnsafePtr(), blob.Layers.Length);
            var stamps = new ReadOnlySpan<GiStampSpec>(blob.Stamps.GetUnsafePtr(), blob.Stamps.Length);
            var cells = new ReadOnlySpan<sbyte>(blob.Cells.GetUnsafePtr(), blob.Cells.Length);
            var bindings = new ReadOnlySpan<GiBindingSpec>(blob.Bindings.GetUnsafePtr(), blob.Bindings.Length);

            var intact = GiProfileHash.Compute(blob.Plane, grids, layers, stamps, cells, bindings) == blob.Hash;
            byte world = 0;
            var tables = default(GiTables);
            var status = intact
                ? GiWorldBuilder.TryBuild(grids, layers, stamps, cells, out world, out tables)
                : GiBuildStatus.Unexpected;
            if (!intact || status != GiBuildStatus.Built)
            {
                _failedHash = blob.Hash;
                _waitingForWorld = status == GiBuildStatus.WorldLimit;
                RaiseProfileFault(ref frame, intact ? status.ToString() : "hash mismatch");
                state.EntityManager.SetComponentData(_frame, frame);
                return;
            }

            _failedHash = 0ul;
            _waitingForWorld = false;
            _builtHash = blob.Hash;
            _builtStates = GiProfileHash.StateHash(blob.Plane, grids, layers, stamps, cells);
            _builtBindings = GiProfileHash.BindingsHash(bindings);
            _generation++;
            frame.World = world;
            frame.Token = GiWorld.Capture(world);
            frame.Tick = GiWorld.Tick(world);
            frame.Generation = _generation;
            frame.ProfileHash = blob.Hash;
            frame.Plane = new GiPlane(blob.Plane);
            frame.Tables = tables;
            frame.Faults.Clear(GiFaultKind.Profile);
            state.EntityManager.SetComponentData(_frame, frame);
            ResetSources(ref state);
        }

        private void Adopt(ref SystemState state, ref GiProfileBlob blob, ulong states, ulong bindings)
        {
            GiRuntime.CompleteAll();
            state.EntityManager.CompleteAllTrackedJobs();
            var frame = state.EntityManager.GetComponentData<GiFrame>(_frame);
            _failedHash = 0ul;
            _builtHash = blob.Hash;
            _builtStates = states;
            _builtBindings = bindings;
            _generation = Math.Max(_generation, frame.Generation) + 1u;
            frame.Token = GiWorld.Capture(frame.World);
            frame.Tick = GiWorld.Tick(frame.World);
            frame.Generation = _generation;
            frame.ProfileHash = blob.Hash;
            frame.Faults.Clear(GiFaultKind.Profile);
            state.EntityManager.SetComponentData(_frame, frame);
        }

        private void Release(ref SystemState state)
        {
            var frame = state.EntityManager.GetComponentData<GiFrame>(_frame);
            if (frame.Alive) GiWorldBuilder.Release(frame.World);
            _generation = Math.Max(_generation, frame.Generation);
            frame.Generation = 0u;
            frame.ProfileHash = 0ul;
            state.EntityManager.SetComponentData(_frame, frame);
            state.EntityManager.GetComponentData<GiPulseMirror>(_frame).Entries->Clear();
            _builtHash = 0ul;
            _failedHash = 0ul;
            _waitingForWorld = false;
            _builtStates = 0ul;
            _builtBindings = 0ul;
            ResetSources(ref state);
        }

        private void ResetSources(ref SystemState state)
        {
            _sourceHandle.Update(ref state);
            state.Dependency = new ResetSourcesJob { Sources = _sourceHandle }.ScheduleParallel(_sources, state.Dependency);
            state.Dependency.Complete();
        }

        private static void RaiseProfileFault(ref GiFrame frame, string reason)
        {
            if (frame.Faults.Raise(GiFaultKind.Profile, frame.Tick))
                GiLog.Error("Gi profile rejected: " + reason);
        }

        [BurstCompile]
        private struct ResetSourcesJob : IJobChunk
        {
            public ComponentTypeHandle<GiSource> Sources;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                var sources = chunk.GetNativeArray(ref Sources);
                for (var i = 0; i < sources.Length; i++)
                {
                    var source = sources[i];
                    source.Id = default;
                    sources[i] = source;
                }
            }
        }
    }
}
