using System;
using System.Collections.Generic;

namespace Gi.Entities.Authoring
{
    public enum GiSense : byte
    {
        Value,
        Gradient,
        Area,
        Max,
        Nearest,
    }

    public static class GiSensorResolve
    {
        public static readonly GiSense[] Senses = { GiSense.Value, GiSense.Gradient, GiSense.Area, GiSense.Max, GiSense.Nearest };

        public static bool Sensor(GiSensorAuthoring authoring, out GiSensorSettings settings, List<string> errors)
        {
            var before = errors.Count;
            settings = Settings(authoring);
            if (authoring.Profile == null)
            {
                errors.Add("No profile is assigned.");
                return false;
            }

            if (authoring.Profile.LayerIndex(authoring.Layer) < 0)
            {
                errors.Add(authoring.Layer == null ? "No layer is assigned." : "The layer is not in the profile's stack.");
                return false;
            }

            Reach(settings.Area, settings.AreaReach, "area", errors);
            Reach(settings.Max, settings.MaxReach, "max", errors);
            Reach(settings.Nearest, settings.NearestReach, "nearest", errors);

            var transient = authoring.Layer.Kind == GiLayerKind.Transient;
            if (transient && (settings.ValueExcludeSelf || settings.GradientExcludeSelf || settings.AreaExcludeSelf))
                errors.Add(GiBindingTable.Describe(GiBindingStatus.ExcludeOnTransient));

            if (errors.Count == before)
                foreach (var sense in Senses)
                    if (Ticked(authoring, sense))
                        Binding(authoring, sense, errors);
            return errors.Count == before;
        }

        public static bool Ticked(GiSensorAuthoring authoring, GiSense sense)
        {
            switch (sense)
            {
                case GiSense.Value: return authoring.Value;
                case GiSense.Gradient: return authoring.Gradient;
                case GiSense.Area: return authoring.Area;
                case GiSense.Max: return authoring.Max;
                default: return authoring.Nearest;
            }
        }

        public static Type Component(GiSense sense)
        {
            switch (sense)
            {
                case GiSense.Value: return typeof(GiSensorValue);
                case GiSense.Gradient: return typeof(GiSensorGradient);
                case GiSense.Area: return typeof(GiSensorArea);
                case GiSense.Max: return typeof(GiSensorMax);
                default: return typeof(GiSensorNearest);
            }
        }

        public static GiBindingKind Kind(GiSense sense)
        {
            switch (sense)
            {
                case GiSense.Value: return GiBindingKind.Value;
                case GiSense.Gradient: return GiBindingKind.Gradient;
                case GiSense.Area: return GiBindingKind.Area;
                case GiSense.Max: return GiBindingKind.Max;
                default: return GiBindingKind.Nearest;
            }
        }

        public static bool ExcludeSelf(GiSensorAuthoring authoring, GiSense sense)
        {
            switch (sense)
            {
                case GiSense.Value: return authoring.ValueExcludeSelf;
                case GiSense.Gradient: return authoring.GradientExcludeSelf;
                case GiSense.Area: return authoring.AreaExcludeSelf;
                default: return false;
            }
        }

        public static bool HasReach(GiSense sense)
        {
            return sense == GiSense.Area || sense == GiSense.Max || sense == GiSense.Nearest;
        }

        public static int Writer(GiProfile profile, GiSense sense)
        {
            for (var i = 0; i < profile.Bindings.Count; i++)
                if (Writes(profile.Bindings[i], sense))
                    return i;
            return -1;
        }

        public static bool Writes(in GiBindingEntry binding, GiSense sense)
        {
            switch (sense)
            {
                case GiSense.Value:
                    return (binding.Kind == GiBindingKind.Value || binding.Kind == GiBindingKind.ValueGradient) && Refers(binding.Value, sense, nameof(GiSensorValue.Value));
                case GiSense.Gradient:
                    return (binding.Kind == GiBindingKind.Gradient || binding.Kind == GiBindingKind.ValueGradient) && Refers(binding.Gradient, sense, nameof(GiSensorGradient.Gradient));
                case GiSense.Area:
                    return binding.Kind == GiBindingKind.Area && Refers(binding.Total, sense, nameof(GiSensorArea.Total));
                case GiSense.Max:
                    return binding.Kind == GiBindingKind.Max && Refers(binding.Value, sense, nameof(GiSensorMax.Value));
                default:
                    return binding.Kind == GiBindingKind.Nearest && Refers(binding.Value, sense, nameof(GiSensorNearest.Value));
            }
        }

        public static bool Refers(GiFieldRef field, GiSense sense, string name)
        {
            return field.IsSet && Type.GetType(field.Type) == Component(sense) && field.Field == name;
        }

        private static void Binding(GiSensorAuthoring authoring, GiSense sense, List<string> errors)
        {
            var profile = authoring.Profile;
            var label = sense.ToString();
            var output = Component(sense).Name + "." + (sense == GiSense.Gradient ? "Gradient" : sense == GiSense.Area ? "Total" : "Value");
            var index = Writer(profile, sense);
            if (index < 0)
            {
                errors.Add(label + " is ticked, but the profile '" + profile.name + "' has no " + Kind(sense) + " binding that writes " + output +
                           ", so it would always read 0. Click Fix bindings on this sensor, or add that row on layer '" + authoring.Layer.name +
                           "' in the profile's Bindings.");
                return;
            }

            var binding = profile.Bindings[index];
            if (binding.Layer != authoring.Layer)
                errors.Add(label + ": the profile's binding that writes " + output + " reads layer '" + (binding.Layer == null ? "none" : binding.Layer.name) +
                           "', not this sensor's layer '" + authoring.Layer.name + "'. Click Fix bindings, or make the two layers the same.");

            if (binding.ExcludeSelf != ExcludeSelf(authoring, sense))
                errors.Add(label + " Exclude Self is " + OnOff(ExcludeSelf(authoring, sense)) + " here but " + OnOff(binding.ExcludeSelf) +
                           " on the profile's binding, and the binding's is the one used. Click Fix bindings, or make them the same.");

            if (HasReach(sense) && !Refers(binding.ReachField, sense, nameof(GiSensorArea.Reach)))
                errors.Add(label + " Reach is not used: the profile's binding reads a fixed Reach of " + binding.Reach +
                           " m. Click Fix bindings, or set the binding's Reach Field to " + Component(sense).Name + ".Reach.");

            if (sense == GiSense.Nearest && !Refers(binding.ThresholdField, sense, nameof(GiSensorNearest.Threshold)))
                errors.Add("Nearest Threshold is not used: the profile's binding reads a fixed Threshold of " + binding.Threshold +
                           ". Click Fix bindings, or set the binding's Threshold Field to GiSensorNearest.Threshold.");

            if (sense == GiSense.Nearest && !(binding.Coverage.IsSet && Type.GetType(binding.Coverage.Type) == typeof(GiSensorFound) && string.IsNullOrEmpty(binding.Coverage.Field)))
                errors.Add("Nearest: GiSensorFound is never switched on, because the profile's binding has no Coverage. Click Fix bindings, or set its Coverage to GiSensorFound.");
        }

        private static string OnOff(bool on)
        {
            return on ? "on" : "off";
        }

        private static GiSensorSettings Settings(GiSensorAuthoring authoring)
        {
            return new GiSensorSettings
            {
                Value = authoring.Value,
                ValueExcludeSelf = authoring.Value && authoring.ValueExcludeSelf,
                Gradient = authoring.Gradient,
                GradientExcludeSelf = authoring.Gradient && authoring.GradientExcludeSelf,
                Area = authoring.Area,
                AreaReach = authoring.AreaReach,
                AreaExcludeSelf = authoring.Area && authoring.AreaExcludeSelf,
                Max = authoring.Max,
                MaxReach = authoring.MaxReach,
                Nearest = authoring.Nearest,
                NearestReach = authoring.NearestReach,
                NearestThreshold = authoring.NearestThreshold,
            };
        }

        private static void Reach(bool enabled, float reach, string what, List<string> errors)
        {
            if (enabled && !(reach > 0f && float.IsFinite(reach)))
                errors.Add("The " + what + " sensor needs a positive reach.");
        }
    }
}
