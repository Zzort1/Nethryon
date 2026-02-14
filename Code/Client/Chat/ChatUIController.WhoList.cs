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
        private void EnsureWhoListPanel()
        {

            const float handleSize = 14f;
            const float pad = 6f;
            const float gap = 4f; // space between close and handle
            if (_whoListPanel != null) return;

            CacheCanvasFromUI();
            if (_chatCanvas == null) return;

            var panelObj = new GameObject("WhoListPanel");
            panelObj.transform.SetParent(_chatCanvas.transform, false);

            _whoListPanel = panelObj.AddComponent<RectTransform>();
            _whoListPanel.anchorMin = new Vector2(0.5f, 0.5f);
            _whoListPanel.anchorMax = new Vector2(0.5f, 0.5f);
            _whoListPanel.pivot = new Vector2(0.5f, 0.5f);
            _whoListPanel.sizeDelta = _hasWhoListSize ? _whoListSize : new Vector2(420f, 240f);
            _whoListPanel.anchoredPosition = _hasWhoListPosition ? _whoListAnchoredPosition : Vector2.zero;

            var bg = panelObj.AddComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0.75f);
            bg.raycastTarget = true;

            var titleObj = new GameObject("Title");
            titleObj.transform.SetParent(panelObj.transform, false);
            var titleRt = titleObj.AddComponent<RectTransform>();
            titleRt.anchorMin = new Vector2(0f, 1f);
            titleRt.anchorMax = new Vector2(1f, 1f);
            titleRt.pivot = new Vector2(0.5f, 1f);

            // Right side reserve: pad + closeWidth(24) + gap + handleSize + pad-ish buffer
            float rightReserve = pad + 24f + gap + handleSize + pad;

            // Left side reserve: pad + handleSize (so title text doesn’t sit under top-left handle)
            float leftReserve = pad + handleSize;

            titleRt.sizeDelta = new Vector2(-(leftReserve + rightReserve), 24f);
            titleRt.anchoredPosition = new Vector2(leftReserve * 0.5f, -6f);

            var titleBg = titleObj.AddComponent<Image>();
            titleBg.color = new Color(0f, 0f, 0f, 0f);
            titleBg.raycastTarget = true;

            var dragHandle = titleObj.AddComponent<WhoListDragHandle>();
            dragHandle.Init(_whoListPanel, _chatCanvas, this);

            var titleLabelObj = new GameObject("Label");
            titleLabelObj.transform.SetParent(titleObj.transform, false);
            var titleLabelRt = titleLabelObj.AddComponent<RectTransform>();
            titleLabelRt.anchorMin = Vector2.zero;
            titleLabelRt.anchorMax = Vector2.one;
            titleLabelRt.offsetMin = new Vector2(16f, 0f); // 16px left padding
            titleLabelRt.offsetMax = Vector2.zero;


            _whoListTitle = titleLabelObj.AddComponent<TextMeshProUGUI>();
            _whoListTitle.text = "Who";
            _whoListTitle.fontSize = 16f;
            _whoListTitle.alignment = TextAlignmentOptions.Left;
            _whoListTitle.color = new Color(1f, 1f, 1f, 0.9f);
            _whoListTitle.raycastTarget = false;

            var closeBtnObj = new GameObject("Close");
            closeBtnObj.transform.SetParent(panelObj.transform, false);
            var closeRt = closeBtnObj.AddComponent<RectTransform>();
            closeRt.anchorMin = new Vector2(1f, 1f);
            closeRt.anchorMax = new Vector2(1f, 1f);
            closeRt.pivot = new Vector2(1f, 1f);
            closeRt.sizeDelta = new Vector2(24f, 20f);
            closeRt.anchoredPosition = new Vector2(-(pad + handleSize + gap), -pad);

            var closeImg = closeBtnObj.AddComponent<Image>();
            closeImg.sprite = GetDefaultUISprite();
            closeImg.color = new Color(0f, 0f, 0f, 0.6f);
            closeImg.raycastTarget = true;

            _whoListCloseButton = closeBtnObj.AddComponent<Button>();
            _whoListCloseButton.targetGraphic = closeImg;
            _whoListCloseButton.onClick.AddListener(HideWhoListPanel);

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

            _whoListField = CreateWhoListField(panelObj.transform);
            CreateWhoListResizeHandle(panelObj.transform, "ResizeTopLeft", new Vector2(0f, 1f), ResizeHandleCorner.TopLeft);
            CreateWhoListResizeHandle(panelObj.transform, "ResizeTopRight", new Vector2(1f, 1f), ResizeHandleCorner.TopRight);
            CreateWhoListResizeHandle(panelObj.transform, "ResizeBottomLeft", new Vector2(0f, 0f), ResizeHandleCorner.BottomLeft);
            CreateWhoListResizeHandle(panelObj.transform, "ResizeBottomRight", new Vector2(1f, 0f), ResizeHandleCorner.BottomRight);
            _whoListPanel.gameObject.SetActive(false);
        }

        private void ShowWhoListPanel(WhoQuery query)
        {
            EnsureWhoListPanel();
            if (_whoListPanel == null) return;

            if (_chatCollapsed)
                SetChatCollapsed(false);

            _hasWhoQuery = true;
            _lastWhoQuery = query;
            if (_hasWhoListPosition)
                _whoListPanel.anchoredPosition = _whoListAnchoredPosition;
            if (_hasWhoListSize)
                _whoListPanel.sizeDelta = _whoListSize;
            _whoListPanel.gameObject.SetActive(true);
            _whoListPanel.SetAsLastSibling();
            UpdateWhoListDisplay(query);
        }

        private void HideWhoListPanel()
        {
            if (_whoListPanel != null)
                _whoListPanel.gameObject.SetActive(false);
        }

        private void RefreshWhoListIfOpen()
        {
            if (!_hasWhoQuery || _whoListPanel == null || !_whoListPanel.gameObject.activeSelf)
                return;

            UpdateWhoListDisplay(_lastWhoQuery);
        }

        private void UpdateWhoListDisplay(WhoQuery query)
        {
            if (_whoListField == null) return;

            _whoEntries.Clear();
            var entries = BuildWhoEntries(query);

            if (_whoListTitle != null)
                _whoListTitle.text = query.Title;

            if (_whoListHintText != null)
                _whoListHintText.gameObject.SetActive(entries.Count > 0);

            _builder.Clear();
            if (entries.Count == 0)
            {
                _builder.AppendLine("No players found.");
            }
            else
            {
                foreach (var entry in entries)
                {
                    string linkId = $"who:{entry.NetId}";
                    _whoEntries[linkId] = entry;

                    string levelHex = LevelToHex(entry.Level);
                    string levelTag = $"<color={levelHex}>[Lv {Mathf.Clamp(entry.Level, 1, 100)}]</color>";
                    string safeName = EscapeText(entry.DisplayName);
                    string safeScene = EscapeText(entry.SceneName);

                    _builder.AppendLine($"{levelTag} <link={linkId}><u>{safeName}</u></link> - {safeScene}");
                }
            }

            _whoListField.SetTextWithoutNotify(_builder.ToString());
            if (_whoListScrollbar != null)
                _whoListScrollbar.value = 0f;
        }

        private List<WhoEntry> BuildWhoEntries(WhoQuery query)
        {
            var entries = new List<WhoEntry>();
            var all = FindObjectsByType<PlayerPersistence>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var seen = new HashSet<ulong>();

            foreach (var p in all)
            {
                if (p == null) continue;

                ulong netId = p.NetworkObjectId;
                if (netId == 0 || !seen.Add(netId))
                    continue;

                string name = p.CharacterName;
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                string sceneName = p.gameObject.scene.name;
                if (!query.MatchesScene(sceneName))
                    continue;

                int level = 1;
                var xp = p.GetComponentInChildren<PlayerExperience>(true);
                if (xp != null)
                    level = Mathf.Max(1, xp.Level);

                if (!query.MatchesName(name))
                    continue;

                if (!query.MatchesLevel(level))
                    continue;

                var entry = new WhoEntry
                {
                    NetId = netId,
                    OwnerClientId = p.OwnerClientId,
                    CharacterId = p.CharacterId,
                    DisplayName = name,
                    Level = level,
                    SceneName = sceneName
                };

                if (ChatIgnoreService.IsIgnored(entry.CharacterId, entry.NetId, entry.DisplayName))
                    continue;

                entries.Add(entry);
            }

            if (entries.Count > 50)
                entries = TakeRandomSubset(entries, 50);

            entries.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
            return entries;
        }

        private static List<WhoEntry> TakeRandomSubset(List<WhoEntry> entries, int max)
        {
            var rng = new System.Random();
            for (int i = entries.Count - 1; i > 0; i--)
            {
                int swapIndex = rng.Next(i + 1);
                (entries[i], entries[swapIndex]) = (entries[swapIndex], entries[i]);
            }

            if (entries.Count > max)
                entries.RemoveRange(max, entries.Count - max);

            return entries;
        }

        private bool TryBuildWhoQuery(string args, out WhoQuery query, out string error)
        {
            query = default;
            error = null;

            if (string.IsNullOrWhiteSpace(args))
            {
                query = WhoQuery.ForScene(SceneManager.GetActiveScene().name);
                return true;
            }

            if (TryParseWhoRange(args, out int minLevel, out int maxLevel))
            {
                query = WhoQuery.ForLevelRange(minLevel, maxLevel);
                return true;
            }

            if (!string.IsNullOrWhiteSpace(args))
            {
                query = WhoQuery.ForName(args.Trim());
                return true;
            }

            error = "Usage: /who or /who <name> or /who <min>-<max>";
            return false;
        }

        private static bool TryParseWhoRange(string args, out int minLevel, out int maxLevel)
        {
            minLevel = 1;
            maxLevel = 100;
            if (string.IsNullOrWhiteSpace(args)) return false;

            var match = WhoRangeRegex.Match(args.Trim());
            if (!match.Success) return false;

            if (!int.TryParse(match.Groups["min"].Value, out minLevel))
                return false;
            if (!int.TryParse(match.Groups["max"].Value, out maxLevel))
                return false;

            minLevel = Mathf.Clamp(minLevel, 1, 100);
            maxLevel = Mathf.Clamp(maxLevel, 1, 100);
            if (minLevel > maxLevel)
                (minLevel, maxLevel) = (maxLevel, minLevel);

            return true;
        }

        private TMP_InputField CreateWhoListField(Transform parent)
        {
            var listObj = new GameObject("WhoList");
            listObj.transform.SetParent(parent, false);

            var listRect = listObj.AddComponent<RectTransform>();
            listRect.anchorMin = new Vector2(0f, 0f);
            listRect.anchorMax = new Vector2(1f, 1f);
            listRect.offsetMin = new Vector2(10f, 10f);
            listRect.offsetMax = new Vector2(-10f, -30f);

            var bg = listObj.AddComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0.4f);
            bg.raycastTarget = true;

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

            _whoListHintText = hintObj.AddComponent<TextMeshProUGUI>();
            _whoListHintText.text = "Right-click a name for options.";
            _whoListHintText.fontSize = 14f;
            _whoListHintText.alignment = TextAlignmentOptions.Left;
            _whoListHintText.color = new Color(1f, 1f, 1f, 0.6f);
            _whoListHintText.raycastTarget = false;

            var viewportRect = CreateViewport(listObj.transform, "Viewport");
            float extraTop = hintTopPadding + hintHeight + 4f;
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
            text.alignment = TextAlignmentOptions.TopLeft;
            text.raycastTarget = true;
            text.overflowMode = TextOverflowModes.Masking;

            var input = listObj.AddComponent<TMP_InputField>();
            input.targetGraphic = bg;
            input.textViewport = viewportRect;
            input.textComponent = text;
            input.readOnly = true;
            input.lineType = TMP_InputField.LineType.MultiLineNewline;

            var scrollbar = CreateScrollbar(listObj.transform, "WhoListScrollbar");
            input.verticalScrollbar = scrollbar;
            _whoListScrollbar = scrollbar;
            EnsureScrollCatcher(input, scrollbar);

            return input;
        }

        private void CreateWhoListResizeHandle(Transform parent, string name, Vector2 anchor, ResizeHandleCorner corner)
        {
            const float visualSize = 14f;     // what you see
            const float hitPadding = 1f;     // invisible hit padding on each side (100px larger total)

            var handleObj = new GameObject(name);
            handleObj.transform.SetParent(parent, false);

            // Root = HIT AREA
            var rect = handleObj.AddComponent<RectTransform>();
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = anchor;
            rect.sizeDelta = new Vector2(visualSize + hitPadding * 2f, visualSize + hitPadding * 2f);
            rect.anchoredPosition = Vector2.zero;

            // Invisible raycast target (hit box)
            var hitImg = handleObj.AddComponent<Image>();
            hitImg.color = new Color(1f, 1f, 1f, 0f); // invisible
            hitImg.raycastTarget = true;

            // Child = VISUAL
            var visualObj = new GameObject("Visual");
            visualObj.transform.SetParent(handleObj.transform, false);

            var visualRt = visualObj.AddComponent<RectTransform>();
            visualRt.anchorMin = new Vector2(0.5f, 0.5f);
            visualRt.anchorMax = new Vector2(0.5f, 0.5f);
            visualRt.pivot = new Vector2(0.5f, 0.5f);
            visualRt.sizeDelta = new Vector2(visualSize, visualSize);
            visualRt.anchoredPosition = Vector2.zero;

            var visualImg = visualObj.AddComponent<Image>();
            visualImg.color = new Color(1f, 1f, 1f, 0.08f);
            visualImg.raycastTarget = false; // IMPORTANT: raycast stays on the big hit area

            var handle = handleObj.AddComponent<WhoListResizeHandle>();
            handle.Init(_whoListPanel, _chatCanvas, this, corner);
        }
        private struct WhoEntry
        {
            public ulong NetId;
            public ulong OwnerClientId;
            public string CharacterId;
            public string DisplayName;
            public int Level;
            public string SceneName;
        }

        private enum WhoQueryType
        {
            Scene,
            Name,
            LevelRange
        }

        public enum ResizeHandleCorner
        {
            TopLeft,
            TopRight,
            BottomLeft,
            BottomRight
        }

        private struct WhoQuery
        {
            public WhoQueryType Type;
            public string SceneName;
            public string NameFilter;
            public int MinLevel;
            public int MaxLevel;
            public string Title;

            public static WhoQuery ForScene(string sceneName)
            {
                return new WhoQuery
                {
                    Type = WhoQueryType.Scene,
                    SceneName = sceneName,
                    Title = $"Who - {sceneName}"
                };
            }

            public static WhoQuery ForName(string name)
            {
                return new WhoQuery
                {
                    Type = WhoQueryType.Name,
                    NameFilter = name,
                    Title = $"Who - \"{name}\""
                };
            }

            public static WhoQuery ForLevelRange(int minLevel, int maxLevel)
            {
                return new WhoQuery
                {
                    Type = WhoQueryType.LevelRange,
                    MinLevel = minLevel,
                    MaxLevel = maxLevel,
                    Title = $"Who - Levels {minLevel}-{maxLevel}"
                };
            }

            public bool MatchesScene(string sceneName)
            {
                if (Type != WhoQueryType.Scene)
                    return true;

                return string.Equals(SceneName, sceneName, StringComparison.Ordinal);
            }

            public bool MatchesName(string name)
            {
                if (Type != WhoQueryType.Name)
                    return true;

                if (string.IsNullOrWhiteSpace(NameFilter))
                    return true;

                return name?.IndexOf(NameFilter, StringComparison.OrdinalIgnoreCase) >= 0;
            }

            public bool MatchesLevel(int level)
            {
                if (Type != WhoQueryType.LevelRange)
                    return true;

                return level >= MinLevel && level <= MaxLevel;
            }
        }

        private sealed class WhoListDragHandle : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
        {
            private RectTransform _panel;
            private Canvas _canvas;
            private RectTransform _canvasRect;
            private ChatUIController _owner;

            // Pointer offset from panel pivot in CANVAS LOCAL space (prevents snapping)
            private Vector2 _pointerOffset;

            public void Init(RectTransform panel, Canvas canvas, ChatUIController owner)
            {
                _panel = panel;
                _canvas = canvas;
                _canvasRect = canvas != null ? canvas.transform as RectTransform : null;
                _owner = owner;
            }

            public void OnBeginDrag(PointerEventData eventData)
            {
                if (_panel == null || _canvasRect == null) return;

                if (!TryGetPointerLocalInCanvas(eventData.position, out var pointerLocal))
                    return;

                // Preserve initial offset so the window doesn't snap pivot to cursor
                _pointerOffset = _panel.anchoredPosition - pointerLocal;

                _owner?.AcquireUiDragLock();
            }

            public void OnDrag(PointerEventData eventData)
            {
                if (_panel == null || _canvasRect == null) return;

                if (!TryGetPointerLocalInCanvas(eventData.position, out var pointerLocal))
                    return;

                _panel.anchoredPosition = pointerLocal + _pointerOffset;

                // Optional: keep on top while dragging
                _panel.SetAsLastSibling();
            }

            public void OnEndDrag(PointerEventData eventData)
            {
                _owner?.ReleaseUiDragLock();
                _owner?.RememberWhoListLayout(_panel);
            }

            private bool TryGetPointerLocalInCanvas(Vector2 screenPos, out Vector2 local)
            {
                local = default;
                if (_canvasRect == null) return false;

                var cam = (_canvas != null && _canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                    ? _canvas.worldCamera
                    : null;

                return RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, screenPos, cam, out local);
            }
        }


        // Called by WhoListResizeHandle / WhoListDragHandle so we remember layout across open/close.
        internal void RememberWhoListPanelLayout(RectTransform panel)
        {
            if (panel == null) return;

            _hasWhoListPosition = true;
            _whoListAnchoredPosition = panel.anchoredPosition;

            _hasWhoListSize = true;
            _whoListSize = panel.sizeDelta;
        }

        /// <summary>
        /// Stable corner resize for a RectTransform in Canvas space.
        /// - No jump on first drag.
        /// - Resizes exactly with cursor movement.
        /// - Keeps the opposite corner fixed by shifting anchoredPosition by half the applied delta.
        /// </summary>
        public sealed class WhoListResizeHandle : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
        {
            private RectTransform _window;
            private Canvas _canvas;
            private ChatUIController _owner;
            private ResizeHandleCorner _corner;

            private Vector2 _pressLocalCanvasPos;
            private Vector2 _startSize;
            private Vector2 _startAnchoredPos;

            private const float MinW = 260f;
            private const float MinH = 160f;

            public void Init(RectTransform window, Canvas canvas, ChatUIController owner, ResizeHandleCorner corner)
            {
                _window = window;
                _canvas = canvas;
                _owner = owner;
                _corner = corner;
            }

            public void OnBeginDrag(PointerEventData eventData)
            {
                if (_window == null || _canvas == null) return;

                // Strongly recommended: ensure we are not using stretch anchors for a resizable window.
                // If someone later sets stretch anchors in the prefab, sizeDelta/anchoredPosition semantics change.
                // We won't hard-fail, but this is a signal for future regression.
                // if (_window.anchorMin != _window.anchorMax) Debug.LogWarning("WhoListResizeHandle: window uses stretch anchors; resize math may be unexpected.", _window);

                _startSize = _window.sizeDelta;
                _startAnchoredPos = _window.anchoredPosition;
                _pressLocalCanvasPos = GetPointerLocalInWindowParent(eventData);

                _owner?.AcquireUiDragLock();
            }

            public void OnDrag(PointerEventData eventData)
            {
                if (_window == null || _canvas == null) return;

                var nowLocalCanvasPos = GetPointerLocalInWindowParent(eventData);
                var delta = nowLocalCanvasPos - _pressLocalCanvasPos; // parent-local units

                // 1) Compute unclamped new size based on corner
                Vector2 newSize = _startSize;

                switch (_corner)
                {
                    case ResizeHandleCorner.TopLeft:
                        newSize.x = _startSize.x - delta.x;
                        newSize.y = _startSize.y + delta.y;
                        break;

                    case ResizeHandleCorner.TopRight:
                        newSize.x = _startSize.x + delta.x;
                        newSize.y = _startSize.y + delta.y;
                        break;

                    case ResizeHandleCorner.BottomLeft:
                        newSize.x = _startSize.x - delta.x;
                        newSize.y = _startSize.y - delta.y;
                        break;

                    case ResizeHandleCorner.BottomRight:
                        newSize.x = _startSize.x + delta.x;
                        newSize.y = _startSize.y - delta.y;
                        break;
                }

                // 2) Clamp
                newSize.x = Mathf.Max(MinW, newSize.x);
                newSize.y = Mathf.Max(MinH, newSize.y);

                // 3) Adjust anchoredPosition to keep the OPPOSITE corner fixed, regardless of pivot.
                //    This avoids regressions if pivot changes away from (0.5, 0.5).
                Vector2 newPos = _startAnchoredPos + ComputePivotShiftKeepingOppositeCornerFixed(_window.pivot, _startSize, newSize, _corner);

                _window.sizeDelta = newSize;
                _window.anchoredPosition = newPos;
            }

            public void OnEndDrag(PointerEventData eventData)
            {
                if (_window == null) return;

                // Persist once per drag (safer than persisting every frame)
                _owner?.RememberWhoListLayout(_window);
                _owner?.ReleaseUiDragLock();
            }

            private static Vector2 ComputePivotShiftKeepingOppositeCornerFixed(Vector2 pivot, Vector2 startSize, Vector2 newSize, ResizeHandleCorner draggedCorner)
            {
                // We keep the corner opposite to the dragged corner stationary in parent space.
                // Corner vectors are defined from the pivot to the corner in local space.

                Vector2 v0 = GetOppositeCornerVectorFromPivot(pivot, startSize, draggedCorner);
                Vector2 v1 = GetOppositeCornerVectorFromPivot(pivot, newSize, draggedCorner);

                // To keep that opposite corner fixed, pivot (anchoredPosition) must move by (v0 - v1).
                return v0 - v1;
            }

            private static Vector2 GetOppositeCornerVectorFromPivot(Vector2 pivot, Vector2 size, ResizeHandleCorner draggedCorner)
            {
                float w = size.x;
                float h = size.y;

                // Corner vectors from pivot:
                // TL: (-w*pivot.x,  h*(1-pivot.y))
                // TR: ( w*(1-pivot.x), h*(1-pivot.y))
                // BL: (-w*pivot.x, -h*pivot.y)
                // BR: ( w*(1-pivot.x), -h*pivot.y)

                switch (draggedCorner)
                {
                    case ResizeHandleCorner.TopLeft:
                        // Opposite is BottomRight
                        return new Vector2(w * (1f - pivot.x), -h * pivot.y);

                    case ResizeHandleCorner.TopRight:
                        // Opposite is BottomLeft
                        return new Vector2(-w * pivot.x, -h * pivot.y);

                    case ResizeHandleCorner.BottomLeft:
                        // Opposite is TopRight
                        return new Vector2(w * (1f - pivot.x), h * (1f - pivot.y));

                    case ResizeHandleCorner.BottomRight:
                        // Opposite is TopLeft
                        return new Vector2(-w * pivot.x, h * (1f - pivot.y));

                    default:
                        return Vector2.zero;
                }
            }

            private Vector2 GetPointerLocalInWindowParent(PointerEventData eventData)
            {
                var parentRect = _window != null ? _window.parent as RectTransform : null;
                if (parentRect == null) return Vector2.zero;

                Camera cam = null;
                if (_canvas != null && _canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                    cam = _canvas.worldCamera != null ? _canvas.worldCamera : eventData.pressEventCamera;

                RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    parentRect,
                    eventData.position,
                    cam,
                    out var localPoint
                );

                return localPoint;
            }
        }
        internal void RememberWhoListLayout(RectTransform panel)
        {
            if (panel == null) return;

            _hasWhoListPosition = true;
            _whoListAnchoredPosition = panel.anchoredPosition;

            _hasWhoListSize = true;
            _whoListSize = panel.sizeDelta;
        }


    }
}
