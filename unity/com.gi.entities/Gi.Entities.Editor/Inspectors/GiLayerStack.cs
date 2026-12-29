using System.Collections.Generic;
using System.Globalization;
using Gi.Entities.Authoring;
using UnityEditor;
using UnityEngine;

namespace Gi.Entities.Editor
{
    public static class GiLayerStack
    {
        private const string LayersProperty = "Layers";

        public static GiLayerAsset Add(SerializedObject profile, GiLayerKind kind)
        {
            var owner = (GiProfile)profile.targetObject;
            Undo.IncrementCurrentGroup();
            var group = Undo.GetCurrentGroup();
            var layer = ScriptableObject.CreateInstance<GiLayerAsset>();
            layer.Owner = owner;
            layer.Kind = kind;
            layer.name = NameFor(owner, kind);
            if (!string.IsNullOrEmpty(AssetDatabase.GetAssetPath(owner))) AssetDatabase.AddObjectToAsset(layer, owner);
            Undo.RegisterCreatedObjectUndo(layer, "Add Gi layer");

            profile.Update();
            var list = profile.FindProperty(LayersProperty);
            var index = list.arraySize;
            list.InsertArrayElementAtIndex(index);
            list.GetArrayElementAtIndex(index).objectReferenceValue = layer;
            profile.ApplyModifiedProperties();
            Undo.SetCurrentGroupName("Add Gi layer");
            Undo.CollapseUndoOperations(group);
            return layer;
        }

        public static bool Rename(GiLayerAsset layer, string name)
        {
            name = name == null ? string.Empty : name.Trim();
            if (layer == null || name.Length == 0 || layer.name == name) return false;
            if (NameTaken(layer.Owner, name, layer)) return false;

            Undo.RecordObject(layer, "Rename Gi layer");
            layer.name = name;
            EditorUtility.SetDirty(layer);
            if (!string.IsNullOrEmpty(AssetDatabase.GetAssetPath(layer))) AssetDatabase.SaveAssetIfDirty(layer);
            return true;
        }

        public static bool Move(SerializedObject profile, int from, int to)
        {
            var owner = (GiProfile)profile.targetObject;
            if (from == to || from < 0 || to < 0 || from >= owner.Layers.Count || to >= owner.Layers.Count) return false;

            var order = new List<GiLayerAsset>(owner.Layers);
            var moved = order[from];
            order.RemoveAt(from);
            order.Insert(to, moved);
            if (HasForwardReference(order)) return false;

            profile.Update();
            profile.FindProperty(LayersProperty).MoveArrayElement(from, to);
            profile.ApplyModifiedProperties();
            return true;
        }

        public static bool Remove(SerializedObject profile, int index)
        {
            var owner = (GiProfile)profile.targetObject;
            if (index < 0 || index >= owner.Layers.Count) return false;

            var layer = owner.Layers[index];
            if (RemovalBlockers(owner, layer).Count != 0) return false;

            Undo.IncrementCurrentGroup();
            var group = Undo.GetCurrentGroup();
            profile.Update();
            var list = profile.FindProperty(LayersProperty);
            var element = list.GetArrayElementAtIndex(index);
            if (element.objectReferenceValue != null) element.objectReferenceValue = null;
            list.DeleteArrayElementAtIndex(index);
            profile.ApplyModifiedProperties();
            if (layer != null) Undo.DestroyObjectImmediate(layer);
            Undo.SetCurrentGroupName("Remove Gi layer");
            Undo.CollapseUndoOperations(group);
            return true;
        }

        internal static List<string> RemovalBlockers(GiProfile profile, GiLayerAsset layer)
        {
            var messages = new List<string>();
            if (layer == null) return messages;

            for (var i = 0; i < profile.Bindings.Count; i++)
            {
                var binding = profile.Bindings[i];
                if (binding.Layer == layer)
                    messages.Add(layer.name + " is used by " + binding.Kind + " binding " + (i + 1) +
                                 ". Reassign or remove that binding before removing " + layer.name + ".");
            }

            foreach (var other in profile.Layers)
                if (other != null && other != layer && !other.IsBase && (other.First == layer || other.Second == layer))
                    messages.Add(layer.name + " is used by the derived layer " + other.name +
                                 ". Reassign its input or remove that layer before removing " + layer.name + ".");
            return messages;
        }

        public static bool SetInput(SerializedObject layer, bool second, GiLayerAsset candidate)
        {
            var target = (GiLayerAsset)layer.targetObject;
            if (candidate != null && !Candidates(target).Contains(candidate)) return false;

            layer.Update();
            layer.FindProperty(second ? "Second" : "First").objectReferenceValue = candidate;
            layer.ApplyModifiedProperties();
            return true;
        }

        public static List<GiLayerAsset> Candidates(GiLayerAsset layer)
        {
            var above = new List<GiLayerAsset>();
            if (layer.Owner == null) return above;

            foreach (var candidate in layer.Owner.Layers)
            {
                if (candidate == layer) break;
                if (candidate != null) above.Add(candidate);
            }

            return above;
        }

        public static bool HasForwardReference(List<GiLayerAsset> order)
        {
            for (var i = 0; i < order.Count; i++)
            {
                var layer = order[i];
                if (layer == null || layer.IsBase) continue;
                if (IsAtOrBelow(order, layer.First, i) || IsAtOrBelow(order, layer.Second, i)) return true;
            }

            return false;
        }

        private static bool IsAtOrBelow(List<GiLayerAsset> order, GiLayerAsset input, int index)
        {
            if (input == null) return false;
            var position = order.IndexOf(input);
            return position >= index;
        }

        internal static bool NameTaken(GiProfile owner, string name, GiLayerAsset except)
        {
            if (owner == null) return false;

            foreach (var other in owner.Layers)
                if (other != null && other != except && other.name == name)
                    return true;
            return false;
        }

        private static string NameFor(GiProfile owner, GiLayerKind kind)
        {
            for (var number = 1; ; number++)
            {
                var name = kind + " " + number.ToString(CultureInfo.InvariantCulture);
                if (!NameTaken(owner, name, null)) return name;
            }
        }
    }
}
