using System.Collections.Generic;
using System.IO;
using Gi.Entities.Presentation;
using Gi.Entities.Tests;
using Gi.Entities.Tests.Support;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using GiWorld = Gi.World;

namespace Gi.Entities.Editor.Tests
{
    public sealed class GiRecorderTests
    {
        private bool _record;
        private int _ticks;
        private int _keyframe;

        [SetUp]
        public void SetUp()
        {
            GiRuntime.CompleteAll();
            GiLiveWorlds.Reclaim();
            _record = GiDebugConfig.Record.Data;
            _ticks = GiDebugConfig.RecordTicks.Data;
            _keyframe = GiDebugConfig.RecordKeyframe.Data;
        }

        [TearDown]
        public void TearDown()
        {
            GiDebugConfig.Record.Data = _record;
            GiDebugConfig.RecordTicks.Data = _ticks;
            GiDebugConfig.RecordKeyframe.Data = _keyframe;
        }

        private static GiEcsFixture Fixture(string name, int emitters = 30)
        {
            var fixture = new GiEcsFixture(name);
            fixture.SetStandardProfile();
            fixture.AddInspector();
            for (var i = 0; i < emitters; i++)
                fixture.CreateEmitter((byte)(i % 2), (byte)(i % 6), (sbyte)(3 + i % 5), 8f + i * 7 % 48, 8f + i * 11 % 48);
            return fixture;
        }

        private static GiRecorder Recorder(GiEcsFixture fixture)
        {
            fixture.Complete();
            return GiRecorderGate.Find(fixture.Frame.World);
        }

        [Test]
        public void TheConfigVarStartsAndStopsRecordingAndTheRecordingIsKept()
        {
            using var fixture = Fixture("RecordSwitch");
            fixture.Frame1();
            Assert.That(GiRecorderGate.Enabled, Is.False);
            Assert.That(Recorder(fixture), Is.Null);

            GiDebugConfig.RecordTicks.Data = 50;
            GiDebugConfig.RecordKeyframe.Data = 10;
            GiDebugConfig.Record.Data = true;
            for (var i = 0; i < 40; i++) fixture.Frame1();
            var world = fixture.Frame.World;
            Assert.That(GiRecorderGate.IsRecording(world), Is.True);
            var recorder = Recorder(fixture);
            Assert.That(recorder.Count, Is.EqualTo(39).Or.EqualTo(40));
            Assert.That(recorder.LiveSources, Is.EqualTo(30));

            GiDebugConfig.Record.Data = false;
            fixture.Frame1();
            Assert.That(GiRecorderGate.IsRecording(world), Is.False);
            Assert.That(GiRecorderGate.Find(world), Is.SameAs(recorder));
            Assert.That(GiRecorderGate.Enabled, Is.False);
            var kept = recorder.Count;
            for (var i = 0; i < 5; i++) fixture.Frame1();
            Assert.That(recorder.Count, Is.EqualTo(kept));
        }

        [Test]
        public void ReplayingTenThousandEcsTicksReproducesEveryLiveHash()
        {
            var scenario = GiScenarioGenerator.Create(77, new GiScenarioOptions(10000, 120, 240, 6, true, true, true, true, 5));
            GiDebugConfig.RecordTicks.Data = 10000;
            GiDebugConfig.RecordKeyframe.Data = 1000;
            GiDebugConfig.Record.Data = true;
            using var executor = new GiEcsExecutor(scenario, "RecordTenThousand");
            var live = new Dictionary<int, ulong[]>();
            for (var t = 0; t < scenario.Ticks.Length; t++)
            {
                var hashes = executor.Step(t);
                if (t % 499 == 0 || t == scenario.Ticks.Length - 1) live[t + 1] = hashes;
            }

            var world = executor.Fixture.Frame.World;
            var recorder = GiRecorderGate.Find(world);
            Assert.That(recorder, Is.Not.Null);
            Assert.That(recorder.Count, Is.EqualTo(10000));
            Assert.That(recorder.TryPlan(0, 10000, out var keyframe, out var ticks), Is.True);
            Assert.That(ticks.Count, Is.EqualTo(10000));
            Assert.That(GiReplay.TryCreate(recorder.Profile, out var replay, out _), Is.True);
            using (replay)
            {
                Assert.That(replay.Restore(keyframe), Is.True);
                foreach (var tick in ticks)
                {
                    Assert.That(replay.Step(tick), Is.True, "tick " + tick.Tick);
                    if (!live.TryGetValue(tick.Tick, out var expected)) continue;

                    for (var l = 0; l < expected.Length; l++)
                    {
                        replay.Tables.TryLayer(new GiLayerKey((byte)l), out var id);
                        Assert.That(GiFieldHash.OfLayer(replay.World, id), Is.EqualTo(expected[l]), "tick " + tick.Tick + " layer " + l);
                    }
                }

                Assert.That(replay.Status, Is.EqualTo(GiReplayStatus.Matching));
            }
        }

        [TestCase("Restore")]
        [TestCase("Step")]
        [TestCase("RetainedRefreshAndTick")]
        public void DisposedReplayCannotTouchAReusedWorldOrLiveNeighbors(string operation)
        {
            var profile = new GiProfileSpec
            {
                Grids = new[] { new GiGridSpec { Power = 5, Size = 32f } },
                Layers = new[] { new GiLayerSpec { Kind = GiLayerKind.Persistent } },
                Stamps = new[] { new GiStampSpec { Shape = GiStampShape.Box, Width = 3, Height = 3, Value = 7 } }
            };
            GiDebugConfig.RecordTicks.Data = 16;
            GiDebugConfig.RecordKeyframe.Data = 8;
            GiDebugConfig.Record.Data = true;
            using var fixture = new GiEcsFixture("DisposedReplay-" + operation);
            fixture.SetProfile(profile);
            for (var i = 0; i < 4; i++) fixture.Frame1();

            var recorder = Recorder(fixture);
            Assert.That(recorder, Is.Not.Null);
            var liveWorld = fixture.Frame.World;
            Assert.That(GiRecorderGate.IsRecording(liveWorld), Is.True);
            Assert.That(recorder.TryWindow(out var first, out var last), Is.True);
            Assert.That(last, Is.GreaterThan(first));
            Assert.That(recorder.TryPlan(first, last, out var keyframe, out var ticks), Is.True);
            Assert.That(keyframe.Sources, Is.Empty);
            Assert.That(keyframe.Hashes.Length, Is.EqualTo(1));
            Assert.That(ticks, Is.Not.Empty);
            var record = ticks[0];
            Assert.That(record.CommandCount, Is.Zero);
            Assert.That(record.SyncTotal, Is.Zero);
            Assert.That(record.SplatTotal, Is.Zero);
            Assert.That(record.Hashes.Length, Is.EqualTo(1));

            var emitter = fixture.CreateEmitter(0, 0, 3, 16.5f, 16.5f);
            var sibling = fixture.CreateEmitter(0, 0, 4, 20.5f, 20.5f);
            for (var i = 0; i < 3; i++) fixture.Frame1();
            fixture.Complete();
            var liveSource = fixture.Manager.GetComponentData<GiSource>(emitter);
            var liveSibling = fixture.Manager.GetComponentData<GiSource>(sibling);
            Assert.That(liveSource.Placed && liveSibling.Placed, Is.True);
            Assert.That(fixture.Frame.Tables.TryGrid(0, out var liveGrid), Is.True);
            Assert.That(fixture.Frame.Tables.TryLayer(new GiLayerKey(0), out var liveLayer), Is.True);
            Assert.That(GiWorld.Query(liveWorld, liveGrid, liveLayer, 16, 16), Is.GreaterThan(0));

            Assert.That(GiReplay.TryCreate(recorder.Profile, out var replay, out _), Is.True);
            using var originalOwner = replay;
            Assert.That(replay.Restore(keyframe), Is.True);
            Assert.That(replay.Step(record), Is.True);
            var retired = replay.World;
            Assert.That(retired, Is.Not.EqualTo(liveWorld));
            var retained = replay.Hashes;
            Seed(replay, 1, 8.5f, 8.5f, out var oldGrid, out var oldLayer);
            retained.Update();
            var oldTick = replay.Tick;
            Assert.That(oldTick, Is.InRange(1, 16));
            var oldTileHash = retained.Tile(0, 0, 0);
            var oldGridHash = retained.Grid(0, 0);
            var oldLayerHash = retained.Layer(0);
            Assert.That(oldTileHash, Is.Not.EqualTo(0ul));
            Assert.That(oldTileHash, Is.EqualTo(GiWorld.TileHash(retired, oldGrid, oldLayer, 0)));
            var oldReplayHash = new ulong[1];
            replay.Hash(oldReplayHash);

            Assert.That(GiReplay.TryCreate(recorder.Profile, out var other, out _), Is.True);
            using var otherOwner = other;
            var otherId = Seed(other, 5, 24.5f, 24.5f, out var otherGrid, out var otherLayer);
            Assert.That(other.World, Is.Not.EqualTo(retired).And.Not.EqualTo(liveWorld));
            Assert.That(GiWorld.Query(other.World, otherGrid, otherLayer, 24, 24), Is.GreaterThan(0));
            var otherTick = other.Tick;
            var otherRevision = GiWorld.Revision(other.World);
            var otherSnapshot = Snapshot(other.World);
            var liveTick = GiWorld.Tick(liveWorld);
            var liveRevision = GiWorld.Revision(liveWorld);
            var liveSnapshot = Snapshot(liveWorld);
            var liveCount = recorder.Count;

            replay.Dispose();
            Assert.That(GiReplay.TryCreate(recorder.Profile, out var replacement, out _), Is.True);
            using var replacementOwner = replacement;
            Assert.That(replacement.World, Is.EqualTo(retired));
            for (var i = 0; i < oldTick; i++) GiWorld.Process(replacement.World);
            var replacementId = Seed(replacement, 2, 8.5f, 8.5f, out var grid, out var layer);
            var replacementWorld = replacement.World;
            var beforeValue = GiWorld.Query(replacementWorld, grid, layer, 8, 8);
            Assert.That(beforeValue, Is.GreaterThan(0));
            Assert.That(replacement.Tick, Is.GreaterThan(oldTick));
            Assert.That(GiWorld.TileHash(replacementWorld, grid, layer, 0), Is.Not.EqualTo(oldTileHash));
            var beforeTick = replacement.Tick;
            var beforeRevision = GiWorld.Revision(replacementWorld);
            var before = Snapshot(replacementWorld);

            System.Exception error;
            System.Exception tickError = null;
            if (operation == "Restore")
                error = Capture(() => { replay.Restore(keyframe); });
            else if (operation == "Step")
                error = Capture(() => { replay.Step(record); });
            else
            {
                Assert.That(operation, Is.EqualTo("RetainedRefreshAndTick"));
                error = Capture(retained.Update);
                tickError = Capture(() => { _ = replay.Tick; });
            }

            Assert.That(Snapshot(liveWorld), Is.EqualTo(liveSnapshot));
            Assert.That(GiWorld.Tick(liveWorld), Is.EqualTo(liveTick));
            Assert.That(GiWorld.Revision(liveWorld), Is.EqualTo(liveRevision));
            Assert.That(GiWorld.TryGetSourceSpec(liveWorld, liveSource.Id, out _), Is.True);
            Assert.That(GiWorld.TryGetSourceSpec(liveWorld, liveSibling.Id, out _), Is.True);
            Assert.That(GiRecorderGate.Find(liveWorld), Is.SameAs(recorder));
            Assert.That(recorder.Count, Is.EqualTo(liveCount));

            Assert.That(Snapshot(other.World), Is.EqualTo(otherSnapshot));
            Assert.That(other.Tick, Is.EqualTo(otherTick));
            Assert.That(GiWorld.Revision(other.World), Is.EqualTo(otherRevision));
            Assert.That(GiWorld.TryGetSourceSpec(other.World, otherId, out _), Is.True);

            Assert.That(Snapshot(replacementWorld), Is.EqualTo(before));
            Assert.That(replacement.Tick, Is.EqualTo(beforeTick));
            Assert.That(GiWorld.Revision(replacementWorld), Is.EqualTo(beforeRevision));
            Assert.That(GiWorld.TryGetSourceSpec(replacementWorld, replacementId, out _), Is.True);
            Assert.That(GiWorld.Query(replacementWorld, grid, layer, 8, 8), Is.EqualTo(beforeValue));
            Assert.That(replay.Hashes, Is.SameAs(retained));
            Assert.That(retained.Tile(0, 0, 0), Is.EqualTo(oldTileHash));
            Assert.That(retained.Grid(0, 0), Is.EqualTo(oldGridHash));
            Assert.That(retained.Layer(0), Is.EqualTo(oldLayerHash));
            var readReplayHash = new ulong[1];
            replay.Hash(readReplayHash);
            Assert.That(readReplayHash, Is.EqualTo(oldReplayHash));

            if (operation == "RetainedRefreshAndTick")
            {
                Assert.That(error, Is.TypeOf<System.ObjectDisposedException>());
                Assert.That(((System.ObjectDisposedException)error).ObjectName, Is.EqualTo(nameof(GiTileHashes)));
                Assert.That(tickError, Is.TypeOf<System.ObjectDisposedException>());
                Assert.That(((System.ObjectDisposedException)tickError).ObjectName, Is.EqualTo(nameof(GiReplay)));
            }
            else
            {
                Assert.That(error, Is.TypeOf<System.ObjectDisposedException>());
                Assert.That(((System.ObjectDisposedException)error).ObjectName, Is.EqualTo(nameof(GiReplay)));
            }

            replay.Dispose();
            Assert.That(Snapshot(replacementWorld), Is.EqualTo(before));
            Assert.That(GiWorld.TryGetSourceSpec(replacementWorld, replacementId, out _), Is.True);
            other.Hashes.Update();
            Assert.That(other.Hashes.Tile(0, 0, 0), Is.EqualTo(GiWorld.TileHash(other.World, otherGrid, otherLayer, 0)));
            fixture.Frame1();
            fixture.Complete();
            Assert.That(GiWorld.Tick(liveWorld), Is.GreaterThan(liveTick));
            Assert.That(GiRecorderGate.Find(liveWorld), Is.SameAs(recorder));
            Assert.That(recorder.Count, Is.GreaterThan(liveCount));
            Assert.That(fixture.Manager.GetComponentData<GiSource>(emitter).Id, Is.EqualTo(liveSource.Id));
            Assert.That(fixture.Manager.GetComponentData<GiSource>(sibling).Id, Is.EqualTo(liveSibling.Id));
        }

        private static GiWorld.SourceId Seed(GiReplay replay, sbyte gain, float x, float y, out byte grid, out byte layer)
        {
            var tables = replay.Tables;
            Assert.That(tables.TryGrid(0, out grid), Is.True);
            Assert.That(tables.TryLayer(new GiLayerKey(0), out layer), Is.True);
            Assert.That(tables.TryStamp(new GiStampKey(0), out var stamp), Is.True);
            var source = GiWorld.Place(replay.World, layer, x, y, stamp, gain);
            Assert.That(source.Generation, Is.Not.EqualTo(0u));
            GiWorld.Process(replay.World);
            return source;
        }

        private static byte[] Snapshot(byte world)
        {
            var bytes = new byte[GiWorld.SnapshotSize(world)];
            Assert.That(bytes.Length, Is.GreaterThan(0));
            Assert.That(GiWorld.TrySnapshot(world, bytes, out var written), Is.True);
            Assert.That(written, Is.EqualTo(bytes.Length));
            return bytes;
        }

        private static System.Exception Capture(System.Action action)
        {
            try
            {
                action();
                return null;
            }
            catch (System.Exception error)
            {
                return error;
            }
        }

        [Test]
        public void CompareWithLiveBeforeAnythingWasRecordedReturnsZero()
        {
            using var fixture = Fixture("RecordNone");
            fixture.Frame1();
            using var model = new GiRecorderModel();
            model.Select("RecordNone");
            Assert.That(model.HasWorld, Is.True);
            Assert.That(Recorder(fixture), Is.Null);
            Assert.That(model.CompareWithLive(), Is.EqualTo(0));
            Assert.That(model.Message, Is.EqualTo("Nothing is recorded."));
        }

        [Test]
        public void TheModelScrubsComparesExportsAndSaves()
        {
            GiDebugConfig.RecordTicks.Data = 200;
            GiDebugConfig.RecordKeyframe.Data = 25;
            GiDebugConfig.Record.Data = true;
            using var fixture = Fixture("RecordModel", 40);
            for (var i = 0; i < 90; i++)
            {
                if (i % 7 == 0) fixture.CreateEmitter(0, 2, 5, 12f + i % 40, 14f + i % 30);
                fixture.Frame1();
            }

            using var model = new GiRecorderModel();
            model.Select("RecordModel");
            Assert.That(model.HasWorld && model.Recording, Is.True);
            Assert.That(model.TryStatus(out var ticks, out var first, out var last, out var bytes), Is.True);
            Assert.That(ticks, Is.GreaterThan(50));
            Assert.That(bytes, Is.GreaterThan(0));

            Assert.That(model.ReplayTo(first + 20), Is.True);
            Assert.That(model.ReplayTick, Is.EqualTo(first + 20));
            Assert.That(model.CompareWithLive(), Is.EqualTo(0));
            Assert.That(model.Replay.Status, Is.EqualTo(GiReplayStatus.Matching));
            Assert.That(model.Message, Is.EqualTo("Replay matches the recording at tick " + last + "."));

            var frame = fixture.Frame;
            frame.Tables.TryLayer(new GiLayerKey(0), out var layer);
            frame.Tables.TryStamp(new GiStampKey(0), out var stamp);
            GiWorld.Place(frame.World, layer, 40.5f, 24.5f, stamp, 9);
            fixture.Frame1();
            fixture.Frame1();
            Assert.That(model.CompareWithLive(), Is.GreaterThan(0));
            Assert.That(model.Diff, Has.Some.Matches<GiTileDiff>(d => d.Grid == 0 && d.Layer == 0 && d.Tile == 1));
            var pixels = GiRecorderWindow.Render(model.Replay, 0, 0, model.Diff, out var side);
            Assert.That(side, Is.EqualTo(64));
            Assert.That(pixels.Length, Is.EqualTo(64 * 64));

            var folder = Path.Combine(Path.GetTempPath(), "gi-recorder-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                model.TryStatus(out _, out first, out last, out _);
                var status = model.Export(folder, first, first + 30, out var path);
                Assert.That(status, Is.EqualTo(GiExportStatus.RasterStamp));
                Assert.That(path, Is.Null);

                var saved = Path.Combine(folder, "recording.girec");
                Directory.CreateDirectory(folder);
                Assert.That(model.Save(saved), Is.True);
                var original = File.ReadAllBytes(saved);
                Assert.That(model.Save(saved), Is.False);
                Assert.That(File.ReadAllBytes(saved), Is.EqualTo(original));
                Assert.That(GiRecorderModel.TryLoad(saved, out var data), Is.True);
                Assert.That(data.Ticks.Count, Is.EqualTo(ticks + 2).Or.EqualTo(ticks + 1).Or.EqualTo(ticks));
                Assert.That(GiRecorderModel.TryLoad(Path.Combine(folder, "missing.girec"), out _), Is.False);
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Test]
        public void ARangeWithoutRasterStampsExportsAGiTest()
        {
            GiDebugConfig.RecordTicks.Data = 100;
            GiDebugConfig.RecordKeyframe.Data = 20;
            var scenario = GiScenarioGenerator.Create(5, new GiScenarioOptions(60, 40, 80, 4, true, true, true, true, 3), WithoutRaster());
            GiDebugConfig.Record.Data = true;
            using var executor = new GiEcsExecutor(scenario, "RecordExport");
            executor.Fixture.AddInspector();
            for (var t = 0; t < scenario.Ticks.Length; t++) executor.Step(t);
            executor.Fixture.Frame1();

            using var model = new GiRecorderModel();
            model.Select("RecordExport");
            Assert.That(model.TryStatus(out _, out var first, out var last, out _), Is.True);
            var folder = Path.Combine(Path.GetTempPath(), "gi-recorder-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                Assert.That(model.Export(folder, first - 1, last, out _), Is.EqualTo(GiExportStatus.EmptyRange));
                Assert.That(model.Message, Is.EqualTo("Choose ticks from " + first + " to " + last + "."));
                Assert.That(model.Export(folder, first, last, out var path), Is.EqualTo(GiExportStatus.Exported));
                Assert.That(model.Message, Is.EqualTo("Exported test to " + path + "."));
                Assert.That(model.Export(folder, first, last, out var second), Is.EqualTo(GiExportStatus.Exported));
                Assert.That(second, Is.Not.EqualTo(path));
                var text = File.ReadAllText(path);
                Assert.That(text, Does.Contain("StreamRunner.TryRun(setup, setup.Commands)"));
                Assert.That(text, Does.Not.Contain("\r"));
                Assert.That(Path.GetFileName(path), Does.StartWith("Recorded_Range_"));
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        private static GiScenarioProfile WithoutRaster()
        {
            var standard = GiScenarioProfile.Standard();
            var stamps = new List<GiScenarioStamp>();
            foreach (var stamp in standard.Stamps)
                if (stamp.Shape != GiScenarioShape.Raster)
                    stamps.Add(stamp);
            return new GiScenarioProfile(standard.Grids, standard.Layers, stamps.ToArray());
        }

        [Test]
        public void WithRecordingOffTheSteadyTickAllocatesNothing()
        {
            using var fixture = Fixture("RecordOff", 100);
            for (var i = 0; i < 40; i++) fixture.Frame1();
            Assert.That(GiRecorderGate.Enabled, Is.False);
            Assert.That(GiAllocation.SteadyZero(() =>
            {
                for (var i = 0; i < 30; i++) fixture.Frame1();
            }, 14, 3), Is.True);
        }

        [Test]
        public void WithRecordingOnTheSteadyTickBetweenKeyframesAllocatesNothing()
        {
            using var fixture = Fixture("RecordOn", 100);
            GiDebugConfig.RecordTicks.Data = 100;
            GiDebugConfig.RecordKeyframe.Data = 90;
            GiDebugConfig.Record.Data = true;
            for (var i = 0; i < 260; i++) fixture.Frame1();
            Assert.That(GiRecorderGate.IsRecording(fixture.Frame.World), Is.True);
            Assert.That(GiAllocation.SteadyZero(() =>
            {
                for (var i = 0; i < 20; i++) fixture.Frame1();
            }, 14, 3), Is.True);
        }

        [Test]
        public void TheWindowBuildsItsInterfaceAndClosesCleanly()
        {
            using var fixture = Fixture("RecordWindow");
            GiDebugConfig.Record.Data = true;
            for (var i = 0; i < 10; i++) fixture.Frame1();

            var window = EditorWindow.CreateInstance<GiRecorderWindow>();
            try
            {
                window.CreateGUI();
                Assert.That(window.rootVisualElement.childCount, Is.GreaterThan(8));
                window.Tick();
                Assert.That(window.Model.HasWorld, Is.True);
                Assert.That(window.Model.ReplayTo(9), Is.True);
                window.Tick();
            }
            finally
            {
                Object.DestroyImmediate(window);
            }
        }

        [Test]
        public void TheRecorderCompressesWithLz4OnlyWhenBovineLabsCoreIsInstalled()
        {
            var raw = new byte[4096];
            for (var i = 0; i < raw.Length; i++) raw[i] = (byte)(i % 7);
            var codec = GiLz4Codec.Create();
#if GI_BOVINELABS_CORE
            Assert.That(GiLz4Codec.Available, Is.True);
            Assert.That(codec, Is.TypeOf<GiLz4Codec>());
#else
            Assert.That(GiLz4Codec.Available, Is.False);
            Assert.That(codec, Is.TypeOf<GiStoredCodec>());
#endif
            var packed = new byte[System.Math.Max(codec.Bound(raw.Length), raw.Length)];
            var length = codec.Compress(raw, raw.Length, packed);
#if GI_BOVINELABS_CORE
            Assert.That(length, Is.LessThan(raw.Length));
#else
            Assert.That(length, Is.EqualTo(raw.Length));
#endif
            var unpacked = new byte[raw.Length];
            Assert.That(codec.Decompress(packed, length, unpacked, raw.Length), Is.True);
            Assert.That(unpacked, Is.EqualTo(raw));
        }
    }
}
