using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Riviana.Client.UI
{
    [DisallowMultipleComponent]
    public sealed class InventoryTooltipUI : MonoBehaviour
    {
        public static InventoryTooltipUI Instance { get; private set; }
        public static bool IsPointerOverInventory { get; private set; }

        [Header("Refs")]
        [SerializeField] private RectTransform canvasRoot;  // HUDCanvas RectTransform
        [SerializeField] private RectTransform panelRoot;   // InventoryTooltipPanel RectTransform (this)
        [SerializeField] private RectTransform backRect;    // "back" RectTransform (Image)
        [SerializeField] private TextMeshProUGUI text;      // "text" TMP

        [Header("Layout")]
        [SerializeField] private Vector2 padding = new(12f, 12f);
        [SerializeField] private float maxWidth = 360f;
        [SerializeField] private bool clampToCanvas = true;

        [Header("Visibility")]
        [SerializeField] private bool startHidden = true;

        private Canvas _canvas;
        private CanvasGroup _cg;
        private bool _visible;
        private string _current;
        private RectTransform _anchor;
        private bool _initialized;

        private void Awake()
        {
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

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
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

            if (panelRoot)
            {
                panelRoot.anchorMin = new Vector2(0.5f, 0.5f);
                panelRoot.anchorMax = new Vector2(0.5f, 0.5f);
                panelRoot.pivot = new Vector2(1f, 0f); // bottom-right pivot
            }
        }

        public static InventoryTooltipUI GetOrFind()
        {
            if (Instance != null) return Instance;

            var all = Resources.FindObjectsOfTypeAll<InventoryTooltipUI>();
            if (all != null && all.Length > 0)
            {
                Instance = all[0];
                Instance.InitializeIfNeeded();
            }

            return Instance;
        }

        public static void SetPointerOverInventory(bool over)
        {
            IsPointerOverInventory = over;
        }

        public void Show(string content, RectTransform anchor)
        {
            InitializeIfNeeded();

            if (string.IsNullOrWhiteSpace(content) || anchor == null)
                return;

            _visible = true;
            _current = content;
            _anchor = anchor;

            if (_cg != null)
            {
                _cg.alpha = 1f;
                _cg.interactable = false;
                _cg.blocksRaycasts = false;
            }

            if (!gameObject.activeSelf)
                gameObject.SetActive(true);
            transform.SetAsLastSibling();

            if (text)
                text.text = content;

            RebuildSizeFromText();
            ApplyAnchorPosition();
        }

        public void Hide()
        {
            _visible = false;
            _current = null;
            _anchor = null;

            if (_cg != null)
                _cg.alpha = 0f;

            gameObject.SetActive(false);
        }

        private void HideImmediate()
        {
            _visible = false;
            _current = null;
            _anchor = null;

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

            Vector2 preferred = text.GetPreferredValues(_current ?? "", maxWidth, 0f);

            float w = Mathf.Min(preferred.x, maxWidth);
            float h = preferred.y;

            float panelW = w + padding.x * 2f;
            float panelH = h + padding.y * 2f;

            panelRoot.sizeDelta = new Vector2(panelW, panelH);

            if (backRect)
            {
                backRect.anchorMin = Vector2.zero;
                backRect.anchorMax = Vector2.one;
                backRect.anchoredPosition = Vector2.zero;
                backRect.sizeDelta = Vector2.zero;
            }

            RectTransform tr = text.rectTransform;
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(padding.x, padding.y);
            tr.offsetMax = new Vector2(-padding.x, -padding.y);
            text.textWrappingMode = TextWrappingModes.Normal;
        }

        private void ApplyAnchorPosition()
        {
            if (!_anchor || !panelRoot || !canvasRoot)
                return;

            // Ensure pivot is bottom-right so the tooltip grows up-left from the anchor point.
            panelRoot.pivot = new Vector2(1f, 0f);

            Vector3[] corners = new Vector3[4];
            _anchor.GetWorldCorners(corners);
            Vector3 topLeftWorld = corners[1];

            var parentRect = panelRoot.parent as RectTransform;
            var spaceRect = parentRect ? parentRect : canvasRoot;

            Vector3 localPoint3 = spaceRect.InverseTransformPoint(topLeftWorld);
            Vector2 anchored = new Vector2(localPoint3.x, localPoint3.y);

            if (clampToCanvas)
                anchored = ClampToCanvas(anchored, spaceRect);

            panelRoot.anchoredPosition = anchored;
        }

        private Vector2 ClampToCanvas(Vector2 desiredAnchoredPos, RectTransform spaceRect)
        {
            Rect c = spaceRect.rect;
            Vector2 size = panelRoot.sizeDelta;

            float minX = c.xMin + size.x;
            float maxX = c.xMax;

            float minY = c.yMin;
            float maxY = c.yMax - size.y;

            desiredAnchoredPos.x = Mathf.Clamp(desiredAnchoredPos.x, minX, maxX);
            desiredAnchoredPos.y = Mathf.Clamp(desiredAnchoredPos.y, minY, maxY);

            return desiredAnchoredPos;
        }
    }
}
