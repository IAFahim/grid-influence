#if !GI_QUILL && (UNITY_EDITOR || UNITY_ENABLE_CHECKS)
using System;
using Gi.Entities.Presentation;
using Gi.Entities.Tests.Support;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Transforms;
using UnityEngine;
using GiGrid = Gi.Grid;
using GiWorld = Gi.World;

namespace Gi.Entities.Tests
{
    public sealed class GiFieldGlDrawTests
    {
        private bool _enabled;
        private bool _heat;
        private bool _cells;
        private bool _bounds;
        private bool _sources;
        private bool _bindings;
        private bool _cull;
        private bool _cullOther;
        private float _height;
        private Color _source;
        private Color _outline;
        private Color _hot;
        private Color _cold;

        [SetUp]
        public void SetUp()
        {
            GiRuntime.CompleteAll();
            GiLiveWorlds.Reclaim();
            _enabled = GiDebugConfig.DrawEnabled.Data;
            _heat = GiDebugConfig.DrawHeat.Data;
            _cells = GiDebugConfig.DrawCells.Data;
            _bounds = GiDebugConfig.DrawBounds.Data;
            _sources = GiDebugConfig.DrawSources.Data;
            _bindings = GiDebugConfig.DrawBindings.Data;
            _cull = GiDebugConfig.DrawCull.Data;
            _cullOther = GiDebugConfig.DrawCullOther.Data;
            _height = GiDebugConfig.DrawHeight.Data;
            _source = GiDebugConfig.DrawSource.Data;
            _outline = GiDebugConfig.DrawTileOutline.Data;
            _hot = GiDebugConfig.DrawHeatHot.Data;
            _cold = GiDebugConfig.DrawHeatCold.Data;
            GiDebugConfig.DrawEnabled.Data = true;
            GiDebugConfig.DrawHeat.Data = true;
            GiDebugConfig.DrawCells.Data = false;
            GiDebugConfig.DrawBounds.Data = true;
            GiDebugConfig.DrawSources.Data = true;
            GiDebugConfig.DrawBindings.Data = true;
            GiDebugConfig.DrawCull.Data = false;
            GiDebugConfig.DrawCullOther.Data = false;
        }

        [TearDown]
        public void TearDown()
        {
            GiDebugConfig.DrawEnabled.Data = _enabled;
            GiDebugConfig.DrawHeat.Data = _heat;
            GiDebugConfig.DrawCells.Data = _cells;
            GiDebugConfig.DrawBounds.Data = _bounds;
            GiDebugConfig.DrawSources.Data = _sources;
            GiDebugConfig.DrawBindings.Data = _bindings;
            GiDebugConfig.DrawCull.Data = _cull;
            GiDebugConfig.DrawCullOther.Data = _cullOther;
            GiDebugConfig.DrawHeight.Data = _height;
            GiDebugConfig.DrawSource.Data = _source;
            GiDebugConfig.DrawTileOutline.Data = _outline;
            GiDebugConfig.DrawHeatHot.Data = _hot;
            GiDebugConfig.DrawHeatCold.Data = _cold;
        }

        private static GiFieldDrawStats Stats(GiEcsFixture fixture)
        {
            return fixture.Manager.GetComponentData<GiFieldDrawStats>(fixture.FrameEntity);
        }

        private static GiEcsFixture Fixture(string name, out SystemHandle draw)
        {
            var fixture = new GiEcsFixture(name);
            fixture.SetProfileWith(GiSenseTests.Sampled, GiSenseTests.Gated, GiSenseKindsTests.Max, GiSenseKindsTests.Nearest);
            draw = fixture.AddFieldDraw();
            for (var i = 0; i < 24; i++)
                fixture.CreateEmitter((byte)(i % 2), (byte)(i % 6), (sbyte)(3 + i % 5), 8f + (i * 7) % 48, 8f + (i * 11) % 48);

            var archetype = fixture.Manager.CreateArchetype(typeof(LocalTransform), typeof(ProbeSample), typeof(KindMax), typeof(KindNearest));
            for (var i = 0; i < 40; i++)
            {
                var probe = fixture.Manager.CreateEntity(archetype);
                fixture.Manager.SetComponentData(probe, LocalTransform.FromPosition(6f + i % 50, 0f, 6f + i / 50));
            }

            return fixture;
        }

        private static void Settle(GiEcsFixture fixture)
        {
            fixture.Frame1();
            fixture.Frame1();
            fixture.Complete();
        }

        private static ref GiFieldGlDrawSystem System(GiEcsFixture fixture, SystemHandle draw)
        {
            return ref fixture.World.Unmanaged.GetUnsafeSystemRef<GiFieldGlDrawSystem>(draw);
        }

        private static int CountColour(NativeArray<GiDrawVertex>.ReadOnly vertices, Color colour)
        {
            var count = 0;
            for (var i = 0; i < vertices.Length; i++)
                if (vertices[i].Color == colour)
                    count++;
            return count;
        }

        [Test]
        public void WithoutQuillTheFieldDrawBuildsHeatSourcesBoundsAndBindings()
        {
            using var fixture = Fixture("GlDrawBuilds", out var draw);
            Settle(fixture);

            var stats = Stats(fixture);
            Assert.That(stats.MirrorTiles, Is.GreaterThan(0));
            Assert.That(stats.DrawnTiles, Is.GreaterThan(0));
            Assert.That(stats.DrawnSources, Is.GreaterThan(0));
            Assert.That(stats.DrawnBindings, Is.GreaterThan(0));
            ref var system = ref System(fixture, draw);
            Assert.That(system.Quads.Length, Is.EqualTo(stats.DrawnTiles * 4));
            Assert.That(system.Lines.Length % 2, Is.EqualTo(0));
            Assert.That(CountColour(system.Lines, GiDebugConfig.DrawSource.Data), Is.GreaterThan(0));
            Assert.That(CountColour(system.Lines, GiDebugConfig.DrawBounds0.Data), Is.EqualTo(24));
            Assert.That(fixture.Frame.Faults.Raised, Is.EqualTo(0));
        }

        [Test]
        public void EachDrawSettingChangesWhatIsBuilt()
        {
            using var fixture = Fixture("GlDrawSettings", out var draw);
            Settle(fixture);
            var tiles = Stats(fixture).DrawnTiles;
            Assert.That(tiles, Is.GreaterThan(0));

            var marker = new Color(0.125f, 0.25f, 0.375f, 0.5f);
            GiDebugConfig.DrawSource.Data = marker;
            GiDebugConfig.DrawTileOutline.Data = marker;
            GiDebugConfig.DrawHeatHot.Data = marker;
            GiDebugConfig.DrawHeatCold.Data = marker;
            GiDebugConfig.DrawHeight.Data = 3f;
            Settle(fixture);
            ref var system = ref System(fixture, draw);
            Assert.That(system.Quads.Length, Is.GreaterThan(0));
            Assert.That(CountColour(system.Quads, marker), Is.EqualTo(system.Quads.Length));
            Assert.That(CountColour(system.Lines, marker), Is.GreaterThan(tiles * 8));
            for (var i = 0; i < system.Quads.Length; i++) Assert.That(system.Quads[i].Position.y, Is.GreaterThanOrEqualTo(3f));

            GiDebugConfig.DrawCells.Data = true;
            Settle(fixture);
            Assert.That(Stats(fixture).DrawnTiles, Is.GreaterThan(tiles));

            GiDebugConfig.DrawCells.Data = false;
            GiDebugConfig.DrawHeat.Data = false;
            GiDebugConfig.DrawSources.Data = false;
            GiDebugConfig.DrawBindings.Data = false;
            GiDebugConfig.DrawBounds.Data = false;
            Settle(fixture);
            var stats = Stats(fixture);
            Assert.That(stats.DrawnTiles, Is.EqualTo(0));
            Assert.That(stats.DrawnSources, Is.EqualTo(0));
            Assert.That(stats.DrawnBindings, Is.EqualTo(0));
            Assert.That(System(fixture, draw).Quads.Length, Is.EqualTo(0));
            Assert.That(System(fixture, draw).Lines.Length, Is.EqualTo(0));

            GiDebugConfig.DrawHeat.Data = true;
            GiDebugConfig.DrawEnabled.Data = false;
            Settle(fixture);
            Assert.That(System(fixture, draw).Quads.Length, Is.EqualTo(0));
            Assert.That(Stats(fixture).Drawn, Is.EqualTo(0));
        }

        [Test]
        public void TilesSourcesAndBindingsOutsideTheCameraAreNotBuilt()
        {
            GiDebugConfig.DrawCull.Data = true;
            using var fixture = Fixture("GlDrawCull", out _);
            var cameraObject = new GameObject("GlDrawCamera");
            try
            {
                cameraObject.tag = "MainCamera";
                var camera = cameraObject.AddComponent<Camera>();
                cameraObject.transform.position = new Vector3(9000f, 900f, 9000f);
                cameraObject.transform.rotation = Quaternion.LookRotation(Vector3.forward);
                camera.nearClipPlane = 0.3f;
                camera.farClipPlane = 100f;
                Settle(fixture);

                var hidden = Stats(fixture);
                Assert.That(hidden.VisibleTiles, Is.EqualTo(0));
                Assert.That(hidden.DrawnSources, Is.EqualTo(0));
                Assert.That(hidden.DrawnBindings, Is.EqualTo(0));

                cameraObject.transform.position = new Vector3(32f, 40f, 32f);
                cameraObject.transform.rotation = Quaternion.LookRotation(new Vector3(-1f, -1f, -1f));
                camera.farClipPlane = 300f;
                Settle(fixture);

                var seen = Stats(fixture);
                Assert.That(seen.VisibleTiles, Is.GreaterThan(0));
                Assert.That(seen.DrawnSources, Is.GreaterThan(0));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        [Test]
        public void ShrinkingTheGridDoesNotKeepTilesFromTheLargerProfile()
        {
            using var fixture = new GiEcsFixture("GlDrawResize");
            var large = GiScenarioProfile.Standard().ToSpec();
            large.Grids[0].Power = 7;
            fixture.SetProfile(large);
            var draw = fixture.AddFieldDraw();
            fixture.CreateEmitter(0, 0, 6, 50f, 50f);
            Settle(fixture);

            var tile = new short[GiFieldGlDrawSystem.CellsPerTile];
            Assert.That(fixture.Frame.Tables.TryGrid(0, out var grid), Is.True);
            Assert.That(System(fixture, draw).TryReadTile(grid, 15, tile), Is.True);

            fixture.SetStandardProfile();
            Settle(fixture);
            Assert.That(fixture.Frame.Tables.TryGrid(0, out grid), Is.True);
            Assert.That(System(fixture, draw).TryReadTile(grid, 15, tile), Is.False);
            Assert.That(System(fixture, draw).TryReadTile(grid, 3, tile), Is.True);
            Assert.That(fixture.Frame.Tables.TryGrid(1, out var unchanged), Is.True);
            Assert.That(System(fixture, draw).TryReadTile(unchanged, 15, tile), Is.True);
            Assert.That(Stats(fixture).MirrorTiles, Is.EqualTo(2));
        }

        [Test]
        public unsafe void TheCachedTilesEqualTheFieldOnTheSameLayerAndTick()
        {
            using var fixture = Fixture("GlDrawTiles", out var draw);
            Settle(fixture);

            var frame = fixture.Frame;
            Assert.That(frame.Tables.TryLayer(new GiLayerKey(0), out var layer), Is.True);
            ref var system = ref System(fixture, draw);
            var cellsPerTile = GiFieldGlDrawSystem.CellsPerTile;
            var tileCells = stackalloc short[cellsPerTile];
            var expected = stackalloc short[cellsPerTile];
            var live = 0;
            for (var grid = 0; grid < frame.Tables.GridCount; grid++)
            {
                Assert.That(frame.Tables.TryGrid(grid, out var gridId), Is.True);
                Assert.That(GiGrid.TryGetSpec(frame.World, gridId, out var power, out _, out _, out _), Is.True);
                var tilesPerSide = Math.Max(1, (1 << power) >> GiFieldGlDrawSystem.TileBits);
                for (var tile = 0; tile < tilesPerSide * tilesPerSide; tile++)
                {
                    GiWorld.QueryRegion(frame.World, gridId, layer, (tile % tilesPerSide) * GiFieldGlDrawSystem.TileCells,
                        (tile / tilesPerSide) * GiFieldGlDrawSystem.TileCells, GiFieldGlDrawSystem.TileCells, GiFieldGlDrawSystem.TileCells, expected);
                    var any = false;
                    for (var cell = 0; cell < cellsPerTile; cell++) any |= expected[cell] != 0;

                    var has = system.TryReadTile(gridId, tile, new Span<short>(tileCells, cellsPerTile));
                    Assert.That(has, Is.EqualTo(any), $"grid {grid} tile {tile} liveness");
                    if (!has) continue;

                    live++;
                    for (var cell = 0; cell < cellsPerTile; cell++)
                        Assert.That(tileCells[cell], Is.EqualTo(expected[cell]), $"grid {grid} tile {tile} cell {cell}");
                }
            }

            Assert.That(live, Is.GreaterThan(0));
            Assert.That(Stats(fixture).MirrorTiles, Is.EqualTo(live));
        }

        [Test]
        public void OneHundredSteadyFramesWithTheDrawActiveAllocateNothing()
        {
            using var fixture = Fixture("GlDrawAlloc", out _);
            Settle(fixture);
            var emitters = fixture.Manager.CreateEntityQuery(typeof(GiEmitter), typeof(LocalTransform)).ToEntityArray(Allocator.Persistent);
            var phase = 0f;

            void Step()
            {
                for (var t = 0; t < 20; t++)
                {
                    phase += 0.25f;
                    for (var i = 0; i < emitters.Length; i += 9)
                        fixture.Manager.SetComponentData(emitters[i], LocalTransform.FromPosition(8f + i % 48 + phase % 3f, 0f, 8f + i / 48));
                    fixture.Frame1();
                }
            }

            try
            {
                Assert.That(SteadyThreadZero(Step, 16, 5), Is.True);
            }
            finally
            {
                emitters.Dispose();
            }
        }

        private static bool SteadyThreadZero(Action window, int windows, int consecutive)
        {
            var run = 0;
            for (var i = 0; i < windows; i++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                window();
                run = GC.GetAllocatedBytesForCurrentThread() - before == 0L ? run + 1 : 0;
                if (run >= consecutive) return true;
            }

            return false;
        }
    }
}
#endif
