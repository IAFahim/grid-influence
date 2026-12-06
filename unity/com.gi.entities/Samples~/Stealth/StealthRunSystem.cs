using Unity.Entities;
using Unity.Transforms;
#if GI_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
using System.Runtime.InteropServices;
using UnityEngine.InputSystem;
#elif ENABLE_LEGACY_INPUT_MANAGER
using UnityEngine;
#endif

namespace Gi.Entities.Samples.Stealth
{
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateBefore(typeof(GiSystemGroup))]
    public partial struct StealthRunSystem : ISystem
#if GI_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
        , ISystemStartStop
#endif
    {
        private EntityQuery _players;
        private EntityQuery _pulses;
        private ushort _tick;
#if GI_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
        private GCHandle _runAction;
#endif

        public void OnCreate(ref SystemState state)
        {
            _players = state.GetEntityQuery(ComponentType.ReadOnly<StealthPlayer>(), ComponentType.ReadOnly<LocalTransform>());
            _pulses = state.GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadWrite<GiPulseSingleton>() },
                Options = EntityQueryOptions.IncludeSystems,
            });
            state.RequireForUpdate(_players);
        }

#if GI_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
        public void OnStartRunning(ref SystemState state)
        {
            if (!_runAction.IsAllocated) _runAction = GCHandle.Alloc(CreateRunAction());
            ((InputAction)_runAction.Target).Enable();
        }

        public void OnStopRunning(ref SystemState state)
        {
            if (_runAction.IsAllocated) ((InputAction)_runAction.Target).Disable();
        }

        public void OnDestroy(ref SystemState state)
        {
            if (!_runAction.IsAllocated) return;

            ((InputAction)_runAction.Target).Dispose();
            _runAction.Free();
        }

        internal static InputAction CreateRunAction()
        {
            var action = new InputAction("Run", InputActionType.Button) { wantsInitialStateCheck = true };
            action.AddBinding("<Keyboard>/leftShift");
            action.AddBinding("<Keyboard>/rightShift");
            action.AddBinding("<Gamepad>/buttonSouth");
            action.AddBinding("<Gamepad>/leftTrigger");
            return action;
        }
#endif

        private bool ReadRun()
        {
#if GI_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
            return ((InputAction)_runAction.Target).IsPressed();
#elif ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
#else
            return false;
#endif
        }

        public void OnUpdate(ref SystemState state)
        {
            _tick++;
            if (!ReadRun()) return;

            var manager = state.EntityManager;
            var players = _players.ToEntityArray(state.WorldUpdateAllocator);
            for (var i = 0; i < players.Length; i++)
            {
                var player = manager.GetComponentData<StealthPlayer>(players[i]);
                if (_tick % player.RunEveryTicks != 0) continue;

                var position = manager.GetComponentData<LocalTransform>(players[i]).Position;
                var writer = _pulses.GetSingleton<GiPulseSingleton>().CreateWriter();
                writer.Enqueue(new GiPulse
                {
                    Layer = player.Layer,
                    Stamp = player.Clash,
                    X = position.x,
                    Y = position.z,
                    Scale = 1f,
                    Gain = player.RunGain,
                    Ticks = 1,
                });
            }

            players.Dispose();
        }
    }
}
