using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Netcode;
using Riviana.Domain;
using Riviana.Client.AI;

namespace Riviana.Client
{
    public sealed class ShockwaveAbilityHandler : MonoBehaviour, IAbilityHandler, ITargetOptionalAbility
    {
        [Header("Ability Id / Cooldown")]
        [SerializeField] private string abilityId = "ground_shockwave";
        [SerializeField] private float defaultCooldown = 5.0f;
        public string AbilityId => abilityId;
        public float DefaultCooldown => defaultCooldown;

        [Header("Range / Shape")]
        [SerializeField] private float maxRangeMeters = 30f;
        [SerializeField] private float lineWidthMeters = 1f;
        [SerializeField] private float stepMeters = 2f;   // sampling along path
        [SerializeField] private float groundClearanceY = 0.25f;
        [SerializeField] private float groundProbeHeight = 50f;
        [SerializeField] private LayerMask groundMask = ~0;

        [Header("Who gets launched")]
        [SerializeField] private LayerMask knockbackLayers = ~0; // e.g. Enemy layer
        [SerializeField] private bool ignoreCasterBody = true;

        [Header("Timing")]
        [SerializeField] private float ruptureDelaySeconds = 0.08f;

        [Header("Knockback Physics")]
        [SerializeField] private float horizontalLaunchStrength = 12f;
        [SerializeField] private float verticalLaunchStrength = 8f;

        [Header("Aggro")]
        [SerializeField] private bool markAggro = true;

        // ------------------ NEW DAMAGE FIELDS ------------------
        [Header("Damage / Crit Tuning")]
        [Tooltip("Non-crit random multiplier range (kept below weakest crit).")]
        [SerializeField] private Vector2 nonCritRandMulRange = new Vector2(0.80f, 1.10f);

        [SerializeField] private AnimationCurve nonCritRandDistribution = AnimationCurve.Linear(0, 0, 1, 1);

        [Tooltip("Ensure any non-crit roll can't exceed the weakest crit by this ratio.")]
        [SerializeField] private float minCritVsNonCritRatio = 1.50f;

        [Tooltip("Crit-only multiplier range.")]
        [SerializeField] private Vector2 critRandMulRange = new Vector2(1.00f, 4.00f);

        [SerializeField] private AnimationCurve critRandDistribution = AnimationCurve.Linear(0, 0, 1, 1);

        // cached from Configure()
        private AbilityConfig _cfg;
        private AbilityContext _lastCtx;

        public void Configure(AbilityContext ctx, AbilityConfig cfg)
        {
            _cfg = cfg ?? ctx.GetConfigOrNull(abilityId);
            _lastCtx = ctx;
        }

        public float Cast(AbilityContext ctx, Transform unusedTarget)
        {
            if (!ctx.caster)
            {
                Debug.LogWarning("[Shockwave] No caster transform.");
                return DefaultCooldown;
            }

            var casterNO = ctx.playerInit
                ? ctx.playerInit.GetComponentInParent<NetworkObject>()
                : null;

            if (!casterNO) //|| !casterNO.IsServer
            {
                Debug.LogWarning("[Shockwave] Cast() but not server.");
                return DefaultCooldown;
            }

            // pick forward from client snapshot (fixes 'always same dir')
            Vector3 fwd = ctx.hasAimForwardOverride
                ? ctx.aimForwardOverride
                : FlatForward(ctx.caster);

            // build terrain-following spline
            Vector3 casterGround = SampleGroundPos(ctx.caster.position);
            Vector3[] pathPoints = BuildGroundPath(casterGround, fwd);

            if (pathPoints.Length < 2)
            {
                Debug.LogWarning("[Shockwave] Path too short.");
                return DefaultCooldown;
            }

            // broadcast VFX to all clients
            var abilityNet = ctx.playerInit
                ? ctx.playerInit.GetComponentInParent<PlayerAbilityNet>()
                : null;

            if (abilityNet && abilityNet.IsServer)
            {
                abilityNet.PlayShockwaveClientRpc(
                    pathPoints,
                    abilityId,
                    ruptureDelaySeconds
                );
            }

            // schedule knockback+damage after brief telegraph delay
            StartCoroutine(DoRuptureAfterDelay(ctx, pathPoints, ruptureDelaySeconds));

            // cooldown
            float cd = (_cfg != null && _cfg.cooldown > 0f)
                ? _cfg.cooldown
                : DefaultCooldown;

            return cd;
        }

        private Vector3 FlatForward(Transform t)
        {
            Vector3 f = t.forward;
            f.y = 0f;
            if (f.sqrMagnitude < 0.0001f) f = t.forward;
            return f.normalized;
        }

        private Vector3[] BuildGroundPath(Vector3 startGround, Vector3 forwardFlatNorm)
        {
            List<Vector3> pts = new List<Vector3>();
            float step = Mathf.Max(0.5f, stepMeters);

            for (float d = 0f; d <= maxRangeMeters; d += step)
            {
                Vector3 raw = startGround + forwardFlatNorm * d;
                Vector3 g = SampleGroundPos(raw);
                pts.Add(g + Vector3.up * groundClearanceY);
            }
            return pts.ToArray();
        }

        private Vector3 SampleGroundPos(Vector3 worldPos)
        {
            Vector3 rayStart = new Vector3(worldPos.x, worldPos.y + groundProbeHeight, worldPos.z);

            if (Physics.Raycast(rayStart, Vector3.down, out var hit,
                    groundProbeHeight * 2f,
                    groundMask,
                    QueryTriggerInteraction.Ignore))
            {
                return hit.point;
            }
            return worldPos;
        }

        private IEnumerator DoRuptureAfterDelay(
            AbilityContext ctx,
            Vector3[] pathPoints,
            float delaySeconds)
        {
            if (delaySeconds > 0f)
                yield return new WaitForSeconds(delaySeconds);

            ApplyKnockbackAndDamageAlongPath(ctx, pathPoints);
        }

        // ------------------ DAMAGE MATH HELPERS ------------------
        /// <summary>
        /// Uses CombatMath just like LightningAbilityHandler.
        /// We:
        ///   1. Compute baseResult from CombatMath (includes crit yes/no).
        ///   2. Roll non-crit or crit multiplier ranges.
        ///   3. Return (finalDamage, isCrit).
        ///
        /// If anything fails, we fall back to a tiny hit so it's never 0.
        /// </summary>
        private (float dmg, bool isCrit) ComputeFinalDamageForTarget(
            AbilityContext ctx,
            EnemyInit defenderInit)
        {
            var defenderSnap = defenderInit ? defenderInit.Snapshot : default;

            var usedCfg = _cfg ?? ctx.GetConfigOrNull(abilityId);
            DamageResult baseResult;
            try
            {
                baseResult = CombatMath.ComputeDamage(ctx.playerInit.Snapshot, defenderSnap, usedCfg);
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[Shockwave] CombatMath.ComputeDamage threw: {ex}");
                baseResult = new DamageResult { finalDamage = 1f, isCrit = false };
            }

            // baseline from math
            float baseNonCrit = Mathf.Max(0.01f, baseResult.finalDamage);
            bool baseCrit = baseResult.isCrit;

            float finalDamage;

            if (!baseCrit)
            {
                // non-crit path
                float u = Random.value;
                float shaped = nonCritRandDistribution.Evaluate(u);
                float nonCritMul = Mathf.Lerp(nonCritRandMulRange.x, nonCritRandMulRange.y, shaped);
                float minCritGuess = baseNonCrit * Mathf.Max(1.01f, minCritVsNonCritRatio);

                finalDamage = Mathf.Min(baseNonCrit * nonCritMul, minCritGuess * 0.999f);
            }
            else
            {
                // crit path
                float u = Random.value;
                float sh = critRandDistribution.Evaluate(u);
                float mul = Mathf.Lerp(critRandMulRange.x, critRandMulRange.y, sh);

                finalDamage = Mathf.Max(0.01f, baseResult.finalDamage * mul);
            }

            return (finalDamage, baseCrit);
        }

        /// <summary>
        /// Apply damage + aggro exactly once to this enemy.
        /// </summary>
        private void DealDamageAndAggro(
            AbilityContext ctx,
            Rigidbody rb,
            Vector3 hitWorldPos)
        {
            // grab enemy root data
            var defenderInit = rb.GetComponentInParent<EnemyInit>();
            var health = rb.GetComponentInParent<Health>();
            var agent = rb.GetComponentInParent<EnemyAgent>();

            if (!health || !defenderInit)
                return; // nothing to damage

            // compute damage numbers
            (float finalDamage, bool isCrit) = ComputeFinalDamageForTarget(ctx, defenderInit);

            // figure out which client should see floating numbers
            // ulong attackerClientId = ulong.MaxValue;
            // NetworkObject casterNO = ctx.playerInit
            //     ? ctx.playerInit.GetComponentInParent<NetworkObject>()
            //     : null;

            // if (casterNO != null)
            //     attackerClientId = casterNO.OwnerClientId;

            var ownerNO = GetComponentInParent<NetworkObject>();
            ulong attackerId = ownerNO ? ownerNO.OwnerClientId : ulong.MaxValue;

            // actually apply HP loss + floating text (server-side)
            health.ApplyDamageDetailed(finalDamage, isCrit, hitWorldPos, attackerId);


            // aggro AI (chase the caster)
            if (agent && ctx.playerInit != null && markAggro)
                agent.OnDamagedBy(ctx.playerInit.transform);
        }

        // ------------------ MAIN HIT LOOP ------------------
        private void ApplyKnockbackAndDamageAlongPath(AbilityContext ctx, Vector3[] pts)
        {
            if (pts == null || pts.Length < 2)
                return;

            // cache caster rb so we don't knock/damage self
            Rigidbody casterRb = null;
            if (ctx.playerInit)
            {
                casterRb = ctx.playerInit.GetComponentInParent<Rigidbody>();
            }

            HashSet<Rigidbody> alreadyHit = new();

            float halfWidth = lineWidthMeters * 0.5f;

            for (int i = 0; i < pts.Length - 1; i++)
            {
                Vector3 segA = pts[i] + Vector3.up * 0.1f;
                Vector3 segB = pts[i + 1] + Vector3.up * 0.1f;

                Collider[] hits = Physics.OverlapCapsule(
                    segA, segB,
                    halfWidth,
                    knockbackLayers,
                    QueryTriggerInteraction.Ignore
                );

                foreach (var c in hits)
                {
                    if (!c) continue;
                    var rb = c.attachedRigidbody;
                    if (!rb) continue;

                    if (!alreadyHit.Add(rb))
                        continue; // already launched & damaged this rigidbody

                    if (ignoreCasterBody && rb == casterRb)
                        continue; // don't hurt/launch self

                    // direction to fling this body
                    Vector3 away = rb.worldCenterOfMass - pts[0];
                    away.y = 0f;
                    if (away.sqrMagnitude < 0.001f)
                        away = (segB - segA);

                    away.Normalize();

                    Vector3 launchVel =
                        away * horizontalLaunchStrength +
                        Vector3.up * verticalLaunchStrength;

                    // Try NavMesh-friendly launch first (KnockbackHandler)
                    var kb = rb.GetComponent<KnockbackHandler>()
                          ?? rb.GetComponentInParent<KnockbackHandler>();

                    if (kb != null && kb.IsServer)
                    {
                        kb.ServerApplyKnockback(launchVel);
                    }
                    else
                    {
                        // fallback pure physics
                        rb.isKinematic = false;
                        rb.useGravity = true;
                        rb.linearVelocity = Vector3.zero;
                        rb.angularVelocity = Vector3.zero;
                        rb.AddForce(launchVel, ForceMode.VelocityChange);
                    }

                    // DEAL DAMAGE + FLOATING TEXT + AGGRO
                    DealDamageAndAggro(ctx, rb, rb.worldCenterOfMass);
                }
            }
        }
    }
}
