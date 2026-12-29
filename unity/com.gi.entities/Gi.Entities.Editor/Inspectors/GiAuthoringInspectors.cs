using System;
using System.Collections.Generic;
using System.Reflection;
using Gi.Entities.Authoring;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Gi.Entities.Editor
{
    internal static class GiAuthoringInspector
    {
        public static string Tooltip(Type type, string field)
        {
            var info = type.GetField(field, BindingFlags.Public | BindingFlags.Instance);
            var attribute = info == null ? null : info.GetCustomAttribute<TooltipAttribute>();
            return attribute == null ? string.Empty : attribute.tooltip;
        }

        public static VisualElement Field(SerializedObject serialized, string property)
        {
            return new PropertyField(serialized.FindProperty(property));
        }

        public static VisualElement Picker<T>(SerializedObject serialized, string property, GiProfile profile, Func<IList<T>> options) where T : Object
        {
            var target = serialized.FindProperty(property);
            if (serialized.isEditingMultipleObjects || target.hasMultipleDifferentValues) return new PropertyField(target);

            Func<T, string> name = value => value == null ? "(none)" : value.name;
            var popup = new PopupField<T>(target.displayName, new List<T> { null }, 0, name, name)
            {
                tooltip = Tooltip(serialized.targetObject.GetType(), property),
            };
            popup.AddToClassList(BaseField<T>.alignedFieldUssClassName);

            void Sync(SerializedProperty selection)
            {
                var choices = new List<T> { null };
                var available = options();
                if (available != null)
                    foreach (var option in available)
                        if (option != null && !choices.Contains(option))
                            choices.Add(option);
                var current = selection.objectReferenceValue as T;
                if (!choices.Contains(current)) choices.Add(current);
                popup.choices = choices;
                popup.SetValueWithoutNotify(current);
            }

            popup.RegisterValueChangedCallback(change =>
            {
                serialized.Update();
                serialized.FindProperty(property).objectReferenceValue = change.newValue;
                serialized.ApplyModifiedProperties();
            });
            popup.TrackPropertyValue(target, Sync);
            Sync(target);
            if (profile == null) return popup;

            var wrapper = new VisualElement();
            wrapper.Add(popup);
            wrapper.TrackSerializedObjectValue(new SerializedObject(profile), _ => Sync(serialized.FindProperty(property)));
            return wrapper;
        }

        public static VisualElement Rebuilding(SerializedObject serialized, Func<VisualElement> build)
        {
            var root = new VisualElement();
            var profile = serialized.FindProperty("Profile");

            void Rebuild()
            {
                root.Clear();
                root.Add(build());
                root.Bind(serialized);
            }

            root.TrackPropertyValue(profile, _ => Rebuild());
            Rebuild();
            return root;
        }

        public static VisualElement Issues(Object[] targets, Func<Object, List<string>> errors, Action<VisualElement> extra = null)
        {
            var box = new VisualElement();
            string shown = null;

            void Refresh()
            {
                var messages = new List<string>();
                foreach (var target in targets)
                {
                    if (target == null) continue;
                    foreach (var error in errors(target))
                        messages.Add(targets.Length > 1 ? target.name + ": " + error : error);
                }

                var now = string.Join("\n", messages);
                if (now == shown) return;
                shown = now;
                box.Clear();
                foreach (var message in messages) box.Add(new HelpBox(message, HelpBoxMessageType.Error));
                extra?.Invoke(box);
            }

            Refresh();
            box.schedule.Execute(Refresh).Every(500);
            return box;
        }
    }

    [CustomEditor(typeof(GiEmitterAuthoring))]
    [CanEditMultipleObjects]
    public sealed class GiEmitterAuthoringEditor : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            return GiAuthoringInspector.Rebuilding(serializedObject, () =>
            {
                var profile = ((GiEmitterAuthoring)target).Profile;
                var root = new VisualElement();
                root.Add(GiAuthoringInspector.Field(serializedObject, "Profile"));
                root.Add(GiAuthoringInspector.Picker(serializedObject, "Layer", profile, () => profile == null ? null : profile.Layers));
                root.Add(GiAuthoringInspector.Picker(serializedObject, "Stamp", profile, () => profile == null ? null : profile.Stamps));
                foreach (var property in new[] { "Gain", "Moves", "Oriented", "Scaled", "RampTicks" })
                    root.Add(GiAuthoringInspector.Field(serializedObject, property));
                root.Add(GiAuthoringInspector.Issues(targets, Errors));
                return root;
            });
        }

        public static List<string> Errors(Object target)
        {
            var errors = new List<string>();
            GiSourceResolve.Emitter((GiEmitterAuthoring)target, out _, errors);
            return errors;
        }
    }

    [CustomEditor(typeof(GiSplatAuthoring))]
    [CanEditMultipleObjects]
    public sealed class GiSplatAuthoringEditor : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            return GiAuthoringInspector.Rebuilding(serializedObject, () =>
            {
                var profile = ((GiSplatAuthoring)target).Profile;
                var root = new VisualElement();
                root.Add(GiAuthoringInspector.Field(serializedObject, "Profile"));
                root.Add(GiAuthoringInspector.Picker(serializedObject, "Layer", profile, () => profile == null ? null : profile.Layers));
                root.Add(GiAuthoringInspector.Picker(serializedObject, "Stamp", profile, () => profile == null ? null : profile.Stamps));
                root.Add(GiAuthoringInspector.Field(serializedObject, "Gain"));
                root.Add(GiAuthoringInspector.Field(serializedObject, "Moves"));
                root.Add(GiAuthoringInspector.Issues(targets, Errors));
                return root;
            });
        }

        public static List<string> Errors(Object target)
        {
            var errors = new List<string>();
            GiSourceResolve.Splat((GiSplatAuthoring)target, out _, errors);
            return errors;
        }
    }

    [CustomEditor(typeof(GiSensorAuthoring))]
    [CanEditMultipleObjects]
    public sealed class GiSensorAuthoringEditor : UnityEditor.Editor
    {
        private static readonly string[][] Senses =
        {
            new[] { "Value", "ValueExcludeSelf" },
            new[] { "Gradient", "GradientExcludeSelf" },
            new[] { "Area", "AreaReach", "AreaExcludeSelf" },
            new[] { "Max", "MaxReach" },
            new[] { "Nearest", "NearestReach", "NearestThreshold" },
        };

        public override VisualElement CreateInspectorGUI()
        {
            return GiAuthoringInspector.Rebuilding(serializedObject, () =>
            {
                var profile = ((GiSensorAuthoring)target).Profile;
                var root = new VisualElement();
                root.Add(GiAuthoringInspector.Field(serializedObject, "Profile"));
                root.Add(GiAuthoringInspector.Picker(serializedObject, "Layer", profile, () => profile == null ? null : profile.Layers));
                root.Add(GiAuthoringInspector.Field(serializedObject, "Moves"));
                foreach (var sense in Senses)
                {
                    var toggle = serializedObject.FindProperty(sense[0]);
                    root.Add(new PropertyField(toggle));
                    var details = new VisualElement { style = { marginLeft = 15 } };
                    for (var i = 1; i < sense.Length; i++) details.Add(GiAuthoringInspector.Field(serializedObject, sense[i]));
                    details.style.display = toggle.boolValue || toggle.hasMultipleDifferentValues ? DisplayStyle.Flex : DisplayStyle.None;
                    details.TrackPropertyValue(toggle, changed => details.style.display = changed.boolValue || changed.hasMultipleDifferentValues ? DisplayStyle.Flex : DisplayStyle.None);
                    root.Add(details);
                }

                root.Add(GiAuthoringInspector.Issues(targets, Errors, FixButton));
                return root;
            });
        }

        public static List<string> Errors(Object target)
        {
            var errors = new List<string>();
            GiSensorResolve.Sensor((GiSensorAuthoring)target, out _, errors);
            return errors;
        }

        private void FixButton(VisualElement box)
        {
            var repairable = new List<GiSensorAuthoring>();
            foreach (var target in targets)
                if (target is GiSensorAuthoring sensor && sensor != null && GiSensorBindings.Needed(sensor))
                    repairable.Add(sensor);
            if (repairable.Count == 0) return;

            if (ConflictingRepairs(repairable))
            {
                box.Add(new HelpBox("The selected sensors require different bindings for the same output. Select one sensor to add the binding.", HelpBoxMessageType.Warning));
                return;
            }

            box.Add(new Button(() =>
            {
                if (ConflictingRepairs(repairable)) return;

                Undo.IncrementCurrentGroup();
                var group = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName("Fix Gi sensor bindings");
                foreach (var sensor in repairable)
                    if (sensor != null) GiSensorBindings.Fix(sensor);
                Undo.CollapseUndoOperations(group);
            })
            {
                text = "Fix bindings",
                tooltip = "Adds a row for each enabled output that has no writer in the profile.",
            });
        }

        private static bool ConflictingRepairs(List<GiSensorAuthoring> sensors)
        {
            for (var i = 0; i < sensors.Count; i++)
            {
                var sensor = sensors[i];
                if (sensor == null || sensor.Profile == null) continue;

                for (var j = 0; j < i; j++)
                {
                    var other = sensors[j];
                    if (other == null || sensor.Profile != other.Profile) continue;

                    foreach (var sense in GiSensorResolve.Senses)
                        if (GiSensorResolve.Ticked(sensor, sense) && GiSensorResolve.Ticked(other, sense) &&
                            GiSensorResolve.Writer(sensor.Profile, sense) < 0 &&
                            (sensor.Layer != other.Layer || GiSensorResolve.ExcludeSelf(sensor, sense) != GiSensorResolve.ExcludeSelf(other, sense)))
                            return true;
                }
            }

            return false;
        }
    }
}
