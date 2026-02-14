using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Riviana.Client.Chat
{
    public sealed class ChatStatusAnchor : MonoBehaviour
    {
        [Header("Layout")]
        [SerializeField] private Vector3 worldOffset = new Vector3(0f, 0.2f, 0f);
        [SerializeField] private float worldScale = 0.01f;
        [SerializeField] private Vector2 iconSize = new Vector2(90f, 90f);
        [SerializeField] private Vector2 textOffset = new Vector2(0f, -80f);
        [SerializeField] private float iconStackSpacing = 55f;

        [Header("Text")]
        [SerializeField] private Color textColor = Color.white;
        [SerializeField] private TMP_FontAsset font;
        [SerializeField] private float textFontSize = 34f;

        private Canvas _canvas;
        private RectTransform _rootRect;
        private Image _awayIcon;
        private RectTransform _awayIconRect;
        private Image _dndIcon;
        private RectTransform _dndIconRect;
        private TextMeshProUGUI _text;
        private RectTransform _textRect;
        private Camera _cam;
        private Transform _targetRoot;
        private Renderer[] _renderers;

        private long _endUtcSeconds;
        private bool _showText;
        private float _nextTickTime;

        public void SetTargetRoot(Transform targetRoot)
        {
            _targetRoot = targetRoot;
            _renderers = _targetRoot != null
                ? _targetRoot.GetComponentsInChildren<Renderer>(true)
                : null;
        }

        public void ShowStatuses(Sprite awayIcon, bool showText, long endUtcSeconds, Sprite dndIcon)
        {
            EnsureAnchor();

            _awayIcon.sprite = awayIcon;
            _awayIcon.enabled = awayIcon != null;
            _dndIcon.sprite = dndIcon;
            _dndIcon.enabled = dndIcon != null;

            _showText = showText;
            _endUtcSeconds = endUtcSeconds;

            UpdateText(force: true);
            UpdateLayout();

            if (_canvas != null)
                _canvas.gameObject.SetActive(true);
        }

        public void ClearStatus()
        {
            _endUtcSeconds = 0;
            _showText = false;
            if (_canvas != null)
                _canvas.gameObject.SetActive(false);
        }

        private void LateUpdate()
        {
            if (_canvas == null || !_canvas.gameObject.activeSelf) return;
            if (_cam == null) _cam = Camera.main;
            if (_cam == null) return;

            _canvas.transform.position = GetAnchorWorldPosition();
            _canvas.transform.forward = _cam.transform.forward;
        }

        private void Update()
        {
            if (_canvas == null || !_canvas.gameObject.activeSelf) return;
            if (!_showText || _text == null) return;

            if (_endUtcSeconds > 0 && Time.unscaledTime >= _nextTickTime)
                UpdateText(force: false);
        }

        private void UpdateText(bool force)
        {
            if (_text == null) return;

            if (!_showText)
            {
                _text.gameObject.SetActive(false);
                return;
            }

            _text.gameObject.SetActive(true);

            if (_endUtcSeconds > 0)
            {
                long remaining = _endUtcSeconds - DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                if (remaining < 0) remaining = 0;
                _text.text = FormatCountdown(remaining);
                _nextTickTime = Time.unscaledTime + 0.9f;
                return;
            }
            if (force)
                _text.text = string.Empty;
        }

        private static string FormatCountdown(long remainingSeconds)
        {
            long minutes = remainingSeconds / 60;
            long seconds = remainingSeconds % 60;
            return $"{minutes}:{seconds:00}";
        }

        private void EnsureAnchor()
        {
            if (_canvas != null) return;

            var root = new GameObject("ChatStatus");
            root.transform.SetParent(transform, false);
            root.transform.localPosition = Vector3.zero;
            root.transform.localScale = Vector3.one * worldScale;

            _canvas = root.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            root.AddComponent<CanvasScaler>();
            root.AddComponent<GraphicRaycaster>();

            _rootRect = root.GetComponent<RectTransform>();
            _rootRect.sizeDelta = new Vector2(220f, 120f);

            var iconObj = new GameObject("AwayIcon");
            iconObj.transform.SetParent(root.transform, false);
            _awayIconRect = iconObj.AddComponent<RectTransform>();
            _awayIconRect.anchorMin = new Vector2(0.5f, 0.5f);
            _awayIconRect.anchorMax = new Vector2(0.5f, 0.5f);
            _awayIconRect.pivot = new Vector2(0.5f, 0.5f);
            _awayIconRect.sizeDelta = iconSize;
            _awayIconRect.anchoredPosition = Vector2.zero;

            _awayIcon = iconObj.AddComponent<Image>();
            _awayIcon.preserveAspect = true;

            var dndObj = new GameObject("DndIcon");
            dndObj.transform.SetParent(root.transform, false);
            _dndIconRect = dndObj.AddComponent<RectTransform>();
            _dndIconRect.anchorMin = new Vector2(0.5f, 0.5f);
            _dndIconRect.anchorMax = new Vector2(0.5f, 0.5f);
            _dndIconRect.pivot = new Vector2(0.5f, 0.5f);
            _dndIconRect.sizeDelta = iconSize;
            _dndIconRect.anchoredPosition = Vector2.zero;

            _dndIcon = dndObj.AddComponent<Image>();
            _dndIcon.preserveAspect = true;

            var textObj = new GameObject("StatusText");
            textObj.transform.SetParent(root.transform, false);
            _textRect = textObj.AddComponent<RectTransform>();
            _textRect.anchorMin = new Vector2(0.5f, 0.5f);
            _textRect.anchorMax = new Vector2(0.5f, 0.5f);
            _textRect.pivot = new Vector2(0.5f, 0.5f);
            _textRect.anchoredPosition = textOffset;

            _text = textObj.AddComponent<TextMeshProUGUI>();
            _text.alignment = TextAlignmentOptions.Center;
            _text.fontSize = textFontSize;
            _text.color = textColor;
            _text.richText = false;
            if (font != null) _text.font = font;

            root.SetActive(false);
        }

        private void UpdateLayout()
        {
            bool awayActive = _awayIcon != null && _awayIcon.enabled;
            bool dndActive = _dndIcon != null && _dndIcon.enabled;

            if (_awayIconRect == null || _dndIconRect == null || _textRect == null)
                return;

            if (awayActive && dndActive)
            {
                _dndIconRect.anchoredPosition = new Vector2(0f, iconStackSpacing * 0.5f);
                _awayIconRect.anchoredPosition = new Vector2(0f, -iconStackSpacing * 0.5f);
            }
            else if (awayActive)
            {
                _awayIconRect.anchoredPosition = Vector2.zero;
                _dndIconRect.anchoredPosition = Vector2.zero;
            }
            else if (dndActive)
            {
                _dndIconRect.anchoredPosition = Vector2.zero;
                _awayIconRect.anchoredPosition = Vector2.zero;
            }
            else
            {
                return;
            }

            _textRect.anchoredPosition = textOffset + (awayActive && dndActive
                ? new Vector2(0f, -iconStackSpacing * 0.5f)
                : Vector2.zero);
        }

        private Vector3 GetAnchorWorldPosition()
        {
            if (_targetRoot == null)
                _targetRoot = transform;

            if (_renderers == null || _renderers.Length == 0)
                _renderers = _targetRoot.GetComponentsInChildren<Renderer>(true);

            float topY = _targetRoot.position.y;
            bool hasBounds = false;

            if (_renderers != null)
            {
                for (int i = 0; i < _renderers.Length; i++)
                {
                    var renderer = _renderers[i];
                    if (renderer == null) continue;
                    var bounds = renderer.bounds;
                    if (!hasBounds || bounds.max.y > topY)
                    {
                        topY = bounds.max.y;
                        hasBounds = true;
                    }
                }
            }

            Vector3 basePos = hasBounds
                ? new Vector3(_targetRoot.position.x, topY, _targetRoot.position.z)
                : _targetRoot.position;

            return basePos + worldOffset;
        }
    }
}
