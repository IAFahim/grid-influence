using UnityEngine;

namespace Gi.Entities.Authoring
{
    [DisallowMultipleComponent]
    public sealed class GiProfileAuthoring : MonoBehaviour
    {
        [Tooltip("The Gi profile for this SubScene. Use one per SubScene; the emitters, splats and sensors in it use this profile.")]
        public GiProfile Profile;
    }
}
