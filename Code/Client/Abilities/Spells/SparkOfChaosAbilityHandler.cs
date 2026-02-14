using Unity.Netcode;
using UnityEngine;
using Riviana.Domain;

namespace Riviana.Client
{
    public sealed class SparkOfChaosAbilityHandler : MonoBehaviour, IAbilityHandler, ITargetOptionalAbility
    {
        [SerializeField] private string abilityId = "spark_of_chaos";
        [SerializeField] private float defaultCooldown = 12f;

        public string AbilityId => abilityId;
        public float DefaultCooldown => defaultCooldown;

        private AbilityConfig _cfg;
        private GameObject _prefab;

        public void Configure(AbilityContext ctx, AbilityConfig cfg)
        {
            _cfg = cfg ?? ctx.GetConfigOrNull(abilityId);
            if (ctx.prefabs != null && ctx.prefabs.TryGet(abilityId, out var entry))
                _prefab = entry.prefab;
        }

        public float Cast(AbilityContext ctx, Transform unusedTarget)
        {
            if (!NetworkManager.Singleton || !NetworkManager.Singleton.IsServer)
                return DefaultCooldown;

            if (_prefab == null)
                return DefaultCooldown;

            Vector3 spawnPos = ctx.muzzle ? ctx.muzzle.position : ctx.caster.position + Vector3.up * 1.1f;

            Vector3 aim = ctx.hasAimForwardOverride ? ctx.aimForwardOverride : ctx.caster.forward;
            aim.y = 0f;
            if (aim.sqrMagnitude < 0.0001f) aim = ctx.caster.forward;
            aim.y = 0f;
            if (aim.sqrMagnitude < 0.0001f) aim = Vector3.forward;
            aim.Normalize();

            Quaternion spawnRot = Quaternion.LookRotation(aim, Vector3.up);
            GameObject go = Instantiate(_prefab, spawnPos, spawnRot);
            var netObj = go.GetComponent<NetworkObject>();
            if (!netObj)
            {
                Debug.LogError("[SparkOfChaos] Prefab missing NetworkObject.");
                Destroy(go);
                return DefaultCooldown;
            }

            ulong attackerId = ulong.MaxValue;
            var casterNO = ctx.caster.GetComponentInParent<NetworkObject>();
            if (casterNO) attackerId = casterNO.OwnerClientId;

            var projectile = go.GetComponent<SparkOfChaosProjectile>();
            if (!projectile)
            {
                Debug.LogError("[SparkOfChaos] Prefab missing SparkOfChaosProjectile.");
                Destroy(go);
                return DefaultCooldown;
            }

            projectile.enemyLayer = ctx.enemyLayer;
            projectile.Initialize(aim, ctx.caster, attackerId, _cfg, ctx.playerInit.Snapshot);

            netObj.Spawn();

            var abilityNet = ctx.playerInit ? ctx.playerInit.GetComponentInParent<PlayerAbilityNet>() : null;
            if (abilityNet != null && abilityNet.IsServer)
            {
                float travelSeconds = projectile.maxDistance / Mathf.Max(0.1f, projectile.speed);
                float swapDuration = travelSeconds + projectile.dotDurationSeconds;
                abilityNet.ServerSwapOwnerAbility("spark_of_chaos", "micro_bolt", swapDuration);
                abilityNet.PlaySparkOfChaosCastSfxClientRpc(spawnPos);
            }

            return (_cfg != null && _cfg.cooldown > 0f) ? _cfg.cooldown : DefaultCooldown;
        }
    }
}
