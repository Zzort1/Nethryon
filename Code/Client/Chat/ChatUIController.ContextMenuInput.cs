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
        private Camera GetHistoryRaycastCamera()
        {
            var canvas = historyField != null ? historyField.GetComponentInParent<Canvas>() : null;
            if (canvas == null)
                canvas = _chatCanvas;

            if (canvas == null)
                return null;

            return canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        }

        private void HandleRightClickOnHistory()
        {
            if (historyField == null || historyField.textComponent == null) return;

#if ENABLE_INPUT_SYSTEM
            if (Mouse.current == null || !Mouse.current.rightButton.wasPressedThisFrame) return;
            Vector2 mousePos = Mouse.current.position.ReadValue();
#else
            if (!UnityEngine.Input.GetMouseButtonDown(1)) return;
            Vector2 mousePos = UnityEngine.Input.mousePosition;
#endif
            var cam = GetHistoryRaycastCamera();
            int linkIndex = TMP_TextUtilities.FindIntersectingLink(historyField.textComponent, mousePos, cam);
            if (linkIndex == -1) return;

            var linkInfo = historyField.textComponent.textInfo.linkInfo[linkIndex];
            string linkId = linkInfo.GetLinkID();
            if (string.IsNullOrWhiteSpace(linkId)) return;

            if (!linkId.StartsWith("p:", StringComparison.Ordinal))
                return;

            if (!ulong.TryParse(linkId.Substring(2), out var netId))
                return;

            if (!_senderByNetId.TryGetValue(netId, out var meta))
                return;

            _contextNetId = netId;
            _contextCharacterId = meta.CharacterId;
            _contextSenderName = meta.SenderName;
            _contextOwnerClientId = ResolveContextOwnerClientId(netId, meta.CharacterId, meta.SenderName);

            ShowContextMenu(mousePos, meta);
        }

        private void HandleLeftClickOnHistory()
        {
            if (historyField == null || historyField.textComponent == null) return;

#if ENABLE_INPUT_SYSTEM
            if (Mouse.current == null || !Mouse.current.leftButton.wasPressedThisFrame) return;
            Vector2 mousePos = Mouse.current.position.ReadValue();
#else
            if (!UnityEngine.Input.GetMouseButtonDown(0)) return;
            Vector2 mousePos = UnityEngine.Input.mousePosition;
#endif

            var cam = GetHistoryRaycastCamera();
            int linkIndex = TMP_TextUtilities.FindIntersectingLink(historyField.textComponent, mousePos, cam);
            if (linkIndex == -1) return;

            var linkInfo = historyField.textComponent.textInfo.linkInfo[linkIndex];
            string linkId = linkInfo.GetLinkID();
            if (string.IsNullOrWhiteSpace(linkId)) return;

            if (linkId.StartsWith("url:", StringComparison.Ordinal))
            {
                string url = linkId.Substring(4);
                OpenUrl(url);
                return;
            }
        }

        private void HandleRightClickOnIgnoredList()
        {
            if (_ignoredListField == null || _ignoredListField.textComponent == null) return;
            if (_ignoredListPanel == null || !_ignoredListPanel.gameObject.activeSelf) return;

#if ENABLE_INPUT_SYSTEM
            if (Mouse.current == null || !Mouse.current.rightButton.wasPressedThisFrame) return;
            Vector2 mousePos = Mouse.current.position.ReadValue();
#else
            if (!UnityEngine.Input.GetMouseButtonDown(1)) return;
            Vector2 mousePos = UnityEngine.Input.mousePosition;
#endif

            var cam = GetHistoryRaycastCamera();
            int linkIndex = TMP_TextUtilities.FindIntersectingLink(_ignoredListField.textComponent, mousePos, cam);
            if (linkIndex == -1) return;

            var linkInfo = _ignoredListField.textComponent.textInfo.linkInfo[linkIndex];
            string linkId = linkInfo.GetLinkID();
            if (string.IsNullOrWhiteSpace(linkId)) return;

            if (!_ignoredEntries.TryGetValue(linkId, out var entry)) return;

            RequestUnignoreByName(entry.DisplayName, entry.NetId, entry.CharacterId);
        }

        private void HandleRightClickOnWhoList()
        {
            if (_whoListField == null || _whoListField.textComponent == null) return;
            if (_whoListPanel == null || !_whoListPanel.gameObject.activeSelf) return;

#if ENABLE_INPUT_SYSTEM
            if (Mouse.current == null || !Mouse.current.rightButton.wasPressedThisFrame) return;
            Vector2 mousePos = Mouse.current.position.ReadValue();
#else
            if (!UnityEngine.Input.GetMouseButtonDown(1)) return;
            Vector2 mousePos = UnityEngine.Input.mousePosition;
#endif

            var cam = GetHistoryRaycastCamera();
            int linkIndex = TMP_TextUtilities.FindIntersectingLink(_whoListField.textComponent, mousePos, cam);
            if (linkIndex == -1) return;

            var linkInfo = _whoListField.textComponent.textInfo.linkInfo[linkIndex];
            string linkId = linkInfo.GetLinkID();
            if (string.IsNullOrWhiteSpace(linkId)) return;

            if (!_whoEntries.TryGetValue(linkId, out var entry)) return;

            _contextNetId = entry.NetId;
            _contextCharacterId = entry.CharacterId;
            _contextSenderName = entry.DisplayName;
            _contextOwnerClientId = entry.OwnerClientId;

            var meta = new SenderMeta(entry.DisplayName, entry.CharacterId, entry.Level);
            ShowContextMenu(mousePos, meta);
        }

        private void HandleContextMenuDismissal()
        {
            if (_contextMenuRoot == null || !_contextMenuRoot.gameObject.activeSelf) return;

            // Prevent immediate close on the same click that opened the menu.
            if (Time.frameCount == _contextMenuOpenedFrame)
                return;

#if ENABLE_INPUT_SYSTEM
            if (Mouse.current == null) return;
            bool clicked = Mouse.current.leftButton.wasPressedThisFrame || Mouse.current.rightButton.wasPressedThisFrame;
            if (!clicked) return;
            Vector2 mousePos = Mouse.current.position.ReadValue();
#else
            if (!UnityEngine.Input.GetMouseButtonDown(0) && !UnityEngine.Input.GetMouseButtonDown(1)) return;
            Vector2 mousePos = UnityEngine.Input.mousePosition;
#endif

            var cam = (_chatCanvas != null && _chatCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
                ? _chatCanvas.worldCamera
                : null;

            bool overMenu = RectTransformUtility.RectangleContainsScreenPoint(_contextMenuRoot, mousePos, cam);
            if (!overMenu)
                HideContextMenu();
        }
    }
}
