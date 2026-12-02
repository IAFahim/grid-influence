using Unity.Collections;
using Unity.Entities;

namespace Gi.Entities
{
    [WorldSystemFilter(GiWorlds.SimulationEditor)]
    [UpdateInGroup(typeof(GiSystemGroup))]
    [UpdateAfter(typeof(GiBootstrapSystem))]
    [UpdateBefore(typeof(GiReconcileSystem))]
    public partial struct GiSaveRestoreSystem : ISystem
    {
        private EntityQuery _saved;
        private EntityQuery _holders;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GiFrame>();
            _saved = state.GetEntityQuery(ComponentType.ReadOnly<GiSavedSource>(), ComponentType.Exclude<GiSource>());
            _holders = state.GetEntityQuery(ComponentType.ReadOnly<GiSaveHolder>());
        }

        public void OnUpdate(ref SystemState state)
        {
            var frameEntity = SystemAPI.GetSingletonEntity<GiFrame>();
            var frame = state.EntityManager.GetComponentData<GiFrame>(frameEntity);
            if (!frame.Alive) return;
            if (_saved.IsEmptyIgnoreFilter && !HasPulses(ref state)) return;

            state.CompleteDependency();
            GiRuntime.CompleteAll();
            Sources(ref state, frame);
            Pulses(ref state, frame, frameEntity);
        }

        private bool HasPulses(ref SystemState state)
        {
            return !_holders.IsEmptyIgnoreFilter && state.EntityManager.GetBuffer<GiSavedPulse>(_holders.GetSingletonEntity(), true).Length > 0;
        }

        private void Sources(ref SystemState state, in GiFrame frame)
        {
            if (_saved.IsEmptyIgnoreFilter) return;

            using var entities = _saved.ToEntityArray(Allocator.Temp);
            using var saved = _saved.ToComponentDataArray<GiSavedSource>(Allocator.Temp);
            state.EntityManager.RemoveComponent<GiSavedSource>(_saved);
            for (var i = 0; i < entities.Length; i++)
            {
                var source = saved[i];
                if (!GiRestore.Place(frame.World, frame.Tables, source.ToState(), out var id)) continue;

                state.EntityManager.AddComponentData(entities[i], new GiSource
                {
                    Id = id,
                    Layer = new GiLayerKey(source.LayerKey),
                    Stamp = new GiStampKey(source.StampKey),
                    Gain = source.AppliedGain,
                });
            }
        }

        private void Pulses(ref SystemState state, in GiFrame frame, Entity frameEntity)
        {
            if (_holders.IsEmptyIgnoreFilter) return;

            var buffer = state.EntityManager.GetBuffer<GiSavedPulse>(_holders.GetSingletonEntity());
            if (buffer.Length == 0) return;

            var mirror = state.EntityManager.GetComponentData<GiPulseMirror>(frameEntity);
            for (var i = 0; i < buffer.Length; i++)
            {
                if (!GiRestore.Place(frame.World, frame.Tables, buffer[i].ToState(), out var id)) continue;

                mirror.Place(id);
                mirror.Expire(id, frame.Tick + buffer[i].ExpireTicksLeft);
            }

            buffer.Clear();
        }
    }
}
