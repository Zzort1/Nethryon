using UnityEngine;
using UnityEngine.AI;

namespace Riviana.Client.AI
{
    [DisallowMultipleComponent]
    public sealed class ModelGroundingVisual : MonoBehaviour
    {
        [SerializeField] private Transform modelRoot; // your mesh/armature root
        [SerializeField] private LayerMask groundMask = ~0;

        [Header("Ray")]
        [SerializeField] private float rayUp = 1.5f;
        [SerializeField] private float rayDown = 6f;

        [Header("Offset")]
        [Tooltip("Extra lift above ground to avoid z-fighting.")]
        [SerializeField] private float lift = 0.02f;

        [Tooltip("Smooth time (0 = snap).")]
        [SerializeField] private float smooth = 0.08f;

        [Header("Slope Tilt (visual)")]
        [SerializeField] private bool alignToSlope = true;
        [SerializeField] private float slopeProbeRadius = 0.35f;

        // Optional: if you want to disable when agent is off-mesh etc.
        [SerializeField] private NavMeshAgent agent;

        float _velY;
        Vector3 _velPos;

        void Awake()
        {
            if (!modelRoot) modelRoot = GetComponentInChildren<Animator>()?.transform;
            if (!agent) agent = GetComponent<NavMeshAgent>();
        }

        void LateUpdate()
        {
            if (!modelRoot) return;

            // If you prefer: only do this when agent is moving / on navmesh.
            if (agent && agent.enabled && !agent.isOnNavMesh) return;

            if (!TryRayToGround(transform.position, out var centerHit)) return;

            // --- vertical grounding (visual-only) ---
            // We set modelRoot world Y to match ground Y + lift, but keep its X/Z.
            Vector3 cur = modelRoot.position;
            float targetY = centerHit.point.y + lift;

            if (smooth <= 0f)
                modelRoot.position = new Vector3(cur.x, targetY, cur.z);
            else
                modelRoot.position = Vector3.SmoothDamp(cur, new Vector3(cur.x, targetY, cur.z), ref _velPos, smooth);

            // --- slope tilt (visual-only) ---
            if (!alignToSlope) return;

            Vector3 planeNormal = centerHit.normal;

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

            Quaternion targetRot = Quaternion.LookRotation(fwd, planeNormal);

            if (smooth <= 0f)
                modelRoot.rotation = targetRot;
            else
                modelRoot.rotation = Quaternion.Slerp(modelRoot.rotation, targetRot, Time.deltaTime / Mathf.Max(0.0001f, smooth));
        }

        bool TryRayToGround(Vector3 from, out RaycastHit hit)
        {
            Vector3 start = from + Vector3.up * rayUp;
            float len = rayUp + rayDown;
            return Physics.Raycast(start, Vector3.down, out hit, len, groundMask, QueryTriggerInteraction.Ignore);
        }
    }
}
