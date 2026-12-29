using System.Linq;
using System.Reflection;
#if GI_SAVANNA
using BovineLabs.Savanna;
#endif
using Gi.Entities.Tests;
using Gi.Entities.Tests.Support;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using GiWorld = Gi.World;

namespace Gi.Entities.Editor.Tests
{
    public sealed class GiSaveTests
    {
        [SetUp]
        public void SetUp()
        {
            GiRuntime.CompleteAll();
            GiLiveWorlds.Reclaim();
        }

        private static int LiveSources(GiEcsFixture fixture)
        {
            fixture.Complete();
            GiWorld.Memory(fixture.Frame.World, out _, out _, out _, out _, out var live);
            return live;
        }

        [Test]
        public void SavingLoadingAndContinuingEqualsAnUninterruptedRun()
        {
            var fadesSaved = 0;
            var pulsesSaved = 0;
            var rampsSaved = 0;
            foreach (var seed in new ulong[] { 3, 8, 12, 17 })
            foreach (var split in new[] { 9, 14, 21, 29, 37, 46, 55, 67, 80 })
            {
                var scenario = GiScenarioGenerator.Create(seed, new GiScenarioOptions(130, 50, 120, 4, true, true, true, true, 3));
                using var uninterrupted = new GiEcsExecutor(scenario, "SaveUninterrupted");
                for (var t = 0; t < split; t++) uninterrupted.Step(t);

                using var loaded = new GiEcsExecutor(scenario, "SaveLoaded");
                loaded.AdoptFrom(uninterrupted);
                var holder = loaded.Fixture.Manager.GetBuffer<GiSavedPulse>(GiSave.Holder(loaded.Fixture.Manager));
                pulsesSaved += holder.Length;
                using (var schedules = loaded.Fixture.Manager.CreateEntityQuery(ComponentType.ReadOnly<GiSavedSource>()))
                {
                    using var saved = schedules.ToComponentDataArray<GiSavedSource>(Allocator.Temp);
                    rampsSaved += saved.Length;
                    foreach (var schedule in saved)
                        if (schedule.FadeTicks > 0)
                            fadesSaved++;
                }

                var aliveBefore = LiveSources(uninterrupted.Fixture);
                for (var t = split; t < scenario.Ticks.Length; t++)
                {
                    var expected = uninterrupted.Step(t);
                    var actual = loaded.Step(t);
                    Assert.That(actual, Is.EqualTo(expected), "seed " + seed + " split " + split + " tick " + t);
                    if (t == split) Assert.That(LiveSources(loaded.Fixture), Is.EqualTo(LiveSources(uninterrupted.Fixture)), "seed " + seed + " split " + split);
                }

                Assert.That(aliveBefore, Is.GreaterThan(0));
            }

            Assert.That(pulsesSaved, Is.GreaterThan(5), "pulses in flight when saved");
            Assert.That(rampsSaved, Is.GreaterThan(10), "ramped emitters when saved");
            Assert.That(fadesSaved, Is.GreaterThan(3), "ramps in flight when saved");
        }

        [Test]
        public void PulsesComeBackWithTheirRemainingTicks()
        {
            var scenario = GiScenarioGenerator.Create(5, new GiScenarioOptions(60, 20, 40, 2, true, false, true, true, 2));
            using var live = new GiEcsExecutor(scenario, "PulseLive");
            for (var t = 0; t < 30; t++) live.Step(t);

            using var loaded = new GiEcsExecutor(scenario, "PulseLoaded");
            loaded.AdoptFrom(live);
            var saved = loaded.Fixture.Manager.GetBuffer<GiSavedPulse>(GiSave.Holder(loaded.Fixture.Manager)).ToNativeArray(Allocator.Temp);
            Assert.That(saved.Length, Is.GreaterThan(0));
            loaded.Fixture.Frame1();
            var mirror = GiSave.Entries(loaded.Fixture.Manager, loaded.Fixture.FrameEntity);
            Assert.That(mirror.Length, Is.GreaterThanOrEqualTo(saved.Length));
            var left = new System.Collections.Generic.List<int>();
            foreach (var entry in mirror)
            {
                GiWorld.TryGetSchedule(loaded.Fixture.Frame.World, entry.Id, out _, out _, out _, out _, out _, out var remaining);
                left.Add(remaining + 1);
            }

            foreach (var pulse in saved) Assert.That(left, Does.Contain(pulse.ExpireTicksLeft));
            saved.Dispose();
            for (var t = 0; t < 14; t++) loaded.Fixture.Frame1();
            Assert.That(GiSave.Entries(loaded.Fixture.Manager, loaded.Fixture.FrameEntity).Length, Is.LessThan(mirror.Length + 1));
        }

#if GI_SAVANNA
        [Test]
        public void TheSavedComponentsCarryTheSaveAttributeAndTheCleanupSourceDoesNot()
        {
            foreach (var type in new[]
                     {
                         typeof(GiEmitter), typeof(GiSplat), typeof(GiGainRamp), typeof(GiOriented), typeof(GiScaled), typeof(GiSavedSource),
                         typeof(GiSavedPulse), typeof(GiSaveHolder),
                     })
                Assert.That(type.GetCustomAttribute<SaveAttribute>(), Is.Not.Null, type.Name);
            Assert.That(typeof(GiSource).GetCustomAttribute<SaveAttribute>(), Is.Null);
            Assert.That(typeof(GiFault).GetCustomAttribute<SaveAttribute>(), Is.Null);
        }
#endif

        [Test]
        public void PrepareAndReleaseLeaveTheLiveRunUntouched()
        {
            var scenario = GiScenarioGenerator.Create(6, new GiScenarioOptions(50, 30, 60, 2, true, true, true, true, 2));
            using var reference = new GiEcsExecutor(scenario, "PrepareReference");
            using var prepared = new GiEcsExecutor(scenario, "PrepareLive");
            for (var t = 0; t < 25; t++)
            {
                reference.Step(t);
                prepared.Step(t);
            }

            Assert.That(GiSave.Prepare(prepared.Fixture.Manager), Is.GreaterThan(0));
            for (var t = 25; t < 40; t++)
                Assert.That(prepared.Step(t), Is.EqualTo(reference.Step(t)), "tick " + t);

            GiSave.Release(prepared.Fixture.Manager);
            using (var query = prepared.Fixture.Manager.CreateEntityQuery(ComponentType.ReadOnly<GiSavedSource>()))
                Assert.That(query.IsEmptyIgnoreFilter, Is.True);
            Assert.That(prepared.Fixture.Manager.GetBuffer<GiSavedPulse>(GiSave.Holder(prepared.Fixture.Manager)).Length, Is.EqualTo(0));
            for (var t = 40; t < 50; t++)
                Assert.That(prepared.Step(t), Is.EqualTo(reference.Step(t)), "tick " + t);
        }

        private static void RestoreEmptyClock(GiEcsFixture fixture, int tick)
        {
            fixture.Complete();
            Assert.That(LiveSources(fixture), Is.EqualTo(0));
            Assert.That(GiSave.Entries(fixture.Manager, fixture.FrameEntity), Is.Empty);
            using (var query = fixture.Manager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<GiSource>() },
                Options = EntityQueryOptions.IncludeDisabledEntities | EntityQueryOptions.IncludePrefab,
            }))
                Assert.That(query.IsEmptyIgnoreFilter, Is.True);

            var oldFrame = fixture.Frame;
            int coreSize = GiWorld.SnapshotSize(oldFrame.World);
            using var image = new NativeList<byte>(1 << 16, Allocator.Persistent);
            Assert.That(GiWorldSnapshot.Capture(fixture.Manager, image), Is.True);
            var bytes = image.AsArray();
            int core = bytes.Length - coreSize;
            Assert.That(coreSize, Is.GreaterThanOrEqualTo(32));
            Assert.That(core, Is.GreaterThan(0));
            Assert.That(bytes[core], Is.EqualTo(0x47));
            Assert.That(bytes[core + 1], Is.EqualTo(0x49));
            Assert.That(bytes[core + 2], Is.EqualTo(0x53));
            Assert.That(bytes[core + 3], Is.EqualTo(0x4E));
            int version = bytes[core + 4] | bytes[core + 5] << 8;
            Assert.That(version, Is.InRange(4, 7));
            int capturedTick = bytes[core + 8] | bytes[core + 9] << 8 | bytes[core + 10] << 16 | bytes[core + 11] << 24;
            Assert.That(capturedTick, Is.EqualTo(oldFrame.Tick));
            for (int i = 0; i < 4; i++)
                bytes[core + 8 + i] = unchecked((byte)((uint)tick >> (8 * i)));

            Assert.That(GiWorldSnapshot.Restore(fixture.Manager, image), Is.True);
            Assert.That(fixture.Frame.Tick, Is.EqualTo(tick));
            Assert.That(GiWorld.Tick(fixture.Frame.World), Is.EqualTo(tick));
            Assert.That(LiveSources(fixture), Is.EqualTo(0));
        }

        [TestCase(100, 1)]
        [TestCase(int.MaxValue - 1, 1)]
        [TestCase(int.MaxValue - 1, 64)]
        [TestCase(int.MaxValue - 1, 65)]
        [TestCase(int.MaxValue, 65)]
        public void PulsesSaveAndExpireAcrossSignedTickRollover(int start, int count)
        {
            using var live = new GiEcsFixture("PulseWrapLive");
            live.SetStandardProfile();
            live.Frame1();
            RestoreEmptyClock(live, start);
            using (var query = live.Manager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadWrite<GiPulseSingleton>() },
                Options = EntityQueryOptions.IncludeSystems,
            }))
            {
                var writer = query.GetSingleton<GiPulseSingleton>().CreateWriter();
                for (int i = 0; i < count; i++)
                    writer.Enqueue(new GiPulse
                    {
                        Layer = new GiLayerKey(0),
                        Stamp = new GiStampKey(0),
                        X = 10f + i % 12,
                        Y = 12f + i / 12,
                        Scale = 1f,
                        Gain = 3,
                        Ticks = 4,
                        FadeOut = (i & 1) == 0,
                    });
            }

            live.Frame1();
            Assert.That(live.Frame.Tick, Is.EqualTo(unchecked(start + 1)));
            Assert.That(LiveSources(live), Is.EqualTo(count), "the core still owns every pulse");
            Assert.That(GiSave.Prepare(live.Manager), Is.EqualTo(count), "every currently live pulse is saved");
            var saved = live.Manager.GetBuffer<GiSavedPulse>(GiSave.Holder(live.Manager));
            Assert.That(saved.Length, Is.EqualTo(count));
            for (int i = 0; i < saved.Length; i++)
                Assert.That(saved[i].ExpireTicksLeft, Is.EqualTo(3));

            var entries = GiSave.Entries(live.Manager, live.FrameEntity);
            Assert.That(entries.Length, Is.EqualTo(count), "reconcile did not discard live pulse ownership");
            foreach (var entry in entries)
            {
                Assert.That(entry.EndTick, Is.EqualTo(unchecked(start + 4)));
                Assert.That(GiWorld.TryGetSchedule(live.Frame.World, entry.Id, out _, out _, out _, out _, out _, out var remaining), Is.True);
                Assert.That(remaining, Is.EqualTo(3));
            }

            using var loaded = new GiEcsFixture("PulseWrapLoaded");
            loaded.SetStandardProfile();
            loaded.Frame1();
            loaded.Complete();
            var destination = loaded.Manager.GetBuffer<GiSavedPulse>(GiSave.Holder(loaded.Manager));
            for (int i = 0; i < saved.Length; i++)
                destination.Add(saved[i]);
            GiSave.Release(live.Manager);

            for (int elapsed = 2; elapsed <= 4; elapsed++)
            {
                live.Frame1();
                loaded.Frame1();
                Assert.That(live.Frame.Tick, Is.EqualTo(unchecked(start + elapsed)));
                int expected = elapsed < 4 ? count : 0;
                Assert.That(LiveSources(live), Is.EqualTo(expected));
                Assert.That(LiveSources(loaded), Is.EqualTo(expected));

                Assert.That(live.Frame.Tables.TryGrid(0, out var liveGrid), Is.True);
                Assert.That(loaded.Frame.Tables.TryGrid(0, out var loadedGrid), Is.True);
                Assert.That(live.Frame.Tables.TryLayer(new GiLayerKey(0), out var liveLayer), Is.True);
                Assert.That(loaded.Frame.Tables.TryLayer(new GiLayerKey(0), out var loadedLayer), Is.True);
                Assert.That(GiWorld.LayerHash(loaded.Frame.World, loadedGrid, loadedLayer),
                    Is.EqualTo(GiWorld.LayerHash(live.Frame.World, liveGrid, liveLayer)), "remaining pulse influence");
                Assert.That(GiSave.Prepare(live.Manager), Is.EqualTo(expected));
                Assert.That(GiSave.Prepare(loaded.Manager), Is.EqualTo(expected));
                var liveSaved = live.Manager.GetBuffer<GiSavedPulse>(GiSave.Holder(live.Manager));
                var loadedSaved = loaded.Manager.GetBuffer<GiSavedPulse>(GiSave.Holder(loaded.Manager));
                Assert.That(liveSaved.Length, Is.EqualTo(expected));
                Assert.That(loadedSaved.Length, Is.EqualTo(expected));
                for (int i = 0; i < expected; i++)
                {
                    Assert.That(liveSaved[i].ExpireTicksLeft, Is.EqualTo(4 - elapsed));
                    Assert.That(loadedSaved[i].ExpireTicksLeft, Is.EqualTo(4 - elapsed));
                }
                GiSave.Release(live.Manager);
                GiSave.Release(loaded.Manager);
            }
        }

        [Test]
        public void TheMirrorStaysSmallUnderConstantPulsing()
        {
            using var fixture = new GiEcsFixture("PulseMirror");
            fixture.SetStandardProfile();
            fixture.Frame1();
            var singleton = fixture.Manager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadWrite<GiPulseSingleton>() },
                Options = EntityQueryOptions.IncludeSystems,
            }).GetSingleton<GiPulseSingleton>();
            var peak = 0;
            for (var t = 0; t < 400; t++)
            {
                var writer = singleton.CreateWriter();
                for (var i = 0; i < 6; i++)
                    writer.Enqueue(new GiPulse
                    {
                        Layer = new GiLayerKey(0),
                        Stamp = new GiStampKey((byte)(i % 3)),
                        X = 10 + (t + i * 7) % 40,
                        Y = 12 + (t * 3 + i) % 40,
                        Scale = 1f,
                        Gain = 3,
                        Ticks = (ushort)(2 + i),
                    });
                fixture.Frame1();
                peak = System.Math.Max(peak, GiSave.Entries(fixture.Manager, fixture.FrameEntity).Length);
            }

            Assert.That(peak, Is.LessThan(2 * GiPulseMirror.PruneAbove + 12));
        }
    }
}
