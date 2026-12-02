using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using NUnit.Framework;
using Unity.Burst;
using Unity.Jobs;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace Gi.Entities.Tests
{
    [NoAutoStaticsCleanup]
    public static class GiMisorderedReaderGate
    {
        public static int Held;
        public static int Release;
    }

    public sealed class GiGuardUnderBurstTests
    {
        private struct MisorderedReaderJob : IJob
        {
            public byte World;
            public int Tag;

            public void Execute()
            {
                GiGuard.Begin(World, Tag, false);
                Volatile.Write(ref GiMisorderedReaderGate.Held, 1);
                var timer = Stopwatch.StartNew();
                while (Volatile.Read(ref GiMisorderedReaderGate.Release) == 0 && timer.ElapsedMilliseconds < 10000) Thread.SpinWait(200);
                GiGuard.End(World, false);
            }
        }

        [SetUp]
        public void SetUp()
        {
#if !ENABLE_UNITY_COLLECTIONS_CHECKS
            Assert.Ignore("GiGuard runs only in checked builds, where ENABLE_UNITY_COLLECTIONS_CHECKS is defined");
#endif
            GiRuntime.CompleteAll();
            GiOrphans.Reclaim(GiRuntime.Stamps);
        }

        private static string OverlapThreeTicks(string name, out int violations)
        {
            using var fixture = new GiEcsFixture(name);
            fixture.SetStandardProfile();
            fixture.CreateEmitter(0, 0, 4, 20f, 20f);
            fixture.Tick();
            fixture.Complete();

            var before = GiGuard.Violations;
            Volatile.Write(ref GiMisorderedReaderGate.Held, 0);
            Volatile.Write(ref GiMisorderedReaderGate.Release, 0);
            var reader = new MisorderedReaderJob { World = fixture.Frame.World, Tag = GiGuard.Register("GiMisorderedReader") }.Schedule();
            JobHandle.ScheduleBatchedJobs();
            var wait = Stopwatch.StartNew();
            while (Volatile.Read(ref GiMisorderedReaderGate.Held) == 0 && wait.ElapsedMilliseconds < 5000) Thread.SpinWait(200);
            var held = Volatile.Read(ref GiMisorderedReaderGate.Held);

            var guardLog = new List<string>();
            void Capture(string message, string stack, LogType type)
            {
                if (type == LogType.Error && message.StartsWith("Gi guard")) guardLog.Add(message);
            }

            var ignored = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            Application.logMessageReceived += Capture;
            try
            {
                fixture.Tick(3);
                fixture.Complete();
            }
            finally
            {
                Application.logMessageReceived -= Capture;
                LogAssert.ignoreFailingMessages = ignored;
            }

            violations = GiGuard.Violations - before;
            var withoutBurst = fixture.Frame.ProcessRunsWithoutBurst;
            Volatile.Write(ref GiMisorderedReaderGate.Release, 1);
            reader.Complete();
            GiGuard.TryTake(out _);
            Assert.That(held, Is.EqualTo(1), "the reader never started");
            return $"three ticks of Gi writers ran while a reader held the guard on world {fixture.Frame.World}; Burst enabled {BurstCompiler.IsEnabled}, ProcessRunsWithoutBurst {withoutBurst}; guard log: [{string.Join(" | ", guardLog)}]";
        }

        [Test]
        public void AReaderThatOverlapsGiOwnWritersTripsTheGuard()
        {
            var report = OverlapThreeTicks("GuardUnderBurst", out var violations);
            Assert.That(violations, Is.GreaterThan(0), report);
        }

        [Test]
        public void WithBurstOffTheSameOverlapTripsTheGuard()
        {
            var enabled = BurstCompiler.Options.EnableBurstCompilation;
            BurstCompiler.Options.EnableBurstCompilation = false;
            string report;
            int violations;
            try
            {
                report = OverlapThreeTicks("GuardWithoutBurst", out violations);
            }
            finally
            {
                BurstCompiler.Options.EnableBurstCompilation = enabled;
            }

            Assert.That(violations, Is.GreaterThan(0), report);
        }
    }
}
