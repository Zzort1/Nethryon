using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Riviana.Client
{
    [ExecuteAlways]
    public sealed class SwordSwingUpArcGizmo3D : MonoBehaviour
    {
        [Header("Refs")]
        [SerializeField] private Transform caster;       // usually casterRoot
        [SerializeField] private Transform aimTransform; // pitch-influenced aim (head/chest proxy)

        [Header("Match SwordSwingUpAbilityHandler (vertical plane)")]
        [SerializeField] private float range = 6f;
        [Range(10f, 180f)] [SerializeField] private float arcDegrees = 110f;
        [SerializeField] private float heightOffset = 1f;
        [SerializeField] private float lateralTolerance = 1.25f;
        [SerializeField] private float verticalTolerance = 0f;
        [SerializeField] private float minForwardDot = 0.01f;

        [Header("Draw")]
        [SerializeField] private bool drawInPlayModeOnly = true;
        [SerializeField] private int arcSegments = 28;
        [SerializeField] private int ribEveryNSegments = 3;
        [SerializeField] private bool drawOverlapSphere = true;
        [SerializeField] private bool drawArcBand = true;

        [SerializeField] private SwordSwingUpAbilityHandler handler;

        private void OnDrawGizmos()
        {
            if (drawInPlayModeOnly && !Application.isPlaying) return;

            Transform c = caster ? caster : transform;
            Transform a = aimTransform ? aimTransform : c;

            // Mirror handler values if assigned
            if (handler)
            {
                range = handler.Debug_Range;
                arcDegrees = handler.Debug_ArcDegrees;
                heightOffset = handler.Debug_HeightOffset;
                lateralTolerance = handler.Debug_LateralTolerance;
                verticalTolerance = handler.Debug_VerticalTolerance;
                minForwardDot = handler.Debug_MinForwardDot;
            }

            Vector3 aim3D = a.forward.sqrMagnitude > 0.0001f ? a.forward : c.forward;
            if (aim3D.sqrMagnitude < 0.0001f) aim3D = Vector3.forward;
            aim3D.Normalize();

            // yawFlat from aim xz
            Vector3 yawFlat = new Vector3(aim3D.x, 0f, aim3D.z);
            if (yawFlat.sqrMagnitude < 0.0001f)
                yawFlat = new Vector3(c.forward.x, 0f, c.forward.z);
            if (yawFlat.sqrMagnitude < 0.0001f)
                yawFlat = Vector3.forward;
            yawFlat.Normalize();

            // plane normal = right
            Vector3 planeNormal = Vector3.Cross(Vector3.up, yawFlat);
            if (planeNormal.sqrMagnitude < 0.0001f) planeNormal = Vector3.right;
            planeNormal.Normalize();

            // aim in plane (pitched)
            Vector3 aimInPlane = Vector3.ProjectOnPlane(aim3D, planeNormal);
            if (aimInPlane.sqrMagnitude < 0.0001f)
                aimInPlane = (yawFlat + Vector3.up * 0.25f);
            aimInPlane.Normalize();

            // clamp center aim front-only (same as handler)
            if (Vector3.Dot(yawFlat, aimInPlane) < minForwardDot)
            {
                Vector3 upInPlane = Vector3.ProjectOnPlane(Vector3.up, planeNormal);
                if (upInPlane.sqrMagnitude < 0.0001f) upInPlane = Vector3.up;
                aimInPlane = upInPlane.normalized;
            }

            Vector3 origin = c.position + Vector3.up * heightOffset;

            // lateral slab offsets (left/right out of plane)
            Vector3 slabL = origin - planeNormal * lateralTolerance;
            Vector3 slabR = origin + planeNormal * lateralTolerance;

            float halfArc = arcDegrees * 0.5f;
            int seg = Mathf.Max(6, arcSegments);
            int ribStep = Mathf.Max(1, ribEveryNSegments);

            // origin marker
            Gizmos.color = Color.magenta;
            Gizmos.DrawLine(c.position, origin);
            Gizmos.DrawSphere(origin, 0.05f);

            // draw yaw + aim
            Gizmos.color = Color.blue;
            Gizmos.DrawLine(origin, origin + yawFlat * Mathf.Max(1f, range));
            Gizmos.color = Color.white;
            Gizmos.DrawLine(origin, origin + aim3D * Mathf.Max(1f, range));

            // plane normal
            Gizmos.color = new Color(1f, 0.9f, 0.2f, 1f);
            Gizmos.DrawLine(origin, origin + planeNormal * Mathf.Max(0.5f, lateralTolerance));

            // optional vertical clamp indicator
            if (verticalTolerance > 0f)
            {
                Gizmos.color = new Color(1f, 0.4f, 1f, 1f);
                Gizmos.DrawLine(origin + Vector3.up * verticalTolerance, origin - Vector3.up * verticalTolerance);
            }

            // arc band (slab)
            if (drawArcBand)
            {
                Vector3 prevL = Vector3.zero, prevR = Vector3.zero;
                bool hasPrev = false;

                for (int i = 0; i <= seg; i++)
                {
                    float t = i / (float)seg;
                    float ang = Mathf.Lerp(-halfArc, halfArc, t);

                    // rotate within vertical plane around planeNormal
                    Vector3 dir = Quaternion.AngleAxis(ang, planeNormal) * aimInPlane;
                    if (dir.sqrMagnitude < 0.0001f) dir = yawFlat;
                    dir.Normalize();

                    // FRONT-ONLY clip for drawing (match handler half-space)
                    if (Vector3.Dot(yawFlat, dir) < minForwardDot)
                    {
                        Vector3 upInPlane = Vector3.ProjectOnPlane(Vector3.up, planeNormal);
                        if (upInPlane.sqrMagnitude < 0.0001f) upInPlane = Vector3.up;
                        dir = upInPlane.normalized;
                    }

                    Vector3 pL = slabL + dir * range;
                    Vector3 pR = slabR + dir * range;

                    Gizmos.color = new Color(0f, 1f, 0.4f, 1f);
                    if (hasPrev)
                    {
                        Gizmos.DrawLine(prevL, pL);
                        Gizmos.DrawLine(prevR, pR);
                    }

                    if (i % ribStep == 0)
                    {
                        Gizmos.color = new Color(0f, 0.8f, 1f, 1f);
                        Gizmos.DrawLine(pL, pR);
                    }

                    prevL = pL;
                    prevR = pR;
                    hasPrev = true;
                }

                // boundary rays
                Vector3 leftDir = Quaternion.AngleAxis(-halfArc, planeNormal) * aimInPlane;
                Vector3 rightDir = Quaternion.AngleAxis(halfArc, planeNormal) * aimInPlane;

                if (Vector3.Dot(yawFlat, leftDir) < minForwardDot)
                    leftDir = Vector3.ProjectOnPlane(Vector3.up, planeNormal).normalized;
                if (Vector3.Dot(yawFlat, rightDir) < minForwardDot)
                    rightDir = Vector3.ProjectOnPlane(Vector3.up, planeNormal).normalized;

                Gizmos.color = Color.cyan;
                Gizmos.DrawLine(origin, origin + leftDir.normalized * range);
                Gizmos.DrawLine(origin, origin + rightDir.normalized * range);

                // show slab thickness at origin
                Gizmos.color = new Color(1f, 0.9f, 0.2f, 1f);
                Gizmos.DrawLine(slabL, slabR);
            }

            // overlap sphere (broadphase)
            if (drawOverlapSphere)
            {
                Vector3 center = origin + yawFlat * (range * 0.6f);
                Gizmos.color = new Color(1f, 0.2f, 0.2f, 0.9f);
                Gizmos.DrawWireSphere(center, range);
            }

#if UNITY_EDITOR
            Handles.color = Color.white;
            Handles.Label(origin + Vector3.up * 0.25f,
                $"SwordSwingUp (Vertical Plane)\narc={arcDegrees:0.0}° range={range:0.0}\nlatTol=±{lateralTolerance:0.00}\nminFwdDot={minForwardDot:0.00}");
#endif
        }
    }
}
