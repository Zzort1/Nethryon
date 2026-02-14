using Riviana.Domain;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using Riviana.Input;
using Unity.Netcode;

namespace Riviana.Client
{
    // Player prefab should also have:
    // - NetworkObject (on the root)
    // - (Recommended) NetworkTransform configured for "Owner" authority so only the owner writes movement.
    [RequireComponent(typeof(Rigidbody), typeof(CapsuleCollider), typeof(NetworkObject))]
    public sealed class PlayerMovement : NetworkBehaviour
    {
        [Header("Ground Movement")]
        [SerializeField] private float speed = 6f;      // ground max speed

        [Header("Air Movement")]
        [Tooltip("Desired speed scale while airborne (0..1). Used as target for air steering, not a hard cap.")]
        [SerializeField] private float airControl = 0.6f;
        [Tooltip("Air accel strength toward your wish direction (m/s^2). Quake-style: only adds, never subtracts.")]
        [SerializeField] private float airAcceleration = 20f;
        [Tooltip("Horizontal air drag rate (per second).")]
        [SerializeField] private float airDrag = 0.4f;
        [Tooltip("Base air speed cap (won’t reduce entry momentum if preserveMomentum is on).")]
        [SerializeField] private float airMaxSpeed = 6f;

        [Header("Preserve Momentum On Lift-off")]
        [Tooltip("Time in seconds after leaving ground where we preserve your entry horizontal speed (no drag, no cap below entry).")]
        [SerializeField] private float preserveMomentumTime = 0.12f;
        [Tooltip("How much air accel is allowed during the preserve window (0 = none, 1 = full).")]
        [Range(0f, 1f)][SerializeField] private float preserveAccelScale = 0.35f;
        [Tooltip("Drag multiplier during preserve window (0 = no drag, 1 = full drag).")]
        [Range(0f, 1f)][SerializeField] private float preserveDragMultiplier = 0f;

        [Header("Jump")]
        [Tooltip("Approx jump apex height in meters.")]
        [SerializeField] private float jumpHeight = 1.1f;
        [Tooltip("Buffer so quick taps between FixedUpdate still register (seconds).")]
        [SerializeField] private float jumpBufferTime = 0.08f;

        [Header("Grounding & Stickiness")]
        [SerializeField] private LayerMask groundMask;
        [Range(10f, 89f)][SerializeField] private float maxGroundAngle = 55f;
        [SerializeField] private float groundCheckDistance = 0.15f;
        [Range(0.5f, 1f)][SerializeField] private float groundRadiusScale = 0.9f;
        [SerializeField] private float groundSnapDistance = 0.35f;
        [SerializeField] private float maxSnapFallSpeed = 6f;
        [SerializeField] private float groundStickyVelocity = 3.5f;
        [SerializeField] private float groundCoyoteTime = 0.08f;

        private Rigidbody _rb;
        private CapsuleCollider _caps;
        private MovementController _movement;
        private PlayerInputActions _inputs;

        private Vector2 _move;
        private bool _driveForward;
        private bool _autoRun;

        private bool _grounded;
        private Vector3 _groundNormal = Vector3.up;
        private float _lastGroundedTime = -999f;

        // jump buffer
        float _jumpBufferTimer = -999f;
        bool _jumpRequested;

        // momentum preservation
        bool _wasGroundedPrev;
        float _airEntryTime;
        float _airEntrySpeed;   // horizontal speed at lift-off

        // -------------------------------------------------
        // Helper: are we allowed to drive this character?
        //
        // - In offline / single-player (no NetworkManager listening yet),
        //   we return true so it still works in the editor.
        // - In multiplayer, only the owning client returns true.
        // -------------------------------------------------
        private bool CanDrive
        {
            get
            {
                if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening)
                    return true;            // not networked yet -> act like single player
                return IsOwner;            // networked -> only owner may drive
            }
        }

        void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _caps = GetComponent<CapsuleCollider>();
            if (!_rb || !_caps) { enabled = false; return; }

            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _rb.linearDamping = 0f; // we do our own horizontal drag

            _movement = new MovementController(speed);
            if (airMaxSpeed <= 0f) airMaxSpeed = speed;
        }

        // This runs after the object is spawned over the network.
        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            // Optional safety: if this is NOT our player on this client,
            // make the RB kinematic so this client doesn't simulate physics
            // for that remote player. The owner will drive & sync via NetworkTransform.
            if (!CanDrive)
            {
                _rb.isKinematic = true;
            }
            else
            {
                _rb.isKinematic = false;
            }

            BindInputIfNeeded();
        }

        void OnEnable() => BindInputIfNeeded();

        void OnDisable() => UnbindInput();

        private void BindInputIfNeeded()
        {
            if (!CanDrive) return;

            if (_inputs == null)
                _inputs = Riviana.Client.Input.InputService.I.Actions;

            // Do NOT enable maps here anymore (InputService controls this)
            _inputs.Player.Move.performed += OnMove;
            _inputs.Player.Move.canceled  += OnMove;
            _inputs.Player.AutoRunToggle.performed += OnAutoRunToggle;
            _inputs.Player.Jump.performed += OnJumpPerformed;
        }

        private void UnbindInput()
        {
            if (_inputs == null) return;

            _inputs.Player.Move.performed -= OnMove;
            _inputs.Player.Move.canceled  -= OnMove;
            _inputs.Player.AutoRunToggle.performed -= OnAutoRunToggle;
            _inputs.Player.Jump.performed -= OnJumpPerformed;
        }

        void OnAutoRunToggle(InputAction.CallbackContext _) => _autoRun = !_autoRun;
        void OnMove(InputAction.CallbackContext ctx) => _move = ctx.ReadValue<Vector2>();
        void OnJumpPerformed(InputAction.CallbackContext _) { _jumpRequested = true; _jumpBufferTimer = Time.time; }

        void Update()
        {
            if (!CanDrive) return;

            if (_inputs != null)
                _driveForward = _inputs.Player.CameraOrbit.IsPressed() && _inputs.Player.CameraAim.IsPressed();
        }

        void FixedUpdate()
        {
            if (!CanDrive) return;

            // Remember grounded state before we update it this frame
            _wasGroundedPrev = _grounded;

            GroundCheckCapsule();

            // Input (+ autorun / double-mouse)
            Vector2 i = _move;
            if (i.y < -0.1f) _autoRun = false;         // pressing back cancels autorun
            if (_autoRun || _driveForward) i.y = 1f;   // classic MMO drive
            if (i.sqrMagnitude > 1f) i.Normalize();

            // Player-relative basis
            Vector3 f = transform.forward; f.y = 0f; f.Normalize();
            Vector3 r = transform.right;  r.y = 0f; r.Normalize();

            // Wish direction/speed
            Vector3 wishDir = (r * i.x + f * i.y);
            float wishSpdGround = speed;
            float wishSpdAir = speed * Mathf.Clamp01(airControl);

            // Current velocity split
            Vector3 vel = _rb.linearVelocity;
            Vector3 horiz = new Vector3(vel.x, 0f, vel.z);
            float dt = Time.fixedDeltaTime;

            // Detect lift-off this frame (after ground check)
            if (_wasGroundedPrev && !_grounded)
            {
                _airEntryTime = Time.time;
                _airEntrySpeed = horiz.magnitude; // preserve this speed
            }

            bool preserve = (!_grounded) && (Time.time - _airEntryTime <= preserveMomentumTime);

            if (IsEffectivelyGroundedForControl())
            {
                // Ground control: project wish onto ground plane and apply instantly
                Vector3 wish = wishDir;
                wish = Vector3.ProjectOnPlane(wish, _groundNormal).normalized * wishSpdGround;
                horiz = wish;
            }
            else
            {
                // ===== Air control (Quake-style) =====
                // Normalize wish direction (if any)
                Vector3 wishDirN = wishDir;
                float wishLen = wishDirN.magnitude;
                if (wishLen > 1e-5f) wishDirN /= wishLen;

                // Desired speed in air (used for accel strength only)
                float wishSpeed = wishSpdAir;

                // Only ACCELERATE toward wish (never decelerate). This preserves momentum.
                if (wishSpeed > 0f && wishLen > 1e-5f)
                {
                    float accelScale = preserve ? preserveAccelScale : 1f;
                    AirAccelerate(wishDirN, wishSpeed, airAcceleration * accelScale, ref horiz, dt);
                }

                // Drag (scaled during preserve window)
                float dragMul = preserve ? preserveDragMultiplier : 1f;
                float dragRate = Mathf.Max(0f, airDrag) * dragMul;
                float dragFactor = Mathf.Exp(-dragRate * dt);
                horiz *= dragFactor;

                // Cap: never clamp below entry speed during preserve window
                float cap = preserve ? Mathf.Max(airMaxSpeed, _airEntrySpeed) : airMaxSpeed;
                float h = horiz.magnitude;
                if (h > cap) horiz *= (cap / h);
            }

            // Jump: only when truly grounded (no coyote)
            float newY = vel.y;
            if (_grounded && _jumpRequested && (Time.time - _jumpBufferTimer) <= jumpBufferTime)
            {
                float g = Mathf.Abs(Physics.gravity.y);
                float jumpV = Mathf.Sqrt(2f * g * Mathf.Max(0.01f, jumpHeight));
                newY = jumpV;

                _jumpRequested = false;
                _jumpBufferTimer = -999f;
                _grounded = false;
                _airEntryTime = Time.time;
                _airEntrySpeed = horiz.magnitude;
            }
            else
            {
                if ((Time.time - _jumpBufferTimer) > jumpBufferTime)
                    _jumpRequested = false;
            }

            // Ground snapping / adhesion (after horizontal updates)
            if (!_grounded)
            {
                if (TrySnapToGround(out RaycastHit snapHit))
                {
                    _grounded = true;
                    _groundNormal = snapHit.normal;
                    _lastGroundedTime = Time.time;

                    // follow slope: project horizontal onto ground and add slight downward bias
                    horiz = Vector3.ProjectOnPlane(horiz, _groundNormal);
                    float stick = -Mathf.Abs(groundStickyVelocity);
                    newY = (vel.y > stick) ? stick : vel.y;
                }
            }

            _rb.linearVelocity = new Vector3(horiz.x, newY, horiz.z);
        }

        // Quake/Source-style air accelerate: only adds component toward wish, never subtracts
        static void AirAccelerate(Vector3 wishDir, float wishSpeed, float accel, ref Vector3 vel, float dt)
        {
            float current = Vector3.Dot(vel, wishDir);
            float add = wishSpeed - current;
            if (add <= 0f) return; // already going at/above desired along this direction

            float accelStep = accel * wishSpeed * dt;
            if (accelStep > add) accelStep = add;
            vel += wishDir * accelStep;
        }

        bool IsEffectivelyGroundedForControl()
        {
            return _grounded || (Time.time - _lastGroundedTime) <= groundCoyoteTime;
        }

        // --- Ground checks & snap ---
        void GroundCheckCapsule()
        {
            var col = _caps;
            float radius = col.radius * Mathf.Abs(transform.localScale.x) * groundRadiusScale;
            float height = Mathf.Max(col.height * Mathf.Abs(transform.localScale.y), radius * 2f);

            Vector3 centerWS = transform.TransformPoint(col.center);
            Vector3 up = transform.up;

            Vector3 bottom = centerWS - up * (height * 0.5f - radius);
            Vector3 top = centerWS + up * (height * 0.5f - radius);

            Vector3 castTop = top;
            Vector3 castBottom = bottom + up * 0.02f;
            float castDistance = groundCheckDistance + 0.02f;

            bool hit = Physics.CapsuleCast(
                castTop, castBottom, radius,
                -up, out RaycastHit h, castDistance,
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

        bool TrySnapToGround(out RaycastHit snapHit)
        {
            Vector3 up = transform.up;
            Vector3 origin = transform.position + up * 0.05f;
            if (Physics.Raycast(origin, -up, out snapHit, groundSnapDistance, groundMask, QueryTriggerInteraction.Ignore))
            {
                if (Vector3.Angle(snapHit.normal, Vector3.up) <= maxGroundAngle)
                {
                    if (Mathf.Abs(_rb.linearVelocity.y) <= maxSnapFallSpeed)
                        return true;
                }
            }
            return false;
        }

#if UNITY_EDITOR
        void OnDrawGizmosSelected()
        {
            if (!_caps) _caps = GetComponent<CapsuleCollider>();
            if (!_caps) return;

            Gizmos.color = _grounded ? Color.green : Color.red;

            float radius = _caps.radius * Mathf.Abs(transform.localScale.x) * groundRadiusScale;
            float height = Mathf.Max(_caps.height * Mathf.Abs(transform.localScale.y), radius * 2f);

            Vector3 centerWS = transform.TransformPoint(_caps.center);
            Vector3 up = transform.up;
            Vector3 bottom = centerWS - up * (height * 0.5f - radius);
            Vector3 top = centerWS + up * (height * 0.5f - radius);

            Gizmos.DrawWireSphere(bottom, radius);
            Gizmos.DrawWireSphere(top, radius);
            Gizmos.DrawLine(bottom, top);

            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(transform.position + up * 0.05f,
                            transform.position + up * 0.05f + (-up * groundSnapDistance));
        }
#endif
    }
}
