using UnityEngine;
#if GI_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Gi.Entities.Samples.Stealth
{
    public sealed class StealthReadout : MonoBehaviour
    {
        private const string Run = " or arrows. Hold Shift to run and make more noise.";
        private string _hint;
        private string _layout;

        private void OnGUI()
        {
            GUI.Label(new Rect(16f, 16f, 560f, 20f), Hint());
        }

        private string Hint()
        {
#if GI_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
            var keyboard = Keyboard.current;
            var layout = keyboard?.keyboardLayout;
            if (_hint != null && layout == _layout) return _hint;
            _layout = layout;
            return _hint = Text(keyboard);
#else
            return _hint ??= "Move with WASD" + Run;
#endif
        }

#if GI_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
        internal static string Text(Keyboard keyboard)
        {
            if (keyboard == null) return "Move with WASD" + Run;
            var keys = string.Concat(keyboard.wKey.displayName, keyboard.aKey.displayName, keyboard.sKey.displayName, keyboard.dKey.displayName);
            return "Move with " + keys.ToUpperInvariant() + Run;
        }
#endif
    }
}
