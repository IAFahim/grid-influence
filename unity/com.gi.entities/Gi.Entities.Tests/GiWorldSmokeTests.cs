using System;
using Gi.Validation;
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

        private static void AssertRestoredSource(byte world, GiWorld.SourceId source, byte layer, byte stamp, float scale)
        {
            Assert.That(GiWorld.TryGetSourceSpec(world, source, out var spec), Is.True);
            Assert.That(spec.X, Is.EqualTo(16f));
            Assert.That(spec.Y, Is.EqualTo(16f));
            Assert.That(spec.HeadingRadians, Is.EqualTo(0f));
            Assert.That(spec.Scale, Is.EqualTo(scale));
            Assert.That(spec.Gain, Is.EqualTo((sbyte)1));
            Assert.That(spec.Layer, Is.EqualTo(layer));
            Assert.That(spec.Stamp, Is.EqualTo(stamp));
        }

        private static int RestoredFootprint(byte world, byte grid, GiWorld.SourceId source)
        {
            Assert.That(GiWorld.TryGetSourceSpec(world, source, out var spec), Is.True);
            Assert.That(Gi.Stamp.TryGetSpec(world, spec.Stamp, out var stamp), Is.True);
            Assert.That(Gi.Grid.TryGetSpec(world, grid, out var power, out _, out _, out var size), Is.True);
            Assert.That(GiValidation.TryGridScaleQ8(power, size, out var scaleQ8), Is.True);
            long sampling = ((long)scaleQ8 * (int)(spec.Scale * 256f)) >> 8;
            int width = (int)((stamp.Width * sampling + 255) >> 8);
            int height = (int)((stamp.Height * sampling + 255) >> 8);
            Assert.That(height, Is.EqualTo(width));
            return width;
        }

        [TestCase("pending-remove")]
        [TestCase("pending-shrink")]
        [TestCase("journal-remove")]
        [TestCase("journal-shrink")]
        [TestCase("journal-expiry")]
        [TestCase("stopped-pending-remove")]
        public void LateGridCannotInvalidateARewindableSource(string history)
        {
            var world = GiWorld.New();
            try
            {
                var coarse = Gi.Grid.New(world, 5, 0f, 0f, 32f);
                var layer = Gi.Layer.New(world);
                var stamp = Gi.Stamp.Box(world, 200, 200, 5);
                var source = GiWorld.Place(world, layer, 16f, 16f, stamp, 1, out var status);
                Assert.That(status, Is.EqualTo(GiWorld.WriteStatus.Applied));
                GiWorld.Process(world);
                Assert.That(GiWorld.QueryAt(world, coarse, layer, 16f, 16f), Is.EqualTo((short)5));

                var recorded = history.StartsWith("journal", StringComparison.Ordinal);
                var stopped = history == "stopped-pending-remove";
                var shrink = history.EndsWith("shrink", StringComparison.Ordinal);
                if (recorded || stopped) GiWorld.Record(world);
                if (history == "journal-expiry")
                    Assert.That(GiWorld.Expire(world, source, 1), Is.EqualTo(GiWorld.WriteStatus.Applied));
                else if (shrink)
                    Assert.That(GiWorld.Scale(world, source, .5f), Is.EqualTo(GiWorld.WriteStatus.Applied));
                else
                    Assert.That(GiWorld.Remove(world, source), Is.EqualTo(GiWorld.WriteStatus.Applied));
                if (recorded) GiWorld.Process(world);
                if (stopped) GiWorld.StopRecording(world);
                if (shrink) AssertRestoredSource(world, source, layer, stamp, .5f);
                else Assert.That(GiWorld.TryGetSourceSpec(world, source, out _), Is.False);

                var revision = GiWorld.Revision(world);
                var tick = GiWorld.Tick(world);
                var hash = GiWorld.LayerHash(world, coarse, layer);
                var rejected = false;
                try
                {
                    Gi.Grid.New(world, 5, 12f, 12f, 8f);
                }
                catch (InvalidOperationException)
                {
                    rejected = true;
                }

                Assert.That(rejected, Is.True, "Late grid accepted a rewindable 800-cell source.");
                if (!rejected) return;
                Assert.That(Gi.Grid.Count(world), Is.EqualTo(1));
                Assert.That(GiWorld.Revision(world), Is.EqualTo(revision));
                Assert.That(GiWorld.Tick(world), Is.EqualTo(tick));
                Assert.That(GiWorld.LayerHash(world, coarse, layer), Is.EqualTo(hash));
                if (shrink) AssertRestoredSource(world, source, layer, stamp, .5f);
                else Assert.That(GiWorld.TryGetSourceSpec(world, source, out _), Is.False);

                GiWorld.Rewind(world);
                AssertRestoredSource(world, source, layer, stamp, 1f);
                Span<byte> ids = stackalloc byte[2];
                Assert.That(Gi.Grid.CopyIds(world, ids), Is.EqualTo(1));
                Assert.That(ids[0], Is.EqualTo(coarse));
                var legal = Gi.Grid.New(world, 5, 8f, 8f, 16f);
                Assert.That(legal, Is.EqualTo((byte)1));
                int legalFootprint = RestoredFootprint(world, legal, source);
                Assert.That(legalFootprint, Is.EqualTo(400));
                Assert.That(GiValidation.TryFootprint(legalFootprint, legalFootprint, out _), Is.True);
                GiWorld.Process(world);
                Assert.That(GiWorld.QueryAt(world, coarse, layer, 16f, 16f), Is.EqualTo((short)5));
                Assert.That(GiWorld.QueryAt(world, legal, layer, 16f, 16f), Is.EqualTo((short)5));
            }
            finally
            {
                GiWorld.Free(world);
            }
        }

        [TestCase("committed-remove")]
        [TestCase("committed-shrink")]
        [TestCase("pending-fresh-removed")]
        [TestCase("recorded-fresh-removed")]
        [TestCase("stopped-recorded-remove")]
        [TestCase("reanchored-recorded-remove")]
        [TestCase("fitting-pending-remove")]
        [TestCase("fitting-recorded-remove")]
        public void LateGridStillAcceptsFittingOrDiscardedSourceHistory(string history)
        {
            var world = GiWorld.New();
            try
            {
                var coarse = Gi.Grid.New(world, 5, 0f, 0f, 32f);
                var layer = Gi.Layer.New(world);
                var fitting = history.StartsWith("fitting", StringComparison.Ordinal);
                var shrink = history == "committed-shrink";
                var pendingFresh = history == "pending-fresh-removed";
                var recordedFresh = history == "recorded-fresh-removed";
                var stopped = history == "stopped-recorded-remove";
                var reanchored = history == "reanchored-recorded-remove";
                var recordedFitting = history == "fitting-recorded-remove";
                var width = (ushort)(fitting ? 128 : 200);
                var stamp = Gi.Stamp.Box(world, width, width, 5);
                if (recordedFresh) GiWorld.Record(world);
                var source = GiWorld.Place(world, layer, 16f, 16f, stamp, 1, out var status);
                Assert.That(status, Is.EqualTo(GiWorld.WriteStatus.Applied));
                if (!pendingFresh) GiWorld.Process(world);
                if (stopped || reanchored || recordedFitting) GiWorld.Record(world);
                if (shrink)
                    Assert.That(GiWorld.Scale(world, source, .5f), Is.EqualTo(GiWorld.WriteStatus.Applied));
                else
                    Assert.That(GiWorld.Remove(world, source), Is.EqualTo(GiWorld.WriteStatus.Applied));
                if (!pendingFresh && history != "fitting-pending-remove") GiWorld.Process(world);
                if (stopped) GiWorld.StopRecording(world);
                if (reanchored) GiWorld.Record(world);

                var fine = Gi.Grid.New(world, 5, 12f, 12f, 8f);
                Assert.That(fine, Is.EqualTo((byte)1));
                Assert.That(Gi.Grid.Count(world), Is.EqualTo(2));
                GiWorld.Rewind(world);
                if (shrink || fitting)
                {
                    AssertRestoredSource(world, source, layer, stamp, shrink ? .5f : 1f);
                    int footprint = RestoredFootprint(world, fine, source);
                    Assert.That(footprint, Is.EqualTo(fitting ? 512 : 400));
                    Assert.That(GiValidation.TryFootprint(footprint, footprint, out _), Is.True);
                }
                else Assert.That(GiWorld.TryGetSourceSpec(world, source, out _), Is.False);
                GiWorld.Process(world);
                var expected = (short)(shrink || fitting ? 5 : 0);
                Assert.That(GiWorld.QueryAt(world, coarse, layer, 16f, 16f), Is.EqualTo(expected));
                Assert.That(GiWorld.QueryAt(world, fine, layer, 16f, 16f), Is.EqualTo(expected));
            }
            finally
            {
                GiWorld.Free(world);
            }
        }

        [Test]
        public void GridFirstRejectsOversizedPlacement()
        {
            var world = GiWorld.New();
            try
            {
                Gi.Grid.New(world, 5, 0f, 0f, 32f);
                Gi.Grid.New(world, 5, 12f, 12f, 8f);
                var layer = Gi.Layer.New(world);
                var stamp = Gi.Stamp.Box(world, 200, 200, 5);
                var source = GiWorld.Place(world, layer, 16f, 16f, stamp, 1, out var status);
                Assert.That(status, Is.EqualTo(GiWorld.WriteStatus.InvalidStamp));
                Assert.That(GiWorld.TryGetSourceSpec(world, source, out _), Is.False);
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
    }
}
