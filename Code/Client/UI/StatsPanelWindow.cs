using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using TMPro;

namespace Riviana.Client.UI
{
    /// Attach this to the root RectTransform of your stats panel.
    /// - Drag by "handle"
    /// - Minimize to hide content (header stays)
    /// - Lock to disable dragging
    /// - Toggle visible with 'C'
    /// Persists position/lock/minimize/visibility in PlayerPrefs.
    public sealed class StatsPanelWindow : MonoBehaviour, IPointerDownHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        [Header("Refs")]
        public RectTransform root;        // default: this transform
        public RectTransform handle;      // header to drag; if null, entire panel drags
        public RectTransform content;     // collapsible area (children with label, etc.)
        public TextMeshProUGUI lockLabel; // optional: shows 🔒/🔓
        public TextMeshProUGUI minLabel;  // optional: shows ⤢/⤡ or −/+

        [Header("Options")]
        public Key toggleKey = Key.C;     // Input System key enum
        public bool locked = false;
        public bool minimized = false;

        // --- internal ---
        RectTransform _canvasRect;
        Vector2 _dragOffset;
        bool _dragValid;

        const string K = "StatsPanel_";

        void Awake()
        {
            if (!root) root = (RectTransform)transform;
            if (!handle) handle = root;
            var canvas = GetComponentInParent<Canvas>();
            if (canvas) _canvasRect = canvas.transform as RectTransform;

            LoadState();
            ApplyMinimized();
            ApplyLockVisual();
        }

        void OnEnable()
        {
            // restore visibility
            bool vis = PlayerPrefs.GetInt(K + "Visible", 1) == 1;
            root.gameObject.SetActive(vis);
        }

        void OnDestroy() => SaveState();

        void Update()
        {
            // Hotkey toggle (Input System)
            if (Keyboard.current != null && Keyboard.current[toggleKey].wasPressedThisFrame)
            {
                ToggleVisible();
            }
        }

        // ---------- UI Buttons ----------
        public void ToggleLock()
        {
            locked = !locked;
            ApplyLockVisual();
            SaveState();
        }

        public void ToggleMinimize()
        {
            minimized = !minimized;
            ApplyMinimized();
            SaveState();
        }

        public void ToggleVisible()
        {
            bool newActive = !root.gameObject.activeSelf;
            root.gameObject.SetActive(newActive);
            PlayerPrefs.SetInt(K + "Visible", newActive ? 1 : 0);
            PlayerPrefs.Save();
        }

        void ApplyMinimized()
        {
            if (content) content.gameObject.SetActive(!minimized);
            if (minLabel) minLabel.text = minimized ? "▢" : "–";
        }

        void ApplyLockVisual()
        {
            if (lockLabel) lockLabel.text = locked ? "🔒" : "🔓";
        }

        // ---------- Dragging ----------
        public void OnPointerDown(PointerEventData e)
        {
            // Only start a drag when pointer is over the handle rect
            _dragValid = RectTransformUtility.RectangleContainsScreenPoint(
                handle ? handle : root, e.position, e.pressEventCamera);
        }

        public void OnBeginDrag(PointerEventData e)
        {
            if (locked || !_dragValid) return;

            // offset inside the panel at the moment drag starts
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                root, e.position, e.pressEventCamera, out _dragOffset);
        }

        public void OnDrag(PointerEventData e)
        {
            if (locked || !_dragValid) return;

            var parent = root.parent as RectTransform;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    parent ? parent : root, e.position, e.pressEventCamera, out var local))
                return;

            var target = local - _dragOffset;
            root.anchoredPosition = ClampToCanvas(target);
        }

        public void OnEndDrag(PointerEventData e)
        {
            if (!_dragValid) return;
            SaveState();
            _dragValid = false;
        }

        Vector2 ClampToCanvas(Vector2 pos)
        {
            if (!_canvasRect) return pos;

            // Keep the panel inside the canvas rect with a small margin
            Vector2 size = root.rect.size;
            float halfW = _canvasRect.rect.width * 0.5f;
            float halfH = _canvasRect.rect.height * 0.5f;

            float margin = 8f;
            float minX = -halfW + margin;
            float maxX = halfW - size.x - margin;
            float minY = -halfH + margin;
            float maxY = halfH - size.y - margin;

            pos.x = Mathf.Clamp(pos.x, minX, maxX);
            pos.y = Mathf.Clamp(pos.y, minY, maxY);
            return pos;
        }

        // ---------- Persist ----------
        void SaveState()
        {
            PlayerPrefs.SetInt(K + "Locked", locked ? 1 : 0);
            PlayerPrefs.SetInt(K + "Min", minimized ? 1 : 0);
            PlayerPrefs.SetFloat(K + "X", root.anchoredPosition.x);
            PlayerPrefs.SetFloat(K + "Y", root.anchoredPosition.y);
            PlayerPrefs.Save();
        }

        void LoadState()
        {
            locked = PlayerPrefs.GetInt(K + "Locked", locked ? 1 : 0) == 1;
            minimized = PlayerPrefs.GetInt(K + "Min", minimized ? 1 : 0) == 1;

            float x = PlayerPrefs.GetFloat(K + "X", root.anchoredPosition.x);
            float y = PlayerPrefs.GetFloat(K + "Y", root.anchoredPosition.y);
            root.anchoredPosition = new Vector2(x, y);
        }
    }
}
