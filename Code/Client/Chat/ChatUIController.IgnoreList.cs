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
        private void EnsureIgnoredListPanel()
        {
            if (_ignoredListPanel != null) return;

            CacheCanvasFromUI();
            CacheChatPanelFromUI();
            if (_chatCanvas == null) return;

            var panelObj = new GameObject("IgnoredListPanel");
            panelObj.transform.SetParent(_chatCanvas.transform, false);

            _ignoredListPanel = panelObj.AddComponent<RectTransform>();
            _ignoredListPanel.anchorMin = new Vector2(0f, 0f);
            _ignoredListPanel.anchorMax = new Vector2(0f, 0f);
            _ignoredListPanel.pivot = new Vector2(0f, 0f);
            _ignoredListPanel.sizeDelta = new Vector2(280f, 220f);

            Vector2 basePos = _chatPanel != null ? _chatPanel.anchoredPosition : new Vector2(16f, 16f);
            _ignoredListPanel.anchoredPosition = new Vector2(basePos.x + 576f, basePos.y);

            var bg = panelObj.AddComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0.7f);
            bg.raycastTarget = true;

            var titleObj = new GameObject("Title");
            titleObj.transform.SetParent(panelObj.transform, false);
            var titleRt = titleObj.AddComponent<RectTransform>();
            titleRt.anchorMin = new Vector2(0f, 1f);
            titleRt.anchorMax = new Vector2(1f, 1f);
            titleRt.pivot = new Vector2(0.5f, 1f);
            titleRt.sizeDelta = new Vector2(-40f, 24f);
            titleRt.anchoredPosition = new Vector2(0f, -6f);

            var titleText = titleObj.AddComponent<TextMeshProUGUI>();
            titleText.text = "Ignored Players";
            titleText.fontSize = 16f;
            titleText.alignment = TextAlignmentOptions.Left;
            titleText.color = new Color(1f, 1f, 1f, 0.9f);
            titleText.raycastTarget = false;

            var closeBtnObj = new GameObject("Close");
            closeBtnObj.transform.SetParent(panelObj.transform, false);
            var closeRt = closeBtnObj.AddComponent<RectTransform>();
            closeRt.anchorMin = new Vector2(1f, 1f);
            closeRt.anchorMax = new Vector2(1f, 1f);
            closeRt.pivot = new Vector2(1f, 1f);
            closeRt.sizeDelta = new Vector2(24f, 20f);
            closeRt.anchoredPosition = new Vector2(-6f, -6f);

            var closeImg = closeBtnObj.AddComponent<Image>();
            closeImg.sprite = GetDefaultUISprite();
            closeImg.color = new Color(0f, 0f, 0f, 0.6f);
            closeImg.raycastTarget = true;

            _ignoredListCloseButton = closeBtnObj.AddComponent<Button>();
            _ignoredListCloseButton.targetGraphic = closeImg;
            _ignoredListCloseButton.onClick.AddListener(HideIgnoredListPanel);

            var closeLabelObj = new GameObject("Label");
            closeLabelObj.transform.SetParent(closeBtnObj.transform, false);
            var closeLabelRt = closeLabelObj.AddComponent<RectTransform>();
            closeLabelRt.anchorMin = Vector2.zero;
            closeLabelRt.anchorMax = Vector2.one;
            closeLabelRt.offsetMin = Vector2.zero;
            closeLabelRt.offsetMax = Vector2.zero;

            var closeLabel = closeLabelObj.AddComponent<TextMeshProUGUI>();
            closeLabel.text = "X";
            closeLabel.fontSize = 14f;
            closeLabel.alignment = TextAlignmentOptions.Center;
            closeLabel.color = new Color(1f, 1f, 1f, 0.9f);
            closeLabel.raycastTarget = false;

            _ignoredListField = CreateIgnoredListField(panelObj.transform);
            _ignoredListPanel.gameObject.SetActive(false);
        }

        private void ShowIgnoredListPanel()
        {
            EnsureIgnoredListPanel();
            if (_ignoredListPanel == null) return;

            if (_chatCollapsed)
                SetChatCollapsed(false);

            _ignoredListPanel.gameObject.SetActive(true);
            UpdateIgnoredListDisplay();
        }

        private void HideIgnoredListPanel()
        {
            if (_ignoredListPanel != null)
                _ignoredListPanel.gameObject.SetActive(false);
        }

        private void UpdateIgnoredListDisplay()
        {
            if (_ignoredListField == null) return;

            _ignoredEntries.Clear();
            var entries = BuildIgnoredEntries();

            if (_ignoredListHintText != null)
                _ignoredListHintText.gameObject.SetActive(entries.Count > 0);

            _builder.Clear();
            if (entries.Count == 0)
            {
                _builder.AppendLine("No ignored players.");
            }
            else
            {
                foreach (var entry in entries)
                {
                    string linkId = entry.NetId != 0
                        ? $"ignored:n:{entry.NetId}"
                        : $"ignored:c:{entry.CharacterId}";

                    _ignoredEntries[linkId] = entry;
                    string display = EscapeText(entry.DisplayName);
                    _builder.AppendLine($"<link={linkId}><u>{display}</u></link>");
                }
            }

            _ignoredListField.SetTextWithoutNotify(_builder.ToString());
            if (_ignoredListScrollbar != null)
                _ignoredListScrollbar.value = 1f;
        }

        private List<IgnoredEntry> BuildIgnoredEntries()
        {
            var entries = new List<IgnoredEntry>();

            // For “exact” dedupe
            var byNetId = new HashSet<ulong>();
            var byCharacterId = new Dictionary<string, IgnoredEntry>(StringComparer.OrdinalIgnoreCase);

            // For “best effort” dedupe when we only have a name
            var byName = new Dictionary<string, IgnoredEntry>(StringComparer.OrdinalIgnoreCase);

            foreach (var netId in ChatIgnoreService.GetIgnoredSenderNetIds())
            {
                if (netId == 0 || !byNetId.Add(netId))
                    continue;

                string name = ResolveIgnoredDisplayName(netId, null);

                string characterId = null;
                if (TryResolveSenderMeta(netId, out var meta))
                    characterId = meta.CharacterId;

                var entry = new IgnoredEntry
                {
                    NetId = netId,
                    CharacterId = characterId,
                    DisplayName = name
                };

                entries.Add(entry);

                if (!string.IsNullOrWhiteSpace(characterId))
                    byCharacterId[characterId] = entry;

                if (!string.IsNullOrWhiteSpace(name))
                    byName[name] = entry;
            }

            if (ChatIgnoreService.HasSourceIgnores)
            {
                foreach (var source in ChatIgnoreService.GetSourceIgnores())
                {
                    string sourceId = source.SourceCharacterId;
                    string sourceName = source.SourceCharacterName;

                    // If this source ignore corresponds to an existing netId entry, don't add a second row.
                    if (!string.IsNullOrWhiteSpace(sourceId) && byCharacterId.TryGetValue(sourceId, out var existingById))
                    {
                        // Optional: prefer a real name from the source ignore if we had a fallback before.
                        if (!string.IsNullOrWhiteSpace(sourceName))
                            existingById.DisplayName = sourceName;

                        // Also ensure CharacterId is set (in case meta was missing earlier).
                        if (string.IsNullOrWhiteSpace(existingById.CharacterId))
                            existingById.CharacterId = sourceId;

                        continue;
                    }

                    // If no character id, dedupe by name (best-effort).
                    if (string.IsNullOrWhiteSpace(sourceId) && !string.IsNullOrWhiteSpace(sourceName)
                        && byName.ContainsKey(sourceName))
                    {
                        continue;
                    }

                    string displayName = string.IsNullOrWhiteSpace(sourceName)
                        ? ResolveIgnoredDisplayName(0, sourceId)
                        : sourceName;

                    // Avoid duplicate “source” rows too
                    if (!string.IsNullOrWhiteSpace(sourceId) && byCharacterId.ContainsKey(sourceId))
                        continue;

                    var entry = new IgnoredEntry
                    {
                        NetId = 0,
                        CharacterId = sourceId,
                        DisplayName = displayName
                    };

                    entries.Add(entry);

                    if (!string.IsNullOrWhiteSpace(sourceId))
                        byCharacterId[sourceId] = entry;

                    if (!string.IsNullOrWhiteSpace(displayName))
                        byName[displayName] = entry;
                }
            }
            else
            {
                foreach (var characterId in ChatIgnoreService.GetIgnoredCharacterIds())
                {
                    if (string.IsNullOrWhiteSpace(characterId)) continue;
                    if (byCharacterId.ContainsKey(characterId)) continue;

                    string name = ResolveIgnoredDisplayName(0, characterId);

                    var entry = new IgnoredEntry
                    {
                        NetId = 0,
                        CharacterId = characterId,
                        DisplayName = name
                    };

                    entries.Add(entry);
                    byCharacterId[characterId] = entry;

                    if (!string.IsNullOrWhiteSpace(name))
                        byName[name] = entry;
                }
            }

            return entries;
        }
        private void RequestIgnoreByName(string targetName)
        {
            string trimmedName = targetName?.Trim();
            if (string.IsNullOrWhiteSpace(trimmedName))
            {
                AddSystemMessage("Usage: /ignore <playerName>");
                return;
            }

            if (TryResolveSender(trimmedName, out var resolved))
            {
                if (IsLocalSender(resolved))
                {
                    AddSystemMessage("You cannot ignore yourself.");
                    return;
                }

                ChatIgnoreService.Ignore(resolved.CharacterId, resolved.SenderNetId);
                ChatIgnoreService.AddSourceIgnore(resolved.CharacterId, resolved.SenderName, null);
                CacheIgnoredName(resolved.SenderNetId, resolved.CharacterId, resolved.SenderName);
                AddSystemMessage($"Ignored {resolved.SenderName}.");
                UpdateIgnoredListDisplay();
                RefreshWhoListIfOpen();
            }
            else
            {
                AddSystemMessage($"Ignoring {trimmedName}…");
                UpdateIgnoredListDisplay();
                RefreshWhoListIfOpen();
            }

            if (ServerApi.I != null)
                StartCoroutine(PostIgnoreToServer(trimmedName));
        }

        private void RequestUnignoreByName(string targetName, ulong senderNetId = 0, string characterId = null)
        {
            string trimmedName = targetName?.Trim();
            if (string.IsNullOrWhiteSpace(trimmedName))
            {
                AddSystemMessage("Usage: /unignore <playerName>");
                return;
            }

            if (TryResolveSender(trimmedName, out var resolved))
            {
                senderNetId = resolved.SenderNetId;
                characterId = resolved.CharacterId;
            }

            if (senderNetId != 0 || !string.IsNullOrWhiteSpace(characterId))
            {
                ChatIgnoreService.Unignore(characterId, senderNetId);
                ChatIgnoreService.RemoveSourceIgnore(characterId, trimmedName);
                RemoveIgnoredNameCache(senderNetId, characterId);
            }

            AddSystemMessage($"Unignoring {trimmedName}…");
            UpdateIgnoredListDisplay();
            RefreshWhoListIfOpen();

            if (ServerApi.I != null)
                StartCoroutine(DeleteIgnoreFromServer(trimmedName));
        }

        private IEnumerator PostIgnoreToServer(string targetName)
        {
            if (ServerApi.I == null)
            {
                AddSystemMessage("Ignore failed: server API missing.");
                yield break;
            }

            string err = null;
            bool ok = false;
            var request = new ServerApi.IgnoreCharacterRequest { targetCharacterName = targetName };
            yield return ServerApi.I.PostIgnoreCharacter(request,
                ok: () => ok = true,
                fail: e => err = e);

            if (!ok)
            {
                AddSystemMessage(err ?? $"Ignore failed for {targetName}.");
                yield break;
            }

            yield return RefreshIgnoreList();
        }

        private IEnumerator RefreshIgnoreList()
        {
            if (ServerApi.I == null)
                yield break;

            ServerApi.IgnoredCharactersResponse response = null;
            string err = null;
            bool done = false;

            yield return ServerApi.I.GetMyIgnores(
                ok: r => { response = r; done = true; },
                fail: e => { err = e; done = true; });

            if (!done || response == null)
            {
                AddSystemMessage(err ?? "Failed to load ignore list.");
                yield break;
            }

            ApplyIgnoreResponse(response);
        }

        private IEnumerator DeleteIgnoreFromServer(string targetName)
        {
            if (ServerApi.I == null)
            {
                AddSystemMessage("Unignore failed: server API missing.");
                yield break;
            }

            string err = null;
            bool ok = false;
            var request = new ServerApi.IgnoreCharacterRequest { targetCharacterName = targetName };
            yield return ServerApi.I.DeleteIgnoreCharacter(request,
                ok: () => ok = true,
                fail: e => err = e);

            if (!ok)
            {
                AddSystemMessage(err ?? $"Unignore failed for {targetName}.");
                yield break;
            }

            yield return RefreshIgnoreList();
        }

        private void ApplyIgnoreResponse(ServerApi.IgnoredCharactersResponse response)
        {
            ChatIgnoreService.ApplyServerIgnoreResponse(response);

            if (response?.sourceIgnores != null)
            {
                foreach (var source in response.sourceIgnores)
                {
                    if (!string.IsNullOrWhiteSpace(source.sourceCharacterName))
                        CacheIgnoredName(0, source.sourceCharacterId, source.sourceCharacterName);
                }
            }

            UpdateIgnoredListDisplay();
            RefreshWhoListIfOpen();
        }

        private string ResolveIgnoredDisplayName(ulong netId, string characterId)
        {
            if (netId != 0 && _senderByNetId.TryGetValue(netId, out var meta))
                return meta.SenderName;

            if (netId != 0 && _ignoredNameByNetId.TryGetValue(netId, out var cachedName))
                return cachedName;

            if (!string.IsNullOrWhiteSpace(characterId)
                && _ignoredNameByCharacterId.TryGetValue(characterId, out var cachedCharName))
                return cachedCharName;

            if (netId != 0) return $"NetId {netId}";
            return string.IsNullOrWhiteSpace(characterId) ? "Unknown" : $"Character {characterId}";
        }

        private TMP_InputField CreateIgnoredListField(Transform parent)
        {
            var listObj = new GameObject("IgnoredList");
            listObj.transform.SetParent(parent, false);

            var listRect = listObj.AddComponent<RectTransform>();
            listRect.anchorMin = new Vector2(0f, 0f);
            listRect.anchorMax = new Vector2(1f, 1f);
            listRect.offsetMin = new Vector2(10f, 10f);
            listRect.offsetMax = new Vector2(-10f, -30f);

            var bg = listObj.AddComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0.4f);
            bg.raycastTarget = true;

            // --- Pinned hint (non-scrolling) ---
            const float hintHeight = 18f;
            const float hintTopPadding = 6f;

            var hintObj = new GameObject("Hint");
            hintObj.transform.SetParent(listObj.transform, false);

            var hintRect = hintObj.AddComponent<RectTransform>();
            hintRect.anchorMin = new Vector2(0f, 1f);
            hintRect.anchorMax = new Vector2(1f, 1f);
            hintRect.pivot = new Vector2(0.5f, 1f);
            hintRect.sizeDelta = new Vector2(-24f, hintHeight);
            hintRect.anchoredPosition = new Vector2(0f, -hintTopPadding);

            _ignoredListHintText = hintObj.AddComponent<TextMeshProUGUI>();
            _ignoredListHintText.text = "Right-click a name to unignore.";
            _ignoredListHintText.fontSize = 14f;
            _ignoredListHintText.alignment = TextAlignmentOptions.Left;
            _ignoredListHintText.color = new Color(1f, 1f, 1f, 0.6f);
            _ignoredListHintText.raycastTarget = false;

            // --- Scroll viewport below hint ---
            var viewportRect = CreateViewport(listObj.transform, "Viewport");

            // Move the viewport down so it doesn't overlap the hint.
            // CreateViewport uses offsetMax.y = -8 by default; make it more negative.
            float extraTop = hintTopPadding + hintHeight + 4f; // 4px spacing under hint
            viewportRect.offsetMax = new Vector2(viewportRect.offsetMax.x, -(8f + extraTop));

            var textObj = new GameObject("Text");
            textObj.transform.SetParent(viewportRect, false);

            var textRect = textObj.AddComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;

            var text = textObj.AddComponent<TextMeshProUGUI>();
            text.fontSize = 16f;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.richText = true;
            text.raycastTarget = true;
            text.overflowMode = TextOverflowModes.Masking;

            var input = listObj.AddComponent<TMP_InputField>();
            input.targetGraphic = bg;
            input.textViewport = viewportRect;
            input.textComponent = text;
            input.readOnly = true;
            input.lineType = TMP_InputField.LineType.MultiLineNewline;

            var scrollbar = CreateScrollbar(listObj.transform, "IgnoredListScrollbar");
            input.verticalScrollbar = scrollbar;
            _ignoredListScrollbar = scrollbar;
            EnsureScrollCatcher(input, scrollbar);

            return input;
        }
    }
}
