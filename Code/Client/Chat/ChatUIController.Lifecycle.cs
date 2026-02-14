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
        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            SceneManager.sceneLoaded += OnSceneLoaded;

            ApplyUiDragThreshold();

            RefreshVisibilityForScene(SceneManager.GetActiveScene().name);
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ForceTyping(false);
            ForceReleaseUiDragLock();
        }

        private void OnEnable()
        {
            ChatEvents.OnChatMessage += HandleChatMessage;
            RegisterPageScrollActions();
        }

        private void OnDisable()
        {
            ChatEvents.OnChatMessage -= HandleChatMessage;
            UnregisterPageScrollActions();

            BlurInput();
            ForceTyping(false);
            SetChatPointerInteracting(false);
            ForceReleaseUiDragLock();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            RefreshVisibilityForScene(scene.name);
            ApplyUiDragThreshold();
        }

        private void ApplyUiDragThreshold()
        {
            if (EventSystem.current == null) return;
            EventSystem.current.pixelDragThreshold = Mathf.Max(0, uiPixelDragThreshold);
        }

        private void AcquireUiDragLock()
        {
            _uiDragLockCount++;
            if (_uiDragLockCount == 1)
            {
                // This is the important part: lock gameplay input until release.
                SetChatPointerInteracting(true);

                // Optional shield if you want it (safe even if omitted):
                EnsureUiDragShield();
                if (_uiDragShield != null)
                {
                    _uiDragShield.gameObject.SetActive(true);
                    _uiDragShield.SetAsLastSibling(); // keep above everything during drag
                }
            }
        }

        private void ReleaseUiDragLock()
        {
            _uiDragLockCount = Mathf.Max(0, _uiDragLockCount - 1);
            if (_uiDragLockCount == 0)
            {
                if (_uiDragShield != null)
                    _uiDragShield.gameObject.SetActive(false);

                SetChatPointerInteracting(false);
            }
        }

        private void ForceReleaseUiDragLock()
        {
            _uiDragLockCount = 0;
            if (_uiDragShield != null)
                _uiDragShield.gameObject.SetActive(false);

            SetChatPointerInteracting(false);
        }

        private void EnsureUiDragShield()
        {
            if (_uiDragShield != null) return;

            CacheCanvasFromUI();
            if (_chatCanvas == null) return;

            var shieldObj = new GameObject("UiDragShield");
            shieldObj.transform.SetParent(_chatCanvas.transform, false);

            _uiDragShield = shieldObj.AddComponent<RectTransform>();
            _uiDragShield.anchorMin = Vector2.zero;
            _uiDragShield.anchorMax = Vector2.one;
            _uiDragShield.offsetMin = Vector2.zero;
            _uiDragShield.offsetMax = Vector2.zero;

            var img = shieldObj.AddComponent<Image>();
            img.color = new Color(0, 0, 0, 0);     // fully transparent
            img.raycastTarget = true;              // blocks UI/world raycasts while dragging

            var cg = shieldObj.AddComponent<CanvasGroup>();
            cg.blocksRaycasts = true;
            cg.interactable = true;

            shieldObj.SetActive(false);
        }


        private void RefreshVisibilityForScene(string sceneName)
        {
            bool shouldShow = IsChatEnabledInScene(sceneName);

            if (!shouldShow)
            {
                SetUIActive(false);
                BlurInput();
                ResetPendingChannel();
                ForceTyping(false);
                return;
            }

            EnsureUI();
            SetUIActive(true);
            ApplyChannelVisuals();
        }

        private bool IsChatEnabledInScene(string sceneName)
        {
            if (!onlyShowInListedScenes) return true;
            if (enabledSceneNames == null || enabledSceneNames.Length == 0) return false;

            for (int i = 0; i < enabledSceneNames.Length; i++)
            {
                if (string.Equals(enabledSceneNames[i], sceneName, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private void Update()
        {
            if (!IsChatEnabledInScene(SceneManager.GetActiveScene().name))
                return;

            if (inputField == null) return;

            // Global slash hotkey: press "/" anywhere to focus chat and start a command/message.
            AutoFocusChatOnSlashIfNeeded();

            // Strong sync: typing lock must follow actual focus state.
            SyncTypingStateToFocus();

            // Right-click name in history
            HandleRightClickOnHistory();
            HandleLeftClickOnHistory();
            HandleRightClickOnIgnoredList();
            HandleRightClickOnWhoList();
            HandleContextMenuDismissal();

#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                HideContextMenu();
                HideWhoListPanel();
                if (inputField.isFocused)
                    BlurInput(); // also clears typing
                ResetPendingChannel();
                ApplyChannelVisuals();
                return;
            }
#else
            if (UnityEngine.Input.GetKeyDown(KeyCode.Escape))
            {
                HideContextMenu();
                HideWhoListPanel();
                if (inputField.isFocused)
                    BlurInput();
                ResetPendingChannel();
                ApplyChannelVisuals();
                return;
            }
#endif

            // If newline typed into multiline input, we submit on next Update.
            if (_submitQueuedFromNewline)
            {
                _submitQueuedFromNewline = false;
                SubmitInput();
                return;
            }

            // Enter key toggles focus/submit (works even if UI Submit action is not wired)
            if (WasEnterPressedThisFrame())
            {
                if (!inputField.isFocused)
                    FocusInput();
                else
                    SubmitInput();
            }
        }

        private void LateUpdate()
        {
            if (!_scrollToBottomPending) return;
            _scrollToBottomPending = false;

            if (historyScrollbar != null)
                historyScrollbar.value = 1f; // TopToBottom => 1 is bottom (latest)
        }

        private void SyncTypingStateToFocus()
        {
            bool focused = inputField != null && inputField.isActiveAndEnabled && inputField.isFocused;

            if (focused != _lastFocused)
            {
                _lastFocused = focused;
                ForceTyping(focused);
            }
            else
            {
                // Defensive: if something externally desynced the InputService, re-assert when focused.
                if (focused && !IsChatTyping)
                    ForceTyping(true);
            }
        }

        private void ForceTyping(bool typing)
        {
            IsChatTyping = typing;
            try
            {
                Riviana.Client.Input.InputService.I.SetTyping(typing);
            }
            catch
            {
                // swallow: boot order can temporarily be out-of-order
            }
        }

        private static void SetChatPointerInteracting(bool interacting)
        {
            IsPointerInteractingWithChatUi = interacting;
        }

        private static bool WasEnterPressedThisFrame()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null) return false;
            return kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame;
#else
            return UnityEngine.Input.GetKeyDown(KeyCode.Return);
#endif
        }

    }
}
