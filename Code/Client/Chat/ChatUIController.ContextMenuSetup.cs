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
        private void EnsureContextMenu()
        {
            if (_contextMenuRoot != null) return;

            CacheCanvasFromUI();
            if (_chatCanvas == null) return;

            // Prefer explicit inspector refs if provided
            if (contextMenuRoot != null)
            {
                _contextMenuRoot = contextMenuRoot;
                _contextTitle = contextTitle != null ? contextTitle : contextMenuRoot.GetComponentInChildren<TextMeshProUGUI>(true);
                _btnIgnore = ignoreButton;
                _btnUnignore = unignoreButton;
                _btnWhisper = whisperButton;
                _btnInvite = inviteButton;
            }
            else
            {
                // Otherwise find by name under the canvas
                var t = _chatCanvas.transform.Find("ChatContextMenu");
                if (t == null)
                {
                    Debug.LogWarning("[ChatUI] ChatContextMenu not found under canvas. Assign it in inspector or ensure correct name.");
                    return;
                }

                _contextMenuRoot = t as RectTransform;
                if (_contextMenuRoot == null)
                {
                    Debug.LogWarning("[ChatUI] ChatContextMenu found but is not a RectTransform.");
                    return;
                }

                _contextTitle = t.Find("Title")?.GetComponent<TextMeshProUGUI>();

                _btnIgnore = t.Find("Ignore")?.GetComponent<Button>();
                _btnUnignore = t.Find("Unignore")?.GetComponent<Button>();
                _btnWhisper = t.Find("Whisper")?.GetComponent<Button>();
                _btnInvite = t.Find("Invite")?.GetComponent<Button>();
            }

            if (_contextMenuRoot == null)
            {
                Debug.LogWarning("[ChatUI] Context menu root is null after lookup.");
                return;
            }

            // Make sure it can receive clicks
            var cg = _contextMenuRoot.GetComponent<CanvasGroup>();
            if (cg != null)
            {
                cg.interactable = true;
                cg.blocksRaycasts = true;
                cg.ignoreParentGroups = true;
            }

            // Ensure Image exists on root for raycast/background
            var bg = _contextMenuRoot.GetComponent<Image>();
            if (bg != null)
                bg.raycastTarget = true;

            // Ensure buttons are properly wired as Selectables
            EnsureButtonIsClickable(_btnIgnore);
            EnsureButtonIsClickable(_btnUnignore);
            EnsureWhisperButton();
            EnsureButtonIsClickable(_btnWhisper);
            EnsureInviteButton();
            EnsureButtonIsClickable(_btnInvite);

            // Force TMP labels inside buttons to not steal pointer events
            ForceDisableTextRaycasts(_btnIgnore);
            ForceDisableTextRaycasts(_btnUnignore);
            ForceDisableTextRaycasts(_btnWhisper);
            ForceDisableTextRaycasts(_btnInvite);

            // Wire listeners (remove first to prevent duplication if EnsureContextMenu called multiple times)
            if (_btnIgnore != null)
            {
                _btnIgnore.onClick.RemoveListener(OnIgnoreClicked);
                _btnIgnore.onClick.AddListener(OnIgnoreClicked);
            }

            if (_btnUnignore != null)
            {
                _btnUnignore.onClick.RemoveListener(OnUnignoreClicked);
                _btnUnignore.onClick.AddListener(OnUnignoreClicked);
            }

            if (_btnWhisper != null)
            {
                _btnWhisper.onClick.RemoveListener(OnWhisperClicked);
                _btnWhisper.onClick.AddListener(OnWhisperClicked);
            }

            if (_btnInvite != null)
            {
                _btnInvite.onClick.RemoveListener(OnInviteClicked);
                _btnInvite.onClick.AddListener(OnInviteClicked);
            }

            _contextMenuRoot.gameObject.SetActive(false);
        }
        private void OnIgnoreClicked()
        {
            if (IsSelfTarget(_contextNetId, _contextCharacterId, _contextSenderName))
            {
                AddSystemMessage("You cannot ignore yourself.");
                HideContextMenu();
                return;
            }

            if (IsSystemTarget(_contextSenderName))
            {
                AddSystemMessage("You cannot ignore system messages.");
                HideContextMenu();
                return;
            }

            RequestIgnoreByName(_contextSenderName);
            HideContextMenu();
        }

        private void OnUnignoreClicked()
        {
            RequestUnignoreByName(_contextSenderName, _contextNetId, _contextCharacterId);
            HideContextMenu();
        }

        private void OnWhisperClicked()
        {
            if (_contextNetId == 0) return;

            ulong localNetId = GetLocalPlayerNetId();
            if (localNetId != 0 && _contextNetId == localNetId)
            {
                AddSystemMessage("You cannot whisper yourself.");
                HideContextMenu();
                return;
            }

            SetWhisperTarget(_contextNetId, _contextSenderName);
            FocusInput();
            HideContextMenu();
        }

        private void OnInviteClicked()
        {
            if (_contextPartyAction == PartyContextAction.Leave)
            {
                RequestLeaveParty();
                HideContextMenu();
                return;
            }

            if (_contextPartyAction == PartyContextAction.Kick)
            {
                if (_contextOwnerClientId == 0 && !string.IsNullOrWhiteSpace(_contextCharacterId))
                    RequestKickFromPartyByCharacterId(_contextCharacterId, _contextSenderName);
                else
                    RequestKickFromParty();
                HideContextMenu();
                return;
            }

            if (IsSelfTarget(_contextNetId, _contextCharacterId, _contextSenderName))
            {
                AddSystemMessage("You cannot invite yourself.");
                HideContextMenu();
                return;
            }

            if (IsSystemTarget(_contextSenderName))
            {
                AddSystemMessage("You cannot invite system messages.");
                HideContextMenu();
                return;
            }

            if (string.IsNullOrWhiteSpace(_contextSenderName))
            {
                AddSystemMessage("Invite failed: missing player name.");
                HideContextMenu();
                return;
            }

            RequestPartyInviteByName(_contextSenderName);
            HideContextMenu();
        }

        private static void EnsureButtonIsClickable(Button btn)
        {
            if (btn == null) return;

            // Button needs a target graphic to tint/highlight correctly
            if (btn.targetGraphic == null)
            {
                var img = btn.GetComponent<Image>();
                if (img == null) img = btn.gameObject.AddComponent<Image>();
                img.raycastTarget = true;

                // Non-zero alpha so it has a hit area in all setups
                if (img.color.a <= 0.001f)
                    img.color = new Color(1f, 1f, 1f, 0.10f);

                btn.targetGraphic = img;
            }
            else if (btn.targetGraphic is Graphic g)
            {
                g.raycastTarget = true;
                if (g.color.a <= 0.001f)
                    g.color = new Color(g.color.r, g.color.g, g.color.b, 0.10f);
            }
        }

        private static void ForceDisableTextRaycasts(Button btn)
        {
            if (btn == null) return;
            var tmps = btn.GetComponentsInChildren<TextMeshProUGUI>(true);
            foreach (var tmp in tmps)
                tmp.raycastTarget = false;
        }

        private void EnsureWhisperButton()
        {
            if (_btnWhisper != null || _contextMenuRoot == null) return;

            var existing = _contextMenuRoot.Find("Whisper")?.GetComponent<Button>();
            if (existing != null)
            {
                _btnWhisper = existing;
                return;
            }

            var template = _btnIgnore != null ? _btnIgnore.gameObject : _btnUnignore?.gameObject;
            if (template == null) return;

            var clone = Instantiate(template, _contextMenuRoot);
            clone.name = "Whisper";
            clone.SetActive(true);
            clone.transform.SetSiblingIndex(_contextMenuRoot.childCount);

            var label = clone.GetComponentInChildren<TextMeshProUGUI>(true);
            if (label != null)
            {
                label.text = "WHISPER";
                label.color = whisperColor;
            }

            var img = clone.GetComponent<Image>();
            if (img != null)
            {
                var c = whisperColor;
                c.a = img.color.a;
                img.color = c;
            }

            _btnWhisper = clone.GetComponent<Button>();
        }
        private void EnsureInviteButton()
        {
            if (_btnInvite != null || _contextMenuRoot == null) return;

            var existing = _contextMenuRoot.Find("Invite")?.GetComponent<Button>();
            if (existing != null)
            {
                _btnInvite = existing;
                return;
            }

            var template = _btnWhisper != null ? _btnWhisper.gameObject : _btnIgnore != null ? _btnIgnore.gameObject : _btnUnignore?.gameObject;
            if (template == null) return;

            var clone = Instantiate(template, _contextMenuRoot);
            clone.name = "Invite";
            clone.SetActive(true);
            clone.transform.SetSiblingIndex(_contextMenuRoot.childCount);

            var label = clone.GetComponentInChildren<TextMeshProUGUI>(true);
            if (label != null)
            {
                label.text = "INVITE";
                label.color = partyColor;
            }

            var img = clone.GetComponent<Image>();
            if (img != null)
            {
                var c = partyColor;
                c.a = img.color.a;
                img.color = c;
            }

            _btnInvite = clone.GetComponent<Button>();
        }
    }
}
