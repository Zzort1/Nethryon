using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Netcode;
using Riviana.Domain;
using Riviana.Client.AI;

namespace Riviana.Client
{
    /// <summary>
    /// "Up" sword swing = VERTICAL-PLANE SECTOR (overhead slice), FRONT-ONLY.
    ///
    /// Sector lives in a vertical plane aligned to the player's yaw (forward-on-ground) + world up.
    /// - planeNormal ~= "right" of yaw
    /// - aimInPlane comes from owner-sent pitched aim at impact time (aim-at-impact),
    ///   unless lockAimAtCastTime is true.
    ///
    /// FRONT-ONLY rule:
    /// - Any candidate direction in the plane must have positive dot with yawFlat (in front half-space).
    ///   So this ability will not hit behind the player.
    /// </summary>
    public sealed class SwordSwingUpAbilityHandler : MonoBehaviour, IAbilityHandler, ITargetOptionalAbility
    {
        [Header("Identity")]
        [SerializeField] private string abilityId = "sword_swing_up_1h";
        [SerializeField] private float defaultCooldown = 4f;

        public string AbilityId => abilityId;
        public float DefaultCooldown => defaultCooldown;

        [Header("Melee Shape (VERTICAL PLANE SECTOR)")]
        [SerializeField] private float range = 6.0f;

        [Range(10f, 180f)]
        [SerializeField] private float arcDegrees = 110f;

        [Tooltip("World-space height offset from caster.position where the swing origin is anchored.")]
        [SerializeField] private float heightOffset = 1.0f;

        [Tooltip("Thickness out of the swing plane (left/right). Bigger = easier to hit off-center.")]
        [SerializeField] private float lateralTolerance = 1.25f;

        [Tooltip("Optional extra vertical clamp vs origin (rarely needed). If <= 0, ignored.")]
        [SerializeField] private float verticalTolerance = 0f;

        [Header("Front-only clamp")]
        [Tooltip("Min dot with yawFlat to be considered 'in front'. 0 = exactly half-space. Use 0.05..0.2 to be stricter.")]
        [SerializeField] private float minForwardDot = 0.01f;

        [Header("Timing")]
        [SerializeField] private float hitDelaySeconds = 0.5f;

        [Header("Sync / Fairness")]
        [Tooltip("If true, aim is locked at cast time. If false, aim is captured at impact time via impact-aim replication.")]
        [SerializeField] private bool lockAimAtCastTime = false;

        [Header("Perf")]
        [SerializeField] private int maxColliders = 32;

        private AbilityConfig _cfg;
        private Collider[] _overlap;

        [Header("Audio/VFX (networked)")]
        [SerializeField] private SwordSwingUpNetSfx netSfx; // assign on player prefab
        [SerializeField] private float sweepDurationSeconds = 0.15f;

        [Header("Audio timing")]
        [SerializeField] private float swishLeadSeconds = 0.15f;

        // Server-only swing sequence for deduping swish
        private uint _serverSwingSeq = 0;

        // Server storage: aim for a given swing sequence (set by ImpactAimServerRpc via router)
        private readonly Dictionary<uint, Vector3> _impactAimBySeq = new Dictionary<uint, Vector3>(16);

        private struct HitSnapshot
        {
            public Health hp;
            public Vector3 hitPos;
            public float signedAngleDeg;
        }

        private struct PlaneAim
        {
            public Vector3 origin;
            public Vector3 planeNormal; // right of yaw
            public Vector3 aimInPlane;  // pitched aim projected into plane
            public Vector3 yawFlat;     // forward on ground
        }

        public void Configure(AbilityContext ctx, AbilityConfig cfg)
        {
            _cfg = cfg ?? ctx.GetConfigOrNull(abilityId);
            _overlap = new Collider[Mathf.Max(8, maxColliders)];
        }

        public float Cast(AbilityContext ctx, Transform target)
        {
            if (!NetworkManager.Singleton || !NetworkManager.Singleton.IsServer)
                return CooldownToConsume();

            Server_BeginSwing(ctx);
            return CooldownToConsume();
        }

        /// <summary>
        /// Server-only: starts the swing timeline and returns a unique swing sequence id.
        /// If lockAimAtCastTime=false, we request impact aim from the owner and use it at hit time.
        /// </summary>
        public uint Server_BeginSwing(AbilityContext ctx)
        {
            if (!NetworkManager.Singleton || !NetworkManager.Singleton.IsServer)
                return 0;

            _serverSwingSeq++;

            if (lockAimAtCastTime)
            {
                Vector3 lockedAim3D = GetAim3DNow(ctx);
                if (lockedAim3D.sqrMagnitude > 0.0001f)
                    _impactAimBySeq[_serverSwingSeq] = lockedAim3D.normalized;
            }
            else
            {
                var net = ctx.caster ? ctx.caster.GetComponentInParent<PlayerAbilityNet>() : null;
                if (net != null)
                    net.ServerScheduleImpactAimForOwner(abilityId, _serverSwingSeq, hitDelaySeconds);
            }

            Debug.Log($"[SwordSwingUp] SERVER BeginSwing swingSeq={_serverSwingSeq} hitDelay={hitDelaySeconds:0.000}s arc={arcDegrees:0.0} range={range:0.0} frontMinDot={minForwardDot:0.00} lockAimAtCastTime={lockAimAtCastTime}");

            StartCoroutine(Server_DoSwingAfterDelay(ctx, _serverSwingSeq));
            return _serverSwingSeq;
        }

        /// <summary>
        /// Server-only: stores the aim that should be used at impact for a given swing.
        /// PlayerAbilityNet.ImpactAimServerRpc should route here for abilityId == "sword_swing_up_1h".
        /// </summary>
        public void Server_SetImpactAim(uint swingSeq, Vector3 aimForward3D)
        {
            if (!NetworkManager.Singleton || !NetworkManager.Singleton.IsServer) return;
            if (aimForward3D.sqrMagnitude < 0.0001f) return;

            _impactAimBySeq[swingSeq] = aimForward3D.normalized;
        }

        private IEnumerator Server_DoSwingAfterDelay(AbilityContext ctx, uint swingSeq)
        {
            float swishTime = Mathf.Max(0f, hitDelaySeconds - Mathf.Max(0f, swishLeadSeconds));
            if (swishTime > 0f)
                yield return new WaitForSeconds(swishTime);

            if (netSfx && ctx.caster)
                netSfx.Server_BroadcastSwishOnce(ctx.caster.position + Vector3.up * heightOffset, swingSeq);

            float remainingToImpact = Mathf.Max(0f, hitDelaySeconds - swishTime);
            if (remainingToImpact > 0f)
                yield return new WaitForSeconds(remainingToImpact);

            Vector3 aim3D;
            if (!_impactAimBySeq.TryGetValue(swingSeq, out aim3D) || aim3D.sqrMagnitude < 0.0001f)
                aim3D = GetAim3DNow(ctx);

            _impactAimBySeq.Remove(swingSeq);

            PlaneAim aim = BuildVerticalPlaneAim(ctx, aim3D);

            var hits = CollectHitsSnapshot_VerticalPlaneSector_FrontOnly(ctx, aim);
            if (hits.Count == 0)
            {
                Debug.Log("[SwordSwingUp] No enemies hit (in range/arc).");
                yield break;
            }

            // Sweep order: right-to-left across the plane (positive angles first around planeNormal)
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

        private PlaneAim BuildVerticalPlaneAim(AbilityContext ctx, Vector3 aim3D)
        {
            Vector3 origin = (ctx.caster ? ctx.caster.position : Vector3.zero) + Vector3.up * heightOffset;

            // yawFlat derived from aim's XZ (camera yaw), stable even when aiming up/down
            Vector3 yawFlat = new Vector3(aim3D.x, 0f, aim3D.z);
            if (yawFlat.sqrMagnitude < 0.0001f && ctx.caster)
                yawFlat = new Vector3(ctx.caster.forward.x, 0f, ctx.caster.forward.z);
            if (yawFlat.sqrMagnitude < 0.0001f)
                yawFlat = Vector3.forward;
            yawFlat.Normalize();

            // vertical plane normal = right vector
            Vector3 planeNormal = Vector3.Cross(Vector3.up, yawFlat);
            if (planeNormal.sqrMagnitude < 0.0001f) planeNormal = Vector3.right;
            planeNormal.Normalize();

            // aim direction constrained to the vertical plane
            Vector3 aimInPlane = Vector3.ProjectOnPlane(aim3D, planeNormal);
            if (aimInPlane.sqrMagnitude < 0.0001f)
                aimInPlane = (yawFlat + Vector3.up * 0.25f);

            aimInPlane.Normalize();

            // Enforce front-only even for center aim: if aim points backward in plane, clamp it to "up".
            if (Vector3.Dot(yawFlat, aimInPlane) < minForwardDot)
            {
                Vector3 upInPlane = Vector3.ProjectOnPlane(Vector3.up, planeNormal);
                if (upInPlane.sqrMagnitude < 0.0001f) upInPlane = Vector3.up;
                aimInPlane = upInPlane.normalized;
            }

            return new PlaneAim
            {
                origin = origin,
                planeNormal = planeNormal,
                aimInPlane = aimInPlane,
                yawFlat = yawFlat
            };
        }

        private List<HitSnapshot> CollectHitsSnapshot_VerticalPlaneSector_FrontOnly(AbilityContext ctx, PlaneAim aim)
        {
            float usedRange = (_cfg != null && _cfg.castRange > 0f) ? _cfg.castRange : range;

            // broadphase sphere centered in front
            Vector3 broadCenter = aim.origin + aim.yawFlat * (usedRange * 0.6f);
            int count = Physics.OverlapSphereNonAlloc(broadCenter, usedRange, _overlap, ctx.enemyLayer, QueryTriggerInteraction.Ignore);

            float cosThreshold = Mathf.Cos((arcDegrees * 0.5f) * Mathf.Deg2Rad);

            var hits = new List<HitSnapshot>(Mathf.Min(count, 16));

            int rejNoHp = 0, rejDead = 0, rejLat = 0, rejVert = 0, rejDist = 0, rejBehind = 0, rejDot = 0;

            for (int i = 0; i < count; i++)
            {
                var col = _overlap[i];
                if (!col) continue;

                var hp = col.GetComponentInParent<Health>();
                if (!hp) { rejNoHp++; continue; }
                if (hp.IsDead) { rejDead++; continue; }

                Vector3 targetPos = col.bounds.center;
                Vector3 v = targetPos - aim.origin;

                if (verticalTolerance > 0f && Mathf.Abs(v.y) > verticalTolerance) { rejVert++; continue; }

                // lateral thickness out of the swing plane
                float lateral = Mathf.Abs(Vector3.Dot(v, aim.planeNormal));
                if (lateral > lateralTolerance) { rejLat++; continue; }

                // project into vertical plane
                Vector3 vPlane = v - aim.planeNormal * Vector3.Dot(v, aim.planeNormal);

                float dist = vPlane.magnitude;
                if (dist > usedRange || dist < 0.0001f) { rejDist++; continue; }

                Vector3 dirPlane = vPlane / dist;

                // FRONT-ONLY: must be in front half-space of yawFlat
                float frontDot = Vector3.Dot(aim.yawFlat, dirPlane);
                if (frontDot < minForwardDot) { rejBehind++; continue; }

                // sector arc within the plane around aimInPlane
                float dot = Vector3.Dot(aim.aimInPlane, dirPlane);
                if (dot < cosThreshold) { rejDot++; continue; }

                float signedAngle = Vector3.SignedAngle(aim.aimInPlane, dirPlane, aim.planeNormal);

                hits.Add(new HitSnapshot
                {
                    hp = hp,
                    hitPos = targetPos,
                    signedAngleDeg = signedAngle
                });
            }

            Debug.Log($"[SwordSwingUp] VerticalPlane overlapCount={count} hits={hits.Count} rej(noHp={rejNoHp}, dead={rejDead}, lat={rejLat}, vert={rejVert}, dist={rejDist}, behind={rejBehind}, dot={rejDot}) " +
                      $"origin={aim.origin} planeNormal={aim.planeNormal} aimInPlane={aim.aimInPlane} yawFlat={aim.yawFlat}");

            return hits;
        }

        private Vector3 GetAim3DNow(AbilityContext ctx)
        {
            // Server fallback. Real aim should come from owner impact-aim packet.
            Vector3 a = (ctx.caster ? ctx.caster.forward : Vector3.forward);
            if (a.sqrMagnitude < 0.0001f) a = Vector3.forward;
            return a.normalized;
        }

        private float CooldownToConsume()
            => (_cfg != null && _cfg.cooldown > 0f) ? _cfg.cooldown : DefaultCooldown;

        private static ulong ResolveAttackerClientId(Transform caster)
        {
            var casterNO = caster ? caster.GetComponentInParent<NetworkObject>() : null;
            return casterNO ? casterNO.OwnerClientId : ulong.MaxValue;
        }

        // Debug read-only accessors (for gizmos)
        public float Debug_Range => range;
        public float Debug_ArcDegrees => arcDegrees;
        public float Debug_HeightOffset => heightOffset;
        public float Debug_LateralTolerance => lateralTolerance;
        public float Debug_VerticalTolerance => verticalTolerance;
        public float Debug_MinForwardDot => minForwardDot;

        // Router can use this if desired
        public float Debug_HitDelaySeconds => hitDelaySeconds;
    }
}
