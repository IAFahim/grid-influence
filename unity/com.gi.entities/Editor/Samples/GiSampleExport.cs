using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Gi.Entities.Authoring;
using UnityEditor;
using UnityEngine;
using static Gi.Entities.Editor.GiSampleDocument;

namespace Gi.Entities.Editor
{
    internal static class GiSampleExport
    {
        internal static byte[] Encode(GiProfileAuthoring world)
        {
            var document = new GiSampleDocument();
            var objects = new Dictionary<string, Transform>(StringComparer.Ordinal);
            var roots = world.gameObject.scene.GetRootGameObjects();
            var profile = world.Profile;

            void Read<T>(string sample, string component, List<T> rows, Action<T, SerializedObject> settings)
                where T : Placement, new()
            {
                var assembly = "Gi.Entities.Samples." + sample;
                var type = Type.GetType(assembly + "." + component + ", " + assembly);
                if (type == null) return;
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var root in roots)
                foreach (var item in root.GetComponentsInChildren(type, true))
                {
                    var transform = item.transform;
                    var id = GiProfileExport.Id(transform);
                    if (!ids.Add(id) || objects.TryGetValue(id, out var other) && other != transform)
                        throw new InvalidDataException(id + ": use unique paths for sample objects and one " + component + " per object.");
                    objects[id] = transform;
                    if (!((MonoBehaviour)item).isActiveAndEnabled)
                        throw new InvalidDataException(id + ": enable the object and " + component + " before export.");
                    var p = transform.position;
                    var q = transform.rotation;
                    var s = transform.lossyScale;
                    var row = new T
                    {
                        Id = id,
                        Position = new[] { p.x, p.y, p.z },
                        Rotation = new[] { q.x, q.y, q.z, q.w },
                        Scale = new[] { s.x, s.y, s.z }
                    };
                    foreach (var vector in new[] { row.Position, row.Rotation, row.Scale })
                        if (Array.Exists(vector, value => !float.IsFinite(value)))
                            throw new InvalidDataException(id + ": use a finite transform.");
                    using var serialized = new SerializedObject(item);
                    settings(row, serialized);
                    rows.Add(row);
                }
                rows.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            }

            Read("Territory", "TerritorySpawnerAuthoring", document.Territory, (row, data) => Spawn(row, data));
            Read("Read", "ReadSpawnerAuthoring", document.Read, (row, data) =>
            {
                Spawn(row, data);
                row.Speed = Number(data, "Speed", 0, 12);
            });
            Read("Crowd", "CrowdSpawnerAuthoring", document.Crowd, (row, data) =>
            {
                Spawn(row, data, 1, 1000000);
                row.Speed = Number(data, "Speed", 0, 8);
                row.Gain = Integer(data, "Gain", 1, 16);
                row.Layer = Layer(data, profile);
                row.Stamp = Stamp(data, profile, "Stamp");
            });
            Read("Stealth", "StealthGuardAuthoring", document.Guards, (row, data) =>
            {
                row.Hearing = Number(data, "Hearing", 4, 60);
                row.SweepRate = Number(data, "SweepRate", -90, 90);
            });
            Read("Stealth", "StealthPlayerAuthoring", document.Players, (row, data) =>
            {
                row.Layer = Layer(data, profile);
                row.Step = Stamp(data, profile, "Step");
                row.Clash = Stamp(data, profile, "Clash");
                row.Speed = Number(data, "Speed", 2, 16);
                row.StepGain = Integer(data, "StepGain", 1, 16);
                row.RunGain = Integer(data, "RunGain", 1, 16);
                row.RunEveryTicks = Integer(data, "RunEveryTicks", 0, ushort.MaxValue);
            });
            if (objects.Count == 0) return null;
            string json = JsonUtility.ToJson(document, true).Replace("\r\n", "\n");
            return Encoding.UTF8.GetBytes(json + "\n");
        }

        private static void Spawn(Spawner row, SerializedObject data, int minimum = 0, int maximum = int.MaxValue)
        {
            row.Count = Integer(data, "Count", minimum, maximum);
            row.Seed = Field(data, "Seed").uintValue;
            row.Radius = Number(data, "Radius", 0, float.MaxValue);
        }

        private static SerializedProperty Field(SerializedObject data, string name)
        {
            return data.FindProperty(name) ?? throw new InvalidDataException(data.targetObject.name +
                ": reimport the Gi sample. Missing field " + name + ".");
        }

        private static float Number(SerializedObject data, string name, float min, float max)
        {
            float value = Field(data, name).floatValue;
            if (!float.IsFinite(value) || value < min || value > max)
                throw new InvalidDataException(data.targetObject.name + ": check the range of " + name + ".");
            return value;
        }

        private static int Integer(SerializedObject data, string name, int min, int max)
        {
            int value = Field(data, name).intValue;
            if (value < min || value > max)
                throw new InvalidDataException(data.targetObject.name + ": check the range of " + name + ".");
            return value;
        }

        private static int Layer(SerializedObject data, GiProfile profile)
        {
            if (Field(data, "Profile").objectReferenceValue != profile)
                throw new InvalidDataException(data.targetObject.name + ": assign the scene profile.");
            int slot = profile.LayerIndex(Field(data, "Layer").objectReferenceValue as GiLayerAsset);
            if (slot < 0) throw new InvalidDataException(data.targetObject.name + ": choose a layer from the scene profile.");
            return slot;
        }

        private static int Stamp(SerializedObject data, GiProfile profile, string name)
        {
            int slot = profile.StampIndex(Field(data, name).objectReferenceValue as GiStampAsset);
            if (slot < 0) throw new InvalidDataException(data.targetObject.name + ": choose " + name + " from the scene profile's stamps.");
            return slot;
        }
    }
}
