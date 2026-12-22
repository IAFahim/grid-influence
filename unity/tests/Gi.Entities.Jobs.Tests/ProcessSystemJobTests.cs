using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using Xunit;
using GiWorld = Gi.World;

namespace Gi.Entities.Jobs.Tests
{
    public sealed unsafe class ProcessSystemJobTests
    {
        private const int Frames = 48;

        private sealed class Scene
        {
            public byte World;
            public byte[] Stamps = Array.Empty<byte>();
            public byte Persistent;
            public byte Transient;
            public byte Wide;
            public int Layers;
            public readonly List<GiWorld.SourceId> Live = new List<GiWorld.SourceId>();
        }

        private sealed class Host
        {
            public GiProcessSystem System;
            public SystemState State;
            public GiFrame Frame;
            public int Pieces;
        }

        private static Scene Build()
        {
            var s = new Scene { World = GiWorld.New() };
            var w = s.World;
            Grid.New(w, 7, 0f, 0f, 128f);
            Grid.New(w, 6, -9.5f, 4.25f, 150f);
            s.Persistent = Layer.New(w, Layer.Precision.Exact);
            var cell = Layer.New(w, Layer.Precision.Cell);
            s.Transient = Layer.New(w, Layer.Residency.Transient, Layer.Precision.Cell);
            s.Wide = Layer.New(w, Layer.Residency.Transient, Layer.Precision.Cell);
            GiWorld.ConfigureConvolveCost(w, s.Transient, 1);
            Layer.Sum(w, cell, 1, s.Transient, 2);
            Layer.Max(w, s.Persistent, s.Wide);
            s.Layers = Layer.Count(w);
            s.Stamps = new[]
            {
                Stamp.Box(w, 4, 4, 90),
                Stamp.Box(w, 3, 5, -70),
                Stamp.Box(w, 6, 6, 127),
                Stamp.Tent(w, 7, 7, 100),
                Stamp.Disk(w, 4, 60),
                Stamp.Cone(w, 5, 45, 90)
            };
            return s;
        }

        private static float Coordinate(Random rng)
        {
            return rng.Next(20) == 0 ? (float)(rng.NextDouble() * 300 - 80) : (float)(rng.NextDouble() * 140 - 6);
        }

        private static void Step(Scene s, Random rng)
        {
            var w = s.World;
            var writes = rng.Next(0, 60);
            for (var i = 0; i < writes; i++)
            {
                var roll = rng.Next(8);
                if (roll < 4 || s.Live.Count == 0)
                {
                    var id = GiWorld.Place(w, s.Persistent, Coordinate(rng), Coordinate(rng), s.Stamps[rng.Next(s.Stamps.Length)], (sbyte)rng.Next(-16, 17));
                    if (id != default) s.Live.Add(id);
                    continue;
                }

                var pick = rng.Next(s.Live.Count);
                if (roll < 6)
                {
                    GiWorld.Move(w, s.Live[pick], Coordinate(rng), Coordinate(rng));
                    continue;
                }

                GiWorld.Remove(w, s.Live[pick]);
                s.Live[pick] = s.Live[s.Live.Count - 1];
                s.Live.RemoveAt(s.Live.Count - 1);
            }

            var count = rng.Next(0, 500);
            var xs = new float[count];
            var ys = new float[count];
            var stamps = new byte[count];
            var gains = new sbyte[count];
            for (var i = 0; i < count; i++)
            {
                xs[i] = Coordinate(rng);
                ys[i] = Coordinate(rng);
                stamps[i] = s.Stamps[rng.Next(2)];
                gains[i] = (sbyte)rng.Next(-16, 17);
            }

            GiWorld.Splat(w, s.Transient, xs, ys, stamps, gains);
            var hot = rng.Next(100, 600);
            var hx = new float[hot];
            var hy = new float[hot];
            var cx = (float)(rng.NextDouble() * 100 + 10);
            var cy = (float)(rng.NextDouble() * 100 + 10);
            for (var i = 0; i < hot; i++)
            {
                hx[i] = cx + (float)(rng.NextDouble() * 6);
                hy[i] = cy + (float)(rng.NextDouble() * 6);
            }

            GiWorld.Splat(w, s.Wide, hx, hy, s.Stamps[2], 16);
        }

        private static Host Open(Scene scene, int pieces)
        {
            var host = new Host { Pieces = pieces };
            host.System.OnCreate(ref host.State);
            host.Frame = new GiFrame { World = scene.World, Token = GiWorld.Capture(scene.World), Tick = GiWorld.Tick(scene.World), Generation = 1u };
            return host;
        }

        private static void Update(Host host)
        {
            GiRuntimeConfig.ProcessPieces.Data = host.Pieces;
            ComponentLookup<GiFrame>.Value = host.Frame;
            host.System.OnUpdate(ref host.State);
            host.State.Dependency.Complete();
            host.Frame = ComponentLookup<GiFrame>.Value;
        }

        private static void AssertSame(Scene a, Scene b, string where)
        {
            Assert.Equal(GiWorld.Tick(a.World), GiWorld.Tick(b.World));
            var tilesA = new int[1 << 12];
            var tilesB = new int[1 << 12];
            for (byte grid = 0; grid < 2; grid++)
            for (byte layer = 0; layer < a.Layers; layer++)
            {
                var at = where + " grid " + grid + " layer " + layer;
                Assert.True(GiWorld.LayerHash(a.World, grid, layer) == GiWorld.LayerHash(b.World, grid, layer), at + " layer hash");
                int changedA, changedB;
                fixed (int* pa = tilesA)
                fixed (int* pb = tilesB)
                {
                    changedA = GiWorld.ChangedTiles(a.World, grid, layer, pa);
                    changedB = GiWorld.ChangedTiles(b.World, grid, layer, pb);
                }

                Assert.True(tilesA.AsSpan(0, changedA).SequenceEqual(tilesB.AsSpan(0, changedB)), at + " changed tiles");
                Assert.True(GiWorld.QueryMax(a.World, grid, layer, out var ax, out var ay) == GiWorld.QueryMax(b.World, grid, layer, out var bx, out var by), at + " max");
                Assert.True(ax == bx && ay == by, at + " argmax");
                var tiles = GiWorld.GetContext(a.World)->Grids[grid].TileCount;
                for (var tile = 0; tile < tiles; tile++)
                    Assert.True(GiWorld.TileHash(a.World, grid, layer, tile) == GiWorld.TileHash(b.World, grid, layer, tile), at + " tile " + tile);
            }

            GiWorld.Memory(a.World, out var bytesA, out var countA, out var pagesA, out _, out var sourcesA);
            GiWorld.Memory(b.World, out var bytesB, out var countB, out var pagesB, out _, out var sourcesB);
            Assert.Equal((bytesA, countA, pagesA, sourcesA), (bytesB, countB, pagesB, sourcesB));
        }

        private static void AssertSameFrame(GiFrame a, GiFrame b, string where)
        {
            Assert.True(a.Tick == b.Tick, where + " frame tick");
            Assert.True(a.Faults.Raised == b.Faults.Raised, where + " faults");
            Assert.True(a.Token.RevisionAtCapture == b.Token.RevisionAtCapture, where + " token");
            Assert.True(a.ProcessRunsWithoutBurst == b.ProcessRunsWithoutBurst, where + " runs without Burst");
        }

        [Theory]
        [InlineData(0, 3, 4)]
        [InlineData(0, 7, 8)]
        [InlineData(2, 3, 4)]
        [InlineData(5, 1, 2)]
        [InlineData(64, 3, 4)]
        public void PiecesOnJobThreadsMatchProcessAndTheSingleJob(int configured, int workers, int threads)
        {
            JobsUtility.JobWorkerCount = workers;
            IJobParallelForDeferExtensions.Threads = threads;
            IJobParallelForDeferExtensions.Widest = 0;
            GiRecorderGate.Enabled = false;
            GiDebugConfig.Guard.Data = true;
            GiGuard.Create();
            var guardBefore = GiGuard.Violations;
            var plain = Build();
            var pieces = Build();
            var single = Build();
            var rngPlain = new Random(1234 + configured);
            var rngPieces = new Random(1234 + configured);
            var rngSingle = new Random(1234 + configured);
            var piecesHost = Open(pieces, configured);
            var singleHost = Open(single, 1);
            try
            {
                for (var frame = 0; frame < Frames; frame++)
                {
                    Step(plain, rngPlain);
                    Step(pieces, rngPieces);
                    Step(single, rngSingle);
                    if (frame == 17)
                    {
                        piecesHost.Frame.Token = new GiWorld.Token(pieces.World, piecesHost.Frame.Token.RevisionAtCapture + 7);
                        singleHost.Frame.Token = new GiWorld.Token(single.World, singleHost.Frame.Token.RevisionAtCapture + 7);
                    }

                    var invalid = frame == 29;
                    var piecesToken = piecesHost.Frame.Token;
                    var singleToken = singleHost.Frame.Token;
                    if (invalid)
                    {
                        piecesHost.Frame.Token = new GiWorld.Token(pieces.World, 0);
                        singleHost.Frame.Token = new GiWorld.Token(single.World, 0);
                    }
                    else
                    {
                        GiWorld.Process(plain.World);
                    }

                    Update(piecesHost);
                    Update(singleHost);
                    if (invalid)
                    {
                        piecesHost.Frame.Token = piecesToken;
                        singleHost.Frame.Token = singleToken;
                    }

                    var where = "pieces " + configured + " frame " + frame;
                    Assert.Equal(0, GiWorld.GetContext(pieces.World)->Pieces);
                    AssertSame(plain, pieces, where);
                    AssertSame(plain, single, where);
                    AssertSameFrame(singleHost.Frame, piecesHost.Frame, where);
                    Assert.Equal(GiWorld.Tick(pieces.World), piecesHost.Frame.Tick);
                    Assert.Equal(frame + 1, piecesHost.Frame.ProcessRunsWithoutBurst);
                }

                Assert.True(piecesHost.Frame.Faults.Raised != 0);
                Assert.InRange(IJobParallelForDeferExtensions.Widest, 2, ProcessWindow.PiecesFor(configured, workers));
                Assert.Equal(guardBefore, GiGuard.Violations);
            }
            finally
            {
                piecesHost.System.OnDestroy(ref piecesHost.State);
                singleHost.System.OnDestroy(ref singleHost.State);
                GiWorld.Free(plain.World);
                GiWorld.Free(pieces.World);
                GiWorld.Free(single.World);
            }
        }

        [Fact]
        public void RecorderAndNoJobWorkersKeepTheSingleJob()
        {
            Assert.Equal(1, ProcessWindow.PiecesFor(0, 0));
            Assert.Equal(16, ProcessWindow.PiecesFor(0, 3));
            Assert.Equal(1, ProcessWindow.PiecesFor(1, 7));
            Assert.Equal(6, ProcessWindow.PiecesFor(6, 0));
            JobsUtility.JobWorkerCount = 3;
            GiRecorderGate.Enabled = true;
            var heard = GiRecorderGate.Heard;
            var scene = Build();
            var host = Open(scene, 0);
            try
            {
                Step(scene, new Random(5));
                Update(host);
                Assert.Equal(heard + 1, GiRecorderGate.Heard);
                Assert.Equal(GiWorld.Tick(scene.World), host.Frame.Tick);
            }
            finally
            {
                GiRecorderGate.Enabled = false;
                host.System.OnDestroy(ref host.State);
                GiWorld.Free(scene.World);
            }
        }

        [Fact]
        public void DeadFrameRunsNothing()
        {
            JobsUtility.JobWorkerCount = 3;
            var scene = Build();
            var host = Open(scene, 0);
            try
            {
                host.Frame.Generation = 0u;
                Step(scene, new Random(9));
                var tick = GiWorld.Tick(scene.World);
                Update(host);
                Assert.Equal(tick, GiWorld.Tick(scene.World));
                Assert.Equal(0, host.Frame.ProcessRunsWithoutBurst);
                Assert.Equal(0, GiWorld.GetContext(scene.World)->Pieces);
            }
            finally
            {
                host.System.OnDestroy(ref host.State);
                GiWorld.Free(scene.World);
            }
        }
    }
}
