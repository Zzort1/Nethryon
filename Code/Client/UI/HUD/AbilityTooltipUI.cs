using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;

namespace Riviana.Client.UI
{
    [DisallowMultipleComponent]
    public sealed class AbilityTooltipUI : MonoBehaviour
    {
        public static AbilityTooltipUI Instance { get; private set; }

        [Header("Refs")]
        [SerializeField] private RectTransform canvasRoot;  // HUDCanvas RectTransform
        [SerializeField] private RectTransform panelRoot;   // AbilityTooltipPanel RectTransform (this)
        [SerializeField] private RectTransform backRect;    // "back" RectTransform (Image)
        [SerializeField] private TextMeshProUGUI text;      // "text" TMP

        [Header("Layout")]
        [SerializeField] private Vector2 padding = new(12f, 12f);
        [SerializeField] private float maxWidth = 360f;
        [SerializeField] private Vector2 screenOffset = new(18f, 18f); // unused in fixed mode
        [SerializeField] private bool clampToCanvas = true;
        [SerializeField] private TooltipPositionMode positionMode = TooltipPositionMode.FixedAnchored;
        [SerializeField] private Vector2 fixedAnchor = new(1f, 0f);      // bottom-right of canvas
        [SerializeField] private Vector2 fixedOffset = new(-24f, 24f);   // inset from edge

        [Header("Visibility")]
        [SerializeField] private bool startHidden = true;

        private Canvas _canvas;
        private CanvasGroup _cg;

        private bool _visible;
        private string _current;
        private bool _initialized;

        private void Awake()
        {
            // Singleton
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            InitializeIfNeeded();

            if (startHidden)
                HideImmediate();
        }

        private void InitializeIfNeeded()
        {
            if (_initialized) return;
            _initialized = true;

            if (!panelRoot) panelRoot = (RectTransform)transform;

            if (!canvasRoot)
            {
                var c = GetComponentInParent<Canvas>();
                if (c) canvasRoot = c.GetComponent<RectTransform>();
            }

            _canvas = canvasRoot ? canvasRoot.GetComponentInParent<Canvas>() : null;

            _cg = GetComponent<CanvasGroup>();
            if (_cg == null) _cg = gameObject.AddComponent<CanvasGroup>();

            ForcePivotAndAnchors();
            ForceSafeScale();
            ApplyPositionModeAnchors();

            if (startHidden)
                HideImmediate();
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        public static AbilityTooltipUI GetOrFind()
        {
            if (Instance != null) return Instance;

            var all = Resources.FindObjectsOfTypeAll<AbilityTooltipUI>();
            if (all != null && all.Length > 0)
            {
                Instance = all[0];
                Instance.InitializeIfNeeded();
            }

            return Instance;
        }

        private void Update()
        {
            if (!_visible) return;
        }

        public void Show(string content)
        {
            InitializeIfNeeded();

            if (string.IsNullOrWhiteSpace(content))
                return;

            _visible = true;
            _current = content;

            if (_cg != null)
            {
                _cg.alpha = 1f;
                _cg.interactable = false;
                _cg.blocksRaycasts = false;
            }

            if (!gameObject.activeSelf)
                gameObject.SetActive(true);
            transform.SetAsLastSibling();
            ForceSafeScale();

            if (text)
                text.text = content;

            RebuildSizeFromText();
            ApplyPosition();
        }

        public void Hide()
        {
            _visible = false;
            _current = null;

            if (_cg != null)
                _cg.alpha = 0f;

            gameObject.SetActive(false);
        }

        private void HideImmediate()
        {
            _visible = false;
            _current = null;

            if (_cg != null)
            {
                _cg.alpha = 0f;
                _cg.interactable = false;
                _cg.blocksRaycasts = false;
            }

            gameObject.SetActive(false);
        }

        private void RebuildSizeFromText()
        {
            if (!panelRoot || !text || !canvasRoot)
                return;

            text.enableWordWrapping = true;
            text.overflowMode = TextOverflowModes.Overflow;

            // Measure text at maxWidth, auto height
            Vector2 preferred = text.GetPreferredValues(_current ?? "", maxWidth, 0f);

            float w = Mathf.Min(preferred.x, maxWidth);
            float h = preferred.y;

            float panelW = w + padding.x * 2f;
            float panelH = h + padding.y * 2f;

            panelRoot.sizeDelta = new Vector2(panelW, panelH);

            // Back stretches to panel
            if (backRect)
            {
                backRect.anchorMin = Vector2.zero;
                backRect.anchorMax = Vector2.one;
                backRect.anchoredPosition = Vector2.zero;
                backRect.sizeDelta = Vector2.zero;
            }

            // Text fills inside padding
            RectTransform tr = text.rectTransform;
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(padding.x, padding.y);
            tr.offsetMax = new Vector2(-padding.x, -padding.y);

            text.textWrappingMode = TextWrappingModes.Normal;
        }

        private void ApplyPosition()
        {
            // Always use fixed anchored placement (bottom-right by default).
            positionMode = TooltipPositionMode.FixedAnchored;
            ApplyPositionModeAnchors();
            panelRoot.anchoredPosition = fixedOffset;
        }

        private void FollowPointer()
        {
            if (!panelRoot || !canvasRoot)
                return;

            if (!TryGetPointerScreenPos(out Vector2 screenPos))
                return;

            Camera cam = null;
            if (_canvas != null && _canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                cam = _canvas.worldCamera;

            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    canvasRoot,
                    screenPos,
                    cam,
                    out Vector2 localPoint))
                return;

            Vector2 anchored = localPoint + screenOffset;

            if (clampToCanvas)
                anchored = ClampToCanvas(anchored);

            panelRoot.anchoredPosition = anchored;
        }

        // ✅ Input System compatible (mouse OR primary touch/pen)
        private bool TryGetPointerScreenPos(out Vector2 screenPos)
        {
            // Mouse
            if (Mouse.current != null)
            {
                screenPos = Mouse.current.position.ReadValue();
                return true;
            }

            // Touch (primary)
            if (Touchscreen.current != null && Touchscreen.current.primaryTouch.press.isPressed)
            {
                screenPos = Touchscreen.current.primaryTouch.position.ReadValue();
                return true;
            }

            // Pen
            if (Pen.current != null)
            {
                screenPos = Pen.current.position.ReadValue();
                return true;
            }

            screenPos = default;
            return false;
        }

        private Vector2 ClampToCanvas(Vector2 desiredAnchoredPos)
        {
            Rect c = canvasRoot.rect;
            Vector2 size = panelRoot.sizeDelta;

            float minX = c.xMin;
            float maxX = c.xMax - size.x;

            float minY = c.yMin;
            float maxY = c.yMax - size.y;

            desiredAnchoredPos.x = Mathf.Clamp(desiredAnchoredPos.x, minX, maxX);
            desiredAnchoredPos.y = Mathf.Clamp(desiredAnchoredPos.y, minY, maxY);

            return desiredAnchoredPos;
        }

        private void ForcePivotAndAnchors()
        {
            if (!panelRoot) return;

            // Grow up/right from cursor (bottom-left pivot)
            panelRoot.pivot = new Vector2(0f, 0f);

            // Stable local-point positioning
            panelRoot.anchorMin = new Vector2(0.5f, 0.5f);
            panelRoot.anchorMax = new Vector2(0.5f, 0.5f);
        }

        private void ApplyPositionModeAnchors()
        {
            if (!panelRoot) return;

            if (positionMode == TooltipPositionMode.FixedAnchored)
            {
                panelRoot.anchorMin = fixedAnchor;
                panelRoot.anchorMax = fixedAnchor;
                panelRoot.pivot = new Vector2(1f, 0f);
            }
            else
            {
                ForcePivotAndAnchors();
            }
        }

        private void ForceSafeScale()
        {
            if (!panelRoot) return;

            Vector3 s = panelRoot.localScale;
            if (Mathf.Approximately(s.x, 0f) || Mathf.Approximately(s.y, 0f) || Mathf.Approximately(s.z, 0f))
                panelRoot.localScale = Vector3.one;
        }

        private enum TooltipPositionMode
        {
            FollowPointer,
            FixedAnchored
        }
    }
}
