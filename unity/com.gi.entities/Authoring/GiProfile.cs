using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gi.Entities.Authoring
{
    [Serializable]
    public struct GiGridEntry
    {
        [Tooltip("Cells per side are 2 to this power: 5 is 32, 7 is 128, 10 is 1024. More cells cost more memory and time.")]
        public int Power;
        [Tooltip("The grid's lower-left corner on the plane, in world units (metres).")]
        public Vector2 Origin;
        [Tooltip("The grid's side, in world units (metres). One cell is Size / 2^Power wide.")]
        public float Size;
    }

    [Serializable]
    public struct GiBindingEntry
    {
        [Tooltip("What is read. Value: the field here. Gradient: the slope here, pointing uphill. Area: the sum within Reach. Max: the highest cell within Reach. Nearest: the closest cell at or above Threshold. Changed: whether the field near the entity changed in the last Since ticks.")]
        public GiBindingKind Kind;
        [Tooltip("The layer this row reads.")]
        public GiLayerAsset Layer;
        [Tooltip("Leave out the entity's own source, so an emitter does not sense itself. Persistent layers only.")]
        public bool ExcludeSelf;
        [Tooltip("Read each entity once every this many ticks and keep its last result in between. 0 and 1 read every tick.")]
        public ushort Period;
        [Tooltip("Changed only: how many ticks back a change still counts.")]
        public ushort Since;
        [Tooltip("Area, Max and Nearest: how far to look, in world units (metres). Used when Reach Field is empty.")]
        public float Reach;
        [Tooltip("Nearest: the lowest cell value that counts as found. Used when Threshold Field is empty.")]
        public short Threshold;
        [Tooltip("The component field the value is written into (a short).")]
        public GiFieldRef Value;
        [Tooltip("The component field the slope is written into (a float2 that points uphill).")]
        public GiFieldRef Gradient;
        [Tooltip("Area: the component field the sum is written into (a long).")]
        public GiFieldRef Total;
        [Tooltip("Max and Nearest: the component field the cell's position is written into (a float2 on the plane, in world units).")]
        public GiFieldRef Position;
        [Tooltip("An enableable component, switched on while Nearest finds a cell or Changed sees a change, and off otherwise.")]
        public GiFieldRef Coverage;
        [Tooltip("Read the reach per entity from this float field (in world units) instead of Reach. The Gi Sensor components carry one.")]
        public GiFieldRef ReachField;
        [Tooltip("Nearest: read the threshold per entity from this short field instead of Threshold.")]
        public GiFieldRef ThresholdField;
    }

    [CreateAssetMenu(menuName = "Gi/Profile", fileName = "GiProfile")]
    public sealed class GiProfile : ScriptableObject
    {
        [Tooltip("Which world plane the field lies on: Xz for ground in 3D (top-down), Xy for 2D.")]
        public GiPlaneAxes Axes;
        [Tooltip("Subtracted from world positions before they reach the grids, in world units (metres). Leave it at 0 unless the world's zero is far from the play area.")]
        public Vector2 Origin;
        [Tooltip("The grids that cover the play area. One is enough; more mix resolutions over different areas.")]
        public List<GiGridEntry> Grids = new List<GiGridEntry>();
        [Tooltip("The layer stack, in recipe order. Add layers with the Add buttons; a derived layer reads only layers above it.")]
        public List<GiLayerAsset> Layers = new List<GiLayerAsset>();
        [Tooltip("The stamps emitters and splats may use. A stamp that is not on this list cannot be used.")]
        public List<GiStampAsset> Stamps = new List<GiStampAsset>();
        [Tooltip("Rows that write what the field holds into entity components every tick. A Gi Sensor needs a row for each sense it ticks: its Fix bindings button adds them.")]
        public List<GiBindingEntry> Bindings = new List<GiBindingEntry>();

        public int LayerIndex(GiLayerAsset layer)
        {
            return layer == null ? -1 : Layers.IndexOf(layer);
        }

        public int StampIndex(GiStampAsset stamp)
        {
            return stamp == null ? -1 : Stamps.IndexOf(stamp);
        }

        public GiProfileSpec ToSpec(List<GiProfileIssue> authoring = null)
        {
            var spec = new GiProfileSpec { Plane = new GiPlaneSpec { Axes = Axes, OriginX = Origin.x, OriginY = Origin.y } };
            spec.Grids = new GiGridSpec[Grids.Count];
            for (var i = 0; i < Grids.Count; i++)
                spec.Grids[i] = new GiGridSpec { Power = Grids[i].Power, X = Grids[i].Origin.x, Y = Grids[i].Origin.y, Size = Grids[i].Size };

            spec.Layers = new GiLayerSpec[Layers.Count];
            for (var i = 0; i < Layers.Count; i++) spec.Layers[i] = LayerSpec(Layers[i], i, authoring);

            var cells = new List<sbyte>();
            spec.Stamps = new GiStampSpec[Stamps.Count];
            for (var i = 0; i < Stamps.Count; i++)
            {
                if (Stamps[i] == null)
                {
                    authoring?.Add(new GiProfileIssue(GiProfileSection.Stamp, i, "The stamp slot is empty."));
                    spec.Stamps[i] = new GiStampSpec { Shape = (GiStampShape)255 };
                    continue;
                }

                spec.Stamps[i] = Stamps[i].ToSpec(cells);
            }

            spec.Cells = cells.ToArray();
            spec.Bindings = new GiBindingSpec[Bindings.Count];
            for (var i = 0; i < Bindings.Count; i++) spec.Bindings[i] = BindingSpec(Bindings[i], i, authoring);
            return spec;
        }

        public List<GiProfileIssue> Check()
        {
            var authoring = new List<GiProfileIssue>();
            var spec = ToSpec(authoring);
            var issues = new List<GiProfileIssue>();
            GiProfileCheck.Check(spec, issues);
            issues.RemoveAll(issue => issue.Section == GiProfileSection.Layer && GiProfileCheck.Has(authoring, GiProfileSection.Layer, issue.Index));
            issues.AddRange(authoring);
            return issues;
        }

        private GiLayerSpec LayerSpec(GiLayerAsset layer, int index, List<GiProfileIssue> authoring)
        {
            if (layer == null)
            {
                authoring?.Add(new GiProfileIssue(GiProfileSection.Layer, index, "The layer slot is empty."));
                return new GiLayerSpec { Kind = (GiLayerKind)255, First = GiLayerSpec.NoLayer, Second = GiLayerSpec.NoLayer };
            }

            var spec = new GiLayerSpec { Kind = layer.Kind, First = GiLayerSpec.NoLayer, Second = GiLayerSpec.NoLayer };
            if (layer.IsBase)
            {
                layer.Bits(out var phaseBits, out var turnBits);
                spec.PhaseBits = phaseBits;
                spec.TurnBits = turnBits;
                return spec;
            }

            spec.FirstWeight = layer.FirstWeight;
            spec.SecondWeight = layer.SecondWeight;
            spec.Shift = layer.Shift;
            spec.MaskLow = layer.MaskLow;
            spec.MaskHigh = layer.MaskHigh;
            spec.First = Input(layer.First, index, "first", authoring, true);
            spec.Second = layer.Kind == GiLayerKind.Sum && layer.Second == null
                ? GiLayerSpec.NoLayer
                : Input(layer.Second, index, "second", authoring, false);
            return spec;
        }

        private byte Input(GiLayerAsset input, int index, string which, List<GiProfileIssue> authoring, bool required)
        {
            var found = LayerIndex(input);
            if (found >= 0) return (byte)found;

            authoring?.Add(new GiProfileIssue(GiProfileSection.Layer, index,
                input == null ? "A derived layer needs its " + which + " input layer chosen." : "The " + which + " input layer is not in this profile's stack."));
            return (byte)index;
        }

        private GiBindingSpec BindingSpec(in GiBindingEntry entry, int index, List<GiProfileIssue> authoring)
        {
            var layer = LayerIndex(entry.Layer);
            if (layer < 0) authoring?.Add(new GiProfileIssue(GiProfileSection.Binding, index, "The binding's layer is not in this profile's stack."));

            var spec = new GiBindingSpec
            {
                Kind = entry.Kind,
                Layer = (byte)(layer < 0 ? GiLayerSpec.NoLayer : layer),
                Flags = entry.ExcludeSelf ? GiBindingSpec.ExcludeSelf : (byte)0,
                Period = entry.Period,
                Since = entry.Since,
                Reach = entry.Reach,
                Threshold = entry.Threshold,
            };
            spec.Value = Field(entry.Value, index, authoring);
            spec.Gradient = Field(entry.Gradient, index, authoring);
            spec.Total = Field(entry.Total, index, authoring);
            spec.Position = Field(entry.Position, index, authoring);
            spec.Coverage = Field(entry.Coverage, index, authoring);
            spec.ReachField = Field(entry.ReachField, index, authoring);
            spec.ThresholdField = Field(entry.ThresholdField, index, authoring);
            return spec;
        }

        private static GiBindingField Field(in GiFieldRef reference, int index, List<GiProfileIssue> authoring)
        {
            if (reference.TryResolve(out var field, out var error)) return field;

            authoring?.Add(new GiProfileIssue(GiProfileSection.Binding, index, error));
            return default;
        }
    }
}
