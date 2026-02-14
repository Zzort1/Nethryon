using UnityEngine;
using UnityEngine.InputSystem;
using Cinemachine;
using Riviana.Client; // <-- to read MinimapBootstrap.IsPointerOverMinimap
using Riviana.Client.Chat; // to read the chat window and not zoom when scrolling chat history.

[DisallowMultipleComponent]
public sealed class CM_ZoomLerped_CM2 : MonoBehaviour
{
    [Header("Distance Limits")]
    public float minDistance = 1.5f;
    public float maxDistance = 12f;

    [Header("Feel")]
    [Tooltip("How much distance to change per wheel tick (scaled by dt).")]
    public float scrollSensitivity = 8f;
    [Tooltip("Seconds to smooth toward the target distance.")]
    public float zoomSmoothTime = 0.12f;
    public bool invertScroll = false;
    public bool useUnscaledTime = true;

    CinemachineVirtualCamera _vcam;
    CinemachineFramingTransposer _framing;   // preferred
    CinemachineTransposer _transposer;       // fallback

    float _targetDistance;
    float _currentDistance;
    float _vel; // SmoothDamp velocity

    void Awake()
    {
        _vcam = GetComponent<CinemachineVirtualCamera>();
        if (!_vcam) { enabled = false; return; }

        _framing = _vcam.GetCinemachineComponent<CinemachineFramingTransposer>();
        if (_framing != null)
        {
            _currentDistance = _targetDistance = Mathf.Clamp(_framing.m_CameraDistance, minDistance, maxDistance);
            return;
        }

        _transposer = _vcam.GetCinemachineComponent<CinemachineTransposer>();
        if (_transposer != null)
        {
            float d = Mathf.Clamp(-_transposer.m_FollowOffset.z, minDistance, maxDistance);
            _currentDistance = _targetDistance = d;
            return;
        }

        Debug.LogWarning("[CM_ZoomLerped_CM2] No Framing Transposer or Transposer body found on this vcam.");
        enabled = false;
    }

    void Update()
    {
        if (Mouse.current == null) return;

        // If the pointer is over the minimap, do NOT zoom the gameplay camera.
        bool blockWheelForGameplayZoom = MinimapBootstrap.IsPointerOverMinimap || ChatScrollCatcher.IsPointerOverChatScroll;

        if (!blockWheelForGameplayZoom)
        {
            float wheel = Mouse.current.scroll.ReadValue().y;
            if (!Mathf.Approximately(wheel, 0f))
            {
                float dt = useUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;
                float signed = invertScroll ? -wheel : wheel;
                _targetDistance = Mathf.Clamp(_targetDistance - signed * scrollSensitivity * dt, minDistance, maxDistance);
            }
        }

        // Smooth toward the target every frame
        {
            float dt = useUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;
            _currentDistance = Mathf.SmoothDamp(_currentDistance, _targetDistance, ref _vel, zoomSmoothTime, Mathf.Infinity, dt);
        }

        // Apply to body (prefer Framing)
        if (_framing != null)
        {
            _framing.m_CameraDistance = _currentDistance;
        }
        else if (_transposer != null)
        {
            var off = _transposer.m_FollowOffset;
            off.z = -_currentDistance;     // assume camera sits behind target on -Z
            _transposer.m_FollowOffset = off;
        }
    }
}
