using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Riviana.Client;
using Riviana.Client.Targeting;
using Riviana.Client.Party;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Riviana.Client.Chat
{
    public sealed partial class ChatUIController : MonoBehaviour
    {
        private static bool WasSlashPressedThisFrame()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null) return false;
            // Forward slash key. (Keypad divide is separate; include it too.)
            return (kb.slashKey != null && kb.slashKey.wasPressedThisFrame)
                   || (kb.numpadDivideKey != null && kb.numpadDivideKey.wasPressedThisFrame);
#else
    return UnityEngine.Input.GetKeyDown(KeyCode.Slash)
           || UnityEngine.Input.GetKeyDown(KeyCode.KeypadDivide);
#endif
        }

        private bool IsOtherInputFieldFocused()
        {
            if (EventSystem.current == null) return false;

            var go = EventSystem.current.currentSelectedGameObject;
            if (go == null) return false;

            // If it's already our chat input, it's fine.
            if (inputField != null && go == inputField.gameObject)
                return false;

            // Don’t steal focus from other UI text inputs.
            if (go.GetComponent<TMP_InputField>() != null) return true;
            if (go.GetComponent<InputField>() != null) return true;

            return false;
        }

        private void AutoFocusChatOnSlashIfNeeded()
        {
            if (inputField == null) return;
            if (inputField.isFocused) return;
            if (!WasSlashPressedThisFrame()) return;
            if (IsOtherInputFieldFocused()) return;

            if (_chatCollapsed)
                SetChatCollapsed(false);

            FocusInput();

            // TMP sometimes re-applies selection after ActivateInputField; clear next frame too.
            StartCoroutine(ClearSelectionNextFrame());

            _suppressValueChanged = true;
            try
            {
                inputField.SetTextWithoutNotify("/");

                // Best-effort clear immediately
                int end = inputField.text.Length;
                inputField.selectionAnchorPosition = end;
                inputField.selectionFocusPosition = end;
                inputField.caretPosition = end;
                inputField.stringPosition = end;
                inputField.MoveTextEnd(false);
                inputField.ForceLabelUpdate();
            }
            finally
            {
                _suppressValueChanged = false;
            }

            ApplyChannelVisuals();
            UpdatePlaceholderVisibility(focused: true);
        }

        private IEnumerator ClearSelectionNextFrame()
        {
            // Wait one frame so TMP finishes any internal focus/selection work.
            yield return null;

            if (inputField == null) yield break;
            if (!inputField.isFocused) yield break;

            int end = inputField.text.Length;

            // Collapse any selection so new chars append instead of replacing.
            inputField.selectionAnchorPosition = end;
            inputField.selectionFocusPosition = end;
            inputField.caretPosition = end;
            inputField.stringPosition = end;

            // Ensure caret is at end with no selection
            inputField.MoveTextEnd(false);
            inputField.ForceLabelUpdate();
        }
    }
}
