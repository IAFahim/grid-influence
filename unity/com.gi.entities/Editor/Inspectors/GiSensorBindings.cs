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
            profile.Bindings.Clear();
            profile.Bindings.AddRange(bindings);
            EditorUtility.SetDirty(profile);
            Undo.SetCurrentGroupName("Fix Gi sensor bindings");
            return true;
        }

        private static bool Plan(GiSensorAuthoring sensor, out System.Collections.Generic.List<GiBindingEntry> bindings)
        {
            bindings = null;
            var profile = sensor.Profile;
            if (profile == null || profile.LayerIndex(sensor.Layer) < 0) return false;

            bindings = new System.Collections.Generic.List<GiBindingEntry>(profile.Bindings);
            var changed = false;
            foreach (var sense in GiSensorResolve.Senses)
            {
                if (!GiSensorResolve.Ticked(sensor, sense)) continue;

                var index = Writer(bindings, sense);
                var binding = index < 0 ? New(sense) : bindings[index];
                var fixedRow = Matched(binding, sensor, sense);
                if (index < 0) bindings.Add(fixedRow);
                else if (!Same(binding, fixedRow)) bindings[index] = fixedRow;
                else continue;
                changed = true;
            }

            return changed;
        }

        private static int Writer(System.Collections.Generic.List<GiBindingEntry> bindings, GiSense sense)
        {
            for (var i = 0; i < bindings.Count; i++)
                if (GiSensorResolve.Writes(bindings[i], sense))
                    return i;
            return -1;
        }

        private static GiBindingEntry New(GiSense sense)
        {
            var type = GiSensorResolve.Component(sense);
            var binding = new GiBindingEntry { Kind = GiSensorResolve.Kind(sense) };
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
                    break;
            }

            return binding;
        }

        private static GiBindingEntry Matched(GiBindingEntry binding, GiSensorAuthoring sensor, GiSense sense)
        {
            var type = GiSensorResolve.Component(sense);
            binding.Layer = sensor.Layer;
            binding.ExcludeSelf = GiSensorResolve.ExcludeSelf(sensor, sense);
            if (GiSensorResolve.HasReach(sense) && !GiSensorResolve.Refers(binding.ReachField, sense, nameof(GiSensorArea.Reach)))
                binding.ReachField = GiFieldRef.Of(type, nameof(GiSensorArea.Reach));
            if (sense == GiSense.Nearest && !GiSensorResolve.Refers(binding.ThresholdField, sense, nameof(GiSensorNearest.Threshold)))
                binding.ThresholdField = GiFieldRef.Of(type, nameof(GiSensorNearest.Threshold));
            if (sense == GiSense.Nearest) binding.Coverage = GiFieldRef.Of(typeof(GiSensorFound));
            return binding;
        }

        private static bool Same(in GiBindingEntry a, in GiBindingEntry b)
        {
            return a.Layer == b.Layer && a.ExcludeSelf == b.ExcludeSelf && a.ReachField.Type == b.ReachField.Type && a.ReachField.Field == b.ReachField.Field &&
                   a.ThresholdField.Type == b.ThresholdField.Type && a.ThresholdField.Field == b.ThresholdField.Field &&
                   a.Coverage.Type == b.Coverage.Type && a.Coverage.Field == b.Coverage.Field;
        }
    }
}
