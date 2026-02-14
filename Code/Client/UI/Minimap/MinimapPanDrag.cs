using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Riviana.Client
{
    public sealed class MinimapPanDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        MinimapBootstrap _bootstrap;
        RawImage _raw;
        float _maxPanWorld;
        bool _grabAndPull;

        Canvas _canvas;
        Camera _uiCamera;

        bool _dragging;

        public void Init(MinimapBootstrap bootstrap, RawImage raw, float maxPanWorld, bool grabAndPull)
        {
            _bootstrap = bootstrap;
            _raw = raw;
            _maxPanWorld = Mathf.Max(0f, maxPanWorld);
            _grabAndPull = grabAndPull;

            _canvas = _raw != null ? _raw.GetComponentInParent<Canvas>() : null;
            _uiCamera = (_canvas != null && _canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                ? _canvas.worldCamera
                : null;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (_bootstrap == null || _raw == null) return;

            // Only begin if the pointer is actually over the minimap when the drag starts.
            if (!RectTransformUtility.RectangleContainsScreenPoint(_raw.rectTransform, eventData.position, _uiCamera))
                return;

            _dragging = true;
            MinimapBootstrap.IsPointerInteractingWithMinimapUI = true;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_dragging || _bootstrap == null || _raw == null) return;

            // Convert pixel drag into world pan amount.
            float ortho = _bootstrap.MinimapOrthoSize;
            float rectH = _raw.rectTransform.rect.height;
            if (ortho <= 0.0001f || rectH <= 0.0001f) return;

            float worldPerPixel = (2f * ortho) / rectH;

            // eventData.delta is pixels (screen-space)
            Vector2 deltaPx = eventData.delta;

            // Convert to world-space on the minimap plane using camera right/up (flattened to XZ by bootstrap)
            Vector3 right = _bootstrap.MinimapCameraRight; // flattened + normalized
            Vector3 up = _bootstrap.MinimapCameraUp;       // flattened + normalized

            Vector3 deltaWorld = (right * (deltaPx.x * worldPerPixel)) + (up * (deltaPx.y * worldPerPixel));

            // "Grab and pull" usually means the map follows the cursor, i.e. dragging right moves view right
            // Depending on feel, you may want to invert. This matches the common "pull the map" behaviour.
            if (_grabAndPull)
                deltaWorld = -deltaWorld;

            _bootstrap.AddPanWorld(new Vector2(deltaWorld.x, deltaWorld.z), _maxPanWorld);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (!_dragging || _bootstrap == null || _raw == null)
            {
                _dragging = false;
                MinimapBootstrap.IsPointerInteractingWithMinimapUI = false;
                return;
            }

            _dragging = false;
            MinimapBootstrap.IsPointerInteractingWithMinimapUI = false;

            // If released while outside the minimap rect -> snap back immediately.
            bool releasedOverMinimap = RectTransformUtility.RectangleContainsScreenPoint(
                _raw.rectTransform, eventData.position, _uiCamera);

            if (!releasedOverMinimap)
                _bootstrap.ResetPan();
        }
    }
}
