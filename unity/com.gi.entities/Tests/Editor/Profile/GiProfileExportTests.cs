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

        [Test]
        public void SceneMatchesTheColumnsFixtureAndRepeatsExactly()
        {
            GiProfileExport.Save(_path, _profile, _world);
            var first = File.ReadAllBytes(_path);
            var fixture = AssetDatabase.LoadAssetAtPath<TextAsset>("Packages/com.gi.entities/Tests/Editor/Profile/Beacon.json");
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
