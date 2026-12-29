using UnityEngine;

namespace Gi.Entities.Authoring
{
    public sealed class GiEmitterAuthoring : MonoBehaviour
    {
        [Tooltip("The Gi profile this emitter writes into: the one on the SubScene's Gi Profile Authoring.")]
        public GiProfile Profile;
        [Tooltip("The layer it writes. Emitters go on Persistent layers.")]
        public GiLayerAsset Layer;
        [Tooltip("The shape it writes. It must be on the profile's Stamps list.")]
        public GiStampAsset Stamp;
        [Tooltip("How strongly it writes, -16 to 16. A cell gets Gain times the stamp's Value; a negative Gain pushes away.")]
        [Range(-16, 16)] public int Gain = 4;
        [Tooltip("On: it follows the object every tick. Off: it is placed once, where the object starts.")]
        public bool Moves = true;
        [Tooltip("Also turn the stamp with the object's heading.")]
        public bool Oriented;
        [Tooltip("Also scale the stamp with the object's scale.")]
        public bool Scaled;
        [Tooltip("Gain changes, and a new emitter fading in, take this many ticks instead of happening at once. 60 ticks are one second at the default fixed step.")]
        public ushort RampTicks;
    }
}
