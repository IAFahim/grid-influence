using System;
using NUnit.Framework;
using Unity.Collections;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using EcsWorld = Unity.Entities.World;

namespace Gi.Entities.Samples.Stealth.Tests
{
    public sealed class StealthInputTests : InputTestFixture
    {
        private NativeLeakDetectionMode previousMode;

        public override void Setup()
        {
            previousMode = NativeLeakDetection.Mode;
            try
            {
                base.Setup();
            }
            catch
            {
                NativeLeakDetection.Mode = previousMode;
                throw;
            }
        }

        public override void TearDown()
        {
            try
            {
                base.TearDown();
            }
            finally
            {
                NativeLeakDetection.Mode = previousMode;
            }
        }

        [TestCase(Key.W, 0f, 1f)]
        [TestCase(Key.S, 0f, -1f)]
        [TestCase(Key.A, -1f, 0f)]
        [TestCase(Key.D, 1f, 0f)]
        [TestCase(Key.UpArrow, 0f, 1f)]
        [TestCase(Key.DownArrow, 0f, -1f)]
        [TestCase(Key.LeftArrow, -1f, 0f)]
        [TestCase(Key.RightArrow, 1f, 0f)]
        public void KeyboardMovesInTheBoundDirection(Key key, float x, float y)
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            using var move = StealthPlayerSystem.CreateMoveAction();
            move.Enable();

            Press(keyboard[key]);
            Assert.That(move.ReadValue<Vector2>(), Is.EqualTo(new Vector2(x, y)));
            Release(keyboard[key]);
            Assert.That(move.ReadValue<Vector2>(), Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void LeftStickMovesWithoutAButtonPress()
        {
            var gamepad = InputSystem.AddDevice<Gamepad>();
            using var move = StealthPlayerSystem.CreateMoveAction();
            move.Enable();

            Set(gamepad.leftStick, Vector2.right);
            Assert.That(move.ReadValue<Vector2>(), Is.EqualTo(Vector2.right));
            Set(gamepad.leftStick, Vector2.zero);
            Assert.That(move.ReadValue<Vector2>(), Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void WarmReadsTrackMixedKeysWithoutAllocating()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            using var move = StealthPlayerSystem.CreateMoveAction();
            using var run = StealthRunSystem.CreateRunAction();
            move.Enable();
            run.Enable();
            Press(keyboard.wKey);
            Press(keyboard.rightArrowKey);
            Press(keyboard.leftShiftKey);

            var direction = move.ReadValue<Vector2>();
            Assert.That(direction.x, Is.EqualTo(0.7071068f).Within(1e-6f));
            Assert.That(direction.y, Is.EqualTo(direction.x));
            Assert.That(run.IsPressed(), Is.True);

            ReadMatching(move, run, direction);
            var startBytes = GC.GetAllocatedBytesForCurrentThread();
            var matchingReads = ReadMatching(move, run, direction);
            var bytes = GC.GetAllocatedBytesForCurrentThread() - startBytes;
            Assert.That(matchingReads, Is.EqualTo(1000));
            Assert.That(bytes, Is.Zero);
        }

        static int ReadMatching(InputAction move, InputAction run, Vector2 direction)
        {
            var matchingReads = 0;
            for (var i = 0; i < 1000; i++)
            {
                if (move.ReadValue<Vector2>() == direction && run.IsPressed()) matchingReads++;
            }

            return matchingReads;
        }

        [TestCase("leftShift", false)]
        [TestCase("rightShift", false)]
        [TestCase("buttonSouth", true)]
        [TestCase("leftTrigger", true)]
        public void RunTracksTheHeldControlAcrossEnableAndRelease(string controlName, bool gamepad)
        {
            InputDevice device = gamepad ? InputSystem.AddDevice<Gamepad>() : InputSystem.AddDevice<Keyboard>();
            var control = (ButtonControl)device[controlName];
            using var run = StealthRunSystem.CreateRunAction();

            Press(control);
            run.Enable();
            InputSystem.Update();
            Assert.That(run.IsPressed(), Is.True);
            run.Disable();
            Assert.That(run.IsPressed(), Is.False);
            run.Enable();
            InputSystem.Update();
            Assert.That(run.IsPressed(), Is.True);
            Release(control);
            Assert.That(run.IsPressed(), Is.False);
        }

        [Test]
        public void HintNamesTheKeysPrintedOnTheActiveLayout()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            Assert.That(StealthReadout.Text(keyboard), Does.StartWith("Move with WASD or arrows."));

            SetKeyboardLayout("AZERTY", keyboard);
            SetKeyInfo(Key.W, "z");
            SetKeyInfo(Key.A, "q");
            Assert.That(StealthReadout.Text(keyboard), Does.StartWith("Move with ZQSD or arrows."));
            Assert.That(StealthReadout.Text(null), Does.StartWith("Move with WASD or arrows."));
        }
    }

    public sealed class StealthGuardTests
    {
        [Test]
        public void AGuardSweepsWhenEveryAlertIsDisabled()
        {
            using var world = new EcsWorld(nameof(AGuardSweepsWhenEveryAlertIsDisabled));
            var guard = CreateGuard(world.EntityManager, false);
            var system = world.GetOrCreateSystem<StealthGuardSystem>();

            Update(world, system, 0);
            Faces(world.EntityManager, guard, new float3(1f, 0f, 0f));
            Update(world, system, 1);
            Faces(world.EntityManager, guard, new float3(0f, 0f, 1f));
        }

        [Test]
        public void SightOverridesSweepAndHearingOnlyWhileFoundIsEnabled()
        {
            using var world = new EcsWorld(nameof(SightOverridesSweepAndHearingOnlyWhileFoundIsEnabled));
            var manager = world.EntityManager;
            var sweeping = CreateGuard(manager, false);
            var hearing = CreateGuard(manager, true);
            var player = manager.CreateEntity(typeof(StealthPlayer), typeof(LocalTransform), typeof(GiSensorFound));
            manager.SetComponentData(player, LocalTransform.FromPosition(0f, 0f, -4f));
            manager.SetComponentEnabled<GiSensorFound>(player, false);
            var system = world.GetOrCreateSystem<StealthGuardSystem>();

            Update(world, system, 0);
            Faces(manager, sweeping, new float3(1f, 0f, 0f));
            Faces(manager, hearing, new float3(-1f, 0f, 0f));

            manager.SetComponentEnabled<GiSensorFound>(player, true);
            Update(world, system, 1);
            Faces(manager, sweeping, new float3(0f, 0f, -1f));
            Faces(manager, hearing, new float3(0f, 0f, -1f));

            manager.SetComponentEnabled<GiSensorFound>(player, false);
            Update(world, system, 1);
            Faces(manager, sweeping, new float3(0f, 0f, 1f));
            Faces(manager, hearing, new float3(-1f, 0f, 0f));
        }

        private static Entity CreateGuard(EntityManager manager, bool alert)
        {
            var entity = manager.CreateEntity(typeof(StealthGuard), typeof(LocalTransform), typeof(StealthAlert));
            manager.SetComponentData(entity, LocalTransform.Identity);
            manager.SetComponentData(entity, new StealthGuard { SweepRate = 90f, Where = new float2(-4f, 0f) });
            manager.SetComponentEnabled<StealthAlert>(entity, alert);
            return entity;
        }

        private static void Update(EcsWorld world, SystemHandle system, double elapsed)
        {
            world.SetTime(new TimeData(elapsed, 1f / 60f));
            system.Update(world.Unmanaged);
            world.EntityManager.CompleteAllTrackedJobs();
        }

        private static void Faces(EntityManager manager, Entity entity, float3 direction)
        {
            var rotation = manager.GetComponentData<LocalTransform>(entity).Rotation;
            Assert.That(math.distance(math.forward(rotation), direction), Is.LessThan(1e-5f));
        }
    }
}
