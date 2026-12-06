using UnityEngine;

namespace Gi.Entities.Samples.Stealth
{
    public sealed class StealthReadout : MonoBehaviour
    {
        private void OnGUI()
        {
            GUI.Label(new Rect(16f, 16f, 520f, 20f), "Move with WASD or arrows. Hold Shift to run and make more noise.");
        }
    }
}
