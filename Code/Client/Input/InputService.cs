using Riviana.Input;
using UnityEngine;

namespace Riviana.Client.Input
{
    /// <summary>
    /// Single source of truth for PlayerInputActions.
    /// Lives in DontDestroyOnLoad.
    /// </summary>
    [DefaultExecutionOrder(-10000)]
    public sealed class InputService : MonoBehaviour
    {
        public static InputService I { get; private set; }

        public PlayerInputActions Actions { get; private set; }

        public bool IsTyping { get; private set; }

        private void Awake()
        {
            if (I != null)
            {
                Destroy(gameObject);
                return;
            }

            I = this;
            DontDestroyOnLoad(gameObject);

            Actions = new PlayerInputActions();

            // Default: gameplay + UI enabled
            Actions.Player.Enable();
            Actions.UI.Enable();
        }

        private void OnDestroy()
        {
            if (I == this) I = null;
        }

        // public void SetTyping(bool typing)
        // {
        //     IsTyping = typing;

        //     if (Actions == null) return;

        //     if (typing) Actions.Player.Disable();
        //     else Actions.Player.Enable();

        //     // Keep UI enabled for clicks / focus / caret
        //     if (!Actions.UI.enabled)
        //         Actions.UI.Enable();
        // }
        public void SetTyping(bool typing)
        {
            if (Actions == null) return;

            if (typing)
            {
                // Disable everything that should NOT happen while typing
                Actions.Player.Move.Disable();
                Actions.Player.Jump.Disable();
                Actions.Player.AutoRunToggle.Disable();
                Actions.Player.Crouch.Disable();
                Actions.Player.ClearTarget.Disable();

                // Keep camera actions enabled
                Actions.Player.Look.Enable();
                Actions.Player.CameraOrbit.Enable();
                Actions.Player.CameraAim.Enable();
                Actions.Player.Zoom.Enable();

                // UI should remain enabled
                Actions.UI.Enable();
            }
            else
            {
                // Re-enable everything for normal play
                Actions.Player.Enable();
                Actions.UI.Enable();
            }
        }

    }
}
