using Unity.Netcode;
using UnityEngine;

namespace Riviana.Client
{
    [RequireComponent(typeof(Rigidbody), typeof(NetworkObject))]
    public sealed class PlayerMovementServer : NetworkBehaviour
    {
        [Header("Control Gate")]
        [SerializeField] private PlayerControlGate controlGate;

        [Header("Collision")]
        [Tooltip("Capsule collider used for grounding checks. Can be on a child object.")]
        [SerializeField] private CapsuleCollider capsuleCollider;

        [Header("Ground Movement")]
        [SerializeField] private float speed = 6f;

        [Header("Directional Speed")]
        [SerializeField, Range(0f, 1f)] private float backwardSpeedScale = 0.6f;

        [Header("Air Movement")]
        [SerializeField] private float airControl = 0.6f;
        [SerializeField] private float airAcceleration = 20f;
        [SerializeField] private float airDrag = 0.4f;
        [SerializeField] private float airMaxSpeed = 6f;

        [Header("Preserve Momentum On Lift-off")]
        [SerializeField] private float preserveMomentumTime = 0.12f;
        [Range(0f, 1f)][SerializeField] private float preserveAccelScale = 0.35f;
        [Range(0f, 1f)][SerializeField] private float preserveDragMultiplier = 0f;

        [Header("Jump")]
        [SerializeField] private float jumpHeight = 1.1f;
        [SerializeField] private float jumpBufferTime = 0.08f;
        [SerializeField] private float standingJumpWindupSeconds = 0.30f;
        [SerializeField] private float runningJumpWindupSeconds = 0.10f;
        [SerializeField] private float runningJumpSpeedThreshold = 0.25f;

        [Header("Grounding & Stickiness")]
        [SerializeField] private LayerMask groundMask;
        [Range(10f, 89f)][SerializeField] private float maxGroundAngle = 55f;
        [SerializeField] private float groundCheckDistance = 0.15f;
        [Range(0.5f, 1f)][SerializeField] private float groundRadiusScale = 0.9f;
        [SerializeField] private float groundSnapDistance = 0.35f;
        [SerializeField] private float maxSnapFallSpeed = 6f;
        [SerializeField] private float groundStickyVelocity = 3.5f;
        [SerializeField] private float groundCoyoteTime = 0.08f;

        [Header("Below-Ground Failsafe")]
        [SerializeField] private bool enableBelowGroundFailsafe = true;
        [SerializeField] private float belowGroundRayUp = 1.0f;
        [SerializeField] private float belowGroundRayDown = 6.0f;
        [SerializeField] private float belowGroundLift = 0.02f;

        [Header("Ghost Flight")]
        [Tooltip("While Ghost: Space (held) goes up, Ctrl (held) goes down.")]
        [SerializeField] private float ghostVerticalSpeed = 6f;

        [Tooltip("While Ghost: planar speed multiplier.")]
        [SerializeField] private float ghostPlanarSpeedMultiplier = 1.25f;

        [Tooltip("While Ghost: keep at least this much above ground (useful if colliders are disabled).")]
        [SerializeField] private float ghostGroundLift = 0.05f;

        [Tooltip("Ray distances for ghost ground clamp.")]
        [SerializeField] private float ghostGroundRayUp = 0.5f;

        [SerializeField] private float ghostGroundRayDown = 4.0f;

        // --- animation nets (unchanged) ---
        public NetworkVariable<Vector2> AnimMoveNet = new(
            Vector2.zero, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public NetworkVariable<bool> IsGroundedNet = new(
            true, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public NetworkVariable<int> JumpKindNet = new(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public NetworkVariable<int> JumpCounterNet = new(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public NetworkVariable<bool> IsFallingNet = new(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        [Header("Falling")]
        [SerializeField] private float fallSpeedThreshold = 0.5f;

        // --- refs ---
        private Rigidbody _rb;
        private CapsuleCollider _caps;

        private bool _grounded;
        private Vector3 _groundNormal = Vector3.up;
        private float _lastGroundedTime = -999f;
        private bool _wasGroundedPrev;

        private float _jumpPressTime = -999f;
        private bool _jumpPressBuffered;

        private bool _jumpScheduled;
        private float _jumpExecuteTime;
        private int _scheduledJumpKind;

        private float _latestYaw;
        private float _airEntryTime;
        private float _airEntrySpeed;
        private Vector2 _latestMoveInput;

        // NEW: held inputs (needed for ghost flight)
        private bool _jumpHeld;
        private bool _crouchHeld;

        // Snapshot gravity so we can restore when leaving Ghost
        private bool _gravitySnapValid;
        private bool _defaultUseGravity;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            if (!controlGate) controlGate = GetComponent<PlayerControlGate>();

            if (capsuleCollider == null)
            {
                capsuleCollider = GetComponentInChildren<CapsuleCollider>();
                if (capsuleCollider == null)
                    Debug.LogError("[PlayerMovementServer] No CapsuleCollider assigned/found.", this);
            }

            _caps = capsuleCollider;

            if (airMaxSpeed <= 0f)
                airMaxSpeed = speed;
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            if (IsServer)
            {
                _rb.isKinematic = false;
                _rb.interpolation = RigidbodyInterpolation.Interpolate;
                _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                _rb.linearDamping = 0f;

                _defaultUseGravity = _rb.useGravity;
                _gravitySnapValid = true;
            }
            else
            {
                _rb.isKinematic = true;
            }
        }

        private bool CanMoveServer()
        {
            if (controlGate == null) return true;
            return controlGate.CanMove;
        }

        private bool IsGhostServer()
        {
            if (controlGate == null) return false;
            return controlGate.NetMode.Value == PlayerControlGate.Mode.Ghost;
        }

        /// <summary>
        /// IMPORTANT: Signature changed to support HELD inputs (needed for ghost flight).
        /// Caller must pass:
        /// - jumpPressedThisFrame: Jump.WasPressedThisFrame()
        /// - jumpHeld: Jump.IsPressed()
        /// - crouchHeld: Crouch.IsPressed()
        /// </summary>
        [ServerRpc]
        public void SendInputServerRpc(float moveX, float moveY, bool jumpPressedThisFrame, bool jumpHeld, bool crouchHeld, float yawDegrees)
        {
            _latestYaw = yawDegrees;

            if (!CanMoveServer())
            {
                _latestMoveInput = Vector2.zero;
                _jumpPressBuffered = false;
                _jumpScheduled = false;
                _jumpHeld = false;
                _crouchHeld = false;
                return;
            }

            Vector2 input = new Vector2(moveX, moveY);
            if (input.sqrMagnitude > 1f)
                input.Normalize();

            _latestMoveInput = input;

            _jumpHeld = jumpHeld;
            _crouchHeld = crouchHeld;

            // Only buffer "jump press" for Alive (ghost uses held flight)
            if (!IsGhostServer() && jumpPressedThisFrame)
            {
                _jumpPressBuffered = true;
                _jumpPressTime = Time.time;
            }
        }

        private void FixedUpdate()
        {
            if (!IsServer) return;
            if (_rb == null) return;
            if (_rb.isKinematic) return; // don't set velocity on kinematic bodies

            // If gated off, stop horizontal motion + cancel jumps.
            if (!CanMoveServer())
            {
                _latestMoveInput = Vector2.zero;
                _jumpPressBuffered = false;
                _jumpScheduled = false;
                _jumpHeld = false;
                _crouchHeld = false;

                Vector3 v = _rb.linearVelocity;
                _rb.linearVelocity = new Vector3(0f, v.y, 0f);

                IsGroundedNet.Value = _grounded;
                AnimMoveNet.Value = Vector2.zero;
                IsFallingNet.Value = (!_grounded && v.y < -Mathf.Abs(fallSpeedThreshold));
                return;
            }

            // -----------------------------
            // GHOST FLIGHT MODE (override)
            // -----------------------------
            if (IsGhostServer())
            {
                // Ensure gravity is off while Ghost (server-authoritative)
                if (_gravitySnapValid)
                    _rb.useGravity = false;

                // Cancel any pending ground jump state
                _jumpPressBuffered = false;
                _jumpScheduled = false;

                float dt = Time.fixedDeltaTime;

                Quaternion yawRot = Quaternion.Euler(0f, _latestYaw, 0f);

                Vector3 f = yawRot * Vector3.forward;
                f.y = 0f; f.Normalize();

                Vector3 r = yawRot * Vector3.right;
                r.y = 0f; r.Normalize();

                Vector2 i = _latestMoveInput;
                Vector3 wishDir = (r * i.x + f * i.y);

                float directionalScale = (i.y < 0f) ? backwardSpeedScale : 1f;
                float wishSpeed = speed * ghostPlanarSpeedMultiplier * directionalScale;

                Vector3 planar = Vector3.zero;
                if (wishDir.sqrMagnitude > 1e-6f)
                    planar = wishDir.normalized * wishSpeed;

                // Vertical: Space up, Ctrl down (held)
                float up = _jumpHeld ? 1f : 0f;
                float down = _crouchHeld ? 1f : 0f;
                float vy = (up - down) * ghostVerticalSpeed;

                // Apply authoritative velocity
                _rb.linearVelocity = new Vector3(planar.x, vy, planar.z);

                // If colliders are disabled in ghost, clamp above ground.
                GhostClampAboveGround();

                // Publish animation nets:
                // - Not grounded (ghost)
                // - Move blend from planar vel
                IsGroundedNet.Value = false;

                float denom = Mathf.Max(0.01f, speed);
                float animX = Mathf.Clamp(Vector3.Dot(planar, r) / denom, -1f, 1f);
                float animY = Mathf.Clamp(Vector3.Dot(planar, f) / denom, -1f, 1f);
                AnimMoveNet.Value = new Vector2(animX, animY);

                // Falling only if you want (usually false for ghost)
                IsFallingNet.Value = false;
                return;
            }
            else
            {
                // Restore gravity when not ghost
                if (_gravitySnapValid)
                    _rb.useGravity = _defaultUseGravity;
            }

            // -----------------------------
            // NORMAL (ALIVE) MOVEMENT
            // -----------------------------
            float dtN = Time.fixedDeltaTime;

            Quaternion yawRotN = Quaternion.Euler(0f, _latestYaw, 0f);

            Vector3 fN = yawRotN * Vector3.forward;
            fN.y = 0f; fN.Normalize();

            Vector3 rN = yawRotN * Vector3.right;
            rN.y = 0f; rN.Normalize();

            _wasGroundedPrev = _grounded;

            GroundCheckCapsule();
            if (enableBelowGroundFailsafe && ClampBelowGroundFailsafe(out RaycastHit clampHit))
            {
                _grounded = true;
                _groundNormal = clampHit.normal;
                _lastGroundedTime = Time.time;
            }

            Vector2 iN = _latestMoveInput;
            Vector3 wishDirN2 = (rN * iN.x + fN * iN.y);

            float directionalScaleN = (iN.y < 0f) ? backwardSpeedScale : 1f;

            float wishSpdGround = speed * directionalScaleN;
            float wishSpdAir = speed * Mathf.Clamp01(airControl) * directionalScaleN;

            Vector3 vel = _rb.linearVelocity;
            Vector3 horiz = new Vector3(vel.x, 0f, vel.z);

            if (_wasGroundedPrev && !_grounded)
            {
                _airEntryTime = Time.time;
                _airEntrySpeed = horiz.magnitude;
            }

            bool preserve = (!_grounded) && (Time.time - _airEntryTime <= preserveMomentumTime);

            TryScheduleJumpWindup(horiz, iN);

            if (IsEffectivelyGroundedForControl())
            {
                Vector3 wish = wishDirN2;
                if (wish.sqrMagnitude > 1e-6f)
                {
                    wish = Vector3.ProjectOnPlane(wish, _groundNormal).normalized * wishSpdGround;
                    horiz = wish;
                }
                else
                {
                    horiz = Vector3.zero;
                }
            }
            else
            {
                Vector3 wishDirN3 = wishDirN2;
                float wishLen = wishDirN3.magnitude;
                if (wishLen > 1e-5f) wishDirN3 /= wishLen;

                float wishSpeed = wishSpdAir;

                if (wishSpeed > 0f && wishLen > 1e-5f)
                {
                    float accelScale = preserve ? preserveAccelScale : 1f;
                    AirAccelerate(wishDirN3, wishSpeed, airAcceleration * accelScale, ref horiz, dtN);
                }

                float dragMul = preserve ? preserveDragMultiplier : 1f;
                float dragRate = Mathf.Max(0f, airDrag) * dragMul;
                float dragFactor = Mathf.Exp(-dragRate * dtN);
                horiz *= dragFactor;

                float cap = preserve ? Mathf.Max(airMaxSpeed, _airEntrySpeed) : airMaxSpeed;
                float h = horiz.magnitude;
                if (h > cap)
                    horiz *= (cap / h);
            }

            float newY = vel.y;

            if (_jumpScheduled && Time.time >= _jumpExecuteTime)
            {
                float g = Mathf.Abs(Physics.gravity.y);
                float jumpV = Mathf.Sqrt(2f * g * Mathf.Max(0.01f, jumpHeight));
                newY = jumpV;

                _jumpScheduled = false;

                _grounded = false;
                _airEntryTime = Time.time;
                _airEntrySpeed = horiz.magnitude;
            }

            if (!_grounded)
            {
                if (TrySnapToGround(out RaycastHit snapHit))
                {
                    _grounded = true;
                    _groundNormal = snapHit.normal;
                    _lastGroundedTime = Time.time;

                    horiz = Vector3.ProjectOnPlane(horiz, _groundNormal);
                    float stick = -Mathf.Abs(groundStickyVelocity);
                    newY = (vel.y > stick) ? stick : vel.y;
                }
            }

            _rb.linearVelocity = new Vector3(horiz.x, newY, horiz.z);

            IsGroundedNet.Value = _grounded;

            float denomN = Mathf.Max(0.01f, speed);
            float animXN = Mathf.Clamp(Vector3.Dot(horiz, rN) / denomN, -1f, 1f);
            float animYN = Mathf.Clamp(Vector3.Dot(horiz, fN) / denomN, -1f, 1f);
            AnimMoveNet.Value = new Vector2(animXN, animYN);

            float vyN = _rb.linearVelocity.y;
            bool falling = !_grounded && (vyN < -Mathf.Abs(fallSpeedThreshold));
            if (_jumpScheduled) falling = false;
            IsFallingNet.Value = falling;
        }

        private void TryScheduleJumpWindup(Vector3 currentHorizVel, Vector2 currentInput)
        {
            if (_jumpScheduled) return;
            if (!_jumpPressBuffered) return;

            bool stillBuffered = (Time.time - _jumpPressTime) <= jumpBufferTime;
            if (!stillBuffered)
            {
                _jumpPressBuffered = false;
                return;
            }

            if (!IsEffectivelyGroundedForControl())
                return;

            bool hasMoveIntent = currentInput.sqrMagnitude > 0.01f;
            bool isActuallyMoving = currentHorizVel.magnitude > runningJumpSpeedThreshold;

            int kind = (hasMoveIntent || isActuallyMoving) ? 1 : 0;

            float windup = (kind == 1)
                ? Mathf.Max(0f, runningJumpWindupSeconds)
                : Mathf.Max(0f, standingJumpWindupSeconds);

            _jumpPressBuffered = false;
            _jumpScheduled = true;
            _scheduledJumpKind = kind;
            _jumpExecuteTime = Time.time + windup;

            JumpKindNet.Value = _scheduledJumpKind;
            JumpCounterNet.Value++;
        }

        private static void AirAccelerate(Vector3 wishDir, float wishSpeed, float accel, ref Vector3 vel, float dt)
        {
            float current = Vector3.Dot(vel, wishDir);
            float add = wishSpeed - current;
            if (add <= 0f) return;

            float accelStep = accel * wishSpeed * dt;
            if (accelStep > add) accelStep = add;

            vel += wishDir * accelStep;
        }

        private bool IsEffectivelyGroundedForControl()
        {
            return _grounded || (Time.time - _lastGroundedTime) <= groundCoyoteTime;
        }

        private void GroundCheckCapsule()
        {
            if (_caps == null)
            {
                _grounded = false;
                _groundNormal = Vector3.up;
                return;
            }

            float radius = _caps.radius * Mathf.Abs(transform.localScale.x) * groundRadiusScale;
            float height = Mathf.Max(_caps.height * Mathf.Abs(transform.localScale.y), radius * 2f);

            Vector3 centerWS = transform.TransformPoint(_caps.center);
            Vector3 up = transform.up;

            Vector3 bottom = centerWS - up * (height * 0.5f - radius);
            Vector3 top = centerWS + up * (height * 0.5f - radius);

            Vector3 castTop = top;
            Vector3 castBottom = bottom + up * 0.02f;
            float castDistance = groundCheckDistance + 0.02f;

            bool hit = Physics.CapsuleCast(
                castTop, castBottom, radius, -up,
                out RaycastHit h, castDistance,
                groundMask, QueryTriggerInteraction.Ignore);

            if (hit && Vector3.Angle(h.normal, Vector3.up) <= maxGroundAngle)
            {
                _grounded = true;
                _groundNormal = h.normal;
                _lastGroundedTime = Time.time;
            }
            else
            {
                _grounded = false;
                _groundNormal = Vector3.up;
            }
        }

        private bool TrySnapToGround(out RaycastHit snapHit)
        {
            Vector3 up = transform.up;
            Vector3 origin = transform.position + up * 0.05f;

            if (Physics.Raycast(origin, -up, out snapHit, groundSnapDistance, groundMask,
                    QueryTriggerInteraction.Ignore))
            {
                if (Vector3.Angle(snapHit.normal, Vector3.up) <= maxGroundAngle)
                {
                    if (Mathf.Abs(_rb.linearVelocity.y) <= maxSnapFallSpeed)
                        return true;
                }
            }

            return false;
        }

        // -------------------------
        // Ghost helpers
        // -------------------------
        private bool TryGetRootToFeetYOffset(out float rootToFeetY)
        {
            rootToFeetY = 0f;
            if (_caps == null) return false;

            // Capsule center in world space (caps can be on a child)
            Vector3 centerW = _caps.transform.TransformPoint(_caps.center);

            float scaleY = Mathf.Abs(_caps.transform.lossyScale.y);
            float scaleXZ = Mathf.Max(Mathf.Abs(_caps.transform.lossyScale.x), Mathf.Abs(_caps.transform.lossyScale.z));

            float radius = _caps.radius * scaleXZ;
            float halfHeight = (_caps.height * scaleY) * 0.5f;

            float down = Mathf.Max(0f, halfHeight - radius);
            Vector3 feetW = centerW - _caps.transform.up * down;

            rootToFeetY = transform.position.y - feetW.y;
            return true;
        }

        private void GhostClampAboveGround()
        {
            // If colliders are enabled, physics will usually prevent tunneling anyway.
            // But your LifeCycle may disable colliders while Ghost, so we raycast and clamp.
            float rootToFeetY = 0f;
            bool hasFeet = TryGetRootToFeetYOffset(out rootToFeetY);

            Vector3 origin = transform.position + Vector3.up * ghostGroundRayUp;
            float len = ghostGroundRayUp + ghostGroundRayDown;

            if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, len, groundMask, QueryTriggerInteraction.Ignore))
            {
                float minRootY = hit.point.y + (hasFeet ? rootToFeetY : 0f) + ghostGroundLift;

                Vector3 p = _rb.position;
                if (p.y < minRootY)
                {
                    p.y = minRootY;
                    _rb.position = p;

                    var v = _rb.linearVelocity;
                    if (v.y < 0f) v.y = 0f;
                    _rb.linearVelocity = v;
                }
            }
        }

        private bool ClampBelowGroundFailsafe(out RaycastHit hit)
        {
            hit = default;

            if (_rb == null)
                return false;

            float rootToFeetY = 0f;
            bool hasFeet = TryGetRootToFeetYOffset(out rootToFeetY);

            Vector3 origin = _rb.position + Vector3.up * belowGroundRayUp;
            float len = belowGroundRayUp + belowGroundRayDown;

            if (!Physics.Raycast(origin, Vector3.down, out hit, len, groundMask, QueryTriggerInteraction.Ignore))
                return false;

            if (Vector3.Angle(hit.normal, Vector3.up) > maxGroundAngle)
                return false;

            float minRootY = hit.point.y + (hasFeet ? rootToFeetY : 0f) + belowGroundLift;
            Vector3 p = _rb.position;
            if (p.y >= minRootY)
                return false;

            p.y = minRootY;
            _rb.position = p;

            Vector3 v = _rb.linearVelocity;
            if (v.y < 0f) v.y = 0f;
            _rb.linearVelocity = v;
            return true;
        }
    }
}
