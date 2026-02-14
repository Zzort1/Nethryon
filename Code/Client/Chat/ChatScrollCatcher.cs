using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Riviana.Client.Chat
{
    public sealed class ChatScrollCatcher : MonoBehaviour, IScrollHandler, IPointerEnterHandler, IPointerExitHandler
    {
        [Header("Base Scroll")]
        [SerializeField] private float scrollSensitivity = 0.04f; // baseline step per notch (0..1)

        [Header("Acceleration")]
        [SerializeField] private float accelMaxMultiplier = 10f;   // cap
        [SerializeField] private float accelRampPerSecond = 6f;    // how quickly it ramps while scrolling
        [SerializeField] private float accelDecayPerSecond = 12f;  // how quickly it decays when user stops
        [SerializeField] private float accelResetAfterSeconds = 0.25f; // inactivity window -> reset baseline

        private Scrollbar _scrollbar;
        private bool _hovering;
        private static int _hoverCount;

        public static bool IsPointerOverChatScroll => _hoverCount > 0;

        // Acceleration state
        private float _accel = 1f;
        private float _lastScrollTime = -999f;

        public void Initialize(Scrollbar scrollbar)
        {
            _scrollbar = scrollbar;
        }

        public void OnScroll(PointerEventData eventData)
        {
            if (_scrollbar == null) return;

            float raw = eventData.scrollDelta.y;
            if (Mathf.Abs(raw) < 0.001f) return;

            float now = Time.unscaledTime;

            // If there was a pause, reset acceleration.
            if (now - _lastScrollTime > accelResetAfterSeconds)
                _accel = 1f;

            _lastScrollTime = now;

            // Ramp up acceleration.
            _accel = Mathf.Min(accelMaxMultiplier, _accel + accelRampPerSecond * Time.unscaledDeltaTime);

            float step = -scrollSensitivity * Mathf.Sign(raw) * _accel;
            _scrollbar.value = Mathf.Clamp01(_scrollbar.value + step);
        }

        private void Update()
        {
            if (_scrollbar == null) return;

            // Decay acceleration when not actively scrolling (smoothly returns to 1).
            float now = Time.unscaledTime;
            if (now - _lastScrollTime > 0.02f && _accel > 1f)
            {
                _accel = Mathf.Max(1f, _accel - accelDecayPerSecond * Time.unscaledDeltaTime);
            }
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (_hovering) return;
            _hovering = true;
            _hoverCount++;
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (!_hovering) return;
            _hovering = false;
            _hoverCount = Mathf.Max(0, _hoverCount - 1);

            // Optional: reset accel when leaving the chat area
            _accel = 1f;
        }

        private void OnDisable()
        {
            if (!_hovering) return;
            _hovering = false;
            _hoverCount = Mathf.Max(0, _hoverCount - 1);
            _accel = 1f;
        }
    }
}
