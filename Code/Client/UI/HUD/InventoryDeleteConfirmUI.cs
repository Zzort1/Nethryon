using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Riviana.Client.Input;

namespace Riviana.Client.UI
{
    [DisallowMultipleComponent]
    public sealed class InventoryDeleteConfirmUI : MonoBehaviour
    {
        public static InventoryDeleteConfirmUI Instance { get; private set; }

        [Header("Refs")]
        [SerializeField] private RectTransform panelRoot;
        [SerializeField] private TextMeshProUGUI messageText;
        [SerializeField] private Button confirmButton;
        [SerializeField] private Button cancelButton;

        [Header("Content")]
        [SerializeField] private string messageFormat = "Destroy {0} x{1}?";
        [SerializeField] private bool startHidden = true;

        private Action _onConfirm;
        private InputAction _cancelAction;
        private bool _wired;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            InitializeIfNeeded();
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        public static InventoryDeleteConfirmUI GetOrFind()
        {
            if (Instance != null) return Instance;
            var all = Resources.FindObjectsOfTypeAll<InventoryDeleteConfirmUI>();
            if (all != null && all.Length > 0)
                Instance = all[0];
            if (Instance == null)
                Instance = CreateDefault();
            return Instance;
        }

        private static InventoryDeleteConfirmUI CreateDefault()
        {
            var parentCanvas = CreateStandaloneCanvas();

            var overlayObj = new GameObject("InventoryDeleteConfirmOverlay");
            overlayObj.transform.SetParent(parentCanvas.transform, false);
            var overlayRect = overlayObj.AddComponent<RectTransform>();
            overlayRect.anchorMin = Vector2.zero;
            overlayRect.anchorMax = Vector2.one;
            overlayRect.offsetMin = Vector2.zero;
            overlayRect.offsetMax = Vector2.zero;

            var overlayImage = overlayObj.AddComponent<Image>();
            overlayImage.color = new Color(0f, 0f, 0f, 0.25f);
            overlayImage.raycastTarget = true;

            var panelObj = new GameObject("InventoryDeleteConfirmPanel");
            panelObj.transform.SetParent(overlayObj.transform, false);

            var panelRect = panelObj.AddComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0.5f, 0.5f);
            panelRect.anchorMax = new Vector2(0.5f, 0.5f);
            panelRect.pivot = new Vector2(0.5f, 0.5f);
            panelRect.anchoredPosition = Vector2.zero;
            panelRect.sizeDelta = new Vector2(420f, 180f);

            var bg = panelObj.AddComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0.85f);

            var layout = panelObj.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(20, 20, 18, 18);
            layout.spacing = 14f;
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlHeight = true;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = false;

            var msgObj = new GameObject("Message");
            msgObj.transform.SetParent(panelObj.transform, false);
            var msgText = msgObj.AddComponent<TextMeshProUGUI>();
            msgText.text = "Destroy item?";
            msgText.alignment = TextAlignmentOptions.Center;
            msgText.fontSize = 22f;
            msgText.enableWordWrapping = true;
            msgText.enableAutoSizing = false;
            msgText.overflowMode = TextOverflowModes.Overflow;
            var msgLayout = msgObj.AddComponent<LayoutElement>();
            msgLayout.preferredWidth = 360f;
            msgLayout.preferredHeight = 60f;
            var msgRect = msgObj.GetComponent<RectTransform>();
            msgRect.sizeDelta = new Vector2(360f, 60f);

            var buttonsObj = new GameObject("Buttons");
            buttonsObj.transform.SetParent(panelObj.transform, false);
            var buttonsLayout = buttonsObj.AddComponent<HorizontalLayoutGroup>();
            buttonsLayout.spacing = 14f;
            buttonsLayout.childAlignment = TextAnchor.MiddleCenter;
            buttonsLayout.childControlHeight = true;
            buttonsLayout.childControlWidth = true;
            buttonsLayout.childForceExpandHeight = false;
            buttonsLayout.childForceExpandWidth = false;
            var buttonsLayoutElement = buttonsObj.AddComponent<LayoutElement>();
            buttonsLayoutElement.preferredWidth = 360f;
            buttonsLayoutElement.preferredHeight = 44f;
            var buttonsRect = buttonsObj.GetComponent<RectTransform>();
            buttonsRect.sizeDelta = new Vector2(360f, 44f);

            var confirmBtn = CreateButton(buttonsObj.transform, "ConfirmButton", "Confirm");
            var cancelBtn = CreateButton(buttonsObj.transform, "CancelButton", "Cancel");

            var ui = panelObj.AddComponent<InventoryDeleteConfirmUI>();
            ui.startHidden = true;
            ui.messageFormat = "Destroy {0} x{1}?";
            ui.Init(panelRect, msgText, confirmBtn, cancelBtn);

            return ui;
        }

        private static Canvas FindBestCanvas()
        {
            var canvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            Canvas best = null;
            int bestOrder = int.MinValue;
            for (int i = 0; i < canvases.Length; i++)
            {
                var c = canvases[i];
                if (c == null || !c.isActiveAndEnabled) continue;
                if (c.sortingOrder >= bestOrder)
                {
                    bestOrder = c.sortingOrder;
                    best = c;
                }
            }
            return best;
        }

        private static Canvas CreateStandaloneCanvas()
        {
            var canvasGo = new GameObject("InventoryDeleteConfirmCanvas");
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 2000;
            canvasGo.AddComponent<CanvasScaler>();
            canvasGo.AddComponent<GraphicRaycaster>();
            return canvas;
        }

        private static Button CreateButton(Transform parent, string name, string label)
        {
            var btnObj = new GameObject(name);
            btnObj.transform.SetParent(parent, false);
            var rect = btnObj.AddComponent<RectTransform>();
            rect.sizeDelta = new Vector2(120f, 36f);

            var img = btnObj.AddComponent<Image>();
            img.color = new Color(1f, 1f, 1f, 0.1f);

            var btn = btnObj.AddComponent<Button>();
            btn.targetGraphic = img;
            var btnLayout = btnObj.AddComponent<LayoutElement>();
            btnLayout.preferredWidth = 120f;
            btnLayout.preferredHeight = 36f;

            var textObj = new GameObject("Text");
            textObj.transform.SetParent(btnObj.transform, false);
            var text = textObj.AddComponent<TextMeshProUGUI>();
            text.text = label;
            text.alignment = TextAlignmentOptions.Center;
            text.fontSize = 20f;
            text.enableWordWrapping = false;

            var textRect = textObj.GetComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;

            return btn;
        }

        public void Show(string itemName, long amount, Action onConfirm)
        {
            InitializeIfNeeded();
            _onConfirm = onConfirm;

            if (messageText != null)
                messageText.text = string.Format(messageFormat, itemName, amount);

            WireButtons();
            HookCancel();

            if (panelRoot != null)
                panelRoot.gameObject.SetActive(true);

            var overlay = panelRoot != null ? panelRoot.parent as RectTransform : null;
            if (overlay != null)
                overlay.gameObject.SetActive(true);
        }

        public void Hide()
        {
            UnhookCancel();
            _onConfirm = null;

            if (panelRoot != null)
                panelRoot.gameObject.SetActive(false);

            var overlay = panelRoot != null ? panelRoot.parent as RectTransform : null;
            if (overlay != null)
                overlay.gameObject.SetActive(false);
        }

        private void WireButtons()
        {
            if (_wired) return;
            _wired = true;

            if (confirmButton != null)
            {
                confirmButton.onClick.RemoveListener(OnConfirmClicked);
                confirmButton.onClick.AddListener(OnConfirmClicked);
            }

            if (cancelButton != null)
            {
                cancelButton.onClick.RemoveListener(OnCancelClicked);
                cancelButton.onClick.AddListener(OnCancelClicked);
            }
        }

        public void Init(
            RectTransform panel,
            TextMeshProUGUI message,
            Button confirm,
            Button cancel)
        {
            panelRoot = panel;
            messageText = message;
            confirmButton = confirm;
            cancelButton = cancel;
            _wired = false;
            InitializeIfNeeded();
        }

        private void InitializeIfNeeded()
        {
            if (panelRoot == null)
                panelRoot = transform as RectTransform;

            if (panelRoot != null)
            {
                panelRoot.anchorMin = new Vector2(0.5f, 0.5f);
                panelRoot.anchorMax = new Vector2(0.5f, 0.5f);
                panelRoot.pivot = new Vector2(0.5f, 0.5f);
                panelRoot.anchoredPosition = Vector2.zero;
            }

            WireButtons();

            if (startHidden)
                Hide();
        }

        private void HookCancel()
        {
            var service = InputService.I;
            if (service == null || service.Actions == null)
                return;

            _cancelAction = service.Actions.UI.Cancel;
            if (_cancelAction == null) return;

            _cancelAction.performed -= OnCancelPerformed;
            _cancelAction.performed += OnCancelPerformed;
            _cancelAction.Enable();
        }

        private void UnhookCancel()
        {
            if (_cancelAction == null) return;
            _cancelAction.performed -= OnCancelPerformed;
            _cancelAction = null;
        }

        private void OnConfirmClicked()
        {
            var action = _onConfirm;
            Hide();
            action?.Invoke();
        }

        private void OnCancelClicked()
        {
            Hide();
        }

        private void OnCancelPerformed(InputAction.CallbackContext _)
        {
            Hide();
        }
    }
}
