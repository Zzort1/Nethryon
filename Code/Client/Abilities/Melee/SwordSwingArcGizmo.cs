using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Riviana.Client
{
    [ExecuteAlways]
    public sealed class SwordSwingArcGizmo3D : MonoBehaviour
    {
        [Header("Refs")]
        [SerializeField] private Transform caster;       // usually casterRoot
        [SerializeField] private Transform aimTransform; // pitch-influenced aim (head/chest proxy)

        [Header("Match SwordSwingAbilityHandler")]
        [SerializeField] private float range = 2f;
        [Range(10f, 180f)] [SerializeField] private float arcDegrees = 110f;
        [SerializeField] private float heightOffset = 1f;
        [SerializeField] private float verticalTolerance = 1.25f;

        [Header("Vertical Aim Influence")]
        [Range(0f, 1f)]
        [Tooltip("0 = no pitch tilt (old flat sector). 1 = full pitch tilt (sector follows head/camera pitch).")]
        [SerializeField] private float verticalEffectiveness = 1f;

        [Header("Draw")]
        [SerializeField] private bool drawInPlayModeOnly = true;
        [SerializeField] private int arcSegments = 28;
        [SerializeField] private int ribEveryNSegments = 3; // fewer ribs = cleaner
        [SerializeField] private bool drawOverlapSphere = true;
        [SerializeField] private bool drawArcBand = true;

        [SerializeField] private SwordSwingAbilityHandler handler;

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
                verticalTolerance = handler.Debug_VerticalTolerance;

                // If you add this getter in handler:
                // public float Debug_VerticalEffectiveness => verticalEffectiveness;
                // ...then it will mirror here automatically.
                // Otherwise you can just tune verticalEffectiveness in this gizmo.
                try
                {
                    verticalEffectiveness = handler.Debug_VerticalEffectiveness;
                }
                catch
                {
                    // ignore if handler doesn't expose it yet
                }
            }

            // Aim3D includes pitch
            Vector3 aim3D = a.forward.sqrMagnitude > 0.0001f ? a.forward : c.forward;
            if (aim3D.sqrMagnitude < 0.0001f) aim3D = Vector3.forward;
            aim3D.Normalize();

            // --- Build tilted sector basis (matches handler) ---

            // Yaw reference (flat) for stable pitch extraction
            Vector3 yawFlat = new Vector3(aim3D.x, 0f, aim3D.z);
            if (yawFlat.sqrMagnitude < 0.0001f)
                yawFlat = new Vector3(c.forward.x, 0f, c.forward.z);

            if (yawFlat.sqrMagnitude < 0.0001f)
                yawFlat = Vector3.forward;

            yawFlat.Normalize();

            // Right axis for pitch measurement
            Vector3 right = Vector3.Cross(Vector3.up, yawFlat);
            if (right.sqrMagnitude < 0.0001f) right = Vector3.right;
            right.Normalize();

            // Pitch (scaled by verticalEffectiveness)
            float pitchDegRaw = Vector3.SignedAngle(yawFlat, aim3D, right);
            float pitchDeg = pitchDegRaw * Mathf.Clamp01(verticalEffectiveness);

            // Sector axis (tilted "up" axis)
            Vector3 axis = Quaternion.AngleAxis(pitchDeg, right) * Vector3.up;
            if (axis.sqrMagnitude < 0.0001f) axis = Vector3.up;
            axis.Normalize();

            // Aim projected into plane perpendicular to axis
            Vector3 aimInPlane = Vector3.ProjectOnPlane(aim3D, axis);
            if (aimInPlane.sqrMagnitude < 0.0001f)
                aimInPlane = Vector3.ProjectOnPlane(yawFlat, axis);
            if (aimInPlane.sqrMagnitude < 0.0001f)
                aimInPlane = yawFlat;

            aimInPlane.Normalize();

            // Origin + slab thickness along AXIS (not world up)
            Vector3 origin = c.position + Vector3.up * heightOffset;
            Vector3 originTop = origin + axis * verticalTolerance;
            Vector3 originBot = origin - axis * verticalTolerance;

            float halfArc = arcDegrees * 0.5f;
            int seg = Mathf.Max(6, arcSegments);
            int ribStep = Mathf.Max(1, ribEveryNSegments);

            // Height indicator line
            Gizmos.color = Color.magenta;
            Gizmos.DrawLine(c.position, origin);
            Gizmos.DrawSphere(origin, 0.05f);

            // Draw yawFlat + aim3D
            Gizmos.color = Color.blue;
            Gizmos.DrawLine(origin, origin + yawFlat * Mathf.Max(1f, range));

            Gizmos.color = Color.white;
            Gizmos.DrawLine(origin, origin + aim3D * Mathf.Max(1f, range));

            // Draw axis
            Gizmos.color = new Color(1f, 0.9f, 0.2f, 1f); // yellow
            Gizmos.DrawLine(origin, origin + axis * Mathf.Max(0.5f, verticalTolerance));

            // Arc band (3D slab)
            if (drawArcBand)
            {
                Gizmos.color = new Color(0f, 1f, 0.4f, 1f); // green
                Vector3 prevTop = Vector3.zero, prevBot = Vector3.zero;

                for (int i = 0; i <= seg; i++)
                {
                    float t = i / (float)seg;
                    float ang = Mathf.Lerp(-halfArc, halfArc, t);

                    // Rotate around the tilted axis (NOT world up)
                    Vector3 dir = Quaternion.AngleAxis(ang, axis) * aimInPlane;

                    Vector3 pTop = originTop + dir * range;
                    Vector3 pBot = originBot + dir * range;

                    if (i > 0)
                    {
                        Gizmos.DrawLine(prevTop, pTop);
                        Gizmos.DrawLine(prevBot, pBot);
                    }

                    if (i % ribStep == 0)
                    {
                        Gizmos.color = new Color(0f, 0.8f, 1f, 1f); // cyan ribs
                        Gizmos.DrawLine(pBot, pTop);
                        Gizmos.color = new Color(0f, 1f, 0.4f, 1f); // back to green
                    }

                    prevTop = pTop;
                    prevBot = pBot;
                }

                // Boundary rays at middle plane
                Vector3 leftDir = Quaternion.AngleAxis(-halfArc, axis) * aimInPlane;
                Vector3 rightDir2 = Quaternion.AngleAxis(halfArc, axis) * aimInPlane;

                Gizmos.color = Color.cyan;
                Gizmos.DrawLine(origin, origin + leftDir * range);
                Gizmos.DrawLine(origin, origin + rightDir2 * range);

                // Connect origin top/bot so the “slab” is obvious
                Gizmos.color = new Color(1f, 0.9f, 0.2f, 1f); // yellow
                Gizmos.DrawLine(originBot, originTop);
            }

            // Overlap sphere (broadphase sampling volume)
            if (drawOverlapSphere)
            {
                Vector3 center = origin + aimInPlane * (range * 0.6f);
                Gizmos.color = new Color(1f, 0.2f, 0.2f, 0.9f); // red
                Gizmos.DrawWireSphere(center, range);
            }

#if UNITY_EDITOR
            Handles.color = Color.white;
            Handles.Label(origin + Vector3.up * 0.25f,
                $"SwordSwing\npitchRaw={pitchDegRaw:0.0}°\npitchUsed={pitchDeg:0.0}°\nvertEff={verticalEffectiveness:0.00}\nvtol=±{verticalTolerance:0.00}");
#endif
        }
    }
}
