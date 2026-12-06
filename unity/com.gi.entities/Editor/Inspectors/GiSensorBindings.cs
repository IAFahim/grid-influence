using System;
using System.Collections.Generic;
using Gi.Entities.Authoring;
using UnityEditor;

namespace Gi.Entities.Editor
{
    public static class GiSensorBindings
    {
        public static bool Needed(GiSensorAuthoring sensor)
        {
            return Plan(sensor, out _);
        }

        public static bool Fix(GiSensorAuthoring sensor)
        {
            if (!Plan(sensor, out var bindings)) return false;

            var profile = sensor.Profile;
            Undo.IncrementCurrentGroup();
            Undo.RecordObject(profile, "Fix Gi sensor bindings");
            profile.Bindings.AddRange(bindings);
            EditorUtility.SetDirty(profile);
            Undo.SetCurrentGroupName("Fix Gi sensor bindings");
            return true;
        }

        private static bool Plan(GiSensorAuthoring sensor, out List<GiBindingEntry> bindings)
        {
            bindings = null;
            var profile = sensor.Profile;
            if (profile == null || profile.LayerIndex(sensor.Layer) < 0) return false;

            foreach (var sense in GiSensorResolve.Senses)
            {
                if (!GiSensorResolve.Ticked(sensor, sense) || GiSensorResolve.Writer(profile, sense) >= 0) continue;

                var binding = New(sensor, sense);
                if (!OutputsAreFree(profile.Bindings, binding)) continue;

                bindings ??= new List<GiBindingEntry>();
                bindings.Add(binding);
            }

            return bindings != null;
        }

        private static bool OutputsAreFree(List<GiBindingEntry> existing, in GiBindingEntry candidate)
        {
            var outputs = Outputs(candidate);
            foreach (var binding in existing)
            foreach (var used in Outputs(binding))
            {
                if (!used.IsSet) continue;

                var usedType = Type.GetType(used.Type);
                foreach (var output in outputs)
                    if (output.IsSet && usedType == Type.GetType(output.Type) &&
                        (used.Field == output.Field || string.IsNullOrEmpty(used.Field) || string.IsNullOrEmpty(output.Field)))
                        return false;
            }

            return true;
        }

        private static GiFieldRef[] Outputs(in GiBindingEntry binding)
        {
            return new[] { binding.Value, binding.Gradient, binding.Total, binding.Position, binding.Coverage };
        }

        private static GiBindingEntry New(GiSensorAuthoring sensor, GiSense sense)
        {
            var type = GiSensorResolve.Component(sense);
            var binding = new GiBindingEntry
            {
                Kind = GiSensorResolve.Kind(sense),
                Layer = sensor.Layer,
                ExcludeSelf = GiSensorResolve.ExcludeSelf(sensor, sense),
            };
            if (GiSensorResolve.HasReach(sense)) binding.ReachField = GiFieldRef.Of(type, nameof(GiSensorArea.Reach));
            switch (sense)
            {
                case GiSense.Value:
                    binding.Value = GiFieldRef.Of(type, nameof(GiSensorValue.Value));
                    break;
                case GiSense.Gradient:
                    binding.Gradient = GiFieldRef.Of(type, nameof(GiSensorGradient.Gradient));
                    break;
                case GiSense.Area:
                    binding.Total = GiFieldRef.Of(type, nameof(GiSensorArea.Total));
                    break;
                case GiSense.Max:
                    binding.Value = GiFieldRef.Of(type, nameof(GiSensorMax.Value));
                    binding.Position = GiFieldRef.Of(type, nameof(GiSensorMax.Position));
                    break;
                default:
                    binding.Value = GiFieldRef.Of(type, nameof(GiSensorNearest.Value));
                    binding.Position = GiFieldRef.Of(type, nameof(GiSensorNearest.Position));
                    binding.ThresholdField = GiFieldRef.Of(type, nameof(GiSensorNearest.Threshold));
                    binding.Coverage = GiFieldRef.Of(typeof(GiSensorFound));
                    break;
            }

            return binding;
        }
    }
}
