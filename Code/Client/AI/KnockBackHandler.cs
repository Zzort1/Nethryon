using System.Collections;
using UnityEngine;
using UnityEngine.AI;
using Unity.Netcode;

namespace Riviana.Client.AI
{
    /// <summary>
    /// Handles physics knockback for NavMeshAgent-driven enemies.
    /// Server-authoritative:
    ///  - "Park" Rigidbody by default (kinematic, no gravity) so navmesh movement is stable.
    ///  - On knockback: disable agent control, enable physics briefly, then warp back to navmesh and re-park.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    [RequireComponent(typeof(Rigidbody))]
    public sealed class KnockbackHandler : NetworkBehaviour
    {
        [Header("Parking (recommended)")]
        [Tooltip("When NOT knocked, keep the Rigidbody kinematic + no gravity so it doesn't slide down hills or fight the NavMeshAgent.")]
        [SerializeField] private bool parkRigidbodyWhenNotKnocked = true;

        [Tooltip("Freeze rotations so physics impulses don't tip the enemy over.")]
        [SerializeField] private bool freezeAllRotation = true;

        [Header("Air timing")]
        [SerializeField] private float minAirTimeSeconds = 0.15f;
        [SerializeField] private float maxAirTimeSeconds = 2.0f;

        [Header("Ground detect")]
        [SerializeField] private float groundCheckRadius = 0.3f;
        [SerializeField] private float groundCheckDistance = 1.0f;
        [SerializeField] private LayerMask groundMask = ~0;

        [Header("Settle on landing")]
        [SerializeField] private float settleDelaySeconds = 0.1f;

        [Header("NavMesh snap")]
        [Tooltip("How far to search for a nearby NavMesh position when landing.")]
        [SerializeField] private float navmeshSnapRadius = 3.0f;

        [Header("Debug")]
        [SerializeField] private bool debugLog = false;

        private NavMeshAgent _agent;
        private Rigidbody _rb;

        // cached original states so we can restore
        private bool _origUpdatePos;
        private bool _origUpdateRot;
        private bool _origAgentStopped;

        private bool _origIsKinematic;
        private bool _origUseGravity;
        private RigidbodyConstraints _origConstraints;

        private void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _rb = GetComponent<Rigidbody>();

            if (!NetworkManager.Singleton.IsServer)
            {
                if (_agent) _agent.enabled = false;
                if (_rb)
                {
                    _rb.isKinematic = true;
                    _rb.useGravity = false;
                }
                enabled = false; // prevent physics simulation on clients
            }
        }


        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            // Clients should never simulate enemy physics.
            if (!IsServer)
            {
                ParkRigidbodyForNavmesh();
                return;
            }

            if (parkRigidbodyWhenNotKnocked)
                ParkRigidbodyForNavmesh();
        }

        /// <summary>
        /// SERVER ONLY.
        /// Apply a launch velocity and temporarily switch to physics control.
        /// </summary>
        public void ServerApplyKnockback(Vector3 launchVel)
        {
            if (!IsServer)
                return;

            if (debugLog)
                Debug.Log($"[KnockbackHandler] Knockback {name} with {launchVel}", this);

            StopAllCoroutines();
            StartCoroutine(KnockRoutine(launchVel));
        }

        private IEnumerator KnockRoutine(Vector3 launchVel)
        {
            if (_agent == null || _rb == null)
                yield break;

            // --- 1) Hand control to physics (SERVER ONLY) ---

            // cache agent flags
            _origUpdatePos = _agent.updatePosition;
            _origUpdateRot = _agent.updateRotation;
            _origAgentStopped = _agent.isStopped;

            // stop nav agent from fighting physics
            _agent.isStopped = true;
            if (_agent.isOnNavMesh)
                _agent.ResetPath();

            _agent.updatePosition = false;
            _agent.updateRotation = false;

            // cache rb settings
            _origIsKinematic = _rb.isKinematic;
            _origUseGravity = _rb.useGravity;
            _origConstraints = _rb.constraints;

            // enable physics briefly
            _rb.isKinematic = false;
            _rb.useGravity = true;

            if (freezeAllRotation)
                _rb.constraints = RigidbodyConstraints.FreezeRotation;
            else
                _rb.constraints = _origConstraints;

            // clean start
            _rb.linearVelocity = Vector3.zero;
            _rb.angularVelocity = Vector3.zero;

            // apply launch impulse
            _rb.AddForce(launchVel, ForceMode.VelocityChange);

            // --- 2) Wait for landing ---

            float elapsed = 0f;
            bool landed = false;

            while (elapsed < maxAirTimeSeconds)
            {
                elapsed += Time.deltaTime;

                if (elapsed >= minAirTimeSeconds)
                {
                    bool notGoingUp = _rb.linearVelocity.y <= 0.05f;
                    bool onGround = IsGrounded();

                    if (notGoingUp && onGround)
                    {
                        landed = true;
                        break;
                    }
                }

                yield return null;
            }

            if (debugLog)
                Debug.Log($"[KnockbackHandler] {name} landed={landed} after {elapsed:0.00}s", this);

            if (landed && settleDelaySeconds > 0f)
                yield return new WaitForSeconds(settleDelaySeconds);

            // --- 3) Snap back to NavMesh + restore nav control ---

            Vector3 finalPos = _rb.position;

            // stop drift
            _rb.linearVelocity = Vector3.zero;
            _rb.angularVelocity = Vector3.zero;

            // restore/park rb
            if (parkRigidbodyWhenNotKnocked)
            {
                ParkRigidbodyForNavmesh();
            }
            else
            {
                _rb.isKinematic = _origIsKinematic;
                _rb.useGravity = _origUseGravity;
                _rb.constraints = _origConstraints;
            }

            // snap to nearest navmesh point before warp (prevents warp failing off-mesh)
            Vector3 warpPos = finalPos;
            if (NavMesh.SamplePosition(finalPos, out var hit, navmeshSnapRadius, NavMesh.AllAreas))
                warpPos = hit.position;

            // Warp is safe even with updatePosition=false
            if (_agent != null)
            {
                if (!_agent.isOnNavMesh)
                {
                    // if agent fell off-mesh, Warp will usually put it back
                    _agent.Warp(warpPos);
                }
                else
                {
                    _agent.Warp(warpPos);
                }

                // restore agent control
                _agent.updatePosition = _origUpdatePos;
                _agent.updateRotation = _origUpdateRot;
                _agent.isStopped = _origAgentStopped;

                // optional: you can choose to keep it stopped for a brief “stun” window,
                // but that should live in EnemyAgent/Combat logic.
            }

            if (debugLog)
                Debug.Log("[KnockbackHandler] Control returned to NavMeshAgent.", this);
        }

        private void ParkRigidbodyForNavmesh()
        {
            if (_rb == null) return;

            // If we're currently dynamic, it's safe to zero velocities before parking.
            // If already kinematic, DO NOT touch velocities (Unity will warn/spam).
            if (!_rb.isKinematic)
            {
                _rb.linearVelocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
            }

            _rb.useGravity = false;
            _rb.isKinematic = true;

            if (freezeAllRotation)
                _rb.constraints = RigidbodyConstraints.FreezeRotation;
        }


        private bool IsGrounded()
        {
            Vector3 origin = _rb.position + Vector3.up * 0.1f;
            float dist = groundCheckDistance + 0.1f;

            return Physics.SphereCast(
                origin,
                groundCheckRadius,
                Vector3.down,
                out _,
                dist,
                groundMask,
                QueryTriggerInteraction.Ignore
            );
        }
    }
}
