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
        public bool TryShowContextMenuForTarget(GameObject target, Vector2 screenPos)
        {
            if (target == null) return false;

            var netObj = target.GetComponentInParent<NetworkObject>();
            if (netObj == null) return false;

            var persistence = target.GetComponentInParent<Riviana.Client.PlayerPersistence>();
            if (persistence == null) return false;

            int level = 1;
            var xp = target.GetComponentInChildren<Riviana.Client.PlayerExperience>(true);
            if (xp != null) level = Mathf.Max(1, xp.Level);

            _contextNetId = netObj.NetworkObjectId;
            _contextCharacterId = persistence.CharacterId;
            _contextSenderName = persistence.CharacterName;
            _contextOwnerClientId = persistence.OwnerClientId;

            var meta = new SenderMeta(_contextSenderName, _contextCharacterId, level);
            if (IsSelfTarget(_contextNetId, _contextCharacterId, _contextSenderName))
                return false;
            ShowContextMenu(screenPos, meta);
            return true;
        }

        public bool TryShowContextMenuForOfflinePartyMember(string name, string characterId, int level, Vector2 screenPos)
        {
            if (string.IsNullOrWhiteSpace(characterId)) return false;

            _contextNetId = 0;
            _contextOwnerClientId = 0;
            _contextCharacterId = characterId;
            _contextSenderName = name ?? string.Empty;
            _contextPartyAction = PartyContextAction.Kick;

            EnsureContextMenu();
            if (_contextMenuRoot == null || _chatCanvas == null) return false;

            _contextTitle.text = $"{_contextSenderName} (Lv {Mathf.Clamp(level, 1, 100)})";

            if (_btnIgnore != null) _btnIgnore.gameObject.SetActive(false);
            if (_btnUnignore != null) _btnUnignore.gameObject.SetActive(false);
            if (_btnWhisper != null) _btnWhisper.gameObject.SetActive(false);

            if (_btnInvite != null)
            {
                _btnInvite.gameObject.SetActive(true);
                SetInviteButtonLabel("KICK");
            }

            _contextMenuRoot.gameObject.SetActive(true);
            _contextMenuRoot.SetAsLastSibling();
            _contextMenuOpenedFrame = Time.frameCount;
            _contextMenuRoot.anchoredPosition = ScreenToCanvasAnchoredPosition(_chatCanvas, screenPos);
            ClampMenuToCanvas(_contextMenuRoot, _chatCanvas);
            return true;
        }

        private void ShowContextMenu(Vector2 screenPos, SenderMeta meta)
        {
            EnsureContextMenu();
            if (_contextMenuRoot == null || _chatCanvas == null) return;
            if (IsSelfTarget(_contextNetId, _contextCharacterId, _contextSenderName))
            {
                HideContextMenu();
                return;
            }

            _contextTitle.text = $"{meta.SenderName} (Lv {Mathf.Clamp(meta.SenderLevel, 1, 100)})";

            bool ignored = ChatIgnoreService.IsIgnored(meta.CharacterId, _contextNetId, meta.SenderName);
            _btnIgnore.gameObject.SetActive(!ignored);
            _btnUnignore.gameObject.SetActive(ignored);
            if (_btnWhisper != null)
                _btnWhisper.gameObject.SetActive(true);
            UpdatePartyContextAction();
            if (_btnInvite != null)
                _btnInvite.gameObject.SetActive(_contextPartyAction != PartyContextAction.Invite || !IsSelfTarget(_contextNetId, _contextCharacterId, _contextSenderName));

            _contextMenuRoot.gameObject.SetActive(true);

            // Make sure it renders above the chat panel/history.
            _contextMenuRoot.SetAsLastSibling();

            // Remember: opened this frame; prevents immediate dismissal.
            _contextMenuOpenedFrame = Time.frameCount;

            _contextMenuRoot.anchoredPosition = ScreenToCanvasAnchoredPosition(_chatCanvas, screenPos);

            ClampMenuToCanvas(_contextMenuRoot, _chatCanvas);
        }


        private static Vector2 ScreenToCanvasAnchoredPosition(Canvas canvas, Vector2 screenPos)
        {
            // Screen Space Overlay => camera is null
            var cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;

            RectTransform canvasRect = canvas.transform as RectTransform;
            if (canvasRect == null) return screenPos;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screenPos, cam, out var localPoint))
                return localPoint;

            return Vector2.zero;
        }

        private static void ClampMenuToCanvas(RectTransform menu, Canvas canvas)
        {
            RectTransform canvasRect = canvas.transform as RectTransform;
            if (canvasRect == null) return;

            // Force rebuild so rect is correct before clamping
            LayoutRebuilder.ForceRebuildLayoutImmediate(menu);

            var cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;

            // Get menu corners in canvas local space
            Vector3[] corners = new Vector3[4];
            menu.GetWorldCorners(corners);

            // Convert world corners to canvas local
            for (int i = 0; i < 4; i++)
                corners[i] = canvasRect.InverseTransformPoint(corners[i]);

            float minX = corners[0].x;
            float minY = corners[0].y;
            float maxX = corners[2].x;
            float maxY = corners[2].y;

            // Canvas rect in local space
            var c = canvasRect.rect;

            // If going out right, flip pivot X to open left
            if (maxX > c.xMax)
                menu.pivot = new Vector2(1f, menu.pivot.y);
            else
                menu.pivot = new Vector2(0f, menu.pivot.y);

            // If going out bottom, flip pivot Y to open up
            if (minY < c.yMin)
                menu.pivot = new Vector2(menu.pivot.x, 0f);
            else
                menu.pivot = new Vector2(menu.pivot.x, 1f);

            // Rebuild again after pivot change (rect changes)
            LayoutRebuilder.ForceRebuildLayoutImmediate(menu);

            // Recalculate corners after pivot change
            menu.GetWorldCorners(corners);
            for (int i = 0; i < 4; i++)
                corners[i] = canvasRect.InverseTransformPoint(corners[i]);

            minX = corners[0].x; minY = corners[0].y;
            maxX = corners[2].x; maxY = corners[2].y;

            Vector2 delta = Vector2.zero;
            if (minX < c.xMin) delta.x += (c.xMin - minX);
            if (maxX > c.xMax) delta.x -= (maxX - c.xMax);
            if (minY < c.yMin) delta.y += (c.yMin - minY);
            if (maxY > c.yMax) delta.y -= (maxY - c.yMax);

            menu.anchoredPosition += delta;
        }

        private void HideContextMenu()
        {
            if (_contextMenuRoot != null)
                _contextMenuRoot.gameObject.SetActive(false);
        }

        private void UpdatePartyContextAction()
        {
            var targetPersistence = ResolveContextPlayer();
            if (targetPersistence != null)
                _contextOwnerClientId = targetPersistence.OwnerClientId;

            bool isSelf = IsSelfTarget(_contextNetId, _contextCharacterId, _contextSenderName);
            int localPartyId = 0;
            bool hasParty = PartyService.TryGetLocalPartyId(out localPartyId);
            int targetPartyId = targetPersistence != null ? targetPersistence.PartyId : 0;

            if (hasParty && isSelf)
            {
                _contextPartyAction = PartyContextAction.Leave;
                SetInviteButtonLabel("LEAVE");
            }
            else if (hasParty && !isSelf && targetPartyId != 0 && targetPartyId == localPartyId)
            {
                _contextPartyAction = PartyContextAction.Kick;
                SetInviteButtonLabel("KICK");
            }
            else
            {
                _contextPartyAction = PartyContextAction.Invite;
                SetInviteButtonLabel("INVITE");
            }
        }

        private void SetInviteButtonLabel(string label)
        {
            if (_btnInvite == null) return;
            var tmp = _btnInvite.GetComponentInChildren<TextMeshProUGUI>(true);
            if (tmp != null)
            {
                tmp.text = label;
                tmp.color = partyColor;
            }
        }

        private PlayerPersistence ResolveContextPlayer()
        {
            if (NetworkManager.Singleton != null
                && _contextNetId != 0
                && NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(_contextNetId, out var netObj))
            {
                var persistence = netObj.GetComponentInParent<PlayerPersistence>();
                if (persistence != null) return persistence;
            }

            if (!string.IsNullOrWhiteSpace(_contextSenderName))
            {
                var all = FindObjectsByType<PlayerPersistence>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                foreach (var player in all)
                {
                    if (player == null) continue;
                    if (!string.IsNullOrWhiteSpace(player.CharacterName)
                        && string.Equals(player.CharacterName, _contextSenderName, StringComparison.OrdinalIgnoreCase))
                    {
                        return player;
                    }
                }
            }

            return null;
        }


        private ulong ResolveContextOwnerClientId(ulong netId, string characterId, string senderName)
        {
            if (NetworkManager.Singleton != null
                && netId != 0
                && NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(netId, out var netObj))
            {
                var persistence = netObj.GetComponentInParent<PlayerPersistence>();
                if (persistence != null) return persistence.OwnerClientId; // host may legitimately return 0
            }
            return ulong.MaxValue;
        }
    }
}
