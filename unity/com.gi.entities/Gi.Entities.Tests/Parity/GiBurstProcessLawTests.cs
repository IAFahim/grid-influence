using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using Gi.Entities.Tests.Support;
using NUnit.Framework;
using Unity.Entities;
using EcsWorld = Unity.Entities.World;
using GiWorld = Gi.World;

namespace Gi.Entities.Tests
{
    public sealed unsafe class GiBurstProcessLawTests
    {
        private const int GridPower = 6;
        private const float GridSize = 64f;
        private const int TileCells = 32;
        private const int TilesPerSide = 2;
        private const int TileCount = TilesPerSide * TilesPerSide;
        private const int RandomFrames = 64;
        private const ulong RandomSeed = 131ul;
        private const double SecondsToWaitForBurst = 30.0;

        [SetUp]
        public void SetUp()
        {
            GiRuntime.CompleteAll();
            GiLiveWorlds.Reclaim();
        }

        private readonly struct LawStamps
        {
            public readonly byte Cover;
            public readonly byte Tent;
            public readonly byte Bell;
            public readonly byte Disk;

            public LawStamps(byte world)
            {
                Cover = Gi.Stamp.Box(world, 24, 24, 100);
                Tent = Gi.Stamp.Tent(world, 9, 9, 5);
                Bell = Gi.Stamp.Bell(world, 7, 7, 4);
                Disk = Gi.Stamp.Disk(world, 4, 3);
            }
        }

        private sealed class FieldTwin : IDisposable
        {
            public readonly byte World;
            public readonly byte Grid;
            public readonly byte Moving;
            public readonly byte Covering;
            public readonly byte Highest;
            public readonly byte Lowest;
            public readonly byte Difference;
            public readonly byte Band;
            public readonly byte Smoke;
            public readonly byte[] Layers;
            private readonly byte[] _sourceLayers;
            private readonly byte[] _sourceStamps;
            private readonly sbyte[] _sourceGains;
            private readonly float[] _xs;
            private readonly float[] _ys;
            private readonly GiWorld.SourceId[] _sources;

            public FieldTwin()
            {
                World = GiWorld.New();
                var stamps = new LawStamps(World);
                Grid = Gi.Grid.New(World, GridPower, 0f, 0f, GridSize);
                Moving = Gi.Layer.New(World);
                Covering = Gi.Layer.New(World);
                Highest = Gi.Layer.Max(World, Moving, Covering);
                Lowest = Gi.Layer.Min(World, Moving, Covering);
                Difference = Gi.Layer.Sum(World, Moving, 1, Covering, -1);
                Band = Gi.Layer.Mask(World, Moving, Covering, 1, 60);
                Assert.That(Gi.Layer.Flow.TryCreate(8, 4096, 512, 8192, -4096, out var flow), Is.True);
                Smoke = Gi.Layer.Spread(World, Moving, flow, Covering, 50);
                Layers = new[] { Moving, Covering, Highest, Lowest, Difference, Band, Smoke };
                _sourceLayers = new[] { Covering, Moving, Moving, Moving, Covering, Moving, Covering };
                _sourceStamps = new[] { stamps.Cover, stamps.Tent, stamps.Tent, stamps.Bell, stamps.Disk, stamps.Tent, stamps.Bell };
                _sourceGains = new sbyte[] { 1, 1, 1, 2, 3, -1, 1 };
                _xs = new[] { 16f, 11f, 21f, 44f, 40f, 20f, 50f };
                _ys = new[] { 16f, 11f, 21f, 12f, 44f, 46f, 50f };
                _sources = new GiWorld.SourceId[_xs.Length];
            }

            public void PlaceEverySource()
            {
                for (var i = 0; i < _sources.Length; i++) Place(i);
            }

            public void SwapTheTwoCoveredTents()
            {
                var firstX = _xs[1];
                var firstY = _ys[1];
                MoveTo(1, _xs[2], _ys[2]);
                MoveTo(2, firstX, firstY);
            }

            public void NudgeACoveredTent()
            {
                MoveTo(1, _xs[1] + 1f, _ys[1]);
            }

            public void ApplyRandomEdit(ref GiRandom random)
            {
                var source = 1 + random.Next(_sources.Length - 1);
                switch (random.Next(4))
                {
                    case 0:
                        MoveTo(source, KeepInside(_xs[source] + (random.Next(25) - 12) * 0.25f), KeepInside(_ys[source] + (random.Next(25) - 12) * 0.25f));
                        break;
                    case 1:
                        var other = 1 + random.Next(_sources.Length - 1);
                        var x = _xs[source];
                        var y = _ys[source];
                        MoveTo(source, _xs[other], _ys[other]);
                        MoveTo(other, x, y);
                        break;
                    case 2:
                        GiWorld.Remove(World, _sources[source]);
                        Place(source);
                        break;
                    default:
                        MoveTo(source, _xs[source], _ys[source]);
                        break;
                }
            }

            public void Dispose()
            {
                GiWorld.Free(World);
            }

            private void Place(int source)
            {
                _sources[source] = GiWorld.Place(World, _sourceLayers[source], _xs[source], _ys[source], _sourceStamps[source], _sourceGains[source]);
            }

            private void MoveTo(int source, float x, float y)
            {
                _xs[source] = x;
                _ys[source] = y;
                GiWorld.Move(World, _sources[source], x, y);
            }

            private static float KeepInside(float coordinate)
            {
                return Math.Max(6f, Math.Min(GridSize - 6f, coordinate));
            }
        }

        private enum ProcessRun
        {
            Skipped,
            Managed,
            Burst,
        }

        private sealed class BurstProcessRunner : IDisposable
        {
            private readonly byte _world;
            private readonly EcsWorld _ecs;
            private readonly SystemHandle _process;
            private readonly Entity _frame;

            public BurstProcessRunner(byte world)
            {
                _world = world;
                _ecs = new EcsWorld("GiBurstProcessLaw");
                _process = _ecs.CreateSystem<GiProcessSystem>();
                _frame = _ecs.EntityManager.CreateEntity(typeof(GiFrame));
                _ecs.EntityManager.SetComponentData(_frame, new GiFrame { World = world, Token = GiWorld.Capture(world), Generation = 1u });
            }

            public ProcessRun Process()
            {
                var tickBefore = GiWorld.Tick(_world);
                var runsWithoutBurstBefore = RunsWithoutBurst();
                _process.Update(_ecs.Unmanaged);
                _ecs.EntityManager.CompleteAllTrackedJobs();
                GiRuntime.CompleteAll();
                var tickAfter = GiWorld.Tick(_world);
                if (tickAfter == tickBefore) return ProcessRun.Skipped;
                return RunsWithoutBurst() != runsWithoutBurstBefore ? ProcessRun.Managed : ProcessRun.Burst;
            }

            public ushort FaultsRaised => _ecs.EntityManager.GetComponentData<GiFrame>(_frame).Faults.Raised;

            private int RunsWithoutBurst()
            {
                return _ecs.EntityManager.GetComponentData<GiFrame>(_frame).ProcessRunsWithoutBurst;
            }

            public string Describe()
            {
                var frame = _ecs.EntityManager.GetComponentData<GiFrame>(_frame);
                return "gi tick " + GiWorld.Tick(_world) + ", frame tick " + frame.Tick + ", faults " + frame.Faults.Raised + ", process runs without Burst " +
                       frame.ProcessRunsWithoutBurst + ", recorder gate enabled " + GiRecorderGate.Enabled;
            }

            public void Dispose()
            {
                _ecs.Dispose();
            }
        }

        private static void WaitUntilProcessJobRunsAsBurst()
        {
            using var warmUp = new FieldTwin();
            using var warmUpProcess = new BurstProcessRunner(warmUp.World);
            warmUp.PlaceEverySource();
            var clock = Stopwatch.StartNew();
            var managedRuns = 0;
            while (true)
            {
                var run = warmUpProcess.Process();
                if (run == ProcessRun.Burst) return;
                if (run == ProcessRun.Skipped) Assert.Fail("GiProcessSystem did not process the world: " + warmUpProcess.Describe());
                managedRuns++;
                if (clock.Elapsed.TotalSeconds > SecondsToWaitForBurst)
                {
                    var stillManaged = "GiProcessSystem.ProcessJob still ran as managed code after " + SecondsToWaitForBurst + " s and " + managedRuns + " runs: " +
                                       warmUpProcess.Describe();
                    Assert.Fail(stillManaged);
                }

                Thread.Sleep(20);
            }
        }

        private static void ApplyToBoth(FieldTwin managed, FieldTwin burst, Action<FieldTwin> edit)
        {
            edit(managed);
            edit(burst);
        }

        private static int ChangedTilesThisProcess(FieldTwin twin, byte layer)
        {
            return GiWorld.ChangedTiles(twin.World, twin.Grid, layer, (int*)null);
        }

        private static string DescribeChangeFeedsAndTileSums(FieldTwin twin, int tickBeforeProcess)
        {
            var text = new StringBuilder();
            var tiles = stackalloc int[TileCount];
            foreach (var layer in twin.Layers)
            {
                text.Append("layer ").Append(layer).Append(" changed this process:");
                var changedThisProcess = GiWorld.ChangedTiles(twin.World, twin.Grid, layer, tiles);
                for (var i = 0; i < changedThisProcess; i++) text.Append(' ').Append(tiles[i]);
                text.Append("; changed since the tick before:");
                var changedSince = GiWorld.ChangedTiles(twin.World, twin.Grid, layer, tickBeforeProcess, tiles);
                for (var i = 0; i < changedSince; i++) text.Append(' ').Append(tiles[i]);
                text.Append("; tile sums:");
                for (var tileY = 0; tileY < TilesPerSide; tileY++)
                for (var tileX = 0; tileX < TilesPerSide; tileX++)
                    text.Append(' ').Append(GiWorld.Query(twin.World, twin.Grid, layer, tileX * TileCells, tileY * TileCells, TileCells, TileCells));
                text.Append('\n');
            }

            return text.ToString();
        }

        private static void ProcessBothAndCompare(FieldTwin managed, FieldTwin burst, BurstProcessRunner burstProcess, string frame, List<string> failures)
        {
            var managedTickBefore = GiWorld.Tick(managed.World);
            var burstTickBefore = GiWorld.Tick(burst.World);
            GiWorld.Process(managed.World);
            var run = burstProcess.Process();
            if (run != ProcessRun.Burst)
                failures.Add(frame + ": GiProcessSystem.ProcessJob " + (run == ProcessRun.Managed ? "ran as managed code" : "did not process the world") +
                             ", so this frame proves nothing about Burst: " + burstProcess.Describe());
            var history = GiWorld.LayerHash(managed.World, managed.Grid, managed.Smoke);
            if (history == 0 || history != GiWorld.LayerHash(burst.World, burst.Grid, burst.Smoke))
                failures.Add(frame + ": expected nonempty, identical smoke pages");
            var expected = DescribeChangeFeedsAndTileSums(managed, managedTickBefore);
            var actual = DescribeChangeFeedsAndTileSums(burst, burstTickBefore);
            if (actual != expected) failures.Add(frame + ": Burst Process differs from managed Process\nmanaged:\n" + expected + "Burst:\n" + actual);
        }

        private static void ExpectChangedTiles(FieldTwin twin, byte layer, bool expectAny, string law, List<string> failures)
        {
            var changed = ChangedTilesThisProcess(twin, layer);
            if ((changed > 0) != expectAny) failures.Add(law + ": layer " + layer + " reported " + changed + " changed tiles");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RepeatedRewindPublishesTheAppliedBaselineUnderBurst(bool recorded)
        {
            WaitUntilProcessJobRunsAsBurst();

            var worlds = new byte[2];
            var created = 0;
            try
            {
                for (; created < worlds.Length; created++) worlds[created] = GiWorld.New();
                var grids = new byte[worlds.Length];
                var layers = new byte[worlds.Length];
                var sources = new GiWorld.SourceId[worlds.Length, 3];
                for (var i = 0; i < worlds.Length; i++)
                {
                    var world = worlds[i];
                    grids[i] = Gi.Grid.New(world, 6, 0f, 0f, 64f);
                    layers[i] = Gi.Layer.New(world, Gi.Layer.Precision.Exact);
                    var stamp = Gi.Stamp.Box(world, 4, 2, 19);
                    sources[i, 0] = GiWorld.Place(world, layers[i], 12.5f, 12.5f, stamp, 2);
                    sources[i, 1] = GiWorld.Place(world, layers[i], 20.5f, 20.5f, stamp, 2);
                    sources[i, 2] = GiWorld.Place(world, layers[i], 7.5f, 24.5f, stamp, 2);
                }

                using var burstProcess = new BurstProcessRunner(worlds[1]);
                void Process()
                {
                    GiWorld.Process(worlds[0]);
                    Assert.That(burstProcess.Process(), Is.EqualTo(ProcessRun.Burst), burstProcess.Describe());
                    Assert.That(burstProcess.FaultsRaised, Is.Zero);
                    Assert.That(GiWorld.Tick(worlds[1]), Is.EqualTo(GiWorld.Tick(worlds[0])));
                }

                GiWorld.SourceSpec[,] CaptureSources()
                {
                    var specs = new GiWorld.SourceSpec[worlds.Length, 3];
                    for (var i = 0; i < worlds.Length; i++)
                    for (var j = 0; j < 3; j++)
                    {
                        Assert.That(GiWorld.TryGetSourceSpec(worlds[i], sources[i, j], out var spec), Is.True);
                        specs[i, j] = spec;
                    }
                    return specs;
                }

                Process();
                var checkpoint = CaptureSources();
                if (recorded)
                {
                    for (var i = 0; i < worlds.Length; i++)
                    {
                        GiWorld.Record(worlds[i]);
                        Assert.That(GiWorld.SetGain(worlds[i], sources[i, 0], -2), Is.EqualTo(GiWorld.WriteStatus.Applied));
                        Assert.That(GiWorld.Move(worlds[i], sources[i, 1], 24.5f, 7.5f), Is.EqualTo(GiWorld.WriteStatus.Applied));
                    }
                    Process();
                }

                var applied = CaptureSources();
                var expectedHash = GiWorld.LayerHash(worlds[0], grids[0], layers[0]);
                Assert.That(expectedHash, Is.Not.EqualTo(0UL));
                Assert.That(GiWorld.LayerHash(worlds[1], grids[1], layers[1]), Is.EqualTo(expectedHash));
                var expectedCells = ReadRewindLayer(worlds[0], grids[0], layers[0]);
                Assert.That(ReadRewindLayer(worlds[1], grids[1], layers[1]), Is.EqualTo(expectedCells));
                var appliedTick = GiWorld.Tick(worlds[0]);

                for (var i = 0; i < worlds.Length; i++)
                {
                    var world = worlds[i];
                    if (recorded)
                    {
                        Assert.That(GiWorld.SetGain(world, sources[i, 2], 4), Is.EqualTo(GiWorld.WriteStatus.Applied));
                        Assert.That(GiWorld.SetGain(world, sources[i, 1], 5), Is.EqualTo(GiWorld.WriteStatus.Applied));
                    }
                    else
                    {
                        Assert.That(GiWorld.SetGain(world, sources[i, 0], 5), Is.EqualTo(GiWorld.WriteStatus.Applied));
                    }
                    GiWorld.Rewind(world);
                    for (var j = 0; j < 3; j++)
                    {
                        Assert.That(GiWorld.TryGetSourceSpec(world, sources[i, j], out var spec), Is.True);
                        AssertRewindSpec(checkpoint[i, j], spec);
                    }
                    if (!recorded)
                        Assert.That(GiWorld.Move(world, sources[i, 0], 24.5f, 7.5f), Is.EqualTo(GiWorld.WriteStatus.Applied));
                    GiWorld.Rewind(world);
                    Assert.That(GiWorld.Tick(world), Is.EqualTo(appliedTick));
                    Assert.That(GiWorld.LayerHash(world, grids[i], layers[i]), Is.EqualTo(expectedHash));
                }

                var restored = CaptureSources();
                Process();
                Assert.That(GiWorld.Tick(worlds[0]), Is.EqualTo(appliedTick + 1));
                for (var i = 0; i < worlds.Length; i++)
                {
                    for (var j = 0; j < 3; j++)
                        AssertRewindSpec(applied[i, j], restored[i, j]);
                    Assert.That(GiWorld.LayerHash(worlds[i], grids[i], layers[i]), Is.EqualTo(expectedHash));
                    Assert.That(ReadRewindLayer(worlds[i], grids[i], layers[i]), Is.EqualTo(expectedCells));
                }
            }
            finally
            {
                for (var i = created - 1; i >= 0; i--)
                    GiWorld.Free(worlds[i]);
            }
        }

        private static void AssertRewindSpec(GiWorld.SourceSpec expected, GiWorld.SourceSpec actual)
        {
            Assert.That(BitConverter.SingleToInt32Bits(actual.X), Is.EqualTo(BitConverter.SingleToInt32Bits(expected.X)));
            Assert.That(BitConverter.SingleToInt32Bits(actual.Y), Is.EqualTo(BitConverter.SingleToInt32Bits(expected.Y)));
            Assert.That(BitConverter.SingleToInt32Bits(actual.HeadingRadians), Is.EqualTo(BitConverter.SingleToInt32Bits(expected.HeadingRadians)));
            Assert.That(BitConverter.SingleToInt32Bits(actual.Scale), Is.EqualTo(BitConverter.SingleToInt32Bits(expected.Scale)));
            Assert.That(actual.Gain, Is.EqualTo(expected.Gain));
            Assert.That(actual.Layer, Is.EqualTo(expected.Layer));
            Assert.That(actual.Stamp, Is.EqualTo(expected.Stamp));
        }

        private static short[] ReadRewindLayer(byte world, byte grid, byte layer)
        {
            var cells = new short[64 * 64];
            fixed (short* output = cells)
                GiWorld.QueryRegion(world, grid, layer, 0, 0, 64, 64, output);
            return cells;
        }

        [Test]
        public void ProcessReportsTheSameChangedTilesInBurstAsInManagedCode()
        {
            var failures = new List<string>();
            WaitUntilProcessJobRunsAsBurst();

            using var managed = new FieldTwin();
            using var burst = new FieldTwin();
            using var burstProcess = new BurstProcessRunner(burst.World);

            ApplyToBoth(managed, burst, twin => twin.PlaceEverySource());
            ProcessBothAndCompare(managed, burst, burstProcess, "frame 0, every source placed", failures);

            ApplyToBoth(managed, burst, twin => twin.SwapTheTwoCoveredTents());
            ProcessBothAndCompare(managed, burst, burstProcess, "frame 1, two identical tents swapped", failures);
            ExpectChangedTiles(managed, managed.Moving, false, "managed frame 1, swapped identical tents republish identical cells", failures);
            ExpectChangedTiles(burst, burst.Moving, false, "Burst frame 1, swapped identical tents republish identical cells", failures);

            ApplyToBoth(managed, burst, twin => twin.NudgeACoveredTent());
            ProcessBothAndCompare(managed, burst, burstProcess, "frame 2, a tent nudged under the cover", failures);
            ExpectChangedTiles(managed, managed.Moving, true, "managed frame 2, the nudged tent changes its own layer", failures);
            ExpectChangedTiles(managed, managed.Highest, false, "managed frame 2, the cover still wins every cell of Max", failures);
            ExpectChangedTiles(burst, burst.Highest, false, "Burst frame 2, the cover still wins every cell of Max", failures);

            var managedRandom = new GiRandom(RandomSeed);
            var burstRandom = new GiRandom(RandomSeed);
            for (var frame = 3; frame < 3 + RandomFrames; frame++)
            {
                managed.ApplyRandomEdit(ref managedRandom);
                burst.ApplyRandomEdit(ref burstRandom);
                ProcessBothAndCompare(managed, burst, burstProcess, "frame " + frame + ", random edit", failures);
            }

            UnityEngine.Debug.Log("GiBurstProcessLaw| frames " + (3 + RandomFrames) + " failures " + failures.Count);
            Assert.That(failures, Is.Empty, failures.Count + " Burst-versus-managed failures:\n" + string.Join("\n", failures));
        }
    }
}
