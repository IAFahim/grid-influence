using Gi.Entities.Tests.Support;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using GiWorld = Gi.World;

namespace Gi.Entities.Tests
{
    public sealed class GiSaveAdversarialTests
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

        private static int PulsesInFlight(GiEcsFixture fixture)
        {
            fixture.Complete();
            var tick = fixture.Frame.Tick;
            var live = 0;
            foreach (var entry in GiSave.Entries(fixture.Manager, fixture.FrameEntity))
                if (entry.EndTick > tick)
                    live++;
            return live;
        }

        [Test]
        public void RestoringASnapshotWhoseEmitterWasDestroyedLeavesNoOwnerlessSourceInGi()
        {
            using var fixture = new GiEcsFixture("SnapshotDestroyedOwner");
            fixture.SetStandardProfile();
            var destroyed = fixture.CreateEmitter(0, 0, 6, 20f, 20f);
            fixture.CreateEmitter(0, 1, 6, 40f, 40f);
            fixture.Tick(2);

            using var snapshot = new NativeList<byte>(1 << 16, Allocator.Persistent);
            fixture.Complete();
            Assert.That(GiWorldSnapshot.Capture(fixture.Manager, snapshot), Is.True);

            fixture.Manager.DestroyEntity(destroyed);
            fixture.Tick(2);
            fixture.Complete();
            Assert.That(fixture.Manager.Exists(destroyed), Is.False);
            Assert.That(LiveSources(fixture), Is.EqualTo(1));

            Assert.That(GiWorldSnapshot.Restore(fixture.Manager, snapshot), Is.True);
            fixture.Tick(3);

            using var reference = new GiEcsFixture("SnapshotDestroyedOwnerReference");
            reference.SetStandardProfile();
            reference.CreateEmitter(0, 1, 6, 40f, 40f);
            reference.Tick(2);
            Assert.That(LiveSources(fixture), Is.EqualTo(1), "live Gi sources after restore; only one emitter entity exists");
            Assert.That(LayerHash(fixture, 0), Is.EqualTo(LayerHash(reference, 0)), "layer 0 against a world holding only the surviving emitter");
        }

        [Test]
        public void SavedPulsesLoadedIntoARunningWorldAreNotReplayedAtTheNextRebuild()
        {
            using var fixture = new GiEcsFixture("SaveIntoRunningWorld");
            fixture.SetStandardProfile();
            fixture.CreateEmitter(1, 0, 4, 20f, 20f);
            fixture.Tick(2);
            fixture.Complete();
            using (var query = fixture.Manager.CreateEntityQuery(new EntityQueryDesc
                   {
                       All = new[] { ComponentType.ReadWrite<GiPulseSingleton>() },
                       Options = EntityQueryOptions.IncludeSystems,
                   }))
                query.GetSingleton<GiPulseSingleton>().CreateWriter()
                    .Enqueue(new GiPulse { Layer = new GiLayerKey(0), Stamp = new GiStampKey(2), X = 40f, Y = 40f, Scale = 1f, Gain = 7, Ticks = 8 });
            fixture.Tick();

            Assert.That(GiSave.Prepare(fixture.Manager), Is.GreaterThan(0));
            var holder = GiSave.Holder(fixture.Manager);
            var saved = fixture.Manager.GetBuffer<GiSavedPulse>(holder).ToNativeArray(Allocator.Temp);
            GiSave.Release(fixture.Manager);
            Assert.That(saved.Length, Is.EqualTo(1));

            fixture.Manager.GetBuffer<GiSavedPulse>(holder).CopyFrom(saved);
            saved.Dispose();
            fixture.Tick(20);
            fixture.Complete();
            var leftInHolder = fixture.Manager.GetBuffer<GiSavedPulse>(holder).Length;
            Assert.That(PulsesInFlight(fixture), Is.EqualTo(0), "no pulse is in flight twenty ticks after the load");

            var changed = GiScenarioProfile.Standard().ToSpec();
            changed.Grids[1].Power = 8;
            fixture.SetProfile(changed);
            fixture.Tick();
            fixture.Complete();

            Assert.That(PulsesInFlight(fixture), Is.EqualTo(0),
                $"pulses in flight after a profile rebuild twenty ticks after the load; the holder still had {leftInHolder} saved pulse(s) before the rebuild");
            Assert.That(LiveSources(fixture), Is.EqualTo(1), "live Gi sources after the rebuild; only the emitter should be placed");
        }

        [Test]
        public void AProfileRebuildAfterASnapshotRestoreStillChangesTheGeneration()
        {
            using var fixture = new GiEcsFixture("SnapshotThenRebuild");
            fixture.SetStandardProfile();
            fixture.CreateEmitter(0, 0, 6, 20f, 20f);
            fixture.Tick(2);

            using var snapshot = new NativeList<byte>(1 << 16, Allocator.Persistent);
            fixture.Complete();
            Assert.That(GiWorldSnapshot.Capture(fixture.Manager, snapshot), Is.True);
            Assert.That(GiWorldSnapshot.Restore(fixture.Manager, snapshot), Is.True);
            fixture.Tick();
            fixture.Complete();
            var restored = fixture.Frame;

            var changed = GiScenarioProfile.Standard().ToSpec();
            changed.Grids[1].Power = 8;
            fixture.SetProfile(changed);
            fixture.Tick();
            fixture.Complete();
            var rebuilt = fixture.Frame;

            Assert.That(rebuilt.ProfileHash, Is.Not.EqualTo(restored.ProfileHash));
            Assert.That(rebuilt.Generation, Is.Not.EqualTo(restored.Generation),
                $"Gi world {restored.World} (generation {restored.Generation}) was replaced by world {rebuilt.World} (generation {rebuilt.Generation})");
        }
    }
}
