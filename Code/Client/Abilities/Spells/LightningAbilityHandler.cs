using UnityEngine;
using Unity.Netcode;
using Riviana.Domain;
using Riviana.Client.AI;

namespace Riviana.Client
{
    /// <summary>
    /// Server-side lightning ability.
    /// - Calculates damage & aggro on the SERVER.
    /// - Applies damage via Health, telling it WHICH client should see floating numbers.
    /// - Asks PlayerAbilityNet (also on server) to broadcast a ClientRpc so EVERY client
    ///   spawns LightningBoltFx that visually links caster -> target (live follow if possible).
    /// </summary>
    public sealed class LightningAbilityHandler : MonoBehaviour, IAbilityHandler, IRequiresSelectedTarget
    {
        [Header("Ability")]
        [SerializeField] private string abilityId = "lightning_bolt";
        [SerializeField] private float defaultCooldown = 6.6f;
        public string AbilityId => abilityId;
        public float DefaultCooldown => defaultCooldown;

        [Header("Pitch Ranges (legacy SFX tuning, still serialized for future crit pitch logic)")]
        public Vector2 nonCritPitchRange = new(0.95f, 1.12f);
        public Vector2 critPitchRange = new(0.68f, 0.86f);
        public float impactPitchOffset = -0.02f;

        [Header("Non-crit Random Damage (kept below weakest crit)")]
        public Vector2 nonCritRandMulRange = new(0.80f, 1.10f);
        public AnimationCurve nonCritRandDistribution = AnimationCurve.Linear(0, 0, 1, 1);
        public float minCritVsNonCritRatio = 1.50f;

        [Header("Crit Random Damage (crits only)")]
        public Vector2 critRandMulRange = new(1.20f, 4.00f);
        public AnimationCurve critRandDistribution = AnimationCurve.Linear(0, 0, 1, 1);

        // cached from Configure()
        private AbilityConfig _cfg;
        private GameObject _prefab; // lightning bolt VFX prefab from registry

        public void Configure(AbilityContext ctx, AbilityConfig cfg)
        {
            // Cache config (can arrive late)
            _cfg = cfg ?? ctx.GetConfigOrNull(abilityId);

            // Cache prefab reference from registry (for clients to spawn VFX)
            if (_prefab == null && ctx.prefabs != null && ctx.prefabs.TryGet(abilityId, out var entry))
                _prefab = entry.prefab;
        }

        public float Cast(AbilityContext ctx, Transform target)
        {
            // ---------- 0. Guards ----------
            if (!target)
            {
                Debug.LogWarning("[Lightning] Cast aborted: target is null");
                return DefaultCooldown;
            }

            if (!target.GetComponentInParent<EnemyInit>())
            {
                Debug.LogWarning("[Lightning] Cast aborted: target is not an enemy");
                return DefaultCooldown;
            }

            var targetHealth = target.GetComponentInParent<Health>();
            if (targetHealth != null && targetHealth.IsDead)
            {
                Debug.LogWarning("[Lightning] Cast aborted: target is dead");
                return DefaultCooldown;
            }

            // Where the bolt should start (caster hand / muzzle / chest)
            Transform startT = ctx.muzzle ? ctx.muzzle : ctx.caster;
            if (!startT)
            {
                Debug.LogError("[Lightning] Cast aborted: no caster/muzzle Transform");
                return DefaultCooldown;
            }

            // ---------- 1. Resolve net IDs *before* damage ----------
            ulong casterNetId = 0;
            {
                var casterNO = ctx.playerInit
                    ? ctx.playerInit.GetComponentInParent<NetworkObject>()
                    : null;
                if (casterNO != null)
                    casterNetId = casterNO.NetworkObjectId;
            }

            ulong targetNetId = 0;
            {
                var targetNO = target.GetComponentInParent<NetworkObject>();
                if (targetNO != null)
                    targetNetId = targetNO.NetworkObjectId;
            }


            // Make sure we know which VFX prefab this ability uses
            if (_prefab == null && ctx.prefabs != null && ctx.prefabs.TryGet(abilityId, out var lateEntry))
                _prefab = lateEntry.prefab;
            if (_prefab == null)
            {
                Debug.LogError($"[Lightning] Cast aborted: prefab for '{abilityId}' is NULL. Check AbilityPrefabRegistry.");
                return DefaultCooldown;
            }

            // We'll snapshot world positions as fallback
            // (used by clients that cannot resolve NetworkObject IDs below)
            Vector3 fallbackStartPos = startT.position + Vector3.up * 1.2f;
            Vector3 fallbackEndPos = target.position + Vector3.up * 1.0f;

            // ---------- 1. Damage math ----------
            var defenderInit = target.GetComponent<EnemyInit>();
            var defenderSnap = defenderInit ? defenderInit.Snapshot : default;

            var usedCfg = _cfg ?? ctx.GetConfigOrNull(abilityId); // can be null, CombatMath should handle
            DamageResult baseResult;
            try
            {
                baseResult = CombatMath.ComputeDamage(ctx.playerInit.Snapshot, defenderSnap, usedCfg);
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[Lightning] CombatMath.ComputeDamage threw: {ex}");
                baseResult = new DamageResult { finalDamage = 1f, isCrit = false };
            }

            float baseNonCrit = Mathf.Max(0.01f, baseResult.finalDamage);

            bool baseCrit = baseResult.isCrit;
            float finalDamage;

            if (!baseCrit)
            {
                // roll a non-crit multiplier that's clamped below the weakest crit
                float u = Random.value;
                float shaped = nonCritRandDistribution.Evaluate(u);
                float nonCritMul = Mathf.Lerp(nonCritRandMulRange.x, nonCritRandMulRange.y, shaped);
                float minCritGuess = baseNonCrit * Mathf.Max(1.01f, minCritVsNonCritRatio);

                finalDamage = Mathf.Min(baseNonCrit * nonCritMul, minCritGuess * 0.999f);
            }
            else
            {
                // crit path: roll multiplier in critRandMulRange
                float u = Random.value;
                float sh = critRandDistribution.Evaluate(u);
                float mul = Mathf.Lerp(critRandMulRange.x, critRandMulRange.y, sh);

                finalDamage = Mathf.Max(0.01f, baseResult.finalDamage * mul);
            }

            // ---------- 2. Apply damage + aggro on the SERVER ----------
            var health = target.GetComponent<Health>();
            if (health)
            {
                // figure out which client should see the floating damage numbers
                // ulong attackerClientId = ulong.MaxValue;
                // NetworkObject casterNO = ctx.playerInit
                //     ? ctx.playerInit.GetComponentInParent<NetworkObject>()
                //     : null;

                // if (casterNO != null)
                //     attackerClientId = casterNO.OwnerClientId;

                var ownerNO = GetComponentInParent<NetworkObject>();
                ulong attackerId = ownerNO ? ownerNO.OwnerClientId : ulong.MaxValue;

                // IMPORTANT:
                // this Health.ApplyDamageDetailed() MUST be the newer version
                // that takes (float amount, bool crit, Vector3 hitPos, ulong attackerClientId)
                health.ApplyDamageDetailed(finalDamage, baseCrit, fallbackEndPos, attackerId);
            }

            // aggro AI
            var enemyAgent = target.GetComponentInParent<EnemyAgent>();
            if (enemyAgent)
            {
                // shove them into chase lock vs this caster
                if (ctx.playerInit != null)
                    enemyAgent.OnDamagedBy(ctx.playerInit.transform);
            }

            // ---------- 3. Broadcast bolt VFX to EVERY client ----------
            // We send:
            //   - casterNetId:  NetworkObjectId of the caster (so clients can follow the hand/muzzle)
            //   - targetNetId:  NetworkObjectId of the target (so clients can follow the enemy)
            //   - fallbackStartPos / fallbackEndPos in world space (if a client can't resolve IDs)
            //   - abilityId so client knows which prefab to spawn

            if (ctx.playerInit)
            {
                var abilityNet = ctx.playerInit.GetComponentInParent<PlayerAbilityNet>();
                if (abilityNet != null && abilityNet.IsServer)
                {
                    abilityNet.PlayLightningVfxClientRpc(
                        casterNetId,
                        targetNetId,
                        fallbackStartPos,
                        fallbackEndPos,
                        abilityId
                    );
                }
            }

            // ---------- 4. Cooldown ----------
            float cd = (usedCfg != null && usedCfg.cooldown > 0f)
                ? usedCfg.cooldown
                : DefaultCooldown;

            return cd;
        }
    }
}
