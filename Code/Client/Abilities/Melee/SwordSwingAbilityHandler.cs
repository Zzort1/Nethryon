using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Netcode;
using Riviana.Domain;
using Riviana.Client.AI;

namespace Riviana.Client
{
    public sealed class SwordSwingAbilityHandler : MonoBehaviour, IAbilityHandler, ITargetOptionalAbility
    {
        [Header("Identity")]
        [SerializeField] private string abilityId = "sword_swing_1h";
        [SerializeField] private float defaultCooldown = 0.8f;

        public string AbilityId => abilityId;
        public float DefaultCooldown => defaultCooldown;

        [Header("Melee Shape (TILTED SECTOR)")]
        [SerializeField] private float range = 2.0f;

        [Range(10f, 180f)]
        [SerializeField] private float arcDegrees = 110f;

        [Tooltip("World-space height offset from caster.position where the swing sector is centered (chest height).")]
        [SerializeField] private float heightOffset = 1.0f;

        [Tooltip("Thickness of the sector along the sector plane axis (like a 'slab').")]
        [SerializeField] private float verticalTolerance = 1.25f;

        [Header("Timing")]
        [SerializeField] private float hitDelaySeconds = 0.15f;

        [Header("Perf")]
        [SerializeField] private int maxColliders = 32;

        private AbilityConfig _cfg;
        private Collider[] _overlap;

        [Header("Audio/VFX (networked)")]
        [SerializeField] private SwordSwingNetSfx netSfx; // assign on player prefab
        [SerializeField] private float sweepDurationSeconds = 0.15f;

        [Header("Audio timing")]
        [SerializeField] private float swishLeadSeconds = 0.15f;

        [Header("Vertical Aim Influence")]
        [Range(0f, 1f)]
        [SerializeField] private float verticalEffectiveness = 1f;

        // Server-only swing sequence for deduping swish
        private uint _serverSwingSeq = 0;

        // Server storage: aim for a given swing sequence (set by ImpactAimServerRpc)
        private readonly Dictionary<uint, Vector3> _impactAimBySeq = new Dictionary<uint, Vector3>(16);

        private struct HitSnapshot
        {
            public Health hp;
            public Vector3 hitPos;
            public float signedAngleDeg;
        }

        private struct AimSnapshot
        {
            public Vector3 aim3D;
            public Vector3 axis;
            public Vector3 aimInPlane;
            public Vector3 origin;
        }

        public void Configure(AbilityContext ctx, AbilityConfig cfg)
        {
            _cfg = cfg ?? ctx.GetConfigOrNull(abilityId);
            _overlap = new Collider[Mathf.Max(8, maxColliders)];
        }

        /// <summary>
        /// Legacy: keeps interface compatibility. This still works (aim at cast time via ctx.aimForwardOverride),
        /// but your new router should call Server_BeginSwing + Server_SetImpactAim for aim-at-impact.
        /// </summary>
        public float Cast(AbilityContext ctx, Transform target)
        {
            if (!NetworkManager.Singleton || !NetworkManager.Singleton.IsServer)
                return CooldownToConsume();

            // Treat this as "begin swing" with whatever aim override is currently in ctx.
            Server_BeginSwing(ctx);
            return CooldownToConsume();
        }

        /// <summary>
        /// Server-only: starts the swing timeline and returns a unique swing sequence id.
        /// The router will send impact aim later via Server_SetImpactAim(swingSeq, aim3D).
        /// </summary>
        public uint Server_BeginSwing(AbilityContext ctx)
        {
            if (!NetworkManager.Singleton || !NetworkManager.Singleton.IsServer)
                return 0;

            _serverSwingSeq++;

            Debug.Log($"[SwordSwing] SERVER BeginSwing swingSeq={_serverSwingSeq} hitDelay={hitDelaySeconds:0.000}s arc={arcDegrees} range={range}");

            var net = ctx.caster ? ctx.caster.GetComponentInParent<PlayerAbilityNet>() : null;
            if (net != null)
                net.ServerScheduleImpactAimForOwner(abilityId, _serverSwingSeq, hitDelaySeconds);

            StartCoroutine(Server_DoSwingAfterDelay_ServerAimsAtImpact(ctx, _serverSwingSeq));
            return _serverSwingSeq;
        }

        /// <summary>
        /// Server-only: stores the aim that should be used at impact for a given swing.
        /// Call this from your router's ImpactAimServerRpc.
        /// </summary>
        public void Server_SetImpactAim(uint swingSeq, Vector3 aimForward3D)
        {
            if (!NetworkManager.Singleton || !NetworkManager.Singleton.IsServer) return;

            if (aimForward3D.sqrMagnitude < 0.0001f) return;
            _impactAimBySeq[swingSeq] = aimForward3D.normalized;
        }

        private IEnumerator Server_DoSwingAfterDelay_ServerAimsAtImpact(AbilityContext ctx, uint swingSeq)
        {
            // Swish lead-in
            float swishTime = Mathf.Max(0f, hitDelaySeconds - Mathf.Max(0f, swishLeadSeconds));
            if (swishTime > 0f)
                yield return new WaitForSeconds(swishTime);

            if (netSfx)
                netSfx.Server_BroadcastSwishOnce(((ctx.caster ? ctx.caster.position : Vector3.zero) + Vector3.up * heightOffset), swingSeq);

            float remainingToImpact = Mathf.Max(0f, hitDelaySeconds - swishTime);
            if (remainingToImpact > 0f)
                yield return new WaitForSeconds(remainingToImpact);

            // --- Impact moment: use stored aim for this swing ---
            Vector3 aim3D;
            if (!_impactAimBySeq.TryGetValue(swingSeq, out aim3D) || aim3D.sqrMagnitude < 0.0001f)
            {
                // Fallback if aim packet didn't arrive in time
                aim3D = (ctx.caster ? ctx.caster.forward : Vector3.forward);
                if (aim3D.sqrMagnitude < 0.0001f) aim3D = Vector3.forward;
                aim3D.Normalize();
            }

            // Clear to keep dictionary small
            _impactAimBySeq.Remove(swingSeq);

            AimSnapshot aim = ComputeTiltedSectorAim_FromAim(ctx, aim3D);

            var hits = CollectHitsSnapshotTilted(ctx, aim);
            if (hits.Count == 0)
            {
                Debug.Log("[SwordSwing] No enemies hit (in range/arc).");
                yield break;
            }

            // Sweep order: right-to-left (positive angles first)
            hits.Sort((a, b) => b.signedAngleDeg.CompareTo(a.signedAngleDeg));

            float step = (hits.Count <= 1) ? 0f : (sweepDurationSeconds / (hits.Count - 1));

            for (int i = 0; i < hits.Count; i++)
            {
                var h = hits[i];
                if (!h.hp || h.hp.IsDead) continue;

                ulong attackerClientId = ResolveAttackerClientId(ctx.caster);

                var enemyInit = h.hp.GetComponentInParent<EnemyInit>();
                CombatSnapshot defenderSnap = enemyInit ? enemyInit.Snapshot : default;

                var result = CombatMath.ComputeDamage(ctx.playerInit.Snapshot, defenderSnap, _cfg);
                h.hp.ApplyDamageDetailed(result.finalDamage, result.isCrit, h.hitPos, attackerClientId);

                if (netSfx)
                    netSfx.Server_BroadcastRandomImpact(h.hitPos);

                if (step > 0f && i < hits.Count - 1)
                    yield return new WaitForSeconds(step);
            }
        }

        private AimSnapshot ComputeTiltedSectorAim_FromAim(AbilityContext ctx, Vector3 aim3D)
        {
            aim3D = (aim3D.sqrMagnitude < 0.0001f) ? Vector3.forward : aim3D.normalized;

            Vector3 origin = (ctx.caster ? ctx.caster.position : Vector3.zero) + Vector3.up * heightOffset;

            Vector3 yawFlat = new Vector3(aim3D.x, 0f, aim3D.z);
            if (yawFlat.sqrMagnitude < 0.0001f && ctx.caster)
                yawFlat = new Vector3(ctx.caster.forward.x, 0f, ctx.caster.forward.z);

            if (yawFlat.sqrMagnitude < 0.0001f)
                yawFlat = Vector3.forward;

            yawFlat.Normalize();

            Vector3 right = Vector3.Cross(Vector3.up, yawFlat);
            if (right.sqrMagnitude < 0.0001f) right = Vector3.right;
            right.Normalize();

            float pitchDegRaw = Vector3.SignedAngle(yawFlat, aim3D, right);
            float pitchDeg = pitchDegRaw * Mathf.Clamp01(verticalEffectiveness);

            Vector3 axis = Quaternion.AngleAxis(pitchDeg, right) * Vector3.up;
            if (axis.sqrMagnitude < 0.0001f) axis = Vector3.up;
            axis.Normalize();

            Vector3 aimInPlane = Vector3.ProjectOnPlane(aim3D, axis);
            if (aimInPlane.sqrMagnitude < 0.0001f)
                aimInPlane = Vector3.ProjectOnPlane(yawFlat, axis);
            if (aimInPlane.sqrMagnitude < 0.0001f)
                aimInPlane = yawFlat;

            aimInPlane.Normalize();

            return new AimSnapshot
            {
                aim3D = aim3D,
                axis = axis,
                aimInPlane = aimInPlane,
                origin = origin
            };
        }

        private List<HitSnapshot> CollectHitsSnapshotTilted(AbilityContext ctx, AimSnapshot aim)
        {
            float usedRange = (_cfg != null && _cfg.castRange > 0f) ? _cfg.castRange : range;

            Vector3 center = aim.origin + aim.aimInPlane * (usedRange * 0.6f);
            int count = Physics.OverlapSphereNonAlloc(center, usedRange, _overlap, ctx.enemyLayer, QueryTriggerInteraction.Ignore);

            float cosThreshold = Mathf.Cos((arcDegrees * 0.5f) * Mathf.Deg2Rad);

            var hits = new List<HitSnapshot>(Mathf.Min(count, 16));

            for (int i = 0; i < count; i++)
            {
                var col = _overlap[i];
                if (!col) continue;

                var hp = col.GetComponentInParent<Health>();
                if (!hp || hp.IsDead) continue;

                Vector3 targetPos = col.bounds.center;

                Vector3 v = targetPos - aim.origin;

                float axisDist = Mathf.Abs(Vector3.Dot(v, aim.axis));
                if (axisDist > verticalTolerance) continue;

                Vector3 vPlane = v - aim.axis * Vector3.Dot(v, aim.axis);
                float dist = vPlane.magnitude;
                if (dist > usedRange || dist < 0.0001f) continue;

                Vector3 dirPlane = vPlane / dist;

                float dot = Vector3.Dot(aim.aimInPlane, dirPlane);
                if (dot < cosThreshold) continue;

                float signedAngle = Vector3.SignedAngle(aim.aimInPlane, dirPlane, aim.axis);

                hits.Add(new HitSnapshot
                {
                    hp = hp,
                    hitPos = targetPos,
                    signedAngleDeg = signedAngle
                });
            }

            Debug.Log($"[SwordSwing] TiltedSector overlapCount={count} hits={hits.Count} origin={aim.origin} axis={aim.axis} aimInPlane={aim.aimInPlane}");
            return hits;
        }

        private float CooldownToConsume()
            => (_cfg != null && _cfg.cooldown > 0f) ? _cfg.cooldown : DefaultCooldown;

        private static ulong ResolveAttackerClientId(Transform caster)
        {
            var casterNO = caster ? caster.GetComponentInParent<NetworkObject>() : null;
            return casterNO ? casterNO.OwnerClientId : ulong.MaxValue;
        }

        // --- Debug / Gizmo read-only accessors ---
        public float Debug_Range => range;
        public float Debug_ArcDegrees => arcDegrees;
        public float Debug_HeightOffset => heightOffset;
        public float Debug_VerticalTolerance => verticalTolerance;
        public float Debug_VerticalEffectiveness => verticalEffectiveness;

        // Router uses this to schedule the "impact aim" send time
        public float Debug_HitDelaySeconds => hitDelaySeconds;
    }
}
