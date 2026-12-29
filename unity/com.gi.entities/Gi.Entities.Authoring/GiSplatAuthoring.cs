using UnityEngine;

namespace Gi.Entities.Authoring
{
    public sealed class GiSplatAuthoring : MonoBehaviour
    {
        [Tooltip("The Gi profile this splat writes into: the one on the SubScene's Gi Profile Authoring.")]
        public GiProfile Profile;
        [Tooltip("The layer it writes each tick. Splats go on Transient layers.")]
        public GiLayerAsset Layer;
        [Tooltip("The shape it writes. It must be on the profile's Stamps list.")]
        public GiStampAsset Stamp;
        [Tooltip("How strongly it writes each tick, -16 to 16. A cell gets Gain times the stamp's Value.")]
        [Range(-16, 16)] public int Gain = 4;
        [Tooltip("On: it follows the object every tick. Off: it stays where the object starts.")]
        public bool Moves = true;
    }
}
