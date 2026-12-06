using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace Gi.Entities.Samples.Stealth.Tests
{
    public sealed class StealthInputTests : InputTestFixture
    {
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
}
