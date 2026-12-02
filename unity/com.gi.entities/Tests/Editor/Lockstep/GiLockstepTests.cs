using Gi.Entities.Editor;
using Gi.Entities.Presentation;
using Gi.Entities.Tests;
using NUnit.Framework;
using Unity.Entities;

namespace Gi.Entities.Editor.Tests
{
    public sealed class GiLockstepTests
    {
        private static ulong OracleTile(short[] page, int size, int tile)
        {
            var tiles = size >> 5;
            var offset = tile / tiles * 32 * size + tile % tiles * 32;
            var any = false;
            for (var y = 0; y < 32 && !any; y++)
            for (var x = 0; x < 32; x++)
                if (page[offset + y * size + x] != 0)
                {
                    any = true;
                    break;
                }

            if (!any) return 0;

            unchecked
            {
                var hash = (0xcbf29ce484222325ul ^ (ulong)tile) * 0x100000001b3ul;
                for (var y = 0; y < 32; y++)
                for (var x = 0; x < 32; x += 4)
                {
                    var row = offset + y * size + x;
                    var low = (uint)((ushort)page[row] | ((ushort)page[row + 1] << 16));
                    var high = (uint)((ushort)page[row + 2] | ((ushort)page[row + 3] << 16));
                    hash = (hash ^ (low | ((ulong)high << 32))) * 0x100000001b3ul;
                }

                return hash;
            }
        }

        private static unsafe short[] OraclePage(byte world, byte grid, byte layer, out int size)
        {
            global::Gi.Grid.TryGetSpec(world, grid, out var power, out _, out _, out _);
            size = 1 << power;
            var page = new short[size * size];
            fixed (short* destination = page) global::Gi.World.QueryRegion(world, grid, layer, 0, 0, size, size, destination);
            return page;
        }

        private static ulong OracleLayer(byte world, byte[] grids, byte layer)
        {
            var hash = GiContentHash.Start();
            for (var g = 0; g < grids.Length; g++)
            {
                var page = OraclePage(world, grids[g], layer, out var size);
                var grid = 0ul;
                for (var tile = 0; tile < (size >> 5) * (size >> 5); tile++) grid ^= OracleTile(page, size, tile);
                hash.Add(grid);
            }

            return hash.Finish();
        }

        private int _check;

        [SetUp]
        public void SetUp()
        {
            GiRuntime.CompleteAll();
            GiOrphans.Reclaim(GiRuntime.Stamps);
            _check = GiNetConfig.Check.Data;
        }

        [TearDown]
        public void TearDown()
        {
            GiNetConfig.Check.Data = _check;
        }

        [Test]
        public void TheSystemRecordsOneHashPerTickThatEqualsAFullRecomputeAndStopsWhenSwitchedOff()
        {
            using var fixture = new GiEcsFixture("LockstepSystem");
            fixture.SetStandardProfile();
            for (var i = 0; i < 20; i++) fixture.CreateEmitter((byte)(i % 2), (byte)(i % 6), 4, 10f + i * 2f, 12f + i * 2f);
            fixture.Frame1();
            Assert.That(GiLockstepGate.Find(fixture.Frame.World), Is.Null);

            GiNetConfig.Check.Data = 5;
            for (var i = 0; i < 12; i++) fixture.Frame1();
            fixture.Complete();
            var frame = fixture.Frame;
            var track = GiLockstepGate.Find(frame.World);
            Assert.That(track, Is.Not.Null);
            Assert.That(track.Lockstep.Latest, Is.EqualTo(frame.Tick));
            var grids = new byte[frame.Tables.GridCount];
            for (var g = 0; g < grids.Length; g++) frame.Tables.TryGrid(g, out grids[g]);
            for (var l = 0; l < frame.Tables.LayerCount; l++)
            {
                frame.Tables.TryLayer(new GiLayerKey((byte)l), out var layer);
                Assert.That(track.Lockstep.TryGet(frame.Tick, l, out var recorded), Is.True);
                Assert.That(recorded, Is.EqualTo(OracleLayer(frame.World, grids, layer)));
            }

            GiNetConfig.Check.Data = 0;
            fixture.Frame1();
            Assert.That(GiLockstepGate.Find(frame.World), Is.Null);
        }

        [Test]
        public void ARaisedDesyncShowsInTheRuntimePanel()
        {
            using var fixture = new GiEcsFixture("LockstepPanel");
            fixture.SetStandardProfile();
            fixture.AddInspector();
            fixture.Frame1();
            fixture.Frame1();
            var info = GiInspectorBoard.Find("LockstepPanel");
            var facts = GiRuntimeFacts.Collect(info).ToDictionaryByKey();
            Assert.That(facts["Faults"], Is.EqualTo("none"));
            Assert.That(facts["Desync"], Is.EqualTo("none"));

            fixture.Complete();
            var frame = fixture.Frame;
            frame.Faults.Raise(GiFaultKind.Desync, 42);
            frame.Faults.Raise(GiFaultKind.Overlap, 7);
            fixture.Manager.SetComponentData(fixture.FrameEntity, frame);
            fixture.Frame1();
            info = GiInspectorBoard.Find("LockstepPanel");
            facts = GiRuntimeFacts.Collect(info).ToDictionaryByKey();
            Assert.That(facts["Desync"], Is.EqualTo("first at tick 42"));
            Assert.That(facts["Faults"], Is.EqualTo("Overlap, Desync"));
            Assert.That(GiRuntimeFacts.Faults(0), Is.EqualTo("none"));
            Assert.That(GiRuntimeFacts.Faults((ushort)GiFaultKind.Profile), Is.EqualTo("Profile"));
        }
    }

    internal static class FactsExtensions
    {
        public static System.Collections.Generic.Dictionary<string, string> ToDictionaryByKey(this System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, string>> rows)
        {
            var result = new System.Collections.Generic.Dictionary<string, string>();
            foreach (var row in rows) result[row.Key] = row.Value;
            return result;
        }
    }
}
