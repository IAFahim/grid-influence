using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace Gi.Entities.Samples.Stealth
{
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateBefore(typeof(GiSystemGroup))]
    [BurstCompile]
    public partial struct StealthGuardSystem : ISystem
    {
        private EntityQuery _guards;
        private EntityQuery _seenPlayers;
        private ComponentLookup<StealthAlert> _alerts;

        public void OnCreate(ref SystemState state)
        {
            _guards = state.GetEntityQuery(ComponentType.ReadWrite<StealthGuard>(), ComponentType.ReadWrite<LocalTransform>(),
                ComponentType.ReadOnly<StealthAlert>());
            _seenPlayers = state.GetEntityQuery(ComponentType.ReadOnly<StealthPlayer>(), ComponentType.ReadOnly<LocalTransform>(),
                ComponentType.ReadOnly<GiSensorFound>());
            state.RequireForUpdate(_guards);
            _alerts = state.GetComponentLookup<StealthAlert>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            _alerts.Update(ref state);
            var seenPlayer = float2.zero;
            var playerSeen = !_seenPlayers.IsEmpty;
            if (playerSeen)
            {
                var seenTransforms = _seenPlayers.ToComponentDataArray<LocalTransform>(Allocator.Temp);
                seenPlayer = new float2(seenTransforms[0].Position.x, seenTransforms[0].Position.z);
                seenTransforms.Dispose();
            }

            state.Dependency = new StealthGuardJob
            {
                DeltaTime = SystemAPI.Time.DeltaTime,
                Time = (float)SystemAPI.Time.ElapsedTime,
                Alerts = _alerts,
                PlayerSeen = playerSeen,
                SeenPlayer = seenPlayer,
            }.Schedule(_guards, state.Dependency);
        }

        [BurstCompile]
        private partial struct StealthGuardJob : IJobEntity
        {
            public float DeltaTime;
            public float Time;
            public ComponentLookup<StealthAlert> Alerts;
            public bool PlayerSeen;
            public float2 SeenPlayer;

            private void Execute(Entity entity, ref StealthGuard guard, ref LocalTransform transform)
            {
                if (PlayerSeen)
                {
                    Face(SeenPlayer, ref transform);
                    return;
                }

                if (Alerts.IsComponentEnabled(entity))
                {
                    Face(guard.Where, ref transform);
                    return;
                }

                var sweep = guard.SweepPhase + Time * math.radians(guard.SweepRate);
                transform.Rotation = quaternion.RotateY(math.PI * 0.5f - sweep);
            }

            private static void Face(float2 target, ref LocalTransform transform)
            {
                var toTarget = target - new float2(transform.Position.x, transform.Position.z);
                if (math.lengthsq(toTarget) <= 1e-4f) return;

                var heading = math.atan2(toTarget.y, toTarget.x);
                transform.Rotation = quaternion.RotateY(math.PI * 0.5f - heading);
            }
        }
    }
}
