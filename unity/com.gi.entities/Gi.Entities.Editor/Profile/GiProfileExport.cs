using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gi.Entities.Authoring;
using UnityEditor;
using UnityEngine;
using static Gi.Entities.Editor.GiProfileDocument;

namespace Gi.Entities.Editor
{
    public static class GiProfileExport
    {
        public static bool CanExport => Current(out _, out _);

        private static bool Current(out GiProfile profile, out GiProfileAuthoring world)
        {
            profile = Selection.activeObject as GiProfile;
            world = null;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return false;
            if (profile != null) return true;
            var selected = Selection.activeGameObject;
            if (selected == null || !selected.scene.IsValid() || !selected.scene.isLoaded) return false;
            world = selected.GetComponent<GiProfileAuthoring>();
            if (world == null || !world.isActiveAndEnabled) return false;
            profile = world.Profile;
            return profile != null;
        }

        public static void Write(string directory)
        {
            if (!Current(out var profile, out var world))
                throw new InvalidOperationException("In Edit Mode select a Gi profile asset or an enabled Gi Profile Authoring with a profile in an open scene.");
            if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory) || !Directory.Exists(directory))
                throw new DirectoryNotFoundException("Supply an existing absolute directory for Gi export.");
            if (Directory.EnumerateFileSystemEntries(directory).Any())
                throw new IOException("Choose an empty directory for Gi export.");
            var sampleOwners = new Dictionary<string, Transform>(StringComparer.Ordinal);
            var samples = world == null ? null : GiSampleExport.Encode(world, sampleOwners);
            var path = Path.Combine(directory, "gi.json");
            Save(path, profile, world, false, sampleOwners);
            if (samples == null) return;
            try
            {
                GiRecorderModel.WriteFile(Path.Combine(directory, "samples.json"), samples, false);
            }
            catch
            {
                File.Delete(path);
                throw;
            }
        }

        [MenuItem("Gi/Export JSON Folder", true)]
        private static bool CanExportFolder() => CanExport;

        [MenuItem("Gi/Export JSON Folder")]
        private static void ExportFolder()
        {
            var directory = EditorUtility.OpenFolderPanel("Export Gi JSON to an empty folder", "", "");
            if (string.IsNullOrEmpty(directory)) return;
            try
            {
                Write(directory);
            }
            catch (Exception error)
            {
                EditorUtility.DisplayDialog("Gi export failed", error.Message, "OK");
            }
        }

        [MenuItem("Gi/Export JSON")]
        private static void Export()
        {
            if (!Current(out var profile, out var world))
            {
                EditorUtility.DisplayDialog("Gi export", "In Edit Mode select a Gi profile asset or an enabled Gi Profile Authoring with a profile in an open scene.", "OK");
                return;
            }

            var path = EditorUtility.SaveFilePanel("Export Gi JSON", "", "gi.json", "json");
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                Save(path, profile, world);
            }
            catch (Exception error)
            {
                EditorUtility.DisplayDialog("Gi export failed", error.Message, "OK");
            }
        }

        public static void Save(string path, GiProfile profile, GiProfileAuthoring world = null, bool replace = true)
        {
            Save(path, profile, world, replace, null);
        }

        private static void Save(string path, GiProfile profile, GiProfileAuthoring world, bool replace,
            Dictionary<string, Transform> sampleOwners)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (!string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a .json file.");
            if (profile == null) throw new InvalidDataException("Assign a Gi profile.");
            var issues = profile.Check();
            if (issues.Count != 0) throw new InvalidDataException(string.Join("\n", issues));
            var spec = profile.ToSpec();
            if (!Enum.IsDefined(typeof(GiPlaneAxes), spec.Plane.Axes))
                throw new InvalidDataException("Choose Xz or Xy for the profile plane.");
            var document = new GiProfileDocument
            {
                Name = profile.name,
                Plane = spec.Plane,
                Grids = spec.Grids,
                Layers = spec.Layers,
                LayerNames = profile.Layers.Select(layer => layer.name).ToArray(),
                Stamps = spec.Stamps,
                StampNames = profile.Stamps.Select(stamp => stamp.name).ToArray(),
                Cells = spec.Cells,
                Bindings = profile.Bindings.Select(row => Row(profile, row)).ToArray()
            };
            if (world != null) document.Actors = Actors(world, profile, sampleOwners);
            var bytes = document.Encode();
            GiRecorderModel.WriteFile(path, bytes, replace);
        }

        private static Binding Row(GiProfile profile, GiBindingEntry row)
        {
            return new Binding
            {
                Kind = row.Kind, Layer = (byte)profile.LayerIndex(row.Layer), ExcludeSelf = row.ExcludeSelf,
                Period = row.Period, Since = row.Since, Reach = row.Reach, Threshold = row.Threshold,
                Value = Field(row.Value), Gradient = Field(row.Gradient), Total = Field(row.Total),
                Position = Field(row.Position), Coverage = Field(row.Coverage),
                ReachField = Field(row.ReachField), ThresholdField = Field(row.ThresholdField)
            };
        }

        private static string Field(GiFieldRef field)
        {
            if (!field.IsSet)
            {
                if (!string.IsNullOrEmpty(field.Field)) throw new InvalidDataException("Choose a type for " + field.Field);
                return null;
            }

            var type = Type.GetType(field.Type, true);
            if (type.IsGenericType) throw new InvalidDataException("Use a non-generic binding component for " + type.Name);
            return type.Assembly.GetName().Name + ":" + type.FullName +
                   (string.IsNullOrEmpty(field.Field) ? "" : "." + field.Field);
        }

        private static Actor[] Actors(GiProfileAuthoring world, GiProfile profile,
            Dictionary<string, Transform> sampleOwners)
        {
            var scene = world.gameObject.scene;
            if (!scene.IsValid() || !scene.isLoaded || world.Profile != profile || !world.isActiveAndEnabled ||
                EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidDataException("Select the matching Gi Profile Authoring in an open scene in Edit Mode.");
            var roots = scene.GetRootGameObjects();
            if (roots.SelectMany(root => root.GetComponentsInChildren<GiProfileAuthoring>(true)).Count() != 1)
                throw new InvalidDataException("Keep exactly one Gi Profile Authoring in the scene.");

            var actors = new SortedDictionary<string, Actor>(StringComparer.Ordinal);
            foreach (var root in roots)
            foreach (var transform in root.GetComponentsInChildren<Transform>(true))
            {
                var emitters = transform.GetComponents<GiEmitterAuthoring>();
                var splats = transform.GetComponents<GiSplatAuthoring>();
                var sensors = transform.GetComponents<GiSensorAuthoring>();
                if (emitters.Length + splats.Length + sensors.Length == 0) continue;

                var id = Id(transform);
                if (sampleOwners != null && sampleOwners.TryGetValue(id, out var owner) && owner != transform)
                    throw new InvalidDataException("Give Gi actors and sample objects unique hierarchy names at " + id);
                if (actors.ContainsKey(id)) throw new InvalidDataException("Give Gi objects unique hierarchy names at " + id);
                var position = transform.position;
                var rotation = transform.rotation;
                var scale = transform.lossyScale;
                var errors = new List<string>();
                var actor = new Actor
                {
                    Id = id,
                    Position = new[] { position.x, position.y, position.z },
                    Rotation = new[] { rotation.x, rotation.y, rotation.z, rotation.w },
                    Scale = new[] { scale.x, scale.y, scale.z },
                    Emitters = emitters.Select(item => Emitter(item, errors)).ToArray(),
                    Splats = splats.Select(item => Splat(item, errors)).ToArray(),
                    Sensors = sensors.Select(item => ReadSensor(item, errors)).ToArray()
                };
                if (emitters.Any(item => item.Profile != profile) || splats.Any(item => item.Profile != profile) ||
                    sensors.Any(item => item.Profile != profile))
                    errors.Add("Assign the scene profile to every Gi component.");
                if (!transform.gameObject.activeInHierarchy || emitters.Any(item => !item.enabled) ||
                    splats.Any(item => !item.enabled) || sensors.Any(item => !item.enabled))
                    errors.Add("Enable the object and its Gi components before exporting.");
                if (errors.Count > 0) throw new InvalidDataException(id + ": " + string.Join("\n", errors));
                actors.Add(id, actor);
            }

            return actors.Values.ToArray();
        }

        internal static string Id(Transform current)
        {
            var names = new Stack<string>();
            while (current != null)
            {
                if (string.IsNullOrWhiteSpace(current.name) || current.name.Contains("/"))
                    throw new InvalidDataException("Give Gi objects and parents names without slashes.");
                names.Push(current.name);
                current = current.parent;
            }

            return string.Join("/", names);
        }

        private static Source Emitter(GiEmitterAuthoring item, List<string> errors)
        {
            GiSourceResolve.Emitter(item, out var settings, errors);
            return new Source
            {
                Layer = settings.Layer.Index, Stamp = settings.Stamp.Index, Gain = settings.Gain,
                Moves = item.Moves, Oriented = settings.Oriented, Scaled = settings.Scaled, RampTicks = settings.RampTicks
            };
        }

        private static Source Splat(GiSplatAuthoring item, List<string> errors)
        {
            GiSourceResolve.Splat(item, out var settings, errors);
            return new Source
            {
                Layer = settings.Layer.Index, Stamp = settings.Stamp.Index, Gain = settings.Gain, Moves = item.Moves
            };
        }

        private static Sensor ReadSensor(GiSensorAuthoring item, List<string> errors)
        {
            GiSensorResolve.Sensor(item, out var settings, errors);
            if (item.Profile == null) return null;
            return new Sensor
            {
                Layer = (byte)item.Profile.LayerIndex(item.Layer), Moves = item.Moves,
                Value = settings.Value, ValueExcludeSelf = settings.ValueExcludeSelf,
                Gradient = settings.Gradient, GradientExcludeSelf = settings.GradientExcludeSelf,
                Area = settings.Area, AreaReach = settings.AreaReach, AreaExcludeSelf = settings.AreaExcludeSelf,
                Max = settings.Max, MaxReach = settings.MaxReach,
                Nearest = settings.Nearest, NearestReach = settings.NearestReach, NearestThreshold = settings.NearestThreshold
            };
        }
    }
}
