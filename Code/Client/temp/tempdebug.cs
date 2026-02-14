using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Riviana.Client
{
    public sealed class AbilityKeyDebugLogger : MonoBehaviour
    {
        private void Update()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.digit1Key.wasPressedThisFrame)
            {
                Debug.Log($"[INPUT] Key '1' pressed. obj={name} frame={Time.frameCount}");
            }
#else
            if (Input.GetKeyDown(KeyCode.Alpha1))
            {
                Debug.Log($"[INPUT] Key '1' pressed. obj={name} frame={Time.frameCount}");
            }
#endif
        }
    }
}
