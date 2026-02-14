using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using Riviana.Input;

namespace Riviana.Client
{
    [RequireComponent(typeof(PlayerMovementServer))]
    public sealed class PlayerMovementClient : NetworkBehaviour
    {
        private PlayerInputActions _inputs;
        private PlayerMovementServer _movementServer;

        [Header("Which transform represents the facing/yaw when the player turns?")]
        [SerializeField] private Transform facingTransform;

        [Header("Control Gate")]
        [SerializeField] private PlayerControlGate controlGate;

        [Header("Network Send Throttling")]
        [SerializeField, Range(1f, 60f)] private float sendRateHz = 20f;
        [SerializeField, Range(0.01f, 0.5f)] private float idleResendSeconds = 0.4f;
        [SerializeField, Range(0.01f, 1f)] private float minMoveDelta = 0.02f;
        [SerializeField, Range(0.1f, 5f)] private float minYawDeltaDegrees = 0.75f;

        private bool _autoRun;
        private bool _driveForward;
        private Vector2 _lastSentMove;
        private float _lastSentYaw;
        private bool _lastSentJumpHeld;
        private bool _lastSentCrouchHeld;
        private bool _hasSentInput;
        private float _nextSendTime;
        private float _lastSendTime;

        private void Awake()
        {
            _movementServer = GetComponent<PlayerMovementServer>();
            if (!controlGate) controlGate = GetComponent<PlayerControlGate>();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            // If this isn't OUR player on THIS client, don't run Update at all.
            if (!IsOwner || !IsClient)
            {
                enabled = false;
                return;
            }

            BindInput();

            if (facingTransform == null)
                facingTransform = this.transform;

            _hasSentInput = false;
            _nextSendTime = 0f;
            _lastSendTime = 0f;
        }

        // private void OnDisable()
        // {
        //     UnbindInput();
        // }

        private void BindInput()
        {
            if (_inputs != null) return;

            _inputs = Riviana.Client.Input.InputService.I.Actions;
            _inputs.Player.Enable();
            _inputs.Player.AutoRunToggle.performed += OnAutoRunToggle;
        }

        // private void UnbindInput()
        // {
        //     if (_inputs == null) return;

        //     _inputs.Player.AutoRunToggle.performed -= OnAutoRunToggle;
        //     _inputs.Player.Disable();
        //     _inputs.Dispose();
        //     _inputs = null;
        // }

        private void OnAutoRunToggle(InputAction.CallbackContext _)
        {
            // Don't allow toggling autorun when movement is gated off.
            if (controlGate != null && !controlGate.CanMove)
            {
                _autoRun = false;
                return;
            }

            _autoRun = !_autoRun;
        }

        private void Update()
        {
            if (!IsOwner || !IsClient)
                return;

            if (_inputs == null)
            {
                BindInput();
                if (_inputs == null) return;
            }

            if (_movementServer == null)
                return;

            float yawDegrees = GetYawDegrees();

            // ✅ HARD GATE: if you can't move, don't send any movement or jump to server.
            if (controlGate != null && !controlGate.CanMove)
            {
                _autoRun = false;
                _driveForward = false;

                SendInputIfNeeded(
                    Vector2.zero,
                    yawDegrees,
                    jumpPressedThisFrame: false,
                    jumpHeld: false,
                    crouchHeld: false
                );
                return;
            }

            // -------- READ INPUT --------
            Vector2 move = _inputs.Player.Move.ReadValue<Vector2>();

            _driveForward =
                _inputs.Player.CameraOrbit.IsPressed() &&
                _inputs.Player.CameraAim.IsPressed();

            // pressing back cancels autorun
            if (move.y < -0.1f)
                _autoRun = false;

            if (_autoRun || _driveForward)
                move.y = 1f;

            if (move.sqrMagnitude > 1f)
                move.Normalize();

            // Jump: press this frame for Alive windup + jump buffer
            bool jumpPressedThisFrame = _inputs.Player.Jump.WasPerformedThisFrame();

            // Held inputs for Ghost flight
            bool jumpHeld = _inputs.Player.Jump.IsPressed();

            // Requires you to add Player/Crouch action (Ctrl) in Input Actions
            bool crouchHeld = _inputs.Player.Crouch.IsPressed();

            // -------- SEND TO SERVER --------
            SendInputIfNeeded(move, yawDegrees, jumpPressedThisFrame, jumpHeld, crouchHeld);
        }

        private float GetYawDegrees()
        {
            if (facingTransform == null)
                facingTransform = this.transform;

            return facingTransform.eulerAngles.y;
        }

        private void SendInputIfNeeded(
            Vector2 move,
            float yawDegrees,
            bool jumpPressedThisFrame,
            bool jumpHeld,
            bool crouchHeld)
        {
            if (_movementServer == null)
                return;

            float now = Time.unscaledTime;
            bool forceSend = jumpPressedThisFrame;
            bool moveChanged = (_lastSentMove - move).sqrMagnitude > (minMoveDelta * minMoveDelta);
            bool yawChanged = Mathf.Abs(Mathf.DeltaAngle(_lastSentYaw, yawDegrees)) > minYawDeltaDegrees;
            bool heldChanged = _lastSentJumpHeld != jumpHeld || _lastSentCrouchHeld != crouchHeld;
            bool idleElapsed = !_hasSentInput || (now - _lastSendTime) >= idleResendSeconds;

            if (!forceSend && now < _nextSendTime)
                return;

            if (!forceSend && !moveChanged && !yawChanged && !heldChanged && !idleElapsed)
                return;

            _movementServer.SendInputServerRpc(
                move.x,
                move.y,
                jumpPressedThisFrame,
                jumpHeld,
                crouchHeld,
                yawDegrees
            );

            _hasSentInput = true;
            _lastSentMove = move;
            _lastSentYaw = yawDegrees;
            _lastSentJumpHeld = jumpHeld;
            _lastSentCrouchHeld = crouchHeld;
            _lastSendTime = now;
            _nextSendTime = now + (1f / Mathf.Max(1f, sendRateHz));
        }
    }
}
