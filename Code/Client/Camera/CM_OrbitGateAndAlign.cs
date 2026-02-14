using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.EventSystems;
using Unity.Netcode;
using UnityEngine.Animations.Rigging;

#if CINEMACHINE_2_9_OR_NEWER
using Cinemachine;
#endif

using Riviana.Input;
using Riviana.Client; // PlayerControlGate namespace (adjust if different)
using Riviana.Client.Chat;
using Riviana.Client.UI;

[DisallowMultipleComponent]
public sealed class CM_OrbitGateAndAlign : NetworkBehaviour
{
    [Header("References")]
    [Tooltip("Player ROOT transform (usually the Rigidbody root) that should rotate while aiming.")]
    public Transform player;

    [Tooltip("Optional: Visual/Animator transform to snap instantly in LateUpdate (child of player). If null, no visual-only snap is applied.")]
    public Transform playerVisual;

    [Header("Control Gate (Option A)")]
    [Tooltip("If set, this script will refuse to rotate the player while Dead/Ghost.")]
    [SerializeField] private PlayerControlGate controlGate;

    [Header("Head Aim Rig (Animation Rigging)")]
    [Tooltip("Drag your Rig (e.g. 'Rig 1') here.")]
    public Rig headAimRig;

    [Header("Head Aim Source (proxy)")]
    [SerializeField] private Transform headAimSource; // assign your HeadAimSource GO here

    [Tooltip("How quickly the head rig blends on/off (higher = snappier).")]
    [Min(0f)] public float headRigBlendSharpness = 18f;

    [Header("Head Aim Persistence")]
    [Tooltip("If true: when you release RMB, the head stays aimed at the last aim direction (aim source freezes).")]
    public bool persistHeadAimAfterRelease = true;

    [Header("Behavior")]
    public bool lockCursorWhileRotating = true;
    public bool useRigidbodyRotation = true;
    public bool treatBothAsAim = true;

    [Tooltip("If true and playerVisual is set, the visual snaps in LateUpdate for zero perceived latency.")]
    public bool zeroLatencyVisualSnap = true;

    [Header("Rotation")]
    [Tooltip("How quickly the player rotates to match aim direction (higher = snappier).")]
    [Min(0f)] public float aimTurnSharpness = 25f;

    [Header("Cursor Lock Rules")]
    public bool onlyRightClickLocks = true;
    [Min(0f)] public float holdToLockSeconds = 0.12f;
    [Min(0f)] public float moveToLockPixels = 6f;
    public bool blockLockOverUI = true;

    private PlayerInputActions _inputs;

#if CINEMACHINE_2_9_OR_NEWER
    private CinemachineInputProvider _provider;
#endif
    private Behaviour _inputDriver;
    private Rigidbody _rb;

    // rotation state
    private Quaternion _targetRot;
    private Quaternion _smoothedRot;
    private bool _applyAlign;

    // cursor/lock state
    private bool _pendingLock;
    private bool _lockedByUs;
    private Vector2 _pressPos;
    private bool _uiDragHeld;

    // head rig gating
    private float _headRigWeight;
    private float _headRigTarget;

    // --- NEW: we’ve captured at least one valid aim snapshot (headAimSource frozen when not aiming) ---
    private bool _hasAimSnapshot;

    private const float kMinSq = 1e-6f;

    void Awake()
    {
#if CINEMACHINE_2_9_OR_NEWER
        _provider = GetComponent<CinemachineInputProvider>();
        _inputDriver = _provider;
#else
        _inputDriver = (Behaviour)GetComponent("CinemachineInputAxisController")
                     ?? (Behaviour)GetComponent("CinemachineInputProvider")
                     ?? (Behaviour)GetComponent("InputAxisController");
#endif
        if (player) _rb = player.GetComponent<Rigidbody>();

        if (!controlGate)
            controlGate = GetComponentInParent<PlayerControlGate>();

        // If not assigned, try find a child Animator as "visual"
        if (playerVisual == null && player != null)
        {
            var anim = player.GetComponentInChildren<Animator>();
            if (anim) playerVisual = anim.transform;
        }
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();

        ConfigureOwnershipState();
    }

    void OnEnable()
    {
        if (!IsSpawned)
            return;

        ConfigureOwnershipState();
    }

    void OnDisable()
    {
        if (_inputs != null) _inputs.Player.Disable();
        SetInputEnabled(false);
        UnlockCursorIfNeeded();
        _applyAlign = false;

        _hasAimSnapshot = false;

        ApplyHeadRigWeightImmediate(0f);
    }

    private void ConfigureOwnershipState()
    {
        if (!IsOwner || !IsClient)
        {
            if (_inputs != null) _inputs.Player.Disable();
            SetInputEnabled(false);
            UnlockCursorIfNeeded();
            _applyAlign = false;

            _hasAimSnapshot = false;

            _headRigTarget = 0f;
            ApplyHeadRigWeightImmediate(0f);
            return;
        }

        _inputs = Riviana.Client.Input.InputService.I.Actions;
        _inputs.Player.Enable();
        UnlockCursorIfNeeded();

        if (player != null)
        {
            _smoothedRot = player.rotation;
            _targetRot = player.rotation;
        }

        _hasAimSnapshot = false;

        // Start with head rig OFF
        _headRigWeight = (headAimRig != null) ? headAimRig.weight : 0f;
        _headRigTarget = 0f;
        ApplyHeadRigWeightImmediate(0f);
    }

    private bool TryInitializeInputs()
    {
        if (_inputs != null) return true;

        var service = Riviana.Client.Input.InputService.I;
        if (service == null) return false;

        _inputs = service.Actions;
        return _inputs != null;
    }

    void Update()
    {
        if (!IsOwner) return;
        if (!TryInitializeInputs()) return;

        // --- HARD BLOCK: if interacting with minimap/chat UI, do not orbit/lock/align ---
        // IMPORTANT: do NOT force head rig off just because UI is involved; we only stop camera input/lock/align.
        if (IsMinimapBlockingGameplayPointer())
        {
            SetInputEnabled(false);
            _pendingLock = false;
            UnlockCursorIfNeeded();
            _applyAlign = false;

            // Do NOT reset _hasAimSnapshot and do NOT force _headRigTarget = 0 here.
            // This prevents the "snap to idle" when merely crossing UI.
            SmoothHeadRigWeight(Time.deltaTime);
            return;
        }

        bool lmb = _inputs.Player.CameraOrbit.IsPressed();
        bool rmb = _inputs.Player.CameraAim.IsPressed();
        bool both = lmb && rmb;

        bool lmbDown = _inputs.Player.CameraOrbit.WasPressedThisFrame();
        bool rmbDown = _inputs.Player.CameraAim.WasPressedThisFrame();

        bool pointerOverUI = IsPointerOverUI();

        bool anyHeld = (lmb || rmb);
        bool anyDown = lmbDown || rmbDown;

        if (anyDown && pointerOverUI)
            _uiDragHeld = true;
        if (!anyHeld)
            _uiDragHeld = false;

        // UI hover should block orbit/lock + body align, but should NOT kill head-aim persistence.
        bool overUI = blockLockOverUI && (pointerOverUI || _uiDragHeld || InventoryTooltipUI.IsPointerOverInventory);

        bool rotating = anyHeld && !overUI;

        // Cinemachine input enabled while rotating
        SetInputEnabled(rotating);

        // Decide if we are allowed to rotate/align the PLAYER body this frame
        bool canRotateBody = true;
        if (controlGate != null)
            canRotateBody = (controlGate.NetMode.Value != PlayerControlGate.Mode.Dead);

        // --- Cursor lock state machine ---
        if (!lockCursorWhileRotating || overUI || !anyHeld)
        {
            _pendingLock = false;
            UnlockCursorIfNeeded();
        }
        else
        {
            if (anyDown)
            {
                _pendingLock = true;
                if (Mouse.current != null)
                    _pressPos = Mouse.current.position.ReadValue();
            }

            if (_lockedByUs)
            {
                _pendingLock = false;
            }
            else if (_pendingLock)
            {
                bool movedEnough = false;
                if (Mouse.current != null)
                {
                    Vector2 delta = Mouse.current.position.ReadValue() - _pressPos;
                    float threshold = Mathf.Max(0f, moveToLockPixels);
                    movedEnough = delta.sqrMagnitude >= threshold * threshold;
                }

                if (movedEnough)
                {
                    LockCursor();
                    _pendingLock = false;
                }
            }
        }

        // --- Player align (ONLY when Alive) ---
        bool alignWanted = rmb || (treatBothAsAim && both);
        bool alignActive = canRotateBody && alignWanted && !overUI;

        // --- FIX: Head aim should persist even if the cursor is hovering UI ---
        // We only require: Alive + either actively aiming OR we have a snapshot and persistence enabled.
        // Removing "!overUI" prevents the rig weight from lerping to 0 on UI hover.
        bool headRigWanted =
            canRotateBody &&
            (alignActive || (persistHeadAimAfterRelease && _hasAimSnapshot));

        _headRigTarget = headRigWanted ? 1f : 0f;

        if (alignActive && player != null)
        {
            var cam = Camera.main;
            if (cam)
            {
                Vector3 fwd = cam.transform.forward;
                fwd.y = 0f;

                if (fwd.sqrMagnitude > kMinSq)
                {
                    _targetRot = Quaternion.LookRotation(fwd.normalized, Vector3.up);
                    _applyAlign = true;
                }
                else _applyAlign = false;
            }
            else _applyAlign = false;
        }
        else
        {
            _applyAlign = false;
        }

        // Smooth body rotation target only if applying align
        if (_applyAlign && player != null)
        {
            float dt = Time.deltaTime;
            float t = 1f - Mathf.Exp(-aimTurnSharpness * dt);
            _smoothedRot = Quaternion.Slerp(_smoothedRot, _targetRot, t);
        }
        else if (player != null)
        {
            _smoothedRot = player.rotation;
        }

        // Smooth head rig weight
        SmoothHeadRigWeight(Time.deltaTime);
    }


    void LateUpdate()
    {
        if (!IsOwner) return;
        if (!TryInitializeInputs()) return;

        if (IsMinimapBlockingGameplayPointer()) return;

        if (_applyAlign && zeroLatencyVisualSnap && playerVisual != null)
            playerVisual.rotation = _smoothedRot;

        if (headAimSource == null) return;

        // Only update headAimSource while align is active (Alive + RMB / both)
        bool lmb = _inputs.Player.CameraOrbit.IsPressed();
        bool rmb = _inputs.Player.CameraAim.IsPressed();
        bool both = lmb && rmb;

        bool canRotateBody = true;
        if (controlGate != null)
        {
            // Only lock body-rotation while DEAD.
            canRotateBody = (controlGate.NetMode.Value != PlayerControlGate.Mode.Dead);
        }

        bool alignWanted = rmb || (treatBothAsAim && both);
        bool alignActive = canRotateBody && alignWanted;

        if (!alignActive) return;

        var cam = Camera.main;
        if (!cam) return;

        headAimSource.position = cam.transform.position;
        headAimSource.rotation = cam.transform.rotation;

        // --- NEW: we now have a valid snapshot to hold after release ---
        _hasAimSnapshot = true;
    }

    void FixedUpdate()
    {
        if (!IsOwner) return;
        if (!_applyAlign || player == null) return;

        // Root rotation ONLY while Alive-align is active
        if (useRigidbodyRotation && _rb != null && !_rb.isKinematic)
            _rb.MoveRotation(_smoothedRot);
        else
            player.rotation = _smoothedRot;
    }

    private void SmoothHeadRigWeight(float dt)
    {
        if (headAimRig == null) return;

        float t = 1f - Mathf.Exp(-headRigBlendSharpness * dt);
        _headRigWeight = Mathf.Lerp(_headRigWeight, _headRigTarget, t);
        headAimRig.weight = _headRigWeight;
    }

    private void ApplyHeadRigWeightImmediate(float w)
    {
        if (headAimRig == null) return;
        _headRigWeight = w;
        _headRigTarget = w;
        headAimRig.weight = w;
    }

    private void SetInputEnabled(bool on)
    {
        if (_inputDriver != null)
            _inputDriver.enabled = on;
    }

    private void LockCursor()
    {
        if (_lockedByUs) return;
        if (Mouse.current != null)
            _pressPos = Mouse.current.position.ReadValue();
        Cursor.lockState = CursorLockMode.Confined;
        Cursor.visible = false;
        _lockedByUs = true;
    }

    private void UnlockCursorIfNeeded()
    {
        if (!_lockedByUs) return;

        if (Mouse.current != null)
            Mouse.current.WarpCursorPosition(_pressPos);
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        _lockedByUs = false;
    }

    private static bool IsPointerOverUI()
    {
        var es = EventSystem.current;
        if (!es) return false;
        return es.IsPointerOverGameObject();
    }

    void OnApplicationFocus(bool focus)
    {
        if (!focus) UnlockCursorIfNeeded();
    }

    private static bool IsMinimapBlockingGameplayPointer()
    {
        return MinimapBootstrap.IsPointerInteractingWithMinimapUI
            || MinimapBootstrap.IsPointerOverMinimap
            || ChatUIController.IsPointerInteractingWithChatUi;
    }
}
