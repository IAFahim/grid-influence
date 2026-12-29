using UnityEngine;

namespace Gi.Entities.Authoring
{
    public sealed class GiSensorAuthoring : MonoBehaviour
    {
        [Tooltip("The Gi profile this sensor reads: the one on the SubScene's Gi Profile Authoring.")]
        public GiProfile Profile;
        [Tooltip("The layer it reads. The profile's binding row for each ticked sense must read this layer: Fix bindings sets it.")]
        public GiLayerAsset Layer;
        [Tooltip("On: it reads where the object is every tick. Off: the object never moves.")]
        public bool Moves = true;

        [Tooltip("Read the field's value here into Gi Sensor Value.")]
        public bool Value;
        [Tooltip("Value: leave out this object's own source. Persistent layers only.")]
        public bool ValueExcludeSelf;
        [Tooltip("Read the slope here into Gi Sensor Gradient. It points uphill.")]
        public bool Gradient;
        [Tooltip("Gradient: leave out this object's own source. Persistent layers only.")]
        public bool GradientExcludeSelf;
        [Tooltip("Read the sum of the field within Area Reach into Gi Sensor Area.")]
        public bool Area;
        [Tooltip("Area: how far to sum, in world units (metres).")]
        [Range(1f, 128f)] public float AreaReach = 16f;
        [Tooltip("Area: leave out this object's own source. Persistent layers only.")]
        public bool AreaExcludeSelf;
        [Tooltip("Find the highest cell within Max Reach. Its value and position go into Gi Sensor Max.")]
        public bool Max;
        [Tooltip("Max: how far to look, in world units (metres).")]
        [Range(1f, 128f)] public float MaxReach = 16f;
        [Tooltip("Find the closest cell at or above Nearest Threshold within Nearest Reach. Its value and position go into Gi Sensor Nearest, and Gi Sensor Found is on while one is found.")]
        public bool Nearest;
        [Tooltip("Nearest: how far to look, in world units (metres).")]
        [Range(1f, 128f)] public float NearestReach = 16f;
        [Tooltip("Nearest: the lowest cell value that counts as found.")]
        public short NearestThreshold;
    }
}
