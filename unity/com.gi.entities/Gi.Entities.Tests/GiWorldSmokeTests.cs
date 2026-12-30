using System;
using GiWorld = Gi.World;
using NUnit.Framework;

namespace Gi.Entities.Tests
{
    public sealed class GiWorldSmokeTests
    {
        [TestCase(17f, 17f, 25)]
        [TestCase(16.5f, 16.5f, 25)]
        [TestCase(16f, 17f, 13)]
        public void SubcellBoxUsesCoveredArea(float x, float y, int expected)
        {
            var world = GiWorld.New();
            try
            {
                var grid = Gi.Grid.New(world, 5, 0, 0, 64);
                var layer = Gi.Layer.New(world);
                var box = Gi.Stamp.Box(world, 1, 1, 100);
                GiWorld.Place(world, layer, x, y, box, 1);
                GiWorld.Process(world);
                Assert.That(GiWorld.Query(world, grid, layer, 8, 8), Is.EqualTo(expected));
            }
            finally
            {
                GiWorld.Free(world);
            }
        }

        [Test]
        public void NewWorldReportsRevisionAndFrees()
        {
            var world = GiWorld.New();
            var revision = GiWorld.Revision(world);
            Assert.That(revision, Is.GreaterThan(0));
            Assert.That(GiWorld.Free(world), Is.True);
        }

        [Test]
        public void RewindWithoutRecordingCancelsPendingMutations()
        {
            var w = GiWorld.New();
            try
            {
                var stamp = Gi.Stamp.Box(w, 4, 4, 60);
                var g = Gi.Grid.New(w, 6, 0f, 0f, 64f);
                var l = Gi.Layer.New(w, Gi.Layer.Precision.Exact);

                var id = GiWorld.Place(w, l, 20.5f, 20.5f, stamp, 2);
                GiWorld.Process(w);
                var baseline = ReadLayer(w, g, l);

                Assert.That(GiWorld.Move(w, id, 40.25f, 12.75f), Is.EqualTo(GiWorld.WriteStatus.Applied));
                Assert.That(GiWorld.SetGain(w, id, -3), Is.EqualTo(GiWorld.WriteStatus.Applied));
                GiWorld.Rewind(w);
                GiWorld.Process(w);

                Assert.That(ReadLayer(w, g, l), Is.EqualTo(baseline));
                Assert.That(GiWorld.QueryAt(w, g, l, 20.5f, 20.5f), Is.Not.EqualTo(0));
                Assert.That(GiWorld.QueryAt(w, g, l, 40.25f, 12.75f), Is.EqualTo(0));
            }
            finally
            {
                GiWorld.Free(w);
            }
        }

        [Test]
        public void RewindRestoresMutationsMadeBeforeRecord()
        {
            var w = GiWorld.New();
            try
            {
                var stamp = Gi.Stamp.Box(w, 4, 4, 60);
                var g = Gi.Grid.New(w, 6, 0f, 0f, 64f);
                var l = Gi.Layer.New(w, Gi.Layer.Precision.Exact);

                var id = GiWorld.Place(w, l, 20.5f, 20.5f, stamp, 2);
                GiWorld.Process(w);
                var baseline = ReadLayer(w, g, l);

                Assert.That(GiWorld.Move(w, id, 40.25f, 12.75f), Is.EqualTo(GiWorld.WriteStatus.Applied));
                GiWorld.Record(w);
                GiWorld.Process(w);
                Assert.That(GiWorld.Move(w, id, 50.5f, 50.5f), Is.EqualTo(GiWorld.WriteStatus.Applied));
                GiWorld.Process(w);
                Assert.That(ReadLayer(w, g, l), Is.Not.EqualTo(baseline));
                Assert.That(GiWorld.QueryAt(w, g, l, 50.5f, 50.5f), Is.Not.EqualTo(0));
                Assert.That(GiWorld.QueryAt(w, g, l, 20.5f, 20.5f), Is.EqualTo(0));

                GiWorld.Rewind(w);
                GiWorld.Process(w);
                Assert.That(ReadLayer(w, g, l), Is.EqualTo(baseline));
                Assert.That(GiWorld.QueryAt(w, g, l, 20.5f, 20.5f), Is.Not.EqualTo(0));
                Assert.That(GiWorld.QueryAt(w, g, l, 50.5f, 50.5f), Is.EqualTo(0));
            }
            finally
            {
                GiWorld.Free(w);
            }
        }

        [TestCase("gain", false)]
        [TestCase("gain", true)]
        [TestCase("move", false)]
        [TestCase("move", true)]
        [TestCase("scale", false)]
        [TestCase("scale", true)]
        [TestCase("turn", false)]
        [TestCase("turn", true)]
        [TestCase("remove", false)]
        [TestCase("remove", true)]
        [TestCase("reuse", false)]
        [TestCase("reuse", true)]
        [TestCase("batch", false)]
        [TestCase("batch", true)]
        [TestCase("sync", false)]
        [TestCase("sync", true)]
        public unsafe void ASecondRewindCancelsMutationsBeforeTheNextProcess(string kind, bool recordAgain)
        {
            var w = GiWorld.New();
            try
            {
                var g = Gi.Grid.New(w, 6, 0, 0, 64);
                var l = Gi.Layer.New(w, Gi.Layer.Precision.Exact);
                var stamp = Gi.Stamp.Box(w, 4, 2, 19);
                var id = GiWorld.Place(w, l, 12.5f, 12.5f, stamp, 2);
                GiWorld.Process(w);
                var baseline = ReadLayer(w, g, l);
                Assert.That(GiWorld.TryGetSourceSpec(w, id, out var original), Is.True);
                var hash = GiWorld.LayerHash(w, g, l);

                Assert.That(GiWorld.SetGain(w, id, 5), Is.EqualTo(GiWorld.WriteStatus.Applied));
                GiWorld.Rewind(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, id, out var first), Is.True);
                AssertSpec(original, first);

                if (recordAgain)
                {
                    GiWorld.Record(w);
                }

                GiWorld.SourceId replacement = default;
                switch (kind)
                {
                    case "gain":
                        Assert.That(GiWorld.SetGain(w, id, -3), Is.EqualTo(GiWorld.WriteStatus.Applied));
                        break;
                    case "move":
                        Assert.That(GiWorld.Move(w, id, 24.5f, 7.5f), Is.EqualTo(GiWorld.WriteStatus.Applied));
                        break;
                    case "scale":
                        Assert.That(GiWorld.Scale(w, id, 1.5f), Is.EqualTo(GiWorld.WriteStatus.Applied));
                        break;
                    case "turn":
                        Assert.That(GiWorld.Turn(w, id, 1.5707964f), Is.EqualTo(GiWorld.WriteStatus.Applied));
                        break;
                    case "remove":
                        Assert.That(GiWorld.Remove(w, id), Is.EqualTo(GiWorld.WriteStatus.Applied));
                        break;
                    case "reuse":
                        Assert.That(GiWorld.Remove(w, id), Is.EqualTo(GiWorld.WriteStatus.Applied));
                        replacement = GiWorld.Place(w, l, 24.5f, 7.5f, stamp, 4);
                        Assert.That(replacement.Slot, Is.EqualTo(id.Slot));
                        Assert.That(replacement.Generation > id.Generation, Is.True);
                        break;
                    case "batch":
                        var commands = new[] { GiWorld.SourceCommand.Move(id, 24.5f, 7.5f) };
                        var results = new GiWorld.SourceResult[1];
                        Assert.That(GiWorld.ApplyBatch(w, commands, results), Is.EqualTo(GiWorld.BatchStatus.Applied));
                        Assert.That(results[0].Status, Is.EqualTo(GiWorld.SourceResultStatus.Applied));
                        Assert.That(results[0].SourceId, Is.EqualTo(id));
                        break;
                    case "sync":
                        GiWorld.SourceId* ids = stackalloc GiWorld.SourceId[1] { id };
                        float* xs = stackalloc float[1] { 24.5f };
                        float* ys = stackalloc float[1] { 7.5f };
                        GiWorld.Sync(w, ids, xs, ys, 1);
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(kind));
                }
                Assert.That(!GiWorld.TryGetSourceSpec(w, id, out var mutated) ||
                    !mutated.X.Equals(original.X) || !mutated.Y.Equals(original.Y) ||
                    !mutated.HeadingRadians.Equals(original.HeadingRadians) || !mutated.Scale.Equals(original.Scale) ||
                    mutated.Gain != original.Gain || mutated.Layer != original.Layer || mutated.Stamp != original.Stamp, Is.True);

                var tick = GiWorld.Tick(w);
                GiWorld.Rewind(w);
                Assert.That(GiWorld.Tick(w), Is.EqualTo(tick));
                Assert.That(GiWorld.LayerHash(w, g, l), Is.EqualTo(hash));
                Assert.That(GiWorld.TryGetSourceSpec(w, id, out var after), Is.True);
                AssertSpec(original, after);
                if (replacement.Generation != 0)
                    Assert.That(GiWorld.TryGetSourceSpec(w, replacement, out _), Is.False);

                GiWorld.Process(w);
                Assert.That(ReadLayer(w, g, l), Is.EqualTo(baseline));
                Assert.That(GiWorld.LayerHash(w, g, l), Is.EqualTo(hash));
            }
            finally
            {
                GiWorld.Free(w);
            }
        }

        [Test]
        public void TwoUnpublishedPlacementsOfTheSameSlotCanBothBeCancelled()
        {
            var w = GiWorld.New();
            try
            {
                var g = Gi.Grid.New(w, 6, 0, 0, 64);
                var l = Gi.Layer.New(w, Gi.Layer.Precision.Exact);
                var stamp = Gi.Stamp.Box(w, 4, 2, 19);
                GiWorld.Process(w);
                var empty = GiWorld.LayerHash(w, g, l);
                var first = GiWorld.Place(w, l, 12.5f, 12.5f, stamp, 2);
                Assert.That(first, Is.Not.EqualTo(default(GiWorld.SourceId)));
                GiWorld.Rewind(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, first, out _), Is.False);

                var second = GiWorld.Place(w, l, 24.5f, 7.5f, stamp, 2);
                Assert.That(second.Slot, Is.EqualTo(first.Slot));
                Assert.That(second.Generation > first.Generation, Is.True);
                GiWorld.Rewind(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, first, out _), Is.False);
                Assert.That(GiWorld.TryGetSourceSpec(w, second, out _), Is.False);
                GiWorld.Process(w);
                Assert.That(GiWorld.LayerHash(w, g, l), Is.EqualTo(empty));
            }
            finally
            {
                GiWorld.Free(w);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RewindPreservesNewGridDeposition(bool cancelAgain)
        {
            var w = GiWorld.New();
            try
            {
                var coarse = Gi.Grid.New(w, 5, 0, 0, 32);
                var l = Gi.Layer.New(w, Gi.Layer.Precision.Exact);
                var stamp = Gi.Stamp.Box(w, 4, 2, 19);
                var source = GiWorld.Place(w, l, 12.5f, 12.5f, stamp, 2);
                GiWorld.Process(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, source, out var original), Is.True);
                var hash = GiWorld.LayerHash(w, coarse, l);
                var fine = Gi.Grid.New(w, 5, 8, 8, 16);

                GiWorld.Rewind(w);
                if (cancelAgain)
                {
                    Assert.That(GiWorld.Move(w, source, 24.5f, 7.5f), Is.EqualTo(GiWorld.WriteStatus.Applied));
                    GiWorld.Rewind(w);
                }
                Assert.That(GiWorld.TryGetSourceSpec(w, source, out var after), Is.True);
                AssertSpec(original, after);
                Assert.That(Gi.Grid.Count(w), Is.EqualTo(2));
                GiWorld.Process(w);
                Assert.That(GiWorld.LayerHash(w, coarse, l), Is.EqualTo(hash));
                Assert.That(GiWorld.QueryAt(w, coarse, l, 12.5f, 12.5f), Is.EqualTo(38));
                Assert.That(GiWorld.QueryAt(w, fine, l, 12.5f, 12.5f), Is.EqualTo(38));
            }
            finally
            {
                GiWorld.Free(w);
            }
        }

        [Test]
        public void RecordAfterCancellingAMixedWindowRetainsBothLiveBaselines()
        {
            var w = GiWorld.New();
            try
            {
                var g = Gi.Grid.New(w, 5, 0, 0, 32);
                var l = Gi.Layer.New(w, Gi.Layer.Precision.Exact);
                var stamp = Gi.Stamp.Box(w, 4, 2, 19);
                var a = GiWorld.Place(w, l, 12.5f, 12.5f, stamp, 2);
                var b = GiWorld.Place(w, l, 20.5f, 20.5f, stamp, 2);
                GiWorld.Process(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, a, out var originalA), Is.True);
                Assert.That(GiWorld.TryGetSourceSpec(w, b, out var originalB), Is.True);
                var hash = GiWorld.LayerHash(w, g, l);
                Assert.That(GiWorld.SetGain(w, a, 5), Is.EqualTo(GiWorld.WriteStatus.Applied));
                var c = GiWorld.Place(w, l, 7.5f, 24.5f, stamp, 4);
                Assert.That(GiWorld.Move(w, b, 24.5f, 7.5f), Is.EqualTo(GiWorld.WriteStatus.Applied));
                GiWorld.Rewind(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, c, out _), Is.False);

                GiWorld.Record(w);
                Assert.That(GiWorld.SetGain(w, b, -3), Is.EqualTo(GiWorld.WriteStatus.Applied));
                var d = GiWorld.Place(w, l, 7.5f, 24.5f, stamp, 4);
                Assert.That(d.Slot, Is.EqualTo(c.Slot));
                Assert.That(d.Generation > c.Generation, Is.True);
                Assert.That(GiWorld.Move(w, a, 7.5f, 24.5f), Is.EqualTo(GiWorld.WriteStatus.Applied));
                GiWorld.Rewind(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, a, out var afterA), Is.True);
                Assert.That(GiWorld.TryGetSourceSpec(w, b, out var afterB), Is.True);
                AssertSpec(originalA, afterA);
                AssertSpec(originalB, afterB);
                Assert.That(GiWorld.TryGetSourceSpec(w, c, out _), Is.False);
                Assert.That(GiWorld.TryGetSourceSpec(w, d, out _), Is.False);
                GiWorld.Process(w);
                Assert.That(GiWorld.LayerHash(w, g, l), Is.EqualTo(hash));
            }
            finally
            {
                GiWorld.Free(w);
            }
        }

        [Test]
        public void CancelledDeadSlotsDoNotKeepUnusedStampsReserved()
        {
            var w = GiWorld.New();
            try
            {
                var g = Gi.Grid.New(w, 5, 0, 0, 32);
                var l = Gi.Layer.New(w, Gi.Layer.Precision.Exact);
                var oldStamp = Gi.Stamp.Box(w, 4, 2, 19);
                var unusedStamp = Gi.Stamp.Box(w, 2, 2, 23);
                var first = GiWorld.Place(w, l, 12.5f, 12.5f, oldStamp, 2);
                GiWorld.Process(w);
                Assert.That(Gi.Stamp.Free(w, oldStamp), Is.False);
                Assert.That(GiWorld.Remove(w, first), Is.EqualTo(GiWorld.WriteStatus.Applied));
                Assert.That(Gi.Stamp.Free(w, oldStamp), Is.False);
                GiWorld.Process(w);
                var empty = GiWorld.LayerHash(w, g, l);

                var cancelled = GiWorld.Place(w, l, 24.5f, 7.5f, unusedStamp, 2);
                Assert.That(cancelled.Slot, Is.EqualTo(first.Slot));
                Assert.That(cancelled.Generation > first.Generation, Is.True);
                GiWorld.Rewind(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, first, out _), Is.False);
                Assert.That(GiWorld.TryGetSourceSpec(w, cancelled, out _), Is.False);
                Assert.That(Gi.Stamp.Free(w, oldStamp), Is.True);
                Assert.That(Gi.Stamp.Free(w, unusedStamp), Is.True);
                GiWorld.Process(w);
                Assert.That(GiWorld.LayerHash(w, g, l), Is.EqualTo(empty));

                var replacementStamp = Gi.Stamp.Box(w, 3, 3, 17);
                Assert.That(replacementStamp, Is.EqualTo(oldStamp));
                var replacement = GiWorld.Place(w, l, 12.5f, 12.5f, replacementStamp, 2);
                Assert.That(replacement.Slot, Is.EqualTo(first.Slot));
                Assert.That(replacement.Generation > cancelled.Generation, Is.True);
                GiWorld.Process(w);
                Assert.That(GiWorld.QueryAt(w, g, l, 12.5f, 12.5f), Is.EqualTo(34));
                Assert.That(GiWorld.TryGetSourceSpec(w, first, out _), Is.False);
                Assert.That(GiWorld.TryGetSourceSpec(w, cancelled, out _), Is.False);
            }
            finally
            {
                GiWorld.Free(w);
            }
        }

        [Test]
        public void ASecondRewindCancelsMixedJournalAndPendingReplay()
        {
            var w = GiWorld.New();
            try
            {
                var g = Gi.Grid.New(w, 5, 0, 0, 32);
                var l = Gi.Layer.New(w, Gi.Layer.Precision.Exact);
                var stamp = Gi.Stamp.Box(w, 4, 2, 19);
                var a = GiWorld.Place(w, l, 12.5f, 12.5f, stamp, 2);
                var b = GiWorld.Place(w, l, 20.5f, 20.5f, stamp, 2);
                var c = GiWorld.Place(w, l, 7.5f, 24.5f, stamp, 2);
                GiWorld.Process(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, a, out var checkpointA), Is.True);
                Assert.That(GiWorld.TryGetSourceSpec(w, b, out var checkpointB), Is.True);
                Assert.That(GiWorld.TryGetSourceSpec(w, c, out var checkpointC), Is.True);

                GiWorld.Record(w);
                Assert.That(GiWorld.SetGain(w, a, -2), Is.EqualTo(GiWorld.WriteStatus.Applied));
                Assert.That(GiWorld.Move(w, b, 24.5f, 7.5f), Is.EqualTo(GiWorld.WriteStatus.Applied));
                GiWorld.Process(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, a, out var appliedA), Is.True);
                Assert.That(GiWorld.TryGetSourceSpec(w, b, out var appliedB), Is.True);
                Assert.That(GiWorld.TryGetSourceSpec(w, c, out var appliedC), Is.True);
                var hash = GiWorld.LayerHash(w, g, l);
                Assert.That(GiWorld.SetGain(w, c, 4), Is.EqualTo(GiWorld.WriteStatus.Applied));
                Assert.That(GiWorld.SetGain(w, b, 5), Is.EqualTo(GiWorld.WriteStatus.Applied));

                GiWorld.Rewind(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, a, out var firstA), Is.True);
                Assert.That(GiWorld.TryGetSourceSpec(w, b, out var firstB), Is.True);
                Assert.That(GiWorld.TryGetSourceSpec(w, c, out var firstC), Is.True);
                AssertSpec(checkpointA, firstA);
                AssertSpec(checkpointB, firstB);
                AssertSpec(checkpointC, firstC);
                GiWorld.Rewind(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, a, out var afterA), Is.True);
                Assert.That(GiWorld.TryGetSourceSpec(w, b, out var afterB), Is.True);
                Assert.That(GiWorld.TryGetSourceSpec(w, c, out var afterC), Is.True);
                AssertSpec(appliedA, afterA);
                AssertSpec(appliedB, afterB);
                AssertSpec(appliedC, afterC);
                GiWorld.Process(w);
                Assert.That(GiWorld.LayerHash(w, g, l), Is.EqualTo(hash));
            }
            finally
            {
                GiWorld.Free(w);
            }
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void UnmarkedWritesRemainImmediateAfterACancelledWindow(bool turn, bool cancelFirst)
        {
            var w = GiWorld.New();
            try
            {
                var g = Gi.Grid.New(w, 6, 0, 0, 64);
                Assert.That(Gi.Layer.Precision.TryCreate(0, 4, out var precision), Is.True);
                var l = Gi.Layer.New(w, precision);
                var stamp = Gi.Stamp.Box(w, 4, 2, 19);
                var id = GiWorld.Place(w, l, 12.25f, 12.25f, stamp, 2);
                Assert.That(GiWorld.Turn(w, id, .5f), Is.EqualTo(GiWorld.WriteStatus.Applied));
                GiWorld.Process(w);
                var baseline = ReadLayer(w, g, l);
                Assert.That(GiWorld.TryGetSourceSpec(w, id, out var original), Is.True);
                var hash = GiWorld.LayerHash(w, g, l);

                if (cancelFirst)
                {
                    Assert.That(GiWorld.SetGain(w, id, 5), Is.EqualTo(GiWorld.WriteStatus.Applied));
                    GiWorld.Rewind(w);
                    Assert.That(GiWorld.TryGetSourceSpec(w, id, out var first), Is.True);
                    AssertSpec(original, first);
                }
                if (turn)
                {
                    Assert.That(GiWorld.Turn(w, id, .5001f), Is.EqualTo(GiWorld.WriteStatus.Applied));
                }
                else
                {
                    Assert.That(GiWorld.Move(w, id, 12.5f, 12.5f), Is.EqualTo(GiWorld.WriteStatus.Applied));
                }
                Assert.That(GiWorld.TryGetSourceSpec(w, id, out var changed), Is.True);
                Assert.That(SameSpec(original, changed), Is.False);
                GiWorld.Rewind(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, id, out var after), Is.True);
                AssertSpec(changed, after);
                GiWorld.Process(w);
                Assert.That(ReadLayer(w, g, l), Is.EqualTo(baseline));
                Assert.That(GiWorld.LayerHash(w, g, l), Is.EqualTo(hash));
            }
            finally
            {
                GiWorld.Free(w);
            }
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void RecordedUnmarkedWritesKeepTheirExactReplayBaseline(bool turn, bool cancelReplay)
        {
            var w = GiWorld.New();
            try
            {
                var g = Gi.Grid.New(w, 5, 0, 0, 32);
                Assert.That(Gi.Layer.Precision.TryCreate(0, 4, out var precision), Is.True);
                var l = Gi.Layer.New(w, precision);
                var stamp = Gi.Stamp.Box(w, 4, 2, 19);
                var id = GiWorld.Place(w, l, 12.25f, 12.25f, stamp, 2);
                Assert.That(GiWorld.Turn(w, id, .5f), Is.EqualTo(GiWorld.WriteStatus.Applied));
                GiWorld.Process(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, id, out var original), Is.True);
                var hash = GiWorld.LayerHash(w, g, l);

                if (!cancelReplay)
                {
                    Assert.That(GiWorld.SetGain(w, id, 5), Is.EqualTo(GiWorld.WriteStatus.Applied));
                    GiWorld.Rewind(w);
                }
                GiWorld.Record(w);
                if (turn)
                    Assert.That(GiWorld.Turn(w, id, .5001f), Is.EqualTo(GiWorld.WriteStatus.Applied));
                else
                    Assert.That(GiWorld.Move(w, id, 12.5f, 12.5f), Is.EqualTo(GiWorld.WriteStatus.Applied));
                Assert.That(GiWorld.TryGetSourceSpec(w, id, out var changed), Is.True);
                Assert.That(SameSpec(original, changed), Is.False);
                if (cancelReplay)
                {
                    GiWorld.Process(w);
                    Assert.That(GiWorld.LayerHash(w, g, l), Is.EqualTo(hash));
                }
                GiWorld.Rewind(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, id, out var first), Is.True);
                AssertSpec(original, first);
                if (cancelReplay) GiWorld.Rewind(w);

                Assert.That(GiWorld.TryGetSourceSpec(w, id, out var after), Is.True);
                AssertSpec(cancelReplay ? changed : original, after);
                GiWorld.Process(w);
                Assert.That(GiWorld.LayerHash(w, g, l), Is.EqualTo(hash));
            }
            finally
            {
                GiWorld.Free(w);
            }
        }

        [Test]
        public unsafe void CancellingAReplayPreservesTheAppliedSignedZeroCoordinate()
        {
            var w = GiWorld.New();
            try
            {
                var g = Gi.Grid.New(w, 5, -16, -16, 32);
                var l = Gi.Layer.New(w, Gi.Layer.Precision.Cell);
                var stamp = Gi.Stamp.Box(w, 4, 2, 19);
                var id = GiWorld.Place(w, l, 0f, 0f, stamp, 2);
                GiWorld.Process(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, id, out var original), Is.True);
                Assert.That(BitConverter.SingleToInt32Bits(original.X), Is.EqualTo(0));
                var hash = GiWorld.LayerHash(w, g, l);
                GiWorld.Record(w);
                GiWorld.SourceId* ids = stackalloc GiWorld.SourceId[1] { id };
                float* xs = stackalloc float[1] { BitConverter.Int32BitsToSingle(int.MinValue) };
                float* ys = stackalloc float[1] { 0f };
                GiWorld.Sync(w, ids, xs, ys, 1);
                Assert.That(GiWorld.TryGetSourceSpec(w, id, out var mutated), Is.True);
                Assert.That(BitConverter.SingleToInt32Bits(mutated.X), Is.EqualTo(int.MinValue));
                GiWorld.Process(w);
                Assert.That(GiWorld.LayerHash(w, g, l), Is.EqualTo(hash));

                GiWorld.Rewind(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, id, out var first), Is.True);
                Assert.That(BitConverter.SingleToInt32Bits(first.X), Is.EqualTo(0));
                GiWorld.Rewind(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, id, out var after), Is.True);
                Assert.That(BitConverter.SingleToInt32Bits(after.X), Is.EqualTo(int.MinValue));
                GiWorld.Process(w);
                Assert.That(GiWorld.LayerHash(w, g, l), Is.EqualTo(hash));
            }
            finally
            {
                GiWorld.Free(w);
            }
        }

        [Test]
        public void CancellingAReplayPreservesTheAppliedGenerationWhenThePoseIsIdentical()
        {
            var w = GiWorld.New();
            try
            {
                var g = Gi.Grid.New(w, 5, 0, 0, 32);
                var l = Gi.Layer.New(w, Gi.Layer.Precision.Cell);
                var stamp = Gi.Stamp.Box(w, 4, 2, 19);
                var old = GiWorld.Place(w, l, 12.25f, 12.25f, stamp, 2);
                GiWorld.Process(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, old, out var original), Is.True);
                var hash = GiWorld.LayerHash(w, g, l);
                GiWorld.Record(w);
                Assert.That(GiWorld.Remove(w, old), Is.EqualTo(GiWorld.WriteStatus.Applied));
                var latest = GiWorld.Place(w, l, 12.25f, 12.25f, stamp, 2);
                Assert.That(latest.Slot, Is.EqualTo(old.Slot));
                Assert.That(latest.Generation > old.Generation, Is.True);
                GiWorld.Process(w);
                Assert.That(GiWorld.LayerHash(w, g, l), Is.EqualTo(hash));

                GiWorld.Rewind(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, old, out var first), Is.True);
                AssertSpec(original, first);
                Assert.That(GiWorld.TryGetSourceSpec(w, latest, out _), Is.False);
                GiWorld.Rewind(w);
                Assert.That(GiWorld.TryGetSourceSpec(w, latest, out var after), Is.True);
                AssertSpec(original, after);
                Assert.That(GiWorld.TryGetSourceSpec(w, old, out _), Is.False);
                GiWorld.Process(w);
                Assert.That(GiWorld.LayerHash(w, g, l), Is.EqualTo(hash));
            }
            finally
            {
                GiWorld.Free(w);
            }
        }

        private static unsafe short[] ReadLayer(byte world, byte grid, byte layer)
        {
            var cells = new short[64 * 64];
            fixed (short* output = cells)
                GiWorld.QueryRegion(world, grid, layer, 0, 0, 64, 64, output);
            return cells;
        }

        private static bool SameSpec(GiWorld.SourceSpec expected, GiWorld.SourceSpec actual)
        {
            return BitConverter.SingleToInt32Bits(actual.X) == BitConverter.SingleToInt32Bits(expected.X) &&
                   BitConverter.SingleToInt32Bits(actual.Y) == BitConverter.SingleToInt32Bits(expected.Y) &&
                   BitConverter.SingleToInt32Bits(actual.HeadingRadians) == BitConverter.SingleToInt32Bits(expected.HeadingRadians) &&
                   BitConverter.SingleToInt32Bits(actual.Scale) == BitConverter.SingleToInt32Bits(expected.Scale) &&
                   actual.Gain == expected.Gain && actual.Layer == expected.Layer && actual.Stamp == expected.Stamp;
        }

        private static void AssertSpec(GiWorld.SourceSpec expected, GiWorld.SourceSpec actual)
        {
            Assert.That(BitConverter.SingleToInt32Bits(actual.X), Is.EqualTo(BitConverter.SingleToInt32Bits(expected.X)));
            Assert.That(BitConverter.SingleToInt32Bits(actual.Y), Is.EqualTo(BitConverter.SingleToInt32Bits(expected.Y)));
            Assert.That(BitConverter.SingleToInt32Bits(actual.HeadingRadians), Is.EqualTo(BitConverter.SingleToInt32Bits(expected.HeadingRadians)));
            Assert.That(BitConverter.SingleToInt32Bits(actual.Scale), Is.EqualTo(BitConverter.SingleToInt32Bits(expected.Scale)));
            Assert.That(actual.Gain, Is.EqualTo(expected.Gain));
            Assert.That(actual.Layer, Is.EqualTo(expected.Layer));
            Assert.That(actual.Stamp, Is.EqualTo(expected.Stamp));
        }
    }
}
