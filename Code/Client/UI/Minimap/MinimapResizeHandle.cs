using UnityEngine;
using UnityEngine.EventSystems;

namespace Riviana.Client
{
    public sealed class MinimapResizeHandle : MonoBehaviour,
        IPointerDownHandler, IDragHandler, IPointerUpHandler, IEndDragHandler
    {
        [Header("Target")]
        [SerializeField] private RectTransform targetRoot;

        [Header("Scale Limits")]
        [SerializeField] private float minScale = 0.5f;
        [SerializeField] private float maxScale = 2.5f;

        [Header("Feel")]
        [Tooltip("How much scale changes per pixel of drag (typical 0.002 - 0.01).")]
        [SerializeField] private float scalePerPixel = 0.004f;

        [Tooltip("If true, dragging down-left (outwards for a bottom-left handle) increases size.")]
        [SerializeField] private bool bottomLeftHandle = true;

        Vector2 _startPointer;
        float _startScale;

        public void Init(RectTransform root, float min, float max, float perPixel, bool isBottomLeft = true)
        {
            targetRoot = root;
            minScale = min;
            maxScale = max;
            scalePerPixel = perPixel;
            bottomLeftHandle = isBottomLeft;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (!targetRoot) return;

            // IMPORTANT: gate gameplay input (orbit camera, etc.)
            MinimapBootstrap.IsPointerInteractingWithMinimapUI = true;

            _startPointer = eventData.position;
            _startScale = targetRoot.localScale.x; // uniform
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!targetRoot) return;

            Vector2 delta = eventData.position - _startPointer;
            float drag = (delta.x + delta.y) * 0.5f;

            if (bottomLeftHandle)
                drag = -drag;

            float newScale = Mathf.Clamp(_startScale + drag * scalePerPixel, minScale, maxScale);
            targetRoot.localScale = new Vector3(newScale, newScale, 1f);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            MinimapBootstrap.IsPointerInteractingWithMinimapUI = false;
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            MinimapBootstrap.IsPointerInteractingWithMinimapUI = false;
        }

        void OnDisable()
        {
            // Safety: if disabled mid-drag, release the gate.
            MinimapBootstrap.IsPointerInteractingWithMinimapUI = false;
        }
    }
}
