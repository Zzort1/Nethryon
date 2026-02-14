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
        private void EnsureUI()
        {
            // If user assigned in inspector, fix wiring.
            if (historyField != null && inputField != null)
            {
                CacheCanvasFromUI();
                CacheChatPanelFromUI();
                EnsureHistoryIsNonEditableAndClickable();
                ApplyFieldDefaults(historyField, isHistory: true);
                ApplyFieldDefaults(inputField, isHistory: false);
                EnsureHistoryScrollbarDefaults();
                HookInputEventsIfNeeded();
                EnsureContextMenu();
                EnsureChannelBadge();
                EnsureChatControls();
                EnsureIgnoredListPanel();
                ApplyChannelVisuals();
                UpdatePlaceholderVisibility(focused: inputField.isFocused);
                return;
            }

            // Dedicated persistent canvas under this DDoL root.
            if (_chatCanvas == null)
            {
                Transform existing = transform.Find("ChatCanvas");
                if (existing != null)
                    _chatCanvas = existing.GetComponent<Canvas>();
            }

            if (_chatCanvas == null)
            {
                var canvasObj = new GameObject("ChatCanvas");
                canvasObj.transform.SetParent(transform, false);

                _chatCanvas = canvasObj.AddComponent<Canvas>();
                _chatCanvas.renderMode = RenderMode.ScreenSpaceOverlay;

                var scaler = canvasObj.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920, 1080);
                scaler.matchWidthOrHeight = 0.5f;

                canvasObj.AddComponent<GraphicRaycaster>();
            }

            if (_chatPanel == null)
            {
                Transform panelT = _chatCanvas.transform.Find("ChatPanel");
                if (panelT != null)
                    _chatPanel = panelT.GetComponent<RectTransform>();
            }

            if (_chatPanel == null)
            {
                var panelObj = new GameObject("ChatPanel");
                panelObj.transform.SetParent(_chatCanvas.transform, false);

                _chatPanel = panelObj.AddComponent<RectTransform>();
                _chatPanel.anchorMin = new Vector2(0f, 0f);
                _chatPanel.anchorMax = new Vector2(0f, 0f);
                _chatPanel.pivot = new Vector2(0f, 0f);
                _chatPanel.anchoredPosition = new Vector2(16f, 16f);
                _chatPanel.sizeDelta = new Vector2(560f, 280f);

                var panelImage = panelObj.AddComponent<Image>();
                panelImage.color = new Color(0f, 0f, 0f, 0.45f);
                panelImage.raycastTarget = false;
                _chatPanelImage = panelImage;
            }

            if (historyField == null)
                historyField = CreateHistoryField(EnsureChatContentRoot());

            if (inputField == null)
                inputField = CreateInputField(EnsureChatContentRoot());

            EnsureHistoryIsNonEditableAndClickable();
            ApplyFieldDefaults(historyField, isHistory: true);
            ApplyFieldDefaults(inputField, isHistory: false);
            EnsureHistoryScrollbarDefaults();
            HookInputEventsIfNeeded();
            EnsureContextMenu();
            EnsureChannelBadge();
            EnsureChatControls();
            EnsureIgnoredListPanel();
            ApplyChannelVisuals();
            UpdatePlaceholderVisibility(focused: inputField != null && inputField.isFocused);
        }

        private void EnsureHistoryScrollbarDefaults()
        {
            if (historyScrollbar == null && historyField != null)
                historyScrollbar = historyField.verticalScrollbar;
            if (historyScrollbar == null) return;
            historyScrollbar.direction = Scrollbar.Direction.TopToBottom;
            historyScrollbar.value = 1f;
            EnsureScrollCatcher(historyField, historyScrollbar);
        }

        private void CacheCanvasFromUI()
        {
            if (_chatCanvas != null) return;

            if (historyField != null)
                _chatCanvas = historyField.GetComponentInParent<Canvas>();
            if (_chatCanvas == null && inputField != null)
                _chatCanvas = inputField.GetComponentInParent<Canvas>();
        }

        private void CacheChatPanelFromUI()
        {
            if (_chatPanel != null) return;

            if (historyField != null)
                _chatPanel = historyField.transform.parent as RectTransform;
            if (_chatPanel == null && inputField != null)
                _chatPanel = inputField.transform.parent as RectTransform;

            if (_chatPanel != null && _chatPanelImage == null)
                _chatPanelImage = _chatPanel.GetComponent<Image>();
        }

        private RectTransform EnsureChatContentRoot()
        {
            if (_chatPanel == null) return null;

            if (_chatContentRoot == null)
            {
                var contentObj = new GameObject("ChatContent");
                contentObj.transform.SetParent(_chatPanel, false);

                _chatContentRoot = contentObj.AddComponent<RectTransform>();
                _chatContentRoot.anchorMin = Vector2.zero;
                _chatContentRoot.anchorMax = Vector2.one;
                _chatContentRoot.offsetMin = Vector2.zero;
                _chatContentRoot.offsetMax = Vector2.zero;
            }

            return _chatContentRoot;
        }

        private void EnsureHistoryIsNonEditableAndClickable()
        {
            if (historyField == null) return;
            historyField.readOnly = true;
            historyField.interactable = true;
            if (historyField.textComponent != null)
            {
                historyField.textComponent.richText = true;
                historyField.textComponent.raycastTarget = true;
            }

            EnsureScrollCatcher(historyField, historyScrollbar);
        }

        private void EnsureScrollCatcher(TMP_InputField field, Scrollbar scrollbar)
        {
            if (field == null || scrollbar == null) return;

            var catcher = field.GetComponent<ChatScrollCatcher>();
            if (catcher == null)
                catcher = field.gameObject.AddComponent<ChatScrollCatcher>();

            catcher.Initialize(scrollbar);
        }

        private void RegisterPageScrollActions()
        {
#if ENABLE_INPUT_SYSTEM
            var inputService = Riviana.Client.Input.InputService.I;
            if (inputService == null || inputService.Actions == null) return;

            _pageUpAction = inputService.Actions.UI.PageUp;
            _pageDownAction = inputService.Actions.UI.PageDown;

            if (_pageUpAction != null)
                _pageUpAction.performed += OnPageUpPerformed;
            if (_pageDownAction != null)
                _pageDownAction.performed += OnPageDownPerformed;
#endif
        }

        private void UnregisterPageScrollActions()
        {
#if ENABLE_INPUT_SYSTEM
            if (_pageUpAction != null)
                _pageUpAction.performed -= OnPageUpPerformed;
            if (_pageDownAction != null)
                _pageDownAction.performed -= OnPageDownPerformed;

            _pageUpAction = null;
            _pageDownAction = null;
#endif
        }

#if ENABLE_INPUT_SYSTEM
        private void OnPageUpPerformed(InputAction.CallbackContext context)
        {
            ScrollChatHistory(-1f);
        }

        private void OnPageDownPerformed(InputAction.CallbackContext context)
        {
            ScrollChatHistory(1f);
        }
#endif

        private void ScrollChatHistory(float direction)
        {
            if (_chatCollapsed || historyScrollbar == null) return;
            if (!historyScrollbar.gameObject.activeInHierarchy) return;

            float step = Mathf.Clamp(historyScrollbar.size, 0.08f, 0.6f);
            float delta = Mathf.Sign(direction) * step;
            historyScrollbar.value = Mathf.Clamp01(historyScrollbar.value + delta);
        }

        private void HookInputEventsIfNeeded()
        {
            if (inputField == null) return;

            inputField.onSubmit.RemoveListener(OnInputSubmit);
            inputField.onSubmit.AddListener(OnInputSubmit);

            inputField.onValueChanged.RemoveListener(OnInputValueChanged);
            inputField.onValueChanged.AddListener(OnInputValueChanged);

            inputField.onSelect.RemoveListener(OnInputSelected);
            inputField.onSelect.AddListener(OnInputSelected);

            inputField.onDeselect.RemoveListener(OnInputDeselected);
            inputField.onDeselect.AddListener(OnInputDeselected);
        }

        private void EnsureChatControls()
        {
            CacheChatPanelFromUI();
            if (_chatPanel == null) return;

            if (_chatPanelImage == null)
                _chatPanelImage = _chatPanel.GetComponent<Image>();

            var contentRoot = EnsureChatContentRoot();
            if (contentRoot != null)
            {
                if (historyField != null && historyField.transform.parent != contentRoot)
                    historyField.transform.SetParent(contentRoot, false);
                if (inputField != null && inputField.transform.parent != contentRoot)
                    inputField.transform.SetParent(contentRoot, false);
            }

            EnsureChatHeader();
            EnsureShowChatButton();
        }

        private void EnsureChatHeader()
        {
            if (_chatHeader != null || _chatPanel == null) return;

            var headerObj = new GameObject("ChatHeader");
            headerObj.transform.SetParent(_chatPanel, false);

            _chatHeader = headerObj.AddComponent<RectTransform>();
            _chatHeader.anchorMin = new Vector2(1f, 1f);
            _chatHeader.anchorMax = new Vector2(1f, 1f);
            _chatHeader.pivot = new Vector2(1f, 1f);
            _chatHeader.sizeDelta = new Vector2(92f, 30f);
            _chatHeader.anchoredPosition = new Vector2(-8f, -6f);

            _clearHistoryButton = CreateHeaderButton(_chatHeader, "Clear", "C", new Vector2(-88f, -15f));
            var ignoredButton = CreateHeaderButton(_chatHeader, "Ignored", "i", new Vector2(-52f, -15f));
            _toggleChatButton = CreateHeaderButton(_chatHeader, "Hide", "–", new Vector2(-16f, -15f));

            if (_clearHistoryButton != null)
            {
                _clearHistoryButton.onClick.RemoveListener(ClearHistory);
                _clearHistoryButton.onClick.AddListener(ClearHistory);
            }

            if (_toggleChatButton != null)
            {
                _toggleChatButton.onClick.RemoveListener(OnToggleChatClicked);
                _toggleChatButton.onClick.AddListener(OnToggleChatClicked);
            }

            if (ignoredButton != null)
            {
                ignoredButton.onClick.RemoveListener(ShowIgnoredListPanel);
                ignoredButton.onClick.AddListener(ShowIgnoredListPanel);
            }
        }

        private void EnsureShowChatButton()
        {
            if (_showChatButton != null || _chatPanel == null) return;

            var showObj = new GameObject("ChatShowButton");
            showObj.transform.SetParent(_chatPanel, false);

            var rt = showObj.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 0.5f);
            rt.anchorMax = new Vector2(0f, 0.5f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.sizeDelta = new Vector2(24f, 34f);
            rt.anchoredPosition = new Vector2(-8f, 0f);

            var img = showObj.AddComponent<Image>();
            img.sprite = GetDefaultUISprite();
            img.color = new Color(0f, 0f, 0f, 0.65f);
            img.raycastTarget = true;

            var btn = showObj.AddComponent<Button>();
            btn.targetGraphic = img;
            _showChatButton = btn;

            var labelObj = new GameObject("Label");
            labelObj.transform.SetParent(showObj.transform, false);
            var labelRt = labelObj.AddComponent<RectTransform>();
            labelRt.anchorMin = Vector2.zero;
            labelRt.anchorMax = Vector2.one;
            labelRt.offsetMin = Vector2.zero;
            labelRt.offsetMax = Vector2.zero;

            var label = labelObj.AddComponent<TextMeshProUGUI>();
            label.text = ">";
            label.fontSize = 18f;
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;

            btn.onClick.RemoveListener(OnShowChatClicked);
            btn.onClick.AddListener(OnShowChatClicked);
            _showChatButton.gameObject.SetActive(false);
        }

        private Button CreateHeaderButton(RectTransform parent, string name, string label, Vector2 anchoredPosition)
        {
            var btnObj = new GameObject(name);
            btnObj.transform.SetParent(parent, false);

            var rt = btnObj.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.sizeDelta = new Vector2(28f, 22f);
            rt.anchoredPosition = anchoredPosition;

            var img = btnObj.AddComponent<Image>();
            img.sprite = GetDefaultUISprite();
            img.color = new Color(0f, 0f, 0f, 0.65f);
            img.raycastTarget = true;

            var btn = btnObj.AddComponent<Button>();
            btn.targetGraphic = img;

            var labelObj = new GameObject("Label");
            labelObj.transform.SetParent(btnObj.transform, false);
            var labelRt = labelObj.AddComponent<RectTransform>();
            labelRt.anchorMin = Vector2.zero;
            labelRt.anchorMax = Vector2.one;
            labelRt.offsetMin = Vector2.zero;
            labelRt.offsetMax = Vector2.zero;

            var text = labelObj.AddComponent<TextMeshProUGUI>();
            text.text = label;
            text.fontSize = 16f;
            text.alignment = TextAlignmentOptions.Center;
            text.color = new Color(1f, 1f, 1f, 0.95f);
            text.raycastTarget = false;

            return btn;
        }

        private void OnToggleChatClicked()
        {
            SetChatCollapsed(true);
        }

        private void OnShowChatClicked()
        {
            SetChatCollapsed(false);
        }

        private void OnInputSelected(string _)
        {
            // When user clicks into the field, lock typing immediately.
            ForceTyping(true);

            UpdatePlaceholderVisibility(focused: true);

            // Make caret visible reliably without reselecting the same object.
            inputField.Select();
            inputField.ActivateInputField();
            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject != inputField.gameObject)
                EventSystem.current.SetSelectedGameObject(inputField.gameObject, null);
        }

        private void OnInputDeselected(string _)
        {
            ForceTyping(false);
            UpdatePlaceholderVisibility(focused: false);
        }

        private void OnInputSubmit(string _)
        {
            SubmitInput();
        }

        private void OnInputValueChanged(string value)
        {
            if (_suppressValueChanged) return;

            // 1) Detect and consume /y /z /p /s /c /r only when followed by whitespace (space pressed)
            if (TryConsumeChannelPrefix(value, out var newText))
            {
                _suppressValueChanged = true;
                try
                {
                    inputField.SetTextWithoutNotify(newText);
                    ApplyChannelVisuals();
                }
                finally
                {
                    _suppressValueChanged = false;
                }
                return;
            }

            // 2) If user typed Enter in multiline mode, TMP inserts newline. Treat that as submit.
            if (value != null && (value.IndexOf('\n') >= 0 || value.IndexOf('\r') >= 0))
            {
                _suppressValueChanged = true;
                try
                {
                    string cleaned = value.Replace("\r", "").Replace("\n", "");
                    inputField.SetTextWithoutNotify(cleaned);
                    _submitQueuedFromNewline = true;
                }
                finally
                {
                    _suppressValueChanged = false;
                }
            }
        }

        private bool TryConsumeChannelPrefix(string value, out string newText)
        {
            newText = value ?? string.Empty;
            if (string.IsNullOrEmpty(value)) return false;

            // Only treat as a command when it is at the start (ignoring leading spaces)
            int i = 0;
            while (i < value.Length && char.IsWhiteSpace(value[i])) i++;
            if (i >= value.Length) return false;
            if (value[i] != '/') return false;

            // Need at least "/x"
            if (i + 1 >= value.Length) return false;

            char cmd = char.ToLowerInvariant(value[i + 1]);
            int afterCmd = i + 2;

            // IMPORTANT: require whitespace AFTER the command to "commit".
            // This ensures "/y" does NOT activate until the user presses space: "/y "
            if (afterCmd >= value.Length) return false;
            if (!char.IsWhiteSpace(value[afterCmd])) return false;

            // Strip "/x" and any whitespace after it.
            int j = afterCmd;
            while (j < value.Length && char.IsWhiteSpace(value[j])) j++;

            // /r: reply-to-last-whisper on space
            if (cmd == 'r')
            {
                if (_lastWhisperSenderNetId != 0 && !string.IsNullOrWhiteSpace(_lastWhisperSenderName))
                {
                    SetWhisperTarget(_lastWhisperSenderNetId, _lastWhisperSenderName);
                    // Leave whatever they typed after "/r " in the input
                    newText = value.Substring(j);
                }
                else
                {
                    // No recent whisper: keep channel as SAY and let them keep typing (prefix removed)
                    _pendingChannel = ChatChannel.Say;
                    ClearWhisperTarget();
                    AddSystemMessage("No recent whisper to reply to.");
                    newText = value.Substring(j);
                }

                return true;
            }

            // /y /z /p /s /c: channel switch on space
            ChatChannel target;
            if (cmd == 'y') target = ChatChannel.Yell;
            else if (cmd == 'z') target = ChatChannel.Zone;
            else if (cmd == 'p') target = ChatChannel.Party;
            else if (cmd == 'c' || cmd == 's') target = ChatChannel.Say;
            else return false;

            _pendingChannel = target;
            if (target != ChatChannel.Whisper)
                ClearWhisperTarget();

            newText = value.Substring(j);
            return true;
        }


        private TMP_InputField CreateHistoryField(Transform parent)
        {
            var historyObj = new GameObject("History");
            historyObj.transform.SetParent(parent, false);

            var historyRect = historyObj.AddComponent<RectTransform>();
            historyRect.anchorMin = new Vector2(0f, 0.24f);
            historyRect.anchorMax = new Vector2(1f, 1f);
            historyRect.offsetMin = new Vector2(10f, 10f);
            historyRect.offsetMax = new Vector2(-28f, -10f);

            var bg = historyObj.AddComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0.55f);
            bg.raycastTarget = true;

            var viewportRect = CreateViewport(historyObj.transform, "Viewport");

            var textObj = new GameObject("Text");
            textObj.transform.SetParent(viewportRect, false);

            var textRect = textObj.AddComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;

            var text = textObj.AddComponent<TextMeshProUGUI>();
            text.fontSize = HISTORY_FONT_SIZE;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.richText = true;
            text.raycastTarget = true;
            text.overflowMode = TextOverflowModes.Masking;

            var input = historyObj.AddComponent<TMP_InputField>();
            input.targetGraphic = bg;
            input.textViewport = viewportRect;
            input.textComponent = text;
            input.readOnly = true;
            input.lineType = TMP_InputField.LineType.MultiLineNewline;

            var scrollbar = CreateScrollbar(historyObj.transform, "HistoryScrollbar");
            input.verticalScrollbar = scrollbar;
            historyScrollbar = scrollbar;

            return input;
        }

        private TMP_InputField CreateInputField(Transform parent)
        {
            var inputObj = new GameObject("Input");
            inputObj.transform.SetParent(parent, false);

            var inputRect = inputObj.AddComponent<RectTransform>();
            inputRect.anchorMin = new Vector2(0f, 0f);
            inputRect.anchorMax = new Vector2(1f, 0.22f);
            inputRect.offsetMin = new Vector2(10f, 10f);
            inputRect.offsetMax = new Vector2(-10f, -10f);

            _inputBgImage = inputObj.AddComponent<Image>();
            _inputBgImage.color = new Color(0f, 0f, 0f, 0.75f);
            _inputBgImage.raycastTarget = true;

            var viewportRect = CreateViewport(inputObj.transform, "Viewport");

            var textObj = new GameObject("Text");
            textObj.transform.SetParent(viewportRect, false);

            var textRect = textObj.AddComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;

            var text = textObj.AddComponent<TextMeshProUGUI>();
            text.fontSize = INPUT_FONT_SIZE;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.overflowMode = TextOverflowModes.Masking;
            text.richText = false;
            text.raycastTarget = true;

            var placeholderObj = new GameObject("Placeholder");
            placeholderObj.transform.SetParent(viewportRect, false);

            var placeholderRect = placeholderObj.AddComponent<RectTransform>();
            placeholderRect.anchorMin = Vector2.zero;
            placeholderRect.anchorMax = Vector2.one;
            placeholderRect.offsetMin = Vector2.zero;
            placeholderRect.offsetMax = Vector2.zero;

            var placeholder = placeholderObj.AddComponent<TextMeshProUGUI>();
            placeholder.fontSize = INPUT_FONT_SIZE;
            placeholder.text = "Type chat here (/y yell, /z zone, /p party, /r reply)";
            placeholder.color = new Color(1f, 1f, 1f, 0.35f);
            placeholder.overflowMode = TextOverflowModes.Masking;
            placeholder.raycastTarget = false;

            var input = inputObj.AddComponent<TMP_InputField>();
            input.targetGraphic = _inputBgImage;
            input.textViewport = viewportRect;
            input.textComponent = text;
            input.placeholder = placeholder;
            _inputPlaceholder = placeholder;
            _inputPlaceholderColor = placeholder.color;

            // Multiline so wrapping works; Enter is handled by Update + newline interception.
            input.lineType = TMP_InputField.LineType.MultiLineNewline;
            input.characterLimit = 2000;

            // Caret/selection visibility
            input.caretWidth = 2;
            input.caretBlinkRate = 0.85f;
            input.customCaretColor = true;
            input.caretColor = Color.white;
            input.selectionColor = new Color(0.25f, 0.5f, 1f, 0.35f);

            return input;
        }

        private RectTransform CreateViewport(Transform parent, string name)
        {
            var viewportObj = new GameObject(name);
            viewportObj.transform.SetParent(parent, false);

            var viewportRect = viewportObj.AddComponent<RectTransform>();
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = new Vector2(10f, 8f);
            viewportRect.offsetMax = new Vector2(-10f, -8f);

            var img = viewportObj.AddComponent<Image>();
            img.color = new Color(0f, 0f, 0f, 0.05f);
            img.raycastTarget = false;

            var mask = viewportObj.AddComponent<Mask>();
            mask.showMaskGraphic = false;

            return viewportRect;
        }

        private void ApplyFieldDefaults(TMP_InputField field, bool isHistory)
        {
            if (field == null) return;

            if (field.textViewport == null)
            {
                var viewport = field.transform.Find("Viewport");
                if (viewport != null)
                    field.textViewport = viewport.GetComponent<RectTransform>();
            }

            if (field.targetGraphic == null)
            {
                var img = field.GetComponent<Image>();
                if (img != null)
                    field.targetGraphic = img;
            }

            if (field.textComponent != null)
            {
                if (isHistory)
                {
                    field.textComponent.fontSize = HISTORY_FONT_SIZE;
                    field.textComponent.textWrappingMode = TextWrappingModes.Normal;
                    field.textComponent.richText = true;
                    field.textComponent.raycastTarget = true;
                    field.textComponent.overflowMode = TextOverflowModes.Masking;
                }
                else
                {
                    field.textComponent.fontSize = INPUT_FONT_SIZE;
                    field.textComponent.textWrappingMode = TextWrappingModes.Normal;
                    field.textComponent.richText = false;
                    field.textComponent.overflowMode = TextOverflowModes.Masking;
                    field.textComponent.raycastTarget = true;
                }
            }

            // Ensure viewport mask exists (avoids TMP selection/drag NRE).
            if (field.textViewport != null)
            {
                var viewportGO = field.textViewport.gameObject;
                if (viewportGO.GetComponent<Mask>() == null)
                {
                    var img = viewportGO.GetComponent<Image>();
                    if (img == null) img = viewportGO.AddComponent<Image>();
                    img.color = new Color(0f, 0f, 0f, 0.05f);
                    img.raycastTarget = false;

                    var m = viewportGO.AddComponent<Mask>();
                    m.showMaskGraphic = false;
                }
            }

            if (!isHistory)
            {
                field.caretWidth = Mathf.Max(2, field.caretWidth);
                field.caretBlinkRate = 0.85f;
                field.customCaretColor = true;
                field.caretColor = Color.white;
                field.selectionColor = new Color(0.25f, 0.5f, 1f, 0.35f);
                field.interactable = true;

                if (field.placeholder is TextMeshProUGUI tmpPlaceholder)
                {
                    _inputPlaceholder = tmpPlaceholder;
                    _inputPlaceholderColor = tmpPlaceholder.color;
                }
            }
        }

        private Scrollbar CreateScrollbar(Transform parent, string name)
        {
            var scrollbarObj = new GameObject(name);
            scrollbarObj.transform.SetParent(parent, false);

            var scrollbarRect = scrollbarObj.AddComponent<RectTransform>();
            scrollbarRect.anchorMin = new Vector2(1f, 0f);
            scrollbarRect.anchorMax = new Vector2(1f, 1f);
            scrollbarRect.pivot = new Vector2(1f, 1f);
            scrollbarRect.sizeDelta = new Vector2(14f, 0f);
            scrollbarRect.anchoredPosition = new Vector2(-6f, 0f);

            var bg = scrollbarObj.AddComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0.5f);
            bg.raycastTarget = true;

            var handleObj = new GameObject("Handle");
            handleObj.transform.SetParent(scrollbarObj.transform, false);

            var handleRect = handleObj.AddComponent<RectTransform>();
            handleRect.anchorMin = Vector2.zero;
            handleRect.anchorMax = Vector2.one;
            handleRect.offsetMin = Vector2.zero;
            handleRect.offsetMax = Vector2.zero;

            var handleImage = handleObj.AddComponent<Image>();
            handleImage.color = new Color(1f, 1f, 1f, 0.7f);

            var scrollbar = scrollbarObj.AddComponent<Scrollbar>();
            scrollbar.targetGraphic = bg;
            scrollbar.handleRect = handleRect;
            scrollbar.direction = Scrollbar.Direction.TopToBottom;

            return scrollbar;
        }

        private void EnsureChannelBadge()
        {
            if (_channelBadgeText != null) return;
            if (inputField == null) return;

            var inputRoot = inputField.transform;

            var badgeObj = new GameObject("ChannelBadge");
            badgeObj.transform.SetParent(inputRoot, false);

            var rt = badgeObj.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-8f, -6f);
            rt.sizeDelta = new Vector2(92f, 26f);

            _channelBadgeBg = badgeObj.AddComponent<Image>();
            _channelBadgeBg.color = badgeBgColor;
            _channelBadgeBg.raycastTarget = false;

            var textObj = new GameObject("Text");
            textObj.transform.SetParent(badgeObj.transform, false);

            var trt = textObj.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero;
            trt.offsetMax = Vector2.zero;

            _channelBadgeText = textObj.AddComponent<TextMeshProUGUI>();
            _channelBadgeText.fontSize = 16f;
            _channelBadgeText.alignment = TextAlignmentOptions.Center;
            _channelBadgeText.color = badgeTextColor;
            _channelBadgeText.raycastTarget = false;
        }

        private void ApplyChannelVisuals()
        {
            if (inputField == null || inputField.textComponent == null) return;

            switch (_pendingChannel)
            {
                case ChatChannel.Whisper:
                    inputField.textComponent.color = inputWhisperTextColor;
                    SetBadge(string.IsNullOrWhiteSpace(_whisperTargetName) ? "WHISPER" : _whisperTargetName, inputWhisperTextColor);
                    break;

                case ChatChannel.Yell:
                    inputField.textComponent.color = inputYellTextColor;
                    SetBadge("YELL", inputYellTextColor);
                    break;

                case ChatChannel.Zone:
                    inputField.textComponent.color = inputZoneTextColor;
                    SetBadge("ZONE", inputZoneTextColor);
                    break;

                case ChatChannel.Party:
                    inputField.textComponent.color = inputPartyTextColor;
                    SetBadge("PARTY", inputPartyTextColor);
                    break;

                default:
                    inputField.textComponent.color = inputSayTextColor;
                    SetBadge("SAY", inputSayTextColor);
                    break;
            }
        }

        private void SetBadge(string text, Color accent)
        {
            EnsureChannelBadge();
            if (_channelBadgeText == null) return;

            _channelBadgeText.text = text;

            // Tint background slightly with accent
            if (_channelBadgeBg != null)
            {
                var c = accent;
                c.a = 0.25f;
                _channelBadgeBg.color = Color.Lerp(badgeBgColor, c, 0.6f);
            }
        }

        private void ResetPendingChannel()
        {
            _pendingChannel = ChatChannel.Say;
            ClearWhisperTarget();
        }

        private void SetWhisperTarget(ulong netId, string name)
        {
            _whisperTargetNetId = netId;
            _whisperTargetName = string.IsNullOrWhiteSpace(name) ? "WHISPER" : name;
            _pendingChannel = ChatChannel.Whisper;
            ApplyChannelVisuals();
        }

        private void ClearWhisperTarget()
        {
            _whisperTargetNetId = 0;
            _whisperTargetName = null;
        }

        private bool TryActivateWhisperReply(string replyText)
        {
            if (_lastWhisperSenderNetId == 0 || string.IsNullOrWhiteSpace(_lastWhisperSenderName))
                return false;

            SetWhisperTarget(_lastWhisperSenderNetId, _lastWhisperSenderName);

            if (inputField != null)
            {
                inputField.SetTextWithoutNotify(replyText);
                if (inputField.isActiveAndEnabled)
                {
                    inputField.Select();
                    inputField.ActivateInputField();
                }
            }

            return true;
        }

        private void SetUIActive(bool active)
        {
            if (_chatCanvasRoot != null) _chatCanvasRoot.gameObject.SetActive(active);
            if (historyField != null) historyField.gameObject.SetActive(active);
            if (inputField != null) inputField.gameObject.SetActive(active);
            if (historyScrollbar != null) historyScrollbar.gameObject.SetActive(active);
            if (_chatHeader != null) _chatHeader.gameObject.SetActive(active);
            if (_showChatButton != null) _showChatButton.gameObject.SetActive(active);
            if (_ignoredListPanel != null) _ignoredListPanel.gameObject.SetActive(active);
            if (_whoListPanel != null) _whoListPanel.gameObject.SetActive(active);
            if (!active)
            {
                HideContextMenu();
                return;
            }
            SetChatCollapsed(_chatCollapsed);
        }

        private void FocusInput()
        {
            if (inputField == null) return;

            ForceTyping(true);
            _lastFocused = true;

            inputField.Select();
            inputField.ActivateInputField();
            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject != inputField.gameObject)
                EventSystem.current.SetSelectedGameObject(inputField.gameObject, null);

            UpdatePlaceholderVisibility(focused: true);

            ApplyChannelVisuals();
        }

        private void BlurInput()
        {
            if (inputField == null) return;

            ForceTyping(false);
            _lastFocused = false;

            inputField.DeactivateInputField();
            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == inputField.gameObject)
                EventSystem.current.SetSelectedGameObject(null);

            UpdatePlaceholderVisibility(focused: false);
        }

        private void SetChatCollapsed(bool collapsed)
        {
            _chatCollapsed = collapsed;

            if (_chatContentRoot != null)
                _chatContentRoot.gameObject.SetActive(!collapsed);
            else
            {
                if (historyField != null) historyField.gameObject.SetActive(!collapsed);
                if (inputField != null) inputField.gameObject.SetActive(!collapsed);
                if (historyScrollbar != null) historyScrollbar.gameObject.SetActive(!collapsed);
            }

            if (_chatPanelImage != null)
                _chatPanelImage.enabled = !collapsed;

            if (_chatHeader != null)
                _chatHeader.gameObject.SetActive(!collapsed);

            if (_showChatButton != null)
                _showChatButton.gameObject.SetActive(collapsed);

            if (collapsed)
            {
                HideContextMenu();
                HideIgnoredListPanel();
                HideWhoListPanel();
                BlurInput();
            }
        }

        private void ClearHistory()
        {
            _lines.Clear();
            _builder.Clear();
            if (historyField != null)
                historyField.SetTextWithoutNotify(string.Empty);
            _scrollToBottomPending = false;
        }

        private Sprite GetDefaultUISprite()
        {
            return defaultButtonSprite;
        }
    }
}
