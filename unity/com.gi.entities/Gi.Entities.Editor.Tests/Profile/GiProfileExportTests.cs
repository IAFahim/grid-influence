using System;
using System.IO;
using System.Runtime.Serialization.Json;
using Gi.Entities.Authoring;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Gi.Entities.Editor.Tests
{
    public sealed class GiProfileExportTests
    {
        private Scene _scene;
        private GiProfile _profile;
        private GiLayerAsset _layer;
        private GiStampAsset _stamp;
        private GiProfileAuthoring _world;
        private GiEmitterAuthoring _emitter;
        private string _path;

        [SetUp]
        public void SetUp()
        {
            _path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
            _profile = ScriptableObject.CreateInstance<GiProfile>();
            _profile.name = "Beacon";
            _profile.Origin = new Vector2(100, 200);
            _profile.Grids.Add(new GiGridEntry { Power = 6, Size = 64 });
            _layer = ScriptableObject.CreateInstance<GiLayerAsset>();
            _layer.name = "Light";
            _layer.Owner = _profile;
            _profile.Layers.Add(_layer);
            _stamp = ScriptableObject.CreateInstance<GiStampAsset>();
            _stamp.name = "Lamp";
            _stamp.Value = 7;
            _profile.Stamps.Add(_stamp);
            _profile.Bindings.Add(new GiBindingEntry
            {
                Kind = GiBindingKind.Value, Layer = _layer,
                Value = GiFieldRef.Of(typeof(GiSensorValue), nameof(GiSensorValue.Value))
            });

            _scene = EditorSceneManager.NewPreviewScene();
            var beacon = new GameObject("Beacon");
            SceneManager.MoveGameObjectToScene(beacon, _scene);
            beacon.transform.position = new Vector3(110.5f, 0, 220.5f);
            _world = beacon.AddComponent<GiProfileAuthoring>();
            _world.Profile = _profile;
            _emitter = beacon.AddComponent<GiEmitterAuthoring>();
            _emitter.Profile = _profile;
            _emitter.Layer = _layer;
            _emitter.Stamp = _stamp;
            _emitter.Gain = 3;
            var sensor = beacon.AddComponent<GiSensorAuthoring>();
            sensor.Profile = _profile;
            sensor.Layer = _layer;
            sensor.Value = true;
        }

        [TearDown]
        public void TearDown()
        {
            EditorSceneManager.ClosePreviewScene(_scene);
            Object.DestroyImmediate(_profile);
            Object.DestroyImmediate(_layer);
            Object.DestroyImmediate(_stamp);
            File.Delete(_path);
        }

        [Test]
        public void StudioEntryRechecksSelectionAndWritesTheSameProfileOnce()
        {
            var previous = Selection.objects;
            var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var output = Path.Combine(directory, "gi.json");
            try
            {
                Selection.activeObject = _profile;
                Assert.That(GiProfileExport.CanExport, Is.True);
                GiProfileExport.Save(_path, _profile);
                GiProfileExport.Write(directory);
                Assert.That(Directory.GetFiles(directory), Has.Length.EqualTo(1));
                Assert.That(File.ReadAllBytes(output), Is.EqualTo(File.ReadAllBytes(_path)));
                Assert.Throws<IOException>(() => GiProfileExport.Write(directory));
                Selection.activeObject = _stamp;
                Assert.That(GiProfileExport.CanExport, Is.False);
                Assert.Throws<InvalidOperationException>(() => GiProfileExport.Write(directory));
                Assert.That(File.ReadAllBytes(output), Is.EqualTo(File.ReadAllBytes(_path)));
            }
            finally
            {
                Selection.objects = previous;
                File.Delete(output);
                Directory.Delete(directory);
            }
        }

        private static Type Sample(string sample, string component)
        {
            string assembly = "Gi.Entities.Samples." + sample;
            var type = Type.GetType(assembly + "." + component + ", " + assembly);
            if (type == null) Assert.Ignore("Import Gi's " + sample + " sample to exercise this component.");
            return type;
        }

        private void ExportScene(Action<string> check)
        {
            var previous = Selection.objects;
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                Selection.activeObject = _world.gameObject;
                check(directory);
            }
            finally
            {
                Selection.objects = previous;
                Directory.Delete(directory, true);
            }
        }

        [Test]
        public void PlainSceneHasNoSampleFile()
        {
            ExportScene(directory =>
            {
                GiProfileExport.Write(directory);
                Assert.That(Directory.GetFiles(directory), Is.EqualTo(new[] { Path.Combine(directory, "gi.json") }));
            });
        }

        [Test]
        public void BannersUseAuthoredSettingsAndPublishOnlyAfterValidation()
        {
            var type = Sample("Territory", "TerritorySpawnerAuthoring");
            var banners = new GameObject("Banners");
            SceneManager.MoveGameObjectToScene(banners, _scene);
            banners.transform.position = new Vector3(2, 3, 4);
            banners.transform.rotation = new Quaternion(0, 1, 0, 0);
            var spawner = (MonoBehaviour)banners.AddComponent(type);
            using var data = new SerializedObject(spawner);
            data.FindProperty("Count").intValue = 293;
            data.FindProperty("Seed").uintValue = uint.MaxValue;
            data.FindProperty("Radius").floatValue = 31.5f;
            data.ApplyModifiedPropertiesWithoutUndo();
            ExportScene(directory =>
            {
                spawner.enabled = false;
                Assert.Throws<InvalidDataException>(() => GiProfileExport.Write(directory));
                Assert.That(Directory.GetFiles(directory), Is.Empty);
                spawner.enabled = true;
                GiProfileExport.Save(_path, _profile, _world);
                GiProfileExport.Write(directory);
                Assert.That(File.ReadAllBytes(Path.Combine(directory, "gi.json")), Is.EqualTo(File.ReadAllBytes(_path)));
                var path = Path.Combine(directory, "samples.json");
                var text = File.ReadAllText(path);
                var row = JsonUtility.FromJson<GiSampleDocument>(text).Territory[0];
                Assert.That(row.Id, Is.EqualTo("Banners"));
                Assert.That(row.Position, Is.EqualTo(new[] { 2f, 3f, 4f }));
                Assert.That(row.Rotation, Is.EqualTo(new[] { 0f, 1f, 0f, 0f }));
                Assert.That(row.Count, Is.EqualTo(293));
                Assert.That(row.Seed, Is.EqualTo(uint.MaxValue));
                Assert.That(row.Radius, Is.EqualTo(31.5f));
                File.Delete(Path.Combine(directory, "gi.json"));
                File.Delete(path);
                GiProfileExport.Write(directory);
                Assert.That(File.ReadAllText(path), Is.EqualTo(text));
            });
        }

        [Test]
        public void CrowdUsesTheSelectedProfileAndRejectsUnregisteredStamps()
        {
            var crowd = _world.gameObject.AddComponent(Sample("Crowd", "CrowdSpawnerAuthoring"));
            using var data = new SerializedObject(crowd);
            data.FindProperty("Profile").objectReferenceValue = _profile;
            data.FindProperty("Layer").objectReferenceValue = _layer;
            data.FindProperty("Count").intValue = 803;
            data.FindProperty("Speed").floatValue = 4.25f;
            data.FindProperty("Gain").intValue = 6;
            data.ApplyModifiedPropertiesWithoutUndo();
            ExportScene(directory =>
            {
                Assert.Throws<InvalidDataException>(() => GiProfileExport.Write(directory));
                Assert.That(Directory.GetFiles(directory), Is.Empty);
                data.FindProperty("Stamp").objectReferenceValue = _stamp;
                data.ApplyModifiedPropertiesWithoutUndo();
                GiProfileExport.Write(directory);
                var json = File.ReadAllText(Path.Combine(directory, "samples.json"));
                var row = JsonUtility.FromJson<GiSampleDocument>(json).Crowd[0];
                Assert.That(row.Layer, Is.Zero);
                Assert.That(row.Stamp, Is.Zero);
                Assert.That(row.Count, Is.EqualTo(803));
                Assert.That(row.Speed, Is.EqualTo(4.25f));
                Assert.That(row.Gain, Is.EqualTo(6));
            });
        }

        [Test]
        public void SampleAndActorWithTheSamePathMustShareTheTransform()
        {
            var type = Sample("Read", "ReadSpawnerAuthoring");
            var duplicate = new GameObject(_world.name);
            SceneManager.MoveGameObjectToScene(duplicate, _scene);
            var spawner = duplicate.AddComponent(type);
            ExportScene(directory =>
            {
                var error = Assert.Throws<InvalidDataException>(() => GiProfileExport.Write(directory));
                Assert.That(error.Message, Does.Contain(_world.name));
                Assert.That(Directory.GetFiles(directory), Is.Empty);

                Object.DestroyImmediate(spawner);
                _world.gameObject.AddComponent(type);
                GiProfileExport.Write(directory);
                using var stream = File.OpenRead(Path.Combine(directory, "gi.json"));
                var profile = (GiProfileDocument)new DataContractJsonSerializer(typeof(GiProfileDocument)).ReadObject(stream);
                var json = File.ReadAllText(Path.Combine(directory, "samples.json"));
                var rows = JsonUtility.FromJson<GiSampleDocument>(json).Read;
                Assert.That(profile.Actors.Length, Is.EqualTo(1));
                Assert.That(rows.Count, Is.EqualTo(1));
                Assert.That(rows[0].Id, Is.EqualTo(profile.Actors[0].Id));
            });
        }

        [Test]
        public void ReadExportsSpeedAndRejectsDuplicatePaths()
        {
            var type = Sample("Read", "ReadSpawnerAuthoring");
            var source = _world.gameObject.AddComponent(type);
            using var data = new SerializedObject(source);
            data.FindProperty("Speed").floatValue = 9.25f;
            data.ApplyModifiedPropertiesWithoutUndo();
            var duplicate = new GameObject(_world.name);
            SceneManager.MoveGameObjectToScene(duplicate, _scene);
            duplicate.AddComponent(type);
            ExportScene(directory =>
            {
                Assert.Throws<InvalidDataException>(() => GiProfileExport.Write(directory));
                Assert.That(Directory.GetFiles(directory), Is.Empty);
                duplicate.name = "Another";
                GiProfileExport.Write(directory);
                var json = File.ReadAllText(Path.Combine(directory, "samples.json"));
                var rows = JsonUtility.FromJson<GiSampleDocument>(json).Read;
                Assert.That(rows[0].Id, Is.EqualTo("Another"));
                Assert.That(rows[1].Speed, Is.EqualTo(9.25f));
            });
        }

        [Test]
        public void GuardKeepsTheSignedSweepRate()
        {
            var guard = _world.gameObject.AddComponent(Sample("Stealth", "StealthGuardAuthoring"));
            using var data = new SerializedObject(guard);
            data.FindProperty("Hearing").floatValue = 24;
            data.FindProperty("SweepRate").floatValue = -17;
            data.ApplyModifiedPropertiesWithoutUndo();
            ExportScene(directory =>
            {
                GiProfileExport.Write(directory);
                var json = File.ReadAllText(Path.Combine(directory, "samples.json"));
                var row = JsonUtility.FromJson<GiSampleDocument>(json).Guards[0];
                Assert.That(row.Hearing, Is.EqualTo(24));
                Assert.That(row.SweepRate, Is.EqualTo(-17));
            });
        }

        [Test]
        public void PlayerResolvesBothStampsAndMatchesThePortableFixture()
        {
            var player = _world.gameObject.AddComponent(Sample("Stealth", "StealthPlayerAuthoring"));
            using var data = new SerializedObject(player);
            data.FindProperty("Profile").objectReferenceValue = _profile;
            data.FindProperty("Layer").objectReferenceValue = _layer;
            data.FindProperty("Step").objectReferenceValue = _stamp;
            data.FindProperty("Speed").floatValue = 8.5f;
            data.FindProperty("StepGain").intValue = 4;
            data.FindProperty("RunGain").intValue = 11;
            data.FindProperty("RunEveryTicks").intValue = 7;
            data.ApplyModifiedPropertiesWithoutUndo();
            ExportScene(directory =>
            {
                StringAssert.Contains("Clash", Assert.Throws<InvalidDataException>(() => GiProfileExport.Write(directory)).Message);
                Assert.That(Directory.GetFiles(directory), Is.Empty);
                data.FindProperty("Clash").objectReferenceValue = _stamp;
                data.ApplyModifiedPropertiesWithoutUndo();
                GiProfileExport.Write(directory);
                var json = File.ReadAllText(Path.Combine(directory, "samples.json"));
                var fixture = AssetDatabase.LoadAssetAtPath<TextAsset>("Packages/com.gi.entities/Gi.Entities.Editor.Tests/Profile/Beacon.samples.json");
                Assert.That(JsonUtility.ToJson(JsonUtility.FromJson<GiSampleDocument>(json)),
                    Is.EqualTo(JsonUtility.ToJson(JsonUtility.FromJson<GiSampleDocument>(fixture.text))));
            });
        }

        [Test]
        public void SceneMatchesTheColumnsFixtureAndRepeatsExactly()
        {
            GiProfileExport.Save(_path, _profile, _world);
            var first = File.ReadAllBytes(_path);
            var fixture = AssetDatabase.LoadAssetAtPath<TextAsset>("Packages/com.gi.entities/Gi.Entities.Editor.Tests/Profile/Beacon.json");
            using var stream = new MemoryStream(fixture.bytes);
            var expected = (GiProfileDocument)new DataContractJsonSerializer(typeof(GiProfileDocument)).ReadObject(stream);
            Assert.That(first, Is.EqualTo(expected.Encode()));
            GiProfileExport.Save(_path, _profile, _world);
            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(first));
        }

        [Test]
        public void ProfileAloneIncludesRasterAndNoSceneObjects()
        {
            _stamp.Shape = GiStampShape.Raster;
            _stamp.Cells = new sbyte[] { -4, 0, 1, 2, 3, 4, 5, 6, 7 };
            GiProfileExport.Save(_path, _profile);
            using var stream = File.OpenRead(_path);
            var result = (GiProfileDocument)new DataContractJsonSerializer(typeof(GiProfileDocument)).ReadObject(stream);
            Assert.That(result.Actors, Is.Empty);
            Assert.That(result.Cells, Is.EqualTo(_stamp.Cells));
            Assert.That(result.Stamps[0].CellCount, Is.EqualTo(9));
        }

        [Test]
        public void SplatsKeepTheirOwnLayerAndDuplicateActorNamesFail()
        {
            var transient = ScriptableObject.CreateInstance<GiLayerAsset>();
            try
            {
                transient.name = "Flash";
                transient.Owner = _profile;
                transient.Kind = GiLayerKind.Transient;
                _profile.Layers.Add(transient);
                var flash = new GameObject("Flash");
                SceneManager.MoveGameObjectToScene(flash, _scene);
                var splat = flash.AddComponent<GiSplatAuthoring>();
                splat.Profile = _profile;
                splat.Layer = transient;
                splat.Stamp = _stamp;
                splat.Gain = -2;
                GiProfileExport.Save(_path, _profile, _world);
                using (var stream = File.OpenRead(_path))
                {
                    var result = (GiProfileDocument)new DataContractJsonSerializer(typeof(GiProfileDocument)).ReadObject(stream);
                    Assert.That(result.Actors[1].Id, Is.EqualTo("Flash"));
                    Assert.That(result.Actors[1].Splats[0].Layer, Is.EqualTo(1));
                    Assert.That(result.Actors[1].Splats[0].Gain, Is.EqualTo(-2));
                }

                flash.name = "Beacon";
                Assert.Throws<InvalidDataException>(() => GiProfileExport.Save(_path, _profile, _world));
            }
            finally
            {
                Object.DestroyImmediate(transient);
            }
        }

        [Test]
        public void InvalidAuthoringPreservesThePreviousFile()
        {
            File.WriteAllText(_path, "previous");
            _emitter.Stamp = null;
            Assert.Throws<InvalidDataException>(() => GiProfileExport.Save(_path, _profile, _world));
            _profile.Grids.Clear();
            Assert.Throws<InvalidDataException>(() => GiProfileExport.Save(_path, _profile));
            Assert.That(File.ReadAllText(_path), Is.EqualTo("previous"));
        }
    }
}
