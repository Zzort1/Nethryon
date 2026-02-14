using System.Collections;
using UnityEngine;
using UnityEngine.AI;
using Unity.Netcode;

namespace Riviana.Client.AI
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Health))]
    public sealed class EnemyDeathDespawn : NetworkBehaviour
    {
        [Header("Animator")]
        [SerializeField] private Animator animator;
        [SerializeField] private string isDeadParam = "IsDead";
        [SerializeField] private string speedParam = "Speed"; // optional

        [Header("Freeze (on death)")]
        [SerializeField] private NavMeshAgent agent;
        [SerializeField] private EnemyAgent enemyAgent; // optional (auto-find)
        [SerializeField] private bool disableAllColliders = true;
        [SerializeField] private bool freezeAllRigidbodies = true;

        [Header("Corpse Lifetime (SERVER)")]
        [Tooltip("Seconds after death to despawn/destroy the corpse (server only).")]
        [SerializeField] private float corpseDespawnDelaySeconds = 30f;

        [Tooltip("If true, sinkStartDelay is automatically set so the sink finishes at corpseDespawnDelaySeconds.")]
        [SerializeField] private bool autoMatchSinkToDespawnDelay = true;

        [Header("Sink Into Ground")]
        [Tooltip("Seconds after death before we start sinking (ignored if Auto-Match is enabled).")]
        [SerializeField] private float sinkStartDelay = 25f;

        [Tooltip("How long the sink takes.")]
        [SerializeField] private float sinkDuration = 5f;

        [Tooltip("How far down to move during the sink (meters).")]
        [SerializeField] private float sinkDistance = 2.0f;

        [Header("Corpse placement (visual)")]
        [SerializeField] private Transform modelRoot; // child mesh root (defaults to animator.transform)
        [SerializeField] private Vector3 deadModelLocalOffset = new Vector3(0f, -0.08f, 0f);

        [Header("Snap corpse root to ground (networked)")]
        [SerializeField] private bool snapRootToGroundOnDeath = true;
        [SerializeField] private LayerMask groundMask = ~0;
        [SerializeField] private float rayUp = 1.5f;
        [SerializeField] private float rayDown = 6f;
        [SerializeField] private float groundLift = 0.02f; // tiny lift to avoid z-fighting

        [Header("Align model to slope (visual)")]
        [SerializeField] private bool alignToSlopeOnDeath = true;

        [Tooltip("How far (in meters) to sample ground around the corpse to estimate the slope plane.")]
        [SerializeField] private float slopeProbeRadius = 0.35f;

        [Tooltip("Extra lift to ensure no body parts clip into the ground after slope alignment.")]
        [SerializeField] private float penetrationSafetyLift = 0.01f;

        private Health _health;
        private int _isDeadHash;
        private int _speedHash;

        private bool _deadApplied;
        private bool _initialSpawnSync = true;

        private Coroutine _sinkRoutine;
        private Coroutine _despawnRoutine;

        private Vector3 _aliveModelLocalPos;
        private Quaternion _aliveModelLocalRot;

        /// <summary>
        /// Called by the spawner right after instantiate (server side) to keep timings consistent.
        /// </summary>
        public void ConfigureCorpseDespawnDelay(float seconds)
        {
            corpseDespawnDelaySeconds = Mathf.Max(0.1f, seconds);
        }

        private void Awake()
        {
            _health = GetComponent<Health>();

            if (!animator) animator = GetComponentInChildren<Animator>();
            if (!agent) agent = GetComponent<NavMeshAgent>();
            if (!enemyAgent) enemyAgent = GetComponent<EnemyAgent>();

            if (!modelRoot && animator) modelRoot = animator.transform;
            if (modelRoot)
            {
                _aliveModelLocalPos = modelRoot.localPosition;
                _aliveModelLocalRot = modelRoot.localRotation;
            }

            _isDeadHash = Animator.StringToHash(isDeadParam);
            _speedHash  = Animator.StringToHash(speedParam);
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            _health.OnHealthChanged += OnHealthChanged;

            // initial sync (late-joiners see corpse state too)
            OnHealthChanged(_health.Current, _health.Max);
            _initialSpawnSync = false;
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();
            if (_health != null) _health.OnHealthChanged -= OnHealthChanged;

            if (_sinkRoutine != null) { StopCoroutine(_sinkRoutine); _sinkRoutine = null; }
            if (_despawnRoutine != null) { StopCoroutine(_despawnRoutine); _despawnRoutine = null; }
        }

        private void OnHealthChanged(float cur, float max)
        {
            bool isDead = cur <= 0f;
            if (!animator) return;

            animator.SetBool(_isDeadHash, isDead);

            if (isDead && animator.HasParameterOfType(speedParam, AnimatorControllerParameterType.Float))
                animator.SetFloat(_speedHash, 0f);

            if (!isDead)
            {
                // If you ever reuse the same object without despawn, clear routines & restore visuals
                _deadApplied = false;
                animator.speed = 1f;

                if (_sinkRoutine != null) { StopCoroutine(_sinkRoutine); _sinkRoutine = null; }
                if (_despawnRoutine != null) { StopCoroutine(_despawnRoutine); _despawnRoutine = null; }

                if (modelRoot)
                {
                    modelRoot.localPosition = _aliveModelLocalPos;
                    modelRoot.localRotation = _aliveModelLocalRot;
                }

                return;
            }

            bool preserveModelLocalPose = false;
            if (_initialSpawnSync)
            {
                ForceDeadPoseInstant();
                preserveModelLocalPose = true;
            }

            if (_deadApplied) return;
            _deadApplied = true;

            ApplyFreeze();
            PlaceCorpseNow(preserveModelLocalPose);

            // Server owns corpse lifetime + sinking (NetworkTransform replicates root movement)
            if (IsServer)
            {
                // Make sink end exactly at despawn time (optional, but matches your desired 25s+5s=30s behaviour)
                if (autoMatchSinkToDespawnDelay && sinkDuration > 0f)
                    sinkStartDelay = Mathf.Max(0f, corpseDespawnDelaySeconds - sinkDuration);

                if (_sinkRoutine != null) { StopCoroutine(_sinkRoutine); _sinkRoutine = null; }
                if (_despawnRoutine != null) { StopCoroutine(_despawnRoutine); _despawnRoutine = null; }

                // Start sink if configured
                if (sinkDuration > 0f && sinkDistance != 0f)
                    _sinkRoutine = StartCoroutine(SinkAfterDelay());

                // Always despawn/destroy after corpse lifetime (THIS is what you were missing)
                _despawnRoutine = StartCoroutine(DespawnAfterDelay());
            }
        }

        private void ForceDeadPoseInstant()
        {
            if (!animator) return;

            animator.Update(0f);
            var state = animator.GetCurrentAnimatorStateInfo(0);
            if (animator.IsInTransition(0))
            {
                var next = animator.GetNextAnimatorStateInfo(0);
                if (next.fullPathHash != 0) state = next;
            }

            animator.Play(state.fullPathHash, 0, 1f);
            animator.Update(0f);
            animator.speed = 0f;
        }

        private void ApplyFreeze()
        {
            if (enemyAgent) enemyAgent.enabled = false;

            if (agent && agent.enabled && agent.isOnNavMesh)
            {
                agent.ResetPath();
                agent.isStopped = true;
                agent.updatePosition = false;
                agent.updateRotation = false;
            }

            if (freezeAllRigidbodies)
            {
                var rbs = GetComponentsInChildren<Rigidbody>(true);
                foreach (var rb in rbs)
                {
                    if (!rb) continue;
                    if (!rb.isKinematic)
                    {
                        rb.linearVelocity = Vector3.zero;
                        rb.angularVelocity = Vector3.zero;
                    }
                    rb.isKinematic = true;
                    rb.constraints = RigidbodyConstraints.FreezeAll;
                    rb.detectCollisions = false;
                }
            }

            if (disableAllColliders)
            {
                var cols = GetComponentsInChildren<Collider>(true);
                foreach (var c in cols)
                {
                    if (!c) continue;
                    c.enabled = false;
                }
            }
        }

        private void PlaceCorpseNow(bool preserveModelLocalPose)
        {
            if (!modelRoot) return;

            if (!preserveModelLocalPose)
                modelRoot.localPosition = _aliveModelLocalPos + deadModelLocalOffset;

            if (!TryRayToGround(transform.position, out var centerHit))
                return;

            if (snapRootToGroundOnDeath && IsServer)
            {
                var p = transform.position;
                p.y = centerHit.point.y + groundLift;
                transform.position = p;
            }

            if (!TryRayToGround(transform.position, out centerHit))
                return;

            Vector3 planeNormal = centerHit.normal;

            if (alignToSlopeOnDeath)
            {
                bool okA = TryRayToGround(transform.position + transform.forward * slopeProbeRadius, out var hitF);
                bool okB = TryRayToGround(transform.position + transform.right   * slopeProbeRadius, out var hitR);

                if (okA && okB)
                {
                    var a = hitF.point - centerHit.point;
                    var b = hitR.point - centerHit.point;
                    var n = Vector3.Cross(a, b).normalized;
                    if (n.sqrMagnitude > 0.001f) planeNormal = n;

                    if (Vector3.Dot(planeNormal, Vector3.up) < 0f) planeNormal = -planeNormal;
                }

                Vector3 fwd = transform.forward;
                fwd = Vector3.ProjectOnPlane(fwd, planeNormal);
                if (fwd.sqrMagnitude < 0.0001f)
                    fwd = Vector3.ProjectOnPlane(transform.right, planeNormal);

                fwd.Normalize();

                Quaternion targetWorldRot = Quaternion.LookRotation(fwd, planeNormal);
                modelRoot.rotation = targetWorldRot;
            }

            LiftModelOutOfGround();
        }

        private void LiftModelOutOfGround()
        {
            if (!modelRoot) return;

            var rends = modelRoot.GetComponentsInChildren<Renderer>(true);
            if (rends == null || rends.Length == 0) return;

            Bounds b = rends[0].bounds;
            for (int i = 1; i < rends.Length; i++)
                if (rends[i]) b.Encapsulate(rends[i].bounds);

            float y = b.min.y + 0.01f;
            Vector3[] corners =
            {
                new Vector3(b.min.x, y, b.min.z),
                new Vector3(b.min.x, y, b.max.z),
                new Vector3(b.max.x, y, b.min.z),
                new Vector3(b.max.x, y, b.max.z),
            };

            float maxPenetration = 0f;

            for (int i = 0; i < corners.Length; i++)
            {
                Vector3 c = corners[i];
                Vector3 start = c + Vector3.up * rayUp;

                if (Physics.Raycast(start, Vector3.down, out var hit, rayUp + rayDown, groundMask, QueryTriggerInteraction.Ignore))
                {
                    float desiredY = hit.point.y + groundLift + penetrationSafetyLift;
                    float penetration = desiredY - c.y;
                    if (penetration > maxPenetration)
                        maxPenetration = penetration;
                }
            }

            if (maxPenetration > 0f)
                modelRoot.position += Vector3.up * maxPenetration;
        }

        private bool TryRayToGround(Vector3 from, out RaycastHit hit)
        {
            Vector3 start = from + Vector3.up * rayUp;
            float len = rayUp + rayDown;
            return Physics.Raycast(start, Vector3.down, out hit, len, groundMask, QueryTriggerInteraction.Ignore);
        }

        private IEnumerator SinkAfterDelay()
        {
            yield return new WaitForSeconds(sinkStartDelay);

            if (!NetworkObject || !NetworkObject.IsSpawned) yield break;

            Vector3 start = transform.position;
            Vector3 end   = start + Vector3.down * sinkDistance;

            float t = 0f;
            while (t < sinkDuration)
            {
                // If we got despawned while waiting, stop immediately
                if (!NetworkObject || !NetworkObject.IsSpawned) yield break;

                t += Time.deltaTime;
                float a = Mathf.Clamp01(t / sinkDuration);
                transform.position = Vector3.Lerp(start, end, a);
                yield return null;
            }

            transform.position = end;
        }

        private IEnumerator DespawnAfterDelay()
        {
            yield return new WaitForSeconds(corpseDespawnDelaySeconds);

            if (!IsServer) yield break;

            // If already despawned/destroyed, nothing to do
            if (!NetworkObject || !NetworkObject.IsSpawned) yield break;

            // Despawn + destroy so the spawner’s slot.instance becomes null.
            NetworkObject.Despawn(true);
        }
    }

    internal static class AnimatorParamUtil
    {
        public static bool HasParameterOfType(this Animator animator, string name, AnimatorControllerParameterType type)
        {
            if (animator == null) return false;
            foreach (var p in animator.parameters)
                if (p.type == type && p.name == name) return true;
            return false;
        }
    }
}
