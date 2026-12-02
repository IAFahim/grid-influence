using System.Collections.Generic;
using Gi.Entities.Tests.Support;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.TestTools;
using GiWorld = Gi.World;

namespace Gi.Entities.Tests
{
    [DisableAutoCreation]
    public partial struct GiJobPulseProducerSystem : ISystem
    {
        private EntityQuery _pulses;

        public void OnCreate(ref SystemState state)
        {
            _pulses = state.GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadWrite<GiPulseSingleton>() },
                Options = EntityQueryOptions.IncludeSystems,
            });
        }

        public void OnUpdate(ref SystemState state)
        {
            var writer = _pulses.GetSingleton<GiPulseSingleton>().CreateWriter();
            state.Dependency = new EnqueuePulseJob { Writer = writer }.Schedule(state.Dependency);
        }

        private struct EnqueuePulseJob : IJob
        {
            public NativeQueue<GiPulse>.ParallelWriter Writer;

            public void Execute()
            {
                Writer.Enqueue(new GiPulse { Layer = new GiLayerKey(0), Stamp = new GiStampKey(0), X = 30f, Y = 30f, Scale = 1f, Gain = 8, Ticks = 4 });
            }
        }
    }

    public sealed class GiReconcileAdversarialTests
    {
        [SetUp]
        public void SetUp()
        {
            GiRuntime.CompleteAll();
            GiOrphans.Reclaim(GiRuntime.Stamps);
        }

        private static int LiveSources(GiEcsFixture fixture)
        {
            fixture.Complete();
            GiWorld.Memory(fixture.Frame.World, out _, out _, out _, out _, out var live);
            return live;
        }

        private static ulong LayerHash(GiEcsFixture fixture, int layer)
        {
            fixture.Complete();
            var frame = fixture.Frame;
            frame.Tables.TryLayer(new GiLayerKey((byte)layer), out var id);
            return GiFieldHash.OfLayer(frame.World, id);
        }

        [Test]
        public void AnEntityDisabledInTheFrameOfARebuildDoesNotRemoveAnotherEntitysNewSource()
        {
            using var fixture = new GiEcsFixture("DisabledDuringRebuild");
            fixture.SetStandardProfile();
            var disabledLater = fixture.CreateEmitter(0, 0, 6, 20f, 20f);
            var survivor = fixture.CreateEmitter(0, 1, 6, 40f, 40f);
            fixture.Tick();
            fixture.Complete();
            var staleId = fixture.Manager.GetComponentData<GiSource>(disabledLater).Id;

            var changed = GiScenarioProfile.Standard().ToSpec();
            changed.Grids[1].Power = 8;
            fixture.Manager.AddComponent<Disabled>(disabledLater);
            fixture.SetProfile(changed);
            fixture.Tick();
            fixture.Complete();

            var frame = fixture.Frame;
            Assert.That(frame.Generation, Is.EqualTo(2u));
            var survivorSource = fixture.Manager.GetComponentData<GiSource>(survivor);
            Assert.That(survivorSource.Placed, Is.True);
            Assert.That(GiWorld.TryGetSourceSpec(frame.World, survivorSource.Id, out _), Is.True,
                $"survivor holds {survivorSource.Id.Slot}/{survivorSource.Id.Generation} but Gi has no such source; the disabled entity kept the pre-rebuild id {staleId.Slot}/{staleId.Generation}");

            fixture.Tick(3);
            using var reference = new GiEcsFixture("DisabledDuringRebuildReference");
            reference.SetProfile(changed);
            reference.CreateEmitter(0, 1, 6, 40f, 40f);
            reference.Tick(4);
            Assert.That(LiveSources(fixture), Is.EqualTo(LiveSources(reference)), "live sources");
            for (var layer = 0; layer < 6; layer++) Assert.That(LayerHash(fixture, layer), Is.EqualTo(LayerHash(reference, layer)), "layer " + layer);
        }

        [Test]
        public void PulsesEnqueuedFromAJobBeforeTheGiGroupAreDrainedWithoutAJobSafetyError()
        {
            using var fixture = new GiEcsFixture("JobPulses");
            fixture.SetStandardProfile();
            fixture.CreateEmitter(0, 1, 4, 10f, 10f);
            fixture.Tick(2);
            var empty = LayerHash(fixture, 0);

            var producer = fixture.World.CreateSystem<GiJobPulseProducerSystem>();
            fixture.FixedStep.AddSystemToUpdateList(producer);
            fixture.FixedStep.SortSystems();

            var errors = new List<string>();
            void Capture(string message, string stack, LogType type)
            {
                if (type == LogType.Exception || type == LogType.Error) errors.Add(message);
            }

            var ignored = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            Application.logMessageReceived += Capture;
            try
            {
                fixture.Tick();
                fixture.Complete();
            }
            finally
            {
                Application.logMessageReceived -= Capture;
                LogAssert.ignoreFailingMessages = ignored;
            }

            Assert.That(errors, Is.Empty, string.Join("\n", errors));
            Assert.That(LayerHash(fixture, 0), Is.Not.EqualTo(empty), "the pulse never reached layer 0");
        }

        [Test]
        public void APulseWithZeroTicksDoesNotStayInGiForever()
        {
            using var fixture = new GiEcsFixture("ZeroTickPulses");
            fixture.SetStandardProfile();
            fixture.Tick();
            var empty = LayerHash(fixture, 0);
            using (var query = fixture.Manager.CreateEntityQuery(new EntityQueryDesc
                   {
                       All = new[] { ComponentType.ReadWrite<GiPulseSingleton>() },
                       Options = EntityQueryOptions.IncludeSystems,
                   }))
            {
                var writer = query.GetSingleton<GiPulseSingleton>().CreateWriter();
                writer.Enqueue(new GiPulse { Layer = new GiLayerKey(0), Stamp = new GiStampKey(0), X = 30f, Y = 30f, Scale = 1f, Gain = 8 });
                writer.Enqueue(new GiPulse { Layer = new GiLayerKey(0), Stamp = new GiStampKey(1), X = 20f, Y = 20f, Scale = 1f, Gain = 8, FadeOut = true });
            }

            fixture.Tick(30);
            Assert.That(LiveSources(fixture), Is.EqualTo(0), "live Gi sources thirty ticks after two pulses with Ticks = 0; no entity owns them");
            Assert.That(LayerHash(fixture, 0), Is.EqualTo(empty), "layer 0 thirty ticks after a pulse with Ticks = 0");
        }
    }
}
