using System;
using System.Collections.Generic;
using Gi.Entities.Authoring;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace Gi.Entities.Editor
{
    [CustomEditor(typeof(GiLayerAsset))]
    public sealed class GiLayerEditor : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            var layer = (GiLayerAsset)target;
            var root = new VisualElement();
            var baseSection = new VisualElement();
            var derivedSection = new VisualElement();
            var issues = new GiIssueBox();

            var name = new TextField("Name")
            {
                value = layer.name,
                isDelayed = true,
                tooltip = "The layer's name in every Layer list. Name it for what it holds, like Pull or Crowding. Two layers of one profile cannot share a name.",
            };
            name.AddToClassList(TextField.alignedFieldUssClassName);
            var nameIssue = new HelpBox("", HelpBoxMessageType.Warning) { style = { display = DisplayStyle.None } };
            name.RegisterValueChangedCallback(change =>
            {
                var requested = change.newValue?.Trim() ?? string.Empty;
                var duplicate = GiLayerStack.NameTaken(layer.Owner, requested, layer);
                nameIssue.text = duplicate ? "A layer named " + requested + " already exists in this profile." : string.Empty;
                nameIssue.style.display = duplicate ? DisplayStyle.Flex : DisplayStyle.None;
                GiLayerStack.Rename(layer, requested);
                name.SetValueWithoutNotify(layer.name);
            });
            root.Add(name);
            root.Add(nameIssue);
            root.Add(new PropertyField(serializedObject.FindProperty("Kind")));
            baseSection.Add(new PropertyField(serializedObject.FindProperty("Precision")));
            var customPrecision = new VisualElement();
            customPrecision.Add(new PropertyField(serializedObject.FindProperty("PhaseBits")));
            customPrecision.Add(new PropertyField(serializedObject.FindProperty("TurnBits")));
            baseSection.Add(customPrecision);
            derivedSection.Add(InputPopup("First input", false));
            var secondInput = InputPopup("Second input", true);
            derivedSection.Add(secondInput);
            var sum = new VisualElement();
            sum.Add(new PropertyField(serializedObject.FindProperty("FirstWeight")));
            sum.Add(new PropertyField(serializedObject.FindProperty("SecondWeight")));
            sum.Add(new PropertyField(serializedObject.FindProperty("Shift")));
            derivedSection.Add(sum);
            var mask = new VisualElement();
            mask.Add(new PropertyField(serializedObject.FindProperty("MaskLow")));
            mask.Add(new PropertyField(serializedObject.FindProperty("MaskHigh")));
            derivedSection.Add(mask);
            root.Add(baseSection);
            root.Add(derivedSection);
            root.Add(issues);
            root.Bind(serializedObject);

            void Refresh()
            {
                name.SetValueWithoutNotify(layer.name);
                baseSection.style.display = layer.IsBase ? DisplayStyle.Flex : DisplayStyle.None;
                derivedSection.style.display = layer.IsBase ? DisplayStyle.None : DisplayStyle.Flex;
                customPrecision.style.display = layer.Precision == GiLayerPrecision.Custom ? DisplayStyle.Flex : DisplayStyle.None;
                sum.style.display = layer.Kind == GiLayerKind.Sum ? DisplayStyle.Flex : DisplayStyle.None;
                mask.style.display = layer.Kind == GiLayerKind.Mask ? DisplayStyle.Flex : DisplayStyle.None;
                secondInput.label = layer.Kind == GiLayerKind.Sum ? "Optional second layer" : "Second input";
                issues.Clear();
                if (layer.Owner == null) return;

                var index = layer.Owner.LayerIndex(layer);
                issues.Show(GiIssueBox.For(layer.Owner.Check(), GiProfileSection.Layer, index));
            }

            root.TrackSerializedObjectValue(serializedObject, _ => Refresh());
            Refresh();
            return root;
        }

        private PopupField<GiLayerAsset> InputPopup(string label, bool second)
        {
            var layer = (GiLayerAsset)target;
            var property = serializedObject.FindProperty(second ? "Second" : "First");
            Func<GiLayerAsset, string> name = value => value == null ? "(none)" : value.name;
            var popup = new PopupField<GiLayerAsset>(label, new List<GiLayerAsset> { null }, 0, name, name);

            void Sync()
            {
                var choices = new List<GiLayerAsset> { null };
                choices.AddRange(GiLayerStack.Candidates(layer));
                var current = second ? layer.Second : layer.First;
                if (!choices.Contains(current)) choices.Add(current);
                popup.choices = choices;
                popup.SetValueWithoutNotify(current);
            }

            popup.RegisterValueChangedCallback(change =>
            {
                if (!GiLayerStack.SetInput(serializedObject, second, change.newValue)) Sync();
            });
            popup.TrackPropertyValue(property, _ => Sync());
            if (layer.Owner != null)
            {
                var watcher = new VisualElement { style = { display = DisplayStyle.None } };
                popup.Add(watcher);
                watcher.TrackSerializedObjectValue(new SerializedObject(layer.Owner), _ => Sync());
            }
            Sync();
            return popup;
        }
    }
}
