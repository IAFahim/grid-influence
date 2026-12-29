using System.Collections.Generic;
using System.Text.RegularExpressions;
using Gi.Entities.Authoring;
using Gi.Entities.Editor;
using Gi.Entities.Tests;
using Gi.Entities.Tests.Authored;
using Gi.Entities.Tests.Support;
using NUnit.Framework;
using Unity.Entities;
using Unity.Transforms;
using UnityEditor;
using UnityEngine;
using EcsWorld = Unity.Entities.World;
using UnityEngine.TestTools;

namespace Gi.Entities.Editor.Tests
{
    public sealed class GiSensorBakingTests
    {
        private readonly List<Object> _made = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var made in _made)
                if (made != null)
                    Object.DestroyImmediate(made);
            _made.Clear();
        }

        private GiProfile Profile()
        {
            return GiAuthoredProfile.FromScenario(GiScenarioProfile.Standard(), _made);
        }

        private GiSensorAuthoring Sensor(string name, GiProfile profile, int layer)
        {
            var authoring = new GameObject(name).AddComponent<GiSensorAuthoring>();
            _made.Add(authoring.gameObject);
            authoring.Profile = profile;
            authoring.Layer = profile.Layers[layer];
            return authoring;
        }

        private static List<Entity> All<T>(EcsWorld world)
        {
            using var query = world.EntityManager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<T>() },
                Options = EntityQueryOptions.IncludePrefab | EntityQueryOptions.IncludeDisabledEntities,
            });
            return new List<Entity>(query.ToEntityArray(Unity.Collections.Allocator.Temp));
        }

        [Test]
        public void ASensorBakesEveryEnabledBindingKindWithItsReachThresholdAndExcludeSelf()
        {
            var profile = Profile();
            var authoring = Sensor("Sensor", profile, 0);
            authoring.Value = true;
            authoring.ValueExcludeSelf = true;
            authoring.Gradient = true;
            authoring.GradientExcludeSelf = true;
            authoring.Area = true;
            authoring.AreaReach = 12.5f;
            authoring.AreaExcludeSelf = true;
            authoring.Max = true;
            authoring.MaxReach = 7.25f;
            authoring.Nearest = true;
            authoring.NearestReach = 21.5f;
            authoring.NearestThreshold = 40;
            Assert.That(GiSensorBindings.Fix(authoring), Is.True);

            var world = GiBaking.Bake(authoring.gameObject);
            try
            {
                var entities = All<GiSensorValue>(world);
                Assert.That(entities.Count, Is.EqualTo(1));
                var manager = world.EntityManager;
                var entity = entities[0];
                Assert.That(manager.GetComponentData<GiSensorValue>(entity).ExcludeSelf, Is.True);
                Assert.That(manager.GetComponentData<GiSensorGradient>(entity).ExcludeSelf, Is.True);
                Assert.That(manager.GetComponentData<GiSensorArea>(entity).Reach, Is.EqualTo(12.5f));
                Assert.That(manager.GetComponentData<GiSensorArea>(entity).ExcludeSelf, Is.True);
                var max = manager.GetComponentData<GiSensorMax>(entity);
                Assert.That(max.Reach, Is.EqualTo(7.25f));
                var nearest = manager.GetComponentData<GiSensorNearest>(entity);
                Assert.That(nearest.Reach, Is.EqualTo(21.5f));
                Assert.That(nearest.Threshold, Is.EqualTo((short)40));
                Assert.That(manager.HasComponent<GiSensorFound>(entity), Is.True);
                Assert.That(manager.IsComponentEnabled<GiSensorFound>(entity), Is.False);
                Assert.That(manager.HasComponent<LocalTransform>(entity), Is.True);
            }
            finally
            {
                GiBaking.Dispose(world);
            }
        }

        [Test]
        public void ASensorWithNoKindsEnabledBakesNoSensorComponents()
        {
            var profile = Profile();
            var authoring = Sensor("Empty", profile, 0);

            var world = GiBaking.Bake(authoring.gameObject);
            try
            {
                Assert.That(All<GiSensorValue>(world), Is.Empty);
                Assert.That(All<GiSensorGradient>(world), Is.Empty);
                Assert.That(All<GiSensorArea>(world), Is.Empty);
                Assert.That(All<GiSensorMax>(world), Is.Empty);
                Assert.That(All<GiSensorNearest>(world), Is.Empty);
                Assert.That(All<GiSensorFound>(world), Is.Empty);
            }
            finally
            {
                GiBaking.Dispose(world);
            }
        }

        [Test]
        public void AStaticSensorBakesWithoutALocalTransform()
        {
            var profile = Profile();
            var authoring = Sensor("Static", profile, 0);
            authoring.Moves = false;
            authoring.Value = true;
            GiSensorBindings.Fix(authoring);

            var world = GiBaking.Bake(authoring.gameObject);
            try
            {
                var entities = All<GiSensorValue>(world);
                Assert.That(entities.Count, Is.EqualTo(1));
                Assert.That(world.EntityManager.HasComponent<LocalTransform>(entities[0]), Is.False);
                Assert.That(world.EntityManager.HasComponent<LocalToWorld>(entities[0]), Is.True);
            }
            finally
            {
                GiBaking.Dispose(world);
            }
        }

        [Test]
        public void SensorBakerErrorsNameTheAuthoringObject()
        {
            var profile = Profile();
            var noProfile = Sensor("No Profile", profile, 0);
            noProfile.Profile = null;
            noProfile.Value = true;
            var noLayer = Sensor("No Layer", profile, 0);
            noLayer.Layer = null;
            var foreign = Sensor("Foreign Layer", profile, 0);
            var other = GiAuthoredProfile.FromScenario(GiScenarioProfile.Standard(), _made);
            foreign.Layer = other.Layers[0];
            var noReach = Sensor("No Reach", profile, 0);
            noReach.Area = true;
            noReach.AreaReach = 0f;
            var onTransient = Sensor("On Transient", profile, 2);
            onTransient.Gradient = true;
            onTransient.GradientExcludeSelf = true;

            EcsWorld world = null;
            var errors = GiBaking.ErrorsLoggedWhile(() =>
                world = GiBaking.Bake(noProfile.gameObject, noLayer.gameObject, foreign.gameObject, noReach.gameObject, onTransient.gameObject));
            try
            {
                Assert.That(errors, Has.Count.EqualTo(5), "one error per broken sensor, in any order: the baker's visiting order is not fixed");
                Assert.That(errors, Has.Exactly(1).Match("Gi sensor 'No Profile': No profile is assigned"));
                Assert.That(errors, Has.Exactly(1).Match("Gi sensor 'No Layer': No layer is assigned"));
                Assert.That(errors, Has.Exactly(1).Match("Gi sensor 'Foreign Layer': The layer is not in the profile's stack"));
                Assert.That(errors, Has.Exactly(1).Match("Gi sensor 'No Reach': The area sensor needs a positive reach"));
                Assert.That(errors, Has.Exactly(1).Match($"Gi sensor 'On Transient': {Regex.Escape(GiBindingTable.Describe(GiBindingStatus.ExcludeOnTransient))}"));
                Assert.That(All<GiSensorValue>(world), Is.Empty);
                Assert.That(All<GiSensorGradient>(world), Is.Empty);
                Assert.That(All<GiSensorArea>(world), Is.Empty);
                Assert.That(All<GiSensorNearest>(world), Is.Empty);
                Assert.That(All<GiSensorFound>(world), Is.Empty);
            }
            finally
            {
                GiBaking.Dispose(world);
            }
        }

        [Test]
        public void ASenseWithNoBindingNamesTheRowToAddAndBakesNothing()
        {
            var profile = Profile();
            var authoring = Sensor("Follower", profile, 0);
            authoring.Gradient = true;

            LogAssert.Expect(LogType.Error, new Regex("Gi sensor 'Follower': Gradient is ticked, but the profile '.*' has no Gradient binding that writes GiSensorGradient.Gradient, so it would always read 0"));
            var world = GiBaking.Bake(authoring.gameObject);
            try
            {
                Assert.That(All<GiSensorGradient>(world), Is.Empty);
            }
            finally
            {
                GiBaking.Dispose(world);
            }
        }

        [Test]
        public void FixBindingsLeavesAnExistingWriterAndItsWorkingSensorAlone()
        {
            var profile = Profile();
            var authoring = Sensor("Guard", profile, 0);
            authoring.Area = true;
            authoring.AreaReach = 6f;
            authoring.AreaExcludeSelf = true;
            profile.Bindings.Add(new GiBindingEntry
            {
                Kind = GiBindingKind.Area,
                Layer = profile.Layers[1],
                Reach = 3f,
                Total = GiFieldRef.Of(typeof(GiSensorArea), nameof(GiSensorArea.Total)),
            });

            var existing = Sensor("Existing guard", profile, 1);
            existing.Area = true;
            var row = profile.Bindings[0];
            row.ReachField = GiFieldRef.Of(typeof(GiSensorArea), nameof(GiSensorArea.Reach));
            profile.Bindings[0] = row;

            var errors = new List<string>();
            Assert.That(GiSensorResolve.Sensor(existing, out _, errors), Is.True, string.Join("\n", errors));
            Assert.That(GiSensorResolve.Sensor(authoring, out _, errors), Is.False);
            Assert.That(errors, Has.Some.Contains("Area is already bound to " + profile.Layers[1].name + " in this profile."));
            Assert.That(GiSensorBindings.Needed(authoring), Is.False);
            Assert.That(GiSensorBindings.Fix(authoring), Is.False);

            authoring.Value = true;
            Assert.That(GiSensorBindings.Fix(authoring), Is.True);
            Assert.That(profile.Bindings.Count, Is.EqualTo(2));
            Assert.That(profile.Bindings[0], Is.EqualTo(row));
            errors.Clear();
            Assert.That(GiSensorResolve.Sensor(existing, out _, errors), Is.True, string.Join("\n", errors));

            Undo.PerformUndo();
            Assert.That(profile.Bindings.Count, Is.EqualTo(1), "Fix bindings is one Undo step");
            Assert.That(profile.Bindings[0].Layer, Is.EqualTo(row.Layer));
            Assert.That(profile.Bindings[0].Total.Field, Is.EqualTo(row.Total.Field));
            Assert.That(profile.Bindings[0].ReachField.Field, Is.EqualTo(row.ReachField.Field));
        }

        [Test]
        public void FixBindingsGivesEverySenseARowThatPassesTheProfileCheck()
        {
            var profile = Profile();
            var authoring = Sensor("Scout", profile, 0);
            authoring.Value = true;
            authoring.Gradient = true;
            authoring.Area = true;
            authoring.Max = true;
            authoring.Nearest = true;

            Assert.That(GiSensorBindings.Fix(authoring), Is.True);
            Assert.That(profile.Bindings.Count, Is.EqualTo(5));
            Assert.That(profile.Check(), Is.Empty);
            var errors = new List<string>();
            Assert.That(GiSensorResolve.Sensor(authoring, out _, errors), Is.True, string.Join("\n", errors));
            var nearest = profile.Bindings[GiSensorResolve.Writer(profile, GiSense.Nearest)];
            Assert.That(System.Type.GetType(nearest.Coverage.Type), Is.EqualTo(typeof(GiSensorFound)), "the found tag is switched on by the Nearest row");
        }

        private Entity SensedEntity(GiEcsFixture fixture, GiSensorSettings settings, float x, float z)
        {
            var entity = fixture.Manager.CreateEntity(typeof(LocalTransform));
            fixture.Manager.SetComponentData(entity, LocalTransform.FromPosition(x, 0f, z));
            var commands = new GiEntityManagerCommands(fixture.Manager, entity);
            GiSensorBuilder.Apply(ref commands, settings);
            return entity;
        }

        [Test]
        public void TheRowsFixBindingsWritesMakeEverySenseReadTheFieldAtRunTime()
        {
            GiRuntime.CompleteAll();
            var profile = ScriptableObject.CreateInstance<GiProfile>();
            _made.Add(profile);
            profile.Axes = GiPlaneAxes.Xz;
            profile.Grids.Add(new GiGridEntry { Power = 6, Origin = Vector2.zero, Size = 64f });
            var layer = ScriptableObject.CreateInstance<GiLayerAsset>();
            _made.Add(layer);
            layer.Owner = profile;
            layer.Kind = GiLayerKind.Persistent;
            profile.Layers.Add(layer);
            var cone = ScriptableObject.CreateInstance<GiStampAsset>();
            _made.Add(cone);
            cone.Shape = GiStampShape.Cone;
            cone.Radius = 10;
            cone.Value = 100;
            profile.Stamps.Add(cone);

            var authoring = Sensor("Scout", profile, 0);
            authoring.Value = true;
            authoring.Gradient = true;
            authoring.Area = true;
            authoring.AreaReach = 6f;
            authoring.Max = true;
            authoring.MaxReach = 12f;
            authoring.Nearest = true;
            authoring.NearestReach = 12f;
            authoring.NearestThreshold = 1;
            Assert.That(GiSensorBindings.Fix(authoring), Is.True);
            var errors = new List<string>();
            Assert.That(GiSensorResolve.Sensor(authoring, out var settings, errors), Is.True, string.Join("\n", errors));
            var issues = new List<GiProfileIssue>();
            var spec = profile.ToSpec(issues);
            Assert.That(issues, Is.Empty);

            using var fixture = new GiEcsFixture("FixBindingsAtRunTime");
            fixture.SetProfile(spec);
            var wide = SensedEntity(fixture, settings, 25f, 32f);
            var narrowSettings = settings;
            narrowSettings.AreaReach = 2f;
            var narrow = SensedEntity(fixture, narrowSettings, 25f, 32f);
            fixture.CreateEmitter(0, 0, 8, 30f, 32f);
            fixture.Tick(2);
            fixture.Complete();

            var manager = fixture.Manager;
            Assert.That(manager.GetComponentData<GiSensorValue>(wide).Value, Is.GreaterThan(0), "Value reads the cone 5 m away");
            var gradient = manager.GetComponentData<GiSensorGradient>(wide).Gradient;
            Assert.That(gradient.x, Is.GreaterThan(0f), "Gradient points uphill, towards the emitter at +x");
            Assert.That(Unity.Mathematics.math.abs(gradient.y), Is.LessThan(gradient.x));
            var wideTotal = manager.GetComponentData<GiSensorArea>(wide).Total;
            var narrowTotal = manager.GetComponentData<GiSensorArea>(narrow).Total;
            Assert.That(narrowTotal, Is.GreaterThan(0));
            Assert.That(wideTotal, Is.GreaterThan(narrowTotal), "each sensor's own Area Reach is read through the row's Reach Field");
            var max = manager.GetComponentData<GiSensorMax>(wide);
            Assert.That(Unity.Mathematics.math.distance(max.Position, new Unity.Mathematics.float2(30f, 32f)), Is.LessThan(1.5f), "Max finds the cone's peak");
            Assert.That(manager.IsComponentEnabled<GiSensorFound>(wide), Is.True, "the row's Coverage switches Found on");
            Assert.That(manager.GetComponentData<GiSensorNearest>(wide).Value, Is.GreaterThanOrEqualTo((short)1));
        }
    }
}
