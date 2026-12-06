using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;
#if GI_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using UnityEngine.InputSystem;

[assembly: InternalsVisibleTo("Gi.Entities.Samples.Stealth.Tests")]
#endif

namespace Gi.Entities.Samples.Stealth
{
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateBefore(typeof(GiSystemGroup))]
    public partial struct StealthPlayerSystem : ISystem, ISystemStartStop
    {
        private EntityQuery _players;
        private UnityObjectRef<GameObject> _readout;
#if GI_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
        private GCHandle _moveAction;
#endif

        public void OnCreate(ref SystemState state)
        {
            _players = state.GetEntityQuery(ComponentType.ReadOnly<StealthPlayer>(), ComponentType.ReadWrite<LocalTransform>());
            state.RequireForUpdate(_players);
        }

        public void OnStartRunning(ref SystemState state)
        {
#if GI_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
            if (!_moveAction.IsAllocated) _moveAction = GCHandle.Alloc(CreateMoveAction());
            ((InputAction)_moveAction.Target).Enable();
#endif
            if (!Application.isPlaying) return;
            var readout = new GameObject("Stealth Controls", typeof(StealthReadout));
            Object.DontDestroyOnLoad(readout);
            _readout = readout;
        }

        public void OnStopRunning(ref SystemState state)
        {
#if GI_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
            if (_moveAction.IsAllocated) ((InputAction)_moveAction.Target).Disable();
#endif
            var readout = _readout.Value;
            if (readout != null) Object.Destroy(readout);
            _readout = default;
        }

#if GI_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
        public void OnDestroy(ref SystemState state)
        {
            if (!_moveAction.IsAllocated) return;

            ((InputAction)_moveAction.Target).Dispose();
            _moveAction.Free();
        }

        internal static InputAction CreateMoveAction()
        {
            var action = new InputAction("Move", InputActionType.Value, expectedControlType: "Vector2");
            action.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w")
                .With("Up", "<Keyboard>/upArrow")
                .With("Down", "<Keyboard>/s")
                .With("Down", "<Keyboard>/downArrow")
                .With("Left", "<Keyboard>/a")
                .With("Left", "<Keyboard>/leftArrow")
                .With("Right", "<Keyboard>/d")
                .With("Right", "<Keyboard>/rightArrow");
            action.AddBinding("<Gamepad>/leftStick");
            return action;
        }
#endif

        private float2 ReadMove()
        {
#if GI_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
            var value = ((InputAction)_moveAction.Target).ReadValue<Vector2>();
            return new float2(value.x, value.y);
#elif ENABLE_LEGACY_INPUT_MANAGER
            return new float2(Input.GetAxis("Horizontal"), Input.GetAxis("Vertical"));
#else
            return default;
#endif
        }

        public void OnUpdate(ref SystemState state)
        {
            var move = ReadMove();
            if (math.lengthsq(move) < 1e-6f) return;

            var manager = state.EntityManager;
            var players = _players.ToEntityArray(state.WorldUpdateAllocator);
            for (var i = 0; i < players.Length; i++)
            {
                var player = manager.GetComponentData<StealthPlayer>(players[i]);
                var transform = manager.GetComponentData<LocalTransform>(players[i]);
                var position = transform.Position + new float3(move.x, 0f, move.y) * (player.Speed * SystemAPI.Time.DeltaTime);
                transform.Position = math.clamp(position, new float3(-30f, 0f, -30f), new float3(30f, 0f, 30f));
                manager.SetComponentData(players[i], transform);
            }

            players.Dispose();
        }
    }
}
