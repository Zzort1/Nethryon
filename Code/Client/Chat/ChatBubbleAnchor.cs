using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Riviana.Client.Chat
{
    public sealed class ChatBubbleAnchor : MonoBehaviour
    {
        [Header("Layout")]
        [SerializeField] private Vector3 worldOffset = new Vector3(0f, 2.2f, 0f);
        [SerializeField] private float worldScale = 0.01f;

        [Tooltip("Maximum width of the bubble body (before wrapping).")]
        [SerializeField] private float maxBodyWidth = 300f;

        [Tooltip("Padding inside the bubble body around the text.")]
        [SerializeField] private Vector2 padding = new Vector2(18f, 12f);

        [Header("Tail")]
        [SerializeField] private bool showTail = true;
        [SerializeField] private Vector2 tailSize = new Vector2(26f, 16f);
        [SerializeField] private float tailOverlap = 2f; // how much tail overlaps into body
        [SerializeField] private float tailYOffset = 0f;  // additional vertical offset (fine-tune)

        [Header("Visuals")]
        [SerializeField] private Color backgroundColor = new Color(0f, 0f, 0f, 0.75f);
        [SerializeField] private Color textColor = Color.white;
        [SerializeField] private TMP_FontAsset font;

        [Header("Timing")]
        [SerializeField] private float baseVisibleSeconds = 3.5f;
        [SerializeField] private float extraSecondsPerCharacter = 0.04f;

        private Canvas _canvas;
        private RectTransform _rootRect;

        private Image _background;
        private RectTransform _backgroundRect;

        private TextMeshProUGUI _text;
        private RectTransform _textRect;

        private Image _tail;
        private RectTransform _tailRect;

        private Coroutine _hideRoutine;
        private Camera _cam;

        private static Sprite _triangleSprite;

        public void ShowMessage(string message, Color? overrideTextColor = null)
        {
            EnsureBubble();
            if (_text == null) return;

            _text.text = message ?? string.Empty;
            _text.color = overrideTextColor ?? textColor;
            _text.richText = false;

            // Force TMP to calculate geometry/layout so preferred values are correct
            _text.ForceMeshUpdate();

            // Measure preferred size with wrapping at maxBodyWidth
            // TMP returns size in its local units (same coordinate space as the RectTransform)
            Vector2 preferred = _text.GetPreferredValues(_text.text, maxBodyWidth - (padding.x * 2f), 0f);

            float bodyWidth = Mathf.Clamp(preferred.x + (padding.x * 2f), 80f, maxBodyWidth);
            float bodyHeight = Mathf.Max(preferred.y + (padding.y * 2f), 40f);

            if (_rootRect != null)
                _rootRect.sizeDelta = new Vector2(bodyWidth, bodyHeight);

            // Ensure background stretches to fill body
            if (_backgroundRect != null)
            {
                _backgroundRect.anchorMin = Vector2.zero;
                _backgroundRect.anchorMax = Vector2.one;
                _backgroundRect.offsetMin = Vector2.zero;
                _backgroundRect.offsetMax = Vector2.zero;
            }

            // Text padding via offsets
            if (_textRect != null)
            {
                _textRect.anchorMin = Vector2.zero;
                _textRect.anchorMax = Vector2.one;
                _textRect.offsetMin = new Vector2(padding.x, padding.y);
                _textRect.offsetMax = new Vector2(-padding.x, -padding.y);
            }

            // Tail positioning (below bubble, centered)
            if (_tailRect != null)
            {
                _tail.gameObject.SetActive(showTail);

                // position tail so it "touches" the bottom edge
                float y = -(tailSize.y * 0.5f) + tailOverlap + tailYOffset;
                _tailRect.sizeDelta = tailSize;
                _tailRect.anchoredPosition = new Vector2(0f, y);

                // Keep tail color synced
                _tail.color = backgroundColor;
            }

            // Background + text color sync
            if (_background != null) _background.color = backgroundColor;

            _canvas.gameObject.SetActive(true);

            if (_hideRoutine != null)
                StopCoroutine(_hideRoutine);

            float duration = baseVisibleSeconds + (_text.text.Length * extraSecondsPerCharacter);
            _hideRoutine = StartCoroutine(HideAfter(duration));
        }

        private void LateUpdate()
        {
            if (_canvas == null || !_canvas.gameObject.activeSelf) return;
            if (_cam == null) _cam = Camera.main;
            if (_cam == null) return;

            _canvas.transform.position = transform.position + worldOffset;

            // Billboard towards camera (no roll)
            Vector3 fwd = _cam.transform.forward;
            _canvas.transform.forward = fwd;
        }

        private void EnsureBubble()
        {
            if (_canvas != null) return;

            var root = new GameObject("ChatBubble");
            root.transform.SetParent(transform, false);
            root.transform.localPosition = worldOffset;
            root.transform.localScale = Vector3.one * worldScale;

            _canvas = root.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            root.AddComponent<CanvasScaler>();
            root.AddComponent<GraphicRaycaster>();

            _rootRect = root.GetComponent<RectTransform>();
            _rootRect.sizeDelta = new Vector2(240f, 80f);

            // Background
            var bgObj = new GameObject("Background");
            bgObj.transform.SetParent(root.transform, false);
            _backgroundRect = bgObj.AddComponent<RectTransform>();
            _backgroundRect.anchorMin = Vector2.zero;
            _backgroundRect.anchorMax = Vector2.one;
            _backgroundRect.offsetMin = Vector2.zero;
            _backgroundRect.offsetMax = Vector2.zero;

            _background = bgObj.AddComponent<Image>();
            _background.color = backgroundColor;

            // Tail (triangle)
            var tailObj = new GameObject("Tail");
            tailObj.transform.SetParent(root.transform, false);
            _tailRect = tailObj.AddComponent<RectTransform>();
            _tailRect.anchorMin = new Vector2(0.5f, 0f);
            _tailRect.anchorMax = new Vector2(0.5f, 0f);
            _tailRect.pivot = new Vector2(0.5f, 0.5f);
            _tailRect.sizeDelta = tailSize;
            _tailRect.anchoredPosition = new Vector2(0f, -(tailSize.y * 0.5f) + tailOverlap + tailYOffset);

            _tail = tailObj.AddComponent<Image>();
            _tail.sprite = GetTriangleSprite();
            _tail.type = Image.Type.Simple;
            _tail.preserveAspect = true;
            _tail.color = backgroundColor;
            _tail.gameObject.SetActive(showTail);

            // Text
            var textObj = new GameObject("Text");
            textObj.transform.SetParent(root.transform, false);
            _textRect = textObj.AddComponent<RectTransform>();
            _textRect.anchorMin = Vector2.zero;
            _textRect.anchorMax = Vector2.one;
            _textRect.offsetMin = new Vector2(padding.x, padding.y);
            _textRect.offsetMax = new Vector2(-padding.x, -padding.y);

            _text = textObj.AddComponent<TextMeshProUGUI>();
            _text.alignment = TextAlignmentOptions.Center;
            _text.fontSize = 28f;
            _text.textWrappingMode = TextWrappingModes.Normal;
            _text.color = textColor;
            _text.richText = false;
            if (font != null) _text.font = font;

            root.SetActive(false);
        }

        private static Sprite GetTriangleSprite()
        {
            if (_triangleSprite != null) return _triangleSprite;

            // Simple filled downward triangle in a square texture (white, alpha on)
            const int w = 64;
            const int h = 64;

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            var clear = new Color(1f, 1f, 1f, 0f);
            var fill = new Color(1f, 1f, 1f, 1f);

            // Triangle points: top-left, top-right, bottom-center (downward triangle)
            Vector2 a = new Vector2(0f, h - 1f);
            Vector2 b = new Vector2(w - 1f, h - 1f);
            Vector2 c = new Vector2((w - 1f) * 0.5f, 0f);

            // Fill by scanline using barycentric technique
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    Vector2 p = new Vector2(x, y);
                    bool inside = PointInTriangle(p, a, b, c);
                    tex.SetPixel(x, y, inside ? fill : clear);
                }
            }

            tex.Apply(false, true);

            _triangleSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
            return _triangleSprite;
        }

        private static bool PointInTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            // Sign of areas method
            float d1 = Sign(p, a, b);
            float d2 = Sign(p, b, c);
            float d3 = Sign(p, c, a);

            bool hasNeg = (d1 < 0f) || (d2 < 0f) || (d3 < 0f);
            bool hasPos = (d1 > 0f) || (d2 > 0f) || (d3 > 0f);

            return !(hasNeg && hasPos);
        }

        private static float Sign(Vector2 p1, Vector2 p2, Vector2 p3)
        {
            return (p1.x - p3.x) * (p2.y - p3.y) - (p2.x - p3.x) * (p1.y - p3.y);
        }

        private IEnumerator HideAfter(float seconds)
        {
            yield return new WaitForSeconds(seconds);
            if (_canvas != null)
                _canvas.gameObject.SetActive(false);
        }
    }
}
